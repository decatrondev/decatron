using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Discord.Models;
using Decatron.Services.DiscordServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Decatron.Discord;

/// <summary>Until: hasta cuándo dura el silencio; en «untimeout», el que se quiere quitar (si alguien lo cambió después, no se toca).</summary>
public class MemberActionParams
{
    public string? RoleId { get; set; }
    public string? RoleName { get; set; }
    public string? Nick { get; set; }
    public DateTimeOffset? Until { get; set; }
    public bool Notify { get; set; }
    /// <summary>Al vetar: de cuántos días se borran los mensajes (0, 1 o 7).</summary>
    public int DeleteDays { get; set; }
    public int Minutes { get; set; }
    /// <summary>No se pudo publicar en el canal de registro.</summary>
    public bool LogFailed { get; set; }
    public string? Lang { get; set; }
}

/// <summary>Status: pending, ok, same (ya estaba así), skipped o failed. Before: el apodo que tenía. Told: ya se le avisó.</summary>
public class MemberActionTarget
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Status { get; set; } = "pending";
    public string? Error { get; set; }
    public string? Before { get; set; }
    public bool Told { get; set; }
}

public static class DiscordMemberRules
{
    public const int MaxTargets = 50, MaxNick = 32, MaxReason = 300, MaxMinutes = 28 * 24 * 60;
    public static readonly Dictionary<string, string> Needs = new()
    {
        ["role_add"] = "MANAGE_ROLES", ["role_remove"] = "MANAGE_ROLES", ["nick"] = "MANAGE_NICKNAMES", ["timeout"] = "MODERATE_MEMBERS", ["untimeout"] = "MODERATE_MEMBERS",
        ["kick"] = "KICK_MEMBERS", ["ban"] = "BAN_MEMBERS", ["unban"] = "BAN_MEMBERS"
    };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    public static string ToJson<T>(T value) => JsonSerializer.Serialize(value, Json);
    public static T Parse<T>(string json) where T : new() => JsonSerializer.Deserialize<T>(json, Json) ?? new();

    public static bool Can(GuildPerson p, string permission) => p.IsAdmin || (p.Permissions & DiscordPermissionBits.Bit(permission)) != 0;

    /// <summary>Por qué no se puede actuar sobre esta persona, o null. self: las cuentas de Discord de quien actúa.</summary>
    public static string? Locked(GuildSummary guild, List<GuildRole> roles, GuildMember m, GuildPerson actor, GuildPerson bot, ICollection<string> self)
    {
        if (m.Id == guild.OwnerId) return "owner";
        if (m.Id == actor.DiscordId || self.Contains(m.Id)) return "self";
        if (m.Bot) return "bot";
        var top = GuildPerson.From(guild, roles, m).TopPosition;
        return top >= bot.TopPosition ? "above_bot" : top >= actor.TopPosition ? "above_you" : null;
    }

    /// <summary>Por qué no se puede dar o quitar este rol, o null.</summary>
    public static string? RoleError(GuildSummary guild, GuildRole? role, GuildPerson actor, GuildPerson bot, bool add)
        => role == null || role.Id == guild.Id ? "role_missing"
            : role.Managed ? "role_managed"
            : add && (role.Permissions & DiscordPermissionBits.Administrator) != 0 ? "role_admin"
            : role.Position >= bot.TopPosition ? "role_above_bot"
            : role.Position >= actor.TopPosition ? "role_above_you" : null;
}

/// <summary>Cola en memoria; la verdad está en discord_member_actions.</summary>
public sealed class DiscordMemberActionQueue
{
    private readonly Channel<long> _ids = Channel.CreateUnbounded<long>();
    public void Add(long id) => _ids.Writer.TryWrite(id);
    public ChannelReader<long> Reader => _ids.Reader;
}

/// <summary>
/// Hace las acciones sobre miembros en segundo plano, persona por persona (.dev/plans/DISCORD_SERVIDORES_PLAN.md, parte 7), y retoma las que un
/// reinicio dejó a medias. Antes de cada persona vuelve a mirar en Discord quién es y si se la puede tocar.
/// </summary>
public sealed class DiscordMemberActionWorker : BackgroundService
{
    private const int Parallel = 2;
    private readonly IServiceProvider _services;
    private readonly DiscordMemberActionQueue _queue;
    private readonly ILogger<DiscordMemberActionWorker> _logger;

    public DiscordMemberActionWorker(IServiceProvider services, DiscordMemberActionQueue queue, ILogger<DiscordMemberActionWorker> logger) { _services = services; _queue = queue; _logger = logger; }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try
        {
            using var scope = _services.CreateScope();
            var pending = await scope.ServiceProvider.GetRequiredService<DecatronDbContext>().DiscordMemberActions.Where(a => a.Status == "running").OrderBy(a => a.Id).Select(a => a.Id).ToListAsync(stop);
            pending.ForEach(_queue.Add);
        }
        catch (Exception ex) when (!stop.IsCancellationRequested) { _logger.LogError(ex, "[Discord] No se pudo mirar si había acciones sobre miembros a medias"); }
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
                    var access = s.GetRequiredService<DiscordServerAccess>();
                    await RunAsync(id, s.GetRequiredService<DecatronDbContext>(), s.GetRequiredService<IDiscordGuildReader>(), s.GetRequiredService<IDiscordMemberWriter>(),
                        access.CheckAsync, access.DiscordIdsAsync, s.GetRequiredService<IDiscordDmSender>().SendDmAsync, _logger, stop);
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    _logger.LogError(ex, "[Discord] Falló la acción sobre miembros {Id}", id);
                    await StopAsync(id);
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { /* queda en «running» y se retoma al volver */ }
    }

    // Un error inesperado no puede dejar el servidor bloqueado con una acción eterna.
    private async Task StopAsync(long id)
    {
        try
        {
            using var scope = _services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<DecatronDbContext>().DiscordMemberActions.Where(a => a.Id == id && a.Status == "running")
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, "stopped").SetProperty(a => a.FinishedAt, DateTime.UtcNow));
        }
        catch (Exception ex) { _logger.LogError(ex, "[Discord] No se pudo cerrar la acción sobre miembros {Id}", id); }
    }

    public static async Task RunAsync(long id, DecatronDbContext db, IDiscordGuildReader reader, IDiscordMemberWriter writer, DiscordServerApplyWorker.AccessCheck access,
        Func<long, Task<List<string>>> identities, Func<string, string, Task<bool>> dm, ILogger logger, CancellationToken stop, Func<TimeSpan, Task>? wait = null)
    {
        var job = await db.DiscordMemberActions.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id && a.Status == "running", stop);
        if (job == null) return;
        var p = DiscordMemberRules.Parse<MemberActionParams>(job.Params);
        var targets = DiscordMemberRules.Parse<List<MemberActionTarget>>(job.Targets);
        Task Pause(int seconds) => wait?.Invoke(TimeSpan.FromSeconds(seconds)) ?? Task.Delay(TimeSpan.FromSeconds(seconds), stop);
        Task Save() { var json = DiscordMemberRules.ToJson(targets); return db.DiscordMemberActions.Where(a => a.Id == id).ExecuteUpdateAsync(s => s.SetProperty(a => a.Targets, json)); }

        var allowed = await access(job.UserId, job.ChannelOwnerId, job.GuildId, true);
        for (var i = 0; i < 5 && allowed.Error == "discord_error"; i++) { await Pause(10); allowed = await access(job.UserId, job.ChannelOwnerId, job.GuildId, true); }
        var stopped = allowed.Error != null || !allowed.CanEdit ? "no_access" : null;

        if (stopped == null)
        {
            var guild = await reader.GetGuildAsync(job.GuildId, true);
            var roles = await reader.GetRolesAsync(job.GuildId, true);
            var bot = GuildPerson.From(guild, roles, await reader.GetBotAsync(job.GuildId, true));
            var self = await identities(job.UserId);
            var need = DiscordMemberRules.Needs[job.Action];
            var role = roles.FirstOrDefault(r => r.Id == p.RoleId);
            stopped = !DiscordMemberRules.Can(allowed.Person!, need) ? "your_permission" : !DiscordMemberRules.Can(bot, need) ? "bot_permission"
                : job.Action is "role_add" or "role_remove" ? DiscordMemberRules.RoleError(guild, role, allowed.Person!, bot, job.Action == "role_add") : null;
            var reason = $"Decatron: {job.UserName}" + (job.Reason == null ? "" : $" · {job.Reason}");

            foreach (var target in stopped == null ? targets.Where(t => t.Status == "pending") : Enumerable.Empty<MemberActionTarget>())
            {
                stop.ThrowIfCancellationRequested();
                for (var attempt = 0; ; attempt++)
                {
                    try { (target.Status, target.Error) = await OneAsync(target); break; }
                    catch (DiscordApiException ex) when (ex.Status is not (429 or >= 500)) { (target.Status, target.Error) = ("failed", ex.Code == 10007 ? "left" : ex.Status == 403 ? "forbidden" : "rejected"); break; }
                    catch (Exception ex) when (ex is DiscordApiException or HttpRequestException or TaskCanceledException && !stop.IsCancellationRequested)
                    {
                        if (attempt < 2) { await Pause(3); continue; } // repetir es seguro: deja lo mismo
                        logger.LogWarning(ex, "[Discord] Sin respuesta en la acción sobre miembros {Id}", id);
                        (target.Status, target.Error) = ("failed", "unreachable"); break;
                    }
                }
                await Save();
            }

            async Task<(string, string?)> OneAsync(MemberActionTarget t)
            {
                if (job.Action == "unban")
                {
                    if (!await reader.IsBannedAsync(job.GuildId, t.Id)) return ("same", null);
                    await writer.UnbanAsync(job.GuildId, t.Id, reason);
                    reader.Forget(job.GuildId, t.Id);
                    return ("ok", null);
                }
                if (await reader.GetMemberAsync(job.GuildId, t.Id, true) is not { } m)
                {
                    if (job.Action == "kick") return ("same", "left");
                    if (job.Action != "ban") return ("skipped", "left");
                    // Si se fue antes, el veto sigue teniendo sentido: es lo que le impide volver.
                    if (self.Contains(t.Id)) return ("skipped", "self");
                    if (await reader.IsBannedAsync(job.GuildId, t.Id)) return ("same", null);
                    await writer.BanAsync(job.GuildId, t.Id, p.DeleteDays, reason);
                    reader.Forget(job.GuildId, t.Id);
                    return ("ok", null);
                }
                t.Name = m.DisplayName;
                if (DiscordMemberRules.Locked(guild, roles, m, allowed.Person!, bot, self) is { } no) return ("skipped", no);
                var now = DateTimeOffset.UtcNow;
                var muted = m.TimeoutUntil > now ? m.TimeoutUntil : null;
                switch (job.Action)
                {
                    case "role_add":
                        if (m.RoleIds.Contains(role!.Id)) return ("same", null);
                        await writer.AddRoleAsync(job.GuildId, m.Id, role.Id, reason);
                        m = m with { RoleIds = m.RoleIds.Append(role.Id).ToList() };
                        break;
                    case "role_remove":
                        if (!m.RoleIds.Contains(role!.Id)) return ("same", null);
                        await writer.RemoveRoleAsync(job.GuildId, m.Id, role.Id, reason);
                        m = m with { RoleIds = m.RoleIds.Where(r => r != role.Id).ToList() };
                        break;
                    case "nick":
                        if (m.Nick == p.Nick) return ("same", null);
                        t.Before = m.Nick;
                        await writer.SetNickAsync(job.GuildId, m.Id, p.Nick, reason);
                        m = m with { Nick = p.Nick };
                        break;
                    case "timeout":
                        if (GuildPerson.From(guild, roles, m).IsAdmin) return ("skipped", "target_admin"); // Discord no deja silenciar a un administrador
                        if (p.Until <= now) return ("skipped", "expired");
                        if (Same(muted, p.Until)) return ("same", null);
                        await writer.SetTimeoutAsync(job.GuildId, m.Id, p.Until, reason);
                        m = m with { TimeoutUntil = p.Until };
                        if (p.Notify) await NotifyAsync(m);
                        break;
                    case "kick" or "ban":
                        // El aviso va antes: después ya no comparten servidor y Discord no lo entrega.
                        if (p.Notify && !t.Told) { t.Told = true; await Save(); await NotifyAsync(m); }
                        if (job.Action == "kick") await writer.KickAsync(job.GuildId, m.Id, reason);
                        else await writer.BanAsync(job.GuildId, m.Id, p.DeleteDays, reason);
                        reader.Forget(job.GuildId, m.Id);
                        return ("ok", null);
                    default:
                        if (muted == null) return ("same", null);
                        if (p.Until != null && !Same(muted, p.Until)) return ("skipped", "changed");
                        await writer.SetTimeoutAsync(job.GuildId, m.Id, null, reason);
                        m = m with { TimeoutUntil = null };
                        break;
                }
                reader.Remember(job.GuildId, m);
                return ("ok", null);
            }

            // Un aviso que no llega (mensajes cerrados) no cambia el resultado.
            async Task NotifyAsync(GuildMember m)
            {
                var until = $"<t:{p.Until?.ToUnixTimeSeconds()}:f>"; // Discord lo enseña en la hora de cada persona
                var en = p.Lang == "en";
                var text = job.Action switch
                {
                    "kick" => en ? $"You have been kicked from **{guild.Name}**." : $"Te expulsaron de **{guild.Name}**.",
                    "ban" => en ? $"You have been banned from **{guild.Name}**." : $"Te vetaron de **{guild.Name}**.",
                    _ => en ? $"You have been timed out in **{guild.Name}** until {until}." : $"Te aislaron temporalmente en **{guild.Name}** hasta el {until}."
                } + (job.Reason == null ? "" : $"\n{(en ? "Reason" : "Motivo")}: {job.Reason}");
                try { await dm(m.Id, text); } catch (Exception ex) { logger.LogInformation("[Discord] No se pudo avisar por mensaje directo: {Error}", ex.Message); }
            }
        }

        if (stopped != null) foreach (var t in targets.Where(t => t.Status == "pending")) (t.Status, t.Error) = ("skipped", stopped);
        await Save();
        var status = stopped != null ? "stopped" : targets.All(t => t.Status is "ok" or "same") ? "done" : "partial";
        var end = DateTime.UtcNow;
        await db.DiscordMemberActions.Where(a => a.Id == id).ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, status).SetProperty(a => a.FinishedAt, end), CancellationToken.None);
        logger.LogInformation("[Discord] Acción {Action} {Id} en {Guild}: {Status}, {Ok} de {Total}", job.Action, id, job.GuildId, status, targets.Count(t => t.Status == "ok"), targets.Count);

        // Después de cerrarla: si el bot se reinicia justo aquí se pierde el mensaje, pero nunca sale dos veces.
        try
        {
            if (await db.DiscordMemberLogs.AsNoTracking().FirstOrDefaultAsync(l => l.GuildId == job.GuildId, CancellationToken.None) is { } log && DiscordMemberLogText.Of(job, p, targets, log) is { } text)
                await writer.PostAsync(log.ChannelId, text);
        }
        catch (Exception ex) when (ex is DiscordApiException or HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning("[Discord] No se pudo publicar la acción {Id} en el canal de registro: {Error}", id, ex.Message);
            p.LogFailed = true;
            var json = DiscordMemberRules.ToJson(p);
            await db.DiscordMemberActions.Where(a => a.Id == id).ExecuteUpdateAsync(s => s.SetProperty(a => a.Params, json), CancellationToken.None);
        }
    }

    // Discord guarda la fecha con menos precisión que la que se le manda.
    private static bool Same(DateTimeOffset? a, DateTimeOffset? b) => a != null && b != null && Math.Abs((a.Value - b.Value).TotalSeconds) < 2;
}
