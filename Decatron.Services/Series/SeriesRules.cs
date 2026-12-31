using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Decatron.Core.Models;
using Decatron.Services.LiveTranslation;
using Decatron.Services.ViewerRoles;

namespace Decatron.Services.Series
{
    /// <summary>Quién entra a la serie (game_series.entry).</summary>
    public sealed class SeriesEntry
    {
        /// <summary>everyone | followers | subscribers | vip | mods | list (solo los nombres de AllowNames).</summary>
        public string Mode { get; set; } = "everyone";
        public int MinSubTier { get; set; } = 1;
        public int MinFollowDays { get; set; }
        /// <summary>manual = el streamer revisa cada solicitud; auto = quien cumple entra directo mientras haya cupo.</summary>
        public string Approval { get; set; } = "manual";
        /// <summary>Nombres que entran siempre y sin revisión, separados por comas.</summary>
        public string AllowNames { get; set; } = "";
    }

    /// <summary>Lo que se edita en el panel. El modpack lo resuelve el servidor con Modrinth antes de guardar.</summary>
    public sealed class SeriesInput
    {
        public string? Name { get; set; }
        public string? Description { get; set; }
        public string? Visibility { get; set; }
        public int MaxPlayers { get; set; } = 20;
        public DateTime? StartsAt { get; set; }
        public DateTime? EndsAt { get; set; }
        public string? McVersion { get; set; }
        public string? Loader { get; set; }
        public string? PackProjectId { get; set; }
        public string? PackVersionId { get; set; }
        public string? ServerAddress { get; set; }
        public string? Rules { get; set; }
        public string? Question { get; set; }
        public SeriesEntry? Entry { get; set; }
        /// <summary>null = no se tocan (un panel abierto desde antes no los manda).</summary>
        public SeriesGateMessages? GateMessages { get; set; }
        /// <summary>null = no se toca; vacío = el color del launcher.</summary>
        public string? Accent { get; set; }
        /// <summary>null = no se tocan.</summary>
        public List<SeriesLink?>? Links { get; set; }
        /// <summary>null = no se tocan.</summary>
        public List<SeriesSponsor?>? Sponsors { get; set; }
    }

    /// <summary>La persona que pide entrar: su cuenta de Decatron (con todos sus nombres) y su cuenta de Minecraft.</summary>
    public sealed record SeriesPerson(long PersonId, string Platform, string Login, string DisplayName, IReadOnlyList<string> Logins, string McUuid, string McName)
    {
        /// <summary>Nombres que valen para «Invitados por nombre»: solo los de plataformas donde el streamer tiene canal. null = todos.</summary>
        public IReadOnlyList<string>? InviteLogins { get; init; }
        /// <summary>El dueño de la serie: entra siempre.</summary>
        public bool IsOwner { get; init; }
    }

    /// <summary>Lo que se sabe de la persona en una plataforma. null = no se sabe (nunca se adivina).</summary>
    public sealed record SeriesRole(bool? Mod, bool? Vip, int? SubTier, bool? Follower, DateTime? FollowedAt = null);

    /// <summary>¿Cumple el requisito? Unknown = no se pudo comprobar: decide el streamer.</summary>
    public enum SeriesCheck { Pass, Fail, Unknown }

    /// <summary>Reglas puras de las Series: validación, estados y quién entra. Sin base, red ni reloj propio.</summary>
    public static class SeriesRules
    {
        public const string Draft = "draft", Open = "open", Closed = "closed", Ended = "ended";
        public const string Pending = "pending", Accepted = "accepted", Rejected = "rejected", Removed = "removed", Left = "left";

        public static readonly string[] Modes = { "everyone", "followers", "subscribers", "vip", "mods", "list" };
        public static readonly string[] Loaders = { "vanilla", "fabric", "quilt", "forge", "neoforge" };

        private static readonly Regex McVersionRx = new(@"^\d{1,2}\.\d{1,2}(\.\d{1,2})?$", RegexOptions.Compiled);
        private static readonly Regex HostRx = new(@"^(?=.{1,253}$)([a-z0-9]([a-z0-9_-]{0,61}[a-z0-9])?\.)+[a-z][a-z0-9-]{0,61}[a-z0-9]$", RegexOptions.Compiled);
        private static readonly Regex McNameRx = new("^[A-Za-z0-9_]{1,16}$", RegexOptions.Compiled);
        private static readonly Regex UuidRx = new("^[0-9a-f]{32}$", RegexOptions.Compiled);
        private static readonly Regex ModrinthIdRx = new("^[A-Za-z0-9]{8}$", RegexOptions.Compiled);
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        public static bool IsActive(string status) => status is Open or Closed;
        public static bool IsModrinthId(string? id) => id != null && ModrinthIdRx.IsMatch(id);
        public static bool IsMcVersion(string? v) => v != null && McVersionRx.IsMatch(v);

        /// <summary>¿Es un nombre de dominio de internet? No vale una IP ni un nombre de la red de casa.</summary>
        public static bool IsPublicHost(string host) => HostRx.IsMatch(host) && !host.EndsWith(".local");

        // ── Ajustes ──

        public static SeriesEntry ReadEntry(string? json)
        {
            try { return NormalizeEntry(JsonSerializer.Deserialize<SeriesEntry>(string.IsNullOrWhiteSpace(json) ? "{}" : json, Json)); }
            catch (JsonException) { return NormalizeEntry(null); }
        }

        public static string WriteEntry(SeriesEntry e) => JsonSerializer.Serialize(e, Json);

        public static SeriesEntry NormalizeEntry(SeriesEntry? e) => new()
        {
            Mode = e != null && Modes.Contains(e.Mode) ? e.Mode : "everyone",
            MinSubTier = Math.Clamp(e?.MinSubTier ?? 1, 1, 3),
            MinFollowDays = Math.Clamp(e?.MinFollowDays ?? 0, 0, 3650),
            Approval = e?.Approval == "auto" ? "auto" : "manual",
            AllowNames = AccessEvaluator.NormalizeList(e?.AllowNames),
        };

        private static string Text(string? s, int max)
        {
            var clean = new string((s ?? "").Replace("\r\n", "\n").Where(c => c == '\n' || !char.IsControl(c)).ToArray()).Trim();
            if (clean.Length <= max) return clean;
            // No cortar un emoji por la mitad
            return (char.IsHighSurrogate(clean[max - 1]) ? clean[..(max - 1)] : clean[..max]).TrimEnd();
        }

        private static string Line(string? s, int max) => Text((s ?? "").Replace('\n', ' ').Replace('\r', ' '), max);

        /// <summary>
        /// Pasa lo editado a la serie, ya limpio. Devuelve el código del primer error (y no toca nada) o null.
        /// Códigos: invalid_name | invalid_dates | invalid_version | invalid_loader | invalid_address | invalid_link | invalid_sponsor.
        /// </summary>
        public static string? Apply(GameSeries s, SeriesInput input)
        {
            var name = Line(input.Name, 60);
            if (name.Length < 3) return "invalid_name";
            if (input.StartsAt != null && input.EndsAt != null && input.EndsAt <= input.StartsAt) return "invalid_dates";
            var version = (input.McVersion ?? "").Trim();
            if (version.Length > 0 && !IsMcVersion(version)) return "invalid_version";
            var loader = (input.Loader ?? "vanilla").Trim().ToLowerInvariant();
            if (!Loaders.Contains(loader)) return "invalid_loader";
            var address = NormalizeAddress(input.ServerAddress, out var ok);
            if (!ok) return "invalid_address";
            var links = SeriesLook.Clean(input.Links, out ok);
            if (!ok) return "invalid_link";
            var sponsors = SeriesSponsors.Clean(input.Sponsors, s.Id, out ok);
            if (!ok) return "invalid_sponsor";

            s.Name = name;
            s.Description = Text(input.Description, 600);
            s.Visibility = input.Visibility == "public" ? "public" : "link";
            s.MaxPlayers = (short)Math.Clamp(input.MaxPlayers, 1, SeriesTierLimits.MaxPlayers);
            s.StartsAt = input.StartsAt;
            s.EndsAt = input.EndsAt;
            s.McVersion = version;
            s.Loader = loader;
            s.ServerAddress = address;
            s.Rules = Text(input.Rules, 3000);
            s.Question = Line(input.Question, 200);
            s.Entry = WriteEntry(NormalizeEntry(input.Entry));
            if (input.Accent != null) s.Accent = SeriesLook.Accent(input.Accent);
            if (input.Links != null) s.Links = SeriesLook.Write(links);
            if (input.Sponsors != null) s.Sponsors = SeriesSponsors.Write(sponsors);
            if (input.GateMessages != null) s.GateMessages = SeriesGateMessages.Write(input.GateMessages);
            return null;
        }

        /// <summary>
        /// «Play.MiServer.net:25565» → «play.miserver.net:25565». Vacío = null y válido (se puede poner después). No acepta direcciones
        /// de la red de casa (192.168.x, 10.x, localhost): nadie de fuera podría entrar.
        /// </summary>
        public static string? NormalizeAddress(string? raw, out bool ok)
        {
            ok = true;
            var a = (raw ?? "").Trim().ToLowerInvariant();
            if (a.Length == 0) return null;
            ok = false;
            var parts = a.Split(':');
            if (parts.Length > 2) return null;
            if (parts.Length == 2 && !(int.TryParse(parts[1], out var port) && port is > 0 and < 65536 && parts[1].All(char.IsAsciiDigit))) return null;
            var host = parts[0];
            if (Regex.IsMatch(host, @"^[\d.]+$"))
            {
                if (host.Count(c => c == '.') != 3 || !IPAddress.TryParse(host, out var ip)) return null;
                var b = ip.GetAddressBytes();
                var local = b[0] is 0 or 10 or 127 or >= 224 || (b[0] == 192 && b[1] == 168) || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 169 && b[1] == 254);
                if (local) return null;
            }
            else if (!IsPublicHost(host)) return null;
            ok = true;
            return a;
        }

        // ── Estados ──

        /// <summary>
        /// ¿Se puede pasar a ese estado? draft→open; open↔closed; open/closed→ended; ended→open.
        /// activeOthers = otras series del canal abiertas o cerradas. Códigos: ok | invalid_status | need_version | active_limit.
        /// </summary>
        public static string CanMove(GameSeries s, string to, int activeOthers, SeriesTierLimits limits)
        {
            var valid = (s.Status, to) is (Draft, Open) or (Open, Closed) or (Closed, Open) or (Open, Ended) or (Closed, Ended) or (Ended, Open);
            if (!valid) return "invalid_status";
            if (to == Open && s.McVersion.Length == 0) return "need_version";
            if (!IsActive(s.Status) && IsActive(to) && activeOthers >= limits.MaxActive) return "active_limit";
            return "ok";
        }

        // ── Quién entra ──

        /// <summary>
        /// ¿Cumple el requisito con lo que se sabe de cada plataforma vinculada? Basta con una. Cada nivel incluye a los de arriba
        /// (un moderador cumple «suscriptores»). Si ninguna cumple pero alguna no se pudo comprobar, Unknown.
        /// </summary>
        public static SeriesCheck Check(SeriesEntry e, IEnumerable<SeriesRole> roles, DateTime now)
        {
            if (e.Mode == "everyone") return SeriesCheck.Pass;
            if (e.Mode == "list") return SeriesCheck.Fail;
            var result = SeriesCheck.Fail;
            foreach (var r in roles)
            {
                var steps = new List<bool?> { r.Mod };
                if (e.Mode is "vip" or "subscribers" or "followers") steps.Add(r.Vip);
                if (e.Mode == "subscribers") steps.Add(r.SubTier is null ? null : r.SubTier >= e.MinSubTier);
                if (e.Mode == "followers")
                {
                    steps.Add(r.SubTier is null ? null : r.SubTier > 0);
                    steps.Add(r.Follower != true || e.MinFollowDays == 0 ? r.Follower
                        : r.FollowedAt is null ? null : (now - r.FollowedAt.Value).TotalDays >= e.MinFollowDays);
                }
                if (steps.Any(x => x == true)) return SeriesCheck.Pass;
                if (steps.Any(x => x is null)) result = SeriesCheck.Unknown;
            }
            return result;
        }

        /// <summary>
        /// Junta lo que Twitch respondió en vivo con lo guardado. Un «no» de Twitch solo vale si el token tenía el permiso para preguntarlo;
        /// si no, manda lo guardado y, si tampoco está, no se sabe.
        /// </summary>
        public static SeriesRole Merge(ViewerRole? live, IReadOnlySet<string>? scopes, string mode, ViewerRoleFacts saved)
        {
            bool Asked(string scope) => live != null && scopes?.Contains(scope) == true;
            var mods = live != null && scopes != null && StreamerRoleService.ScopeMods.Any(scopes.Contains);
            var vips = mode is "followers" or "subscribers" or "vip" && Asked(StreamerRoleService.ScopeVips);
            var subs = mode is "followers" or "subscribers" && Asked(StreamerRoleService.ScopeSubs);
            var follows = mode == "followers" && Asked(StreamerRoleService.ScopeFollowers);
            return new SeriesRole(
                mods ? live!.IsMod : saved.Mod,
                vips ? live!.IsVip : saved.Vip,
                subs ? live!.SubTier : saved.SubTier,
                follows ? live!.FollowedAt != null : saved.Follower,
                follows ? live!.FollowedAt : null);
        }

        /// <summary>Sin entrada por rol no hace falta preguntarle nada a las plataformas.</summary>
        public static bool ByRole(SeriesEntry e) => e.Mode is not ("everyone" or "list");

        // ── Lo que ve quien pide entrar (Decatron Launcher) ──

        /// <summary>¿Puede ver la serie? Un borrador no lo ve nadie de fuera; una terminada, solo quien ya estaba.</summary>
        public static bool CanSee(GameSeries s, bool isOwner, string? myStatus) => s.Status switch
        {
            Draft => isOwner,
            Ended => isOwner || (myStatus != null && myStatus != Left),
            _ => true,
        };

        /// <summary>¿Recibe la dirección del servidor? Solo un aceptado (sin bloqueo) mientras la serie está activa.</summary>
        public static bool CanPlay(GameSeries s, string? myStatus, bool blocked) => IsActive(s.Status) && myStatus == Accepted && !blocked;

        public static bool IsNamed(SeriesEntry e, IEnumerable<string> logins)
        {
            var names = AccessEvaluator.ParseList(e.AllowNames);
            return logins.Any(l => names.Contains(l.ToLowerInvariant()));
        }

        /// <summary>
        /// Qué pasa con una solicitud. Code: accepted | pending | not_open | full | not_eligible.
        /// NeedsCheck: el requisito no se pudo comprobar y lo decide el streamer, aunque la serie sea automática.
        /// </summary>
        public static (string Code, bool NeedsCheck) Decide(GameSeries s, SeriesEntry e, bool named, SeriesCheck check, int accepted)
        {
            if (s.Status != Open) return ("not_open", false);
            if (!named && check == SeriesCheck.Fail) return ("not_eligible", false);
            var direct = named || (e.Approval == "auto" && check == SeriesCheck.Pass);
            if (direct) return accepted >= s.MaxPlayers ? ("full", false) : (Accepted, false);
            return (Pending, check == SeriesCheck.Unknown);
        }

        /// <summary>«a1b2-…» → 32 letras en minúsculas; null si no es un identificador de Minecraft.</summary>
        public static string? NormalizeUuid(string? raw)
        {
            var u = (raw ?? "").Replace("-", "").Trim().ToLowerInvariant();
            return UuidRx.IsMatch(u) ? u : null;
        }

        public static bool IsMcName(string? n) => n != null && McNameRx.IsMatch(n);

        /// <summary>¿Está bloqueada esta persona? Por cuenta de Decatron, por cualquiera de sus nombres o por su Minecraft.</summary>
        public static bool IsBlocked(IEnumerable<GameSeriesBlock> blocks, long seriesId, SeriesPerson p) => blocks.Any(b =>
            (b.SeriesId == null || b.SeriesId == seriesId) &&
            ((b.PersonId != null && b.PersonId == p.PersonId) || p.Logins.Contains(b.Login, StringComparer.OrdinalIgnoreCase) || (b.McUuid != null && b.McUuid == p.McUuid)));

        public static string CleanText(string? s, int max) => Text(s, max);
        public static string CleanLine(string? s, int max) => Line(s, max);
        public static string CleanAnswer(string? a) => Text(a, 300);
        public static string CleanNote(string? n) => Line(n, 200);

        /// <summary>Un solo nombre de usuario válido, en minúsculas y sin @; null si no lo es.</summary>
        public static string? CleanLogin(string? raw)
        {
            var set = AccessEvaluator.ParseList(raw);
            return set.Count == 1 ? set.First() : null;
        }
    }
}
