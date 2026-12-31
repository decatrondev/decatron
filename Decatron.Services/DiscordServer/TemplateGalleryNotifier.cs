using System.Text;
using System.Text.Json;
using Decatron.Data;
using Decatron.Discord.Models;
using Decatron.Services.SoundLibrary;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.DiscordServer;

/// <summary>Envíos a la galería de plantillas de Discord y sus avisos al Discord de administración (DiscordSettings:AlertWebhookUrl). Un aviso perdido no frena nada.</summary>
public class TemplateGalleryNotifier
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly IConfiguration _config;
    private readonly ILogger<TemplateGalleryNotifier> _logger;

    public TemplateGalleryNotifier(IConfiguration config, ILogger<TemplateGalleryNotifier> logger) { _config = config; _logger = logger; }

    /// <summary>Pone en revisión una copia de la plantilla como está ahora, en lugar del envío anterior. La aprobada, si la hay, no se toca.</summary>
    public async Task SubmitAsync(DecatronDbContext db, long templateId)
    {
        var t = await db.DiscordDesignTemplates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == templateId);
        if (t == null) return;
        var again = await db.DiscordTemplatePublications.AnyAsync(p => p.TemplateId == templateId && p.Status == DiscordTemplatePublication.Pending);
        await db.DiscordTemplatePublications.Where(p => p.TemplateId == templateId && p.Status != DiscordTemplatePublication.Approved).ExecuteDeleteAsync();
        var row = new DiscordTemplatePublication { TemplateId = t.Id, UserId = t.UserId, Name = t.Name, Description = t.Description, Design = t.Design, Categories = t.Categories, Channels = t.Channels, Roles = t.Roles };
        db.DiscordTemplatePublications.Add(row);
        await db.SaveChangesAsync();
        if (!again) Send($"🧩 Plantilla de Discord por revisar: «{SoundTakedownNotifier.Plain(t.Name)}». https://decatron.net/admin/plantillas-discord");
    }

    /// <summary>Tras cambiar una plantilla que está en la galería o en revisión, la nueva versión se vuelve a revisar.</summary>
    public async Task ResubmitAsync(DecatronDbContext db, long templateId)
    {
        if (await db.DiscordTemplatePublications.AnyAsync(p => p.TemplateId == templateId && (p.Status == DiscordTemplatePublication.Approved || p.Status == DiscordTemplatePublication.Pending)))
            await SubmitAsync(db, templateId);
    }

    public void Reported(string name) => Send($"🚩 Reporte de la plantilla de Discord «{SoundTakedownNotifier.Plain(name)}». Sigue en la galería hasta que decidas: https://decatron.net/admin/plantillas-discord");

    private void Send(string message) => _ = Task.Run(async () =>
    {
        try
        {
            var url = _config["DiscordSettings:AlertWebhookUrl"];
            if (string.IsNullOrWhiteSpace(url)) return;
            var body = JsonSerializer.Serialize(new { content = message, allowed_mentions = new { parse = Array.Empty<string>() } });
            using var r = await Http.PostAsync(url, new StringContent(body, Encoding.UTF8, "application/json"));
            if (!r.IsSuccessStatusCode) _logger.LogWarning("[Discord] El aviso de la galería de plantillas no salió: {Status}", (int)r.StatusCode);
        }
        catch (Exception ex) { _logger.LogWarning("[Discord] El aviso de la galería de plantillas no salió: {Error}", ex.Message); }
    });
}
