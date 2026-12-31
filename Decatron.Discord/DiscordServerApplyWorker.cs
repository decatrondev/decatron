using System.Threading.Channels;
using Decatron.Data;
using Decatron.Discord.Models;
using Decatron.Services.DiscordServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Decatron.Discord;

/// <summary>Cola en memoria de aplicaciones por hacer; la verdad está en discord_server_applies.</summary>
public sealed class DiscordApplyQueue
{
    private readonly Channel<long> _ids = Channel.CreateUnbounded<long>();
    public void Add(long id) => _ids.Writer.TryWrite(id);
    public ChannelReader<long> Reader => _ids.Reader;
}

/// <summary>
/// Pasa los borradores a Discord en segundo plano (.dev/plans/DISCORD_SERVIDORES_PLAN.md, parte 3). Al arrancar retoma lo que un reinicio
/// dejó a medias. Solo tenant #1, que es el del bot y el de las tareas de fondo.
/// </summary>
public sealed class DiscordServerApplyWorker : BackgroundService
{
    private const int Parallel = 3; // servidores a la vez: comparten los límites de Discord del mismo bot
    private readonly IServiceProvider _services;
    private readonly DiscordApplyQueue _queue;
    private readonly ILogger<DiscordServerApplyWorker> _logger;

    public DiscordServerApplyWorker(IServiceProvider services, DiscordApplyQueue queue, ILogger<DiscordServerApplyWorker> logger) { _services = services; _queue = queue; _logger = logger; }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try
        {
            using var scope = _services.CreateScope();
            var pending = await scope.ServiceProvider.GetRequiredService<DecatronDbContext>().DiscordServerApplies.Where(a => a.Status == "running").OrderBy(a => a.Id).Select(a => a.Id).ToListAsync(stop);
            pending.ForEach(_queue.Add);
        }
        catch (Exception ex) when (!stop.IsCancellationRequested) { _logger.LogError(ex, "[Discord] No se pudo mirar si había aplicaciones a medias"); }
        await Task.WhenAll(Enumerable.Range(0, Parallel).Select(_ => LoopAsync(stop)));
    }

    private async Task LoopAsync(CancellationToken stop)
    {
        try
        {
            await foreach (var id in _queue.Reader.ReadAllAsync(stop))
            {
                try
                {
                    using var scope = _services.CreateScope();
                    var s = scope.ServiceProvider;
                    await RunAsync(id, s.GetRequiredService<DecatronDbContext>(), s.GetRequiredService<IDiscordGuildReader>(), s.GetRequiredService<IDiscordGuildWriter>(),
                        s.GetRequiredService<DiscordServerAccess>().CheckAsync, _logger, stop);
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    _logger.LogError(ex, "[Discord] Falló la aplicación {Id}", id);
                    await StopAsync(id);
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { /* el bot se apaga: queda en «running» y se retoma al volver */ }
    }

    // Un error inesperado no puede dejar el servidor bloqueado con una aplicación eterna.
    private async Task StopAsync(long id)
    {
        try
        {
            using var scope = _services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<DecatronDbContext>().DiscordServerApplies.Where(a => a.Id == id && a.Status == "running")
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, "stopped").SetProperty(a => a.FinishedAt, DateTime.UtcNow));
        }
        catch (Exception ex) { _logger.LogError(ex, "[Discord] No se pudo cerrar la aplicación {Id}", id); }
    }

    public delegate Task<GuildAccessResult> AccessCheck(long userId, long channelOwnerId, string guildId, bool fresh);

    public static async Task RunAsync(long id, DecatronDbContext db, IDiscordGuildReader reader, IDiscordGuildWriter writer, AccessCheck access, ILogger logger, CancellationToken stop, Func<TimeSpan, Task>? wait = null)
    {
        var job = await db.DiscordServerApplies.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id && a.Status == "running", stop);
        if (job == null) return;
        var state = ApplyState.Parse(job.State);
        var (was, design) = (ServerDesign.Parse(job.Before), ServerDesign.Parse(job.Design));
        Task Save() { var json = state.ToJson(); return db.DiscordServerApplies.Where(a => a.Id == id).ExecuteUpdateAsync(s => s.SetProperty(a => a.State, json)); }

        // Entre el inicio y ahora (o un reinicio) la persona pudo perder el acceso.
        var allowed = await access(job.UserId, job.ChannelOwnerId, job.GuildId, true);
        for (var i = 0; i < 5 && allowed.Error == "discord_error"; i++) { await (wait?.Invoke(TimeSpan.FromSeconds(10)) ?? Task.Delay(TimeSpan.FromSeconds(10), stop)); allowed = await access(job.UserId, job.ChannelOwnerId, job.GuildId, true); }
        var denied = allowed.Error ?? (allowed.CanEdit ? null : "not_primary");

        var applier = new ServerDesignApplier(reader, writer, job.GuildId, $"Decatron: {job.UserName}", DateTime.SpecifyKind(job.CreatedAt, DateTimeKind.Utc), was, design, state, Save, wait);
        if (denied == null) await applier.RunAsync(stop);
        else foreach (var step in state.Steps.Where(s => s.Status is "pending" or "running")) (step.Status, step.Error) = ("skipped", "no_access");

        // El borrador se pone al día con lo que hay en Discord. Si no se puede leer, se conservan al menos los ids de lo creado para no repetirlo.
        ServerDesign? live = null;
        var next = ServerDesignApplier.WithIds(design, state.Ids);
        try { (live, next) = await applier.FinishAsync(denied == null); }
        catch (Exception ex) when (ex is DiscordApiException or HttpRequestException or TaskCanceledException) { logger.LogWarning(ex, "[Discord] No se pudo comprobar el resultado de la aplicación {Id}", id); }

        var done = live != null && state.Left.Count == 0;
        var status = done ? "done" : denied != null ? "stopped" : "partial";
        await Save();
        var draft = db.DiscordServerDrafts.Where(d => d.GuildId == job.GuildId);
        if (done) await draft.ExecuteDeleteAsync(CancellationToken.None);
        else
        {
            var (json, start) = (next.ToJson(), (live ?? was).ToJson());
            await draft.ExecuteUpdateAsync(s => s.SetProperty(d => d.Base, start).SetProperty(d => d.Design, json).SetProperty(d => d.Revision, d => d.Revision + 1), CancellationToken.None);
        }
        var now = DateTime.UtcNow;
        await db.DiscordServerApplies.Where(a => a.Id == id).ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, status).SetProperty(a => a.FinishedAt, now), CancellationToken.None);
        logger.LogInformation("[Discord] Aplicación {Id} en {Guild}: {Status}, {Ok} pasos hechos, {Bad} no", id, job.GuildId, status, state.Steps.Count(s => s.Status == "ok"), state.Steps.Count(s => s.Status != "ok"));
    }
}
