using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Decatron.Services.Series
{
    /// <summary>Una red de la serie. Kind: uno de SeriesLook.Kinds. En el panel, Url puede ser solo el usuario; guardada, siempre es un enlace https.</summary>
    public sealed class SeriesLink
    {
        public string Kind { get; set; } = "";
        public string Url { get; set; } = "";
    }

    /// <summary>Reglas puras del aspecto de una serie: su color, sus redes y los nombres de sus imágenes.</summary>
    public static class SeriesLook
    {
        public const int MaxUrl = 200;
        /// <summary>En este orden se muestran. Una de cada una.</summary>
        public static readonly string[] Kinds = { "twitch", "kick", "youtube", "discord", "tiktok", "instagram", "x", "web" };

        private static readonly Regex AssetRx = new("^(cover|banner|layer|logo|background|news|sponsor)-[0-9a-f]{32}\\.webp$", RegexOptions.Compiled);
        private static readonly Regex HexRx = new("^#[0-9a-fA-F]{6}$", RegexOptions.Compiled);
        private static readonly Regex HandleRx = new("^@?[A-Za-z0-9_-]{1,60}$", RegexOptions.Compiled);
        private static readonly Regex DottedHandleRx = new("^@?[A-Za-z0-9_.-]{1,60}$", RegexOptions.Compiled);
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        // Dominios que valen para cada red y cómo se arma el enlace a partir del usuario
        private static readonly Dictionary<string, (string[] Hosts, string? Profile)> Networks = new()
        {
            ["twitch"] = (new[] { "twitch.tv" }, "https://www.twitch.tv/{0}"),
            ["kick"] = (new[] { "kick.com" }, "https://kick.com/{0}"),
            ["youtube"] = (new[] { "youtube.com", "youtu.be" }, "https://www.youtube.com/@{0}"),
            ["discord"] = (new[] { "discord.gg", "discord.com" }, null),
            ["tiktok"] = (new[] { "tiktok.com" }, "https://www.tiktok.com/@{0}"),
            ["instagram"] = (new[] { "instagram.com" }, "https://www.instagram.com/{0}"),
            ["x"] = (new[] { "x.com", "twitter.com" }, "https://x.com/{0}"),
        };

        public static bool IsAsset(string? file) => file != null && (AssetRx.IsMatch(file) || SeriesGameLook.IsUpload(file) || SeriesGameLook.IsSong(file));

        /// <summary>La dirección, solo si es una imagen de ese tipo subida a esa misma serie.</summary>
        public static string? OwnAsset(string? url, long seriesId, string kind)
        {
            var file = url?.Split('/')[^1];
            return IsAsset(file) && file!.StartsWith(kind + "-") && url == SeriesBanner.AssetUrl(seriesId, file) ? url : null;
        }

        /// <summary>El color en minúsculas, o null (el del launcher) si está vacío o no es un color.</summary>
        public static string? Accent(string? c) => c != null && HexRx.IsMatch(c) ? c.ToLowerInvariant() : null;

        /// <summary>Lo escrito en el panel → el enlace que se guarda. null si no sirve para esa red.</summary>
        public static string? Link(string? kind, string? raw)
        {
            var text = (raw ?? "").Trim();
            if (text.Length is 0 or > MaxUrl || text.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))) return null;
            var known = Networks.TryGetValue(kind ?? "", out var net);
            if (!known && kind != "web") return null;

            var host = text.ToLowerInvariant();
            if (known && net.Profile != null && !net.Hosts.Contains(Bare(host)) && (kind is "youtube" or "tiktok" or "instagram" ? DottedHandleRx : HandleRx).IsMatch(text))
                return string.Format(net.Profile, text.TrimStart('@'));

            if (!text.Contains("://")) text = "https://" + text;
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") || uri.UserInfo.Length > 0 || !uri.IsDefaultPort) return null;
            host = uri.IdnHost.ToLowerInvariant();
            if (known)
            {
                if (!net.Hosts.Contains(Bare(host)) || uri.AbsolutePath.Trim('/').Length == 0) return null;
                // De Discord, solo invitaciones: el enlace a un canal no le sirve a quien no está dentro
                if (Bare(host) == "discord.com" && !(uri.AbsolutePath.StartsWith("/invite/") && uri.AbsolutePath.Length > 8)) return null;
            }
            else if (!SeriesRules.IsPublicHost(host)) return null;
            var url = "https://" + host + uri.PathAndQuery + uri.Fragment;
            return url.Length <= MaxUrl ? url : null;
        }

        private static string Bare(string host) => host.StartsWith("www.") ? host[4..] : host.StartsWith("m.") ? host[2..] : host;

        /// <summary>Las redes limpias y en orden; los campos vacíos se quitan. ok = false si alguna escrita no sirve.</summary>
        public static List<SeriesLink> Clean(IEnumerable<SeriesLink?>? links, out bool ok)
        {
            ok = true;
            var result = new List<SeriesLink>();
            foreach (var l in links ?? Enumerable.Empty<SeriesLink?>())
            {
                if (l == null || string.IsNullOrWhiteSpace(l.Url)) continue;
                var url = Link(l.Kind, l.Url);
                if (url == null) { ok = false; continue; }
                if (result.All(x => x.Kind != l.Kind)) result.Add(new SeriesLink { Kind = l.Kind, Url = url });
            }
            return result.OrderBy(l => Array.IndexOf(Kinds, l.Kind)).ToList();
        }

        public static List<SeriesLink> Read(string? json)
        {
            try { return Clean(string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<List<SeriesLink?>>(json, Json), out _); }
            catch (JsonException) { return new(); }
        }

        public static string? Write(List<SeriesLink> links) => links.Count == 0 ? null : JsonSerializer.Serialize(links, Json);
    }
}
