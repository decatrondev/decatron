using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Helpers;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Accounts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>
    /// Ajustes del comando del chat de la cuenta (sound_board_channels.settings → "command"). Base decidida 2026-12-18:
    /// !sonido con alias !sound y !sonidos para ver los sonidos (el enlace de la página pública o, si está apagada, la lista en el chat). Rol y esperas son los
    /// VALORES DE LOS BOTONES NUEVOS (y de los migrados al armar el tablero): suscriptores, VIP, moderadores y Lead Moderators,
    /// 2 min por persona y 30 s por sonido. Manda lo de cada botón. Todo editable en «Formas de pedir».
    /// </summary>
    public record BoardCommandSettings(bool Enabled, string Name, IReadOnlyList<string> Aliases, string Role, int UserCooldownS, int SoundCooldownS, string ListCommand)
    {
        public static readonly BoardCommandSettings Default = new(true, "sonido", new[] { "sound" }, "subs", 120, 30, "sonidos");
        public const int AliasesMax = 5;

        public static BoardCommandSettings Parse(string? settingsJson)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(settingsJson)) return Default;
                var root = JsonDocument.Parse(settingsJson).RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("command", out var c) || c.ValueKind != JsonValueKind.Object) return Default;
                bool B(string k, bool d) => c.TryGetProperty(k, out var v) ? v.ValueKind == JsonValueKind.True || (v.ValueKind != JsonValueKind.False && d) : d;
                int I(string k, int d) => c.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)
                    ? Math.Clamp(n, 0, SoundBoardRules.CooldownMaxS) : d;
                string? S(string k) => c.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                var aliases = c.TryGetProperty("aliases", out var a) && a.ValueKind == JsonValueKind.Array
                    ? a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => SoundBoardRules.CleanCommand(x.GetString())).OfType<string>()
                        .Distinct().Take(AliasesMax).ToArray()
                    : Default.Aliases.ToArray();
                var role = S("role");
                return new(B("enabled", Default.Enabled),
                    SoundBoardRules.CleanCommand(S("name")) ?? Default.Name,
                    aliases,
                    role != null && SoundBoardRules.Roles.Contains(role) ? role : Default.Role,
                    I("userCooldownS", Default.UserCooldownS),
                    I("soundCooldownS", Default.SoundCooldownS),
                    SoundBoardRules.CleanCommand(S("listCommand")) ?? Default.ListCommand);
            }
            catch (JsonException) { return Default; }
        }

        /// <summary>Lo que se guarda (JSON del panel).</summary>
        public Dictionary<string, object> ToJson() => new()
        {
            ["enabled"] = Enabled, ["name"] = Name, ["aliases"] = Aliases, ["role"] = Role,
            ["userCooldownS"] = UserCooldownS, ["soundCooldownS"] = SoundCooldownS, ["listCommand"] = ListCommand,
        };
    }

    /// <summary>Qué pidió el mensaje del chat.</summary>
    public enum BoardChatKind { None, List, Play }

    public record BoardChatIntent(BoardChatKind Kind, string? Word, bool ByName);

    /// <summary>F4.2 — Reglas puras del comando del chat del tablero.</summary>
    public static class SoundBoardChat
    {
        public const int MaxChatLength = 480;

        /// <summary>
        /// Lee un mensaje: «!sonidos» (o «!sonido» solo) = lista; «!sonido risa» / «!sound risa» = el botón «risa» (por su comando o
        /// por su nombre); «!risa» = el botón con ese comando propio. None si no es del tablero.
        /// </summary>
        public static BoardChatIntent Parse(string message, BoardCommandSettings s)
        {
            var parts = (message ?? "").Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || !parts[0].StartsWith('!') || parts[0].Length < 2) return new(BoardChatKind.None, null, false);
            var word = parts[0][1..].ToLowerInvariant();
            var rest = parts.Length > 1 ? parts[1].Trim() : "";
            if (word == s.ListCommand) return new(BoardChatKind.List, null, false);
            if (word == s.Name || s.Aliases.Contains(word))
                return rest.Length == 0 ? new(BoardChatKind.List, null, false) : new(BoardChatKind.Play, rest, true);
            return new(BoardChatKind.Play, word, false);
        }

        /// <summary>Nombre comparable: minúsculas y espacios simples.</summary>
        public static string Norm(string? s) => string.Join(' ', (s ?? "").ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        /// <summary>El botón que pide el mensaje entre los del perfil activo, o null. Por nombre: primero el comando, después el nombre.</summary>
        public static SoundBoardButton? Find(IReadOnlyList<SoundBoardButton> buttons, BoardChatIntent intent)
        {
            if (intent.Kind != BoardChatKind.Play || string.IsNullOrEmpty(intent.Word)) return null;
            var usable = buttons.Where(b => b.CommandEnabled).ToList();
            if (!intent.ByName) return usable.FirstOrDefault(b => b.Command == intent.Word);
            var asCommand = SoundBoardRules.CleanCommand(intent.Word);
            var target = Norm(intent.Word);
            return usable.FirstOrDefault(b => asCommand != null && b.Command == asCommand)
                ?? usable.FirstOrDefault(b => Norm(b.Name) == target);
        }

        /// <summary>Nivel del que escribe: 0 cualquiera, 1 seguidor, 2 suscriptor, 3 VIP, 4 moderador o Lead Moderator, 5 el canal.</summary>
        public static int Level(CommandContext ctx, bool isFollower) =>
            ctx.IsBroadcaster ? 5 : ctx.IsModerator || ctx.IsLeadModerator ? 4 : ctx.IsVip ? 3 : ctx.IsSubscriber ? 2 : isFollower ? 1 : 0;

        /// <summary>Nivel mínimo de un rol (everyone, followers, subs, vip, mods).</summary>
        public static int Need(string role) => Math.Max(0, Array.IndexOf(SoundBoardRules.Roles, role));

        /// <summary>F4.3 — Respuesta corta del bot a una orden de moderación de la cola.</summary>
        public static string QueueReply(string action, int affected, bool en) => action switch
        {
            "skip" => affected > 0 ? (en ? "🔊 Sound skipped." : "🔊 Sonido saltado.") : (en ? "🔊 Nothing is playing." : "🔊 No está sonando nada."),
            "pause" => en ? "🔊 Sound queue paused." : "🔊 Cola de sonidos en pausa.",
            "resume" => en ? "🔊 Sound queue resumed." : "🔊 La cola de sonidos sigue.",
            "clear" => en ? $"🔊 Sound queue cleared ({affected})." : $"🔊 Cola de sonidos vaciada ({affected}).",
            _ => "",
        };

        /// <summary>Lista de comandos para el chat («!risa, !pedo, Aplausos…»), recortada al largo del chat.</summary>
        public static string ListText(string prefix, IEnumerable<SoundBoardButton> buttons, string commandName)
        {
            var items = buttons.Select(b => b.Command != null ? "!" + b.Command : b.Name).ToList();
            var text = prefix;
            var shown = 0;
            foreach (var i in items)
            {
                var add = (shown == 0 ? "" : ", ") + i;
                if (text.Length + add.Length > MaxChatLength - 30) break;
                text += add; shown++;
            }
            if (shown < items.Count) text += $" (+{items.Count - shown})";
            return text + $" · !{commandName} <nombre>";
        }
    }

    /// <summary>
    /// F4.2 — Comando del chat del tablero en Twitch y Kick. CommandService pregunta aquí al FINAL (después de los comandos del bot,
    /// de cada módulo y de los propios del streamer): un comando que ya existe siempre gana. Devuelve false si el canal no tiene el
    /// tablero a cargo o el mensaje no es del tablero, para que siga su camino. Enfriamientos o sin permiso: no responde, solo registra.
    /// </summary>
    public sealed class SoundBoardChatHandler
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly AccountChannelResolver _accounts;
        private readonly ILogger<SoundBoardChatHandler> _logger;
        private static readonly ConcurrentDictionary<long, SemaphoreSlim> Locks = new();
        /// <summary>El turno de la cuenta: un pedido a la vez, venga del chat o de la extensión.</summary>
        internal static SemaphoreSlim GateOf(long ownerId) => Locks.GetOrAdd(ownerId, _ => new SemaphoreSlim(1, 1));
        private readonly ConcurrentDictionary<long, DateTime> _lastList = new();
        private static readonly TimeSpan ListCooldown = TimeSpan.FromSeconds(30);

        public SoundBoardChatHandler(IServiceScopeFactory scopes, AccountChannelResolver accounts, ILogger<SoundBoardChatHandler> logger)
        {
            _scopes = scopes; _accounts = accounts; _logger = logger;
        }

        private static string PlatformOf(CommandContext ctx)
            => ctx.Metadata != null && ctx.Metadata.TryGetValue("platform", out var p) && string.Equals(p?.ToString(), "kick", StringComparison.OrdinalIgnoreCase) ? "kick" : "twitch";

        public async Task<bool> TryHandleAsync(CommandContext ctx, IMessageSender sender)
        {
            if (ctx.ChannelUserId is not long rowUserId || !(ctx.Message ?? "").TrimStart().StartsWith('!')) return false;
            try
            {
                var account = await _accounts.ResolveByUserIdAsync(rowUserId);
                var ownerId = account?.Principal.UserId ?? rowUserId;
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                var channel = await db.SoundBoardChannels.AsNoTracking()
                    .Where(c => c.ChannelOwnerId == ownerId && c.Enabled && c.MigratedAt != null && c.ActiveBoardId != null)
                    .Select(c => new { c.ActiveBoardId, c.Settings }).FirstOrDefaultAsync();
                if (channel == null) return false;

                var settings = BoardCommandSettings.Parse(channel.Settings);
                if (!settings.Enabled) return false;
                var intent = SoundBoardChat.Parse(ctx.Message!, settings);
                if (intent.Kind == BoardChatKind.None) return false;

                var buttons = await db.SoundBoardButtons.AsNoTracking().Where(b => b.BoardId == channel.ActiveBoardId && b.ChannelOwnerId == ownerId)
                    .OrderBy(b => b.SortOrder).ThenBy(b => b.Id).ToListAsync();

                if (intent.Kind == BoardChatKind.List)
                {
                    var now0 = DateTime.UtcNow;
                    if (_lastList.TryGetValue(ownerId, out var last) && now0 - last < ListCooldown) return true;
                    _lastList[ownerId] = now0;
                    var lang = await db.Users.AsNoTracking().Where(u => u.Id == ownerId).Select(u => u.PreferredLanguage).FirstOrDefaultAsync();
                    var en = lang != null && lang.StartsWith("en", StringComparison.OrdinalIgnoreCase);
                    // F6.1: con la página pública encendida, el enlace; apagada, la lista de comandos como antes (decidido 2026-12-21)
                    if (account != null && BoardPageSettings.Parse(channel.Settings).Enabled && buttons.Any(b => b.Enabled))
                    {
                        var url = await scope.ServiceProvider.GetRequiredService<SoundPublicPageService>().UrlAsync(account, en);
                        await sender.SendMessageAsync(ctx.Channel, SoundPublicPageRules.ChatLink(url, en));
                        return true;
                    }
                    var visible = buttons.Where(b => b.Enabled && b.CommandEnabled).ToList();
                    var text = visible.Count == 0
                        ? (en ? "🔊 There are no sounds on the board right now." : "🔊 Por ahora no hay sonidos en el tablero.")
                        : SoundBoardChat.ListText(en ? "🔊 Sounds: " : "🔊 Sonidos: ", visible, settings.Name);
                    if (en) text = text.Replace(" <nombre>", " <name>");
                    await sender.SendMessageAsync(ctx.Channel, text);
                    return true;
                }

                // F4.3 — «!sonido saltar|pausar|seguir|vaciar»: palabras reservadas para moderar la cola (ganan a un botón con ese nombre).
                if (intent.ByName && SoundBoardQueueRules.ParseAction(intent.Word) is string action)
                {
                    await ModerateAsync(ctx, sender, scope.ServiceProvider, db, ownerId, channel.Settings, action);
                    return true;
                }

                var button = SoundBoardChat.Find(buttons, intent);
                if (button == null) return intent.ByName; // «!sonido algo» que no existe: es del tablero, sin respuesta; «!algo» sigue su camino
                await PlayAsync(ctx, scope.ServiceProvider, db, account, ownerId, settings, button);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[SoundBoard] Error con el comando del chat en {Channel}", ctx.Channel);
                return false;
            }
        }

        /// <summary>
        /// F4.3 — Orden de moderación de la cola desde el chat. Sin permiso: no responde (como los disparos). Con permiso: aplica la
        /// orden y confirma con una respuesta corta (decidido 2026-12-18).
        /// </summary>
        private async Task ModerateAsync(CommandContext ctx, IMessageSender sender, IServiceProvider sp, DecatronDbContext db, long ownerId,
            string? settingsJson, string action)
        {
            var who = BoardQueueSettings.Parse(settingsJson).Moderators;
            if (!SoundBoardQueueRules.CanModerate(ctx, who))
            {
                _logger.LogDebug("[SoundBoard] {User} sin permiso para moderar la cola en {Channel}", ctx.Username, ctx.Channel);
                return;
            }
            var affected = await sp.GetRequiredService<SoundBoardQueueService>()
                .ApplyAsync(ownerId, action, "chat", PlatformOf(ctx), ctx.UserId, ctx.Username);
            if (affected == null) return;
            var lang = await db.Users.AsNoTracking().Where(u => u.Id == ownerId).Select(u => u.PreferredLanguage).FirstOrDefaultAsync();
            var en = lang != null && lang.StartsWith("en", StringComparison.OrdinalIgnoreCase);
            await sender.SendMessageAsync(ctx.Channel, SoundBoardChat.QueueReply(action, affected.Value, en));
        }

        private async Task PlayAsync(CommandContext ctx, IServiceProvider sp, DecatronDbContext db, AccountChannels? account, long ownerId,
            BoardCommandSettings settings, SoundBoardButton button)
        {
            var platform = PlatformOf(ctx);
            var now = DateTime.UtcNow;
            var trigger = sp.GetRequiredService<ISoundAlertTriggerService>();
            // F4.5b — rol de quien pide: las insignias del mensaje encima de la tabla de roles (para «Populares entre suscriptores / seguidores»)
            var (viewerRole, viewerRoleExact) = await ChatRoleAsync(db, account, platform, ctx);
            var play = new BoardButtonPlay(ctx.ChannelUserId!.Value, (ctx.Channel ?? "").ToLowerInvariant(), ownerId, button.Id, platform, "command",
                ctx.UserId, ctx.Username, button.Name, ApplyButtonLimits: true, ViewerRole: viewerRole, ViewerRoleExact: viewerRoleExact);

            async Task Skip(string reason)
            {
                db.SoundBoardPlays.Add(new SoundBoardPlay
                {
                    ChannelOwnerId = ownerId, ButtonId = button.Id, ButtonName = button.Name, Platform = platform, Via = "command",
                    ViewerId = Cut(ctx.UserId, 64), ViewerLogin = Cut(ctx.Username, 100), Status = "skipped", Reason = reason,
                    ViewerRole = viewerRole, ViewerRoleExact = viewerRoleExact, CreatedAt = now,
                });
                await db.SaveChangesAsync();
            }

            // Quién puede y cuánto esperar: los del botón (decisión 2026-12-18: lo del comando son los valores de los botones nuevos).
            // Seguidor: la lista guardada, sin llamar a la plataforma. Lead Moderators y el canal siempre pueden.
            var need = SoundBoardChat.Need(button.AllowedRole);
            var level = SoundBoardChat.Level(ctx, false);
            if (level < need && need == 1) level = SoundBoardChat.Level(ctx, await IsFollowerAsync(db, account, platform, ctx));
            if (level < need) { await Skip("role"); return; }

            // Un pedido a la vez por cuenta: los enfriamientos se leen y se escriben sin que otro se cuele en medio.
            var gate = GateOf(ownerId);
            await gate.WaitAsync();
            try
            {
                await trigger.PlayBoardButtonAsync(play); // revisa los enfriamientos y el límite por directo del botón y registra el uso
            }
            finally { gate.Release(); }
        }

        private static async Task<(string? Role, bool? Exact)> ChatRoleAsync(DecatronDbContext db, AccountChannels? account, string platform, CommandContext ctx)
        {
            try
            {
                var broadcaster = platform == "kick" ? account?.KickId : account?.TwitchId ?? ctx.ChannelTwitchId;
                var table = await new Decatron.Services.ViewerRoles.ViewerRoleService(db).GetAsync(platform, broadcaster, ctx.UserId);
                var facts = Decatron.Services.ViewerRoles.ViewerRoleRules.MergeChat(platform, table, ctx.IsBroadcaster, ctx.IsLeadModerator,
                    ctx.IsModerator, ctx.IsVip, ctx.IsSubscriber);
                return Decatron.Services.ViewerRoles.ViewerRoleRules.ForPlay(facts);
            }
            catch (Exception) { return (null, null); } // el rol es solo para estadísticas: nunca frena el pedido
        }

        private static async Task<bool> IsFollowerAsync(DecatronDbContext db, AccountChannels? account, string platform, CommandContext ctx)
        {
            var broadcaster = platform == "kick" ? account?.KickId : account?.TwitchId ?? ctx.ChannelTwitchId;
            if (broadcaster == null || string.IsNullOrEmpty(ctx.UserId)) return false;
            var p = platform == "kick" ? FollowerPlatforms.Kick : FollowerPlatforms.Twitch;
            return await db.ChannelFollowers.AsNoTracking().AnyAsync(f => f.Platform == p && f.BroadcasterId == broadcaster && f.UserId == ctx.UserId && f.IsFollowing == 0);
        }

        private static string? Cut(string? v, int max) => v == null || v.Length <= max ? v : v[..max];
    }
}
