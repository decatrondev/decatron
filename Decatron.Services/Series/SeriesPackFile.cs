using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Decatron.Services.Series
{
    /// <summary>Un mod, paquete de texturas o shader del modpack. own = no está en Modrinth y lo reparte Decatron.</summary>
    public sealed record PackFile(string Path, string Sha1, long Size, bool Own);

    public sealed record PackContent(string Name, string McVersion, string Loader, string LoaderVersion, List<PackFile> Files);

    /// <summary>
    /// Comprueba el .mrpack que armó el panel antes de guardarlo. No confía en el navegador: un .jar es un programa que correrá en la PC de
    /// cada jugador, así que solo se aceptan mods en «mods/», direcciones de Modrinth y rutas que no salgan de la carpeta del juego.
    /// </summary>
    public static class SeriesPackFile
    {
        public const int MaxEntries = 10_000;
        private const long MaxIndexBytes = 8 * 1024 * 1024, MaxFileBytes = 512L * 1024 * 1024, MaxTotalBytes = 2L * 1024 * 1024 * 1024;
        private const string Cdn = "https://cdn.modrinth.com/data/";

        private static readonly Regex Program = new(@"\.(exe|dll|so|dylib|bat|cmd|com|scr|msi|ps1|psm1|sh|vbs|vbe|wsf|hta|lnk|pif|reg|cpl|class|app|dmg|pkg|deb|rpm|appimage|py)$", RegexOptions.IgnoreCase);
        /// <summary>Lo personal de quien armó el paquete. El panel ya lo saca; aquí se comprueba.</summary>
        private static readonly HashSet<string> Private = new(StringComparer.OrdinalIgnoreCase)
        {
            "saves", "screenshots", "logs", "crash-reports", "backups", "servers.dat", "servers.dat_old", "usercache.json", "usernamecache.json", "command_history.txt", "launcher_profiles.json", "launcher_accounts.json",
        };
        private static readonly Dictionary<string, string> LoaderKeys = new() { ["fabric-loader"] = "fabric", ["quilt-loader"] = "quilt", ["forge"] = "forge", ["neoforge"] = "neoforge" };

        /// <summary>Lo que alguien hizo y para repartirlo hace falta su permiso (en el panel, lo mismo que se busca en Modrinth).</summary>
        private static readonly Regex Work = new(@"^(mods|resourcepacks|shaderpacks)/[^/]+\.(jar|zip)$", RegexOptions.IgnoreCase);

        private static bool IsMod(string path) => path.StartsWith("mods/", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".jar", StringComparison.OrdinalIgnoreCase);

        private static bool SafePath(string p) =>
            p.Length is > 0 and <= 240 && !p.Any(c => c < 32 || ":*?\"<>|\\".Contains(c)) && p.Split('/').All(x => x.Length > 0 && x != "." && x != ".." && !x.EndsWith('.') && !x.EndsWith(' '));

        private static bool Allowed(string p)
        {
            if (!SafePath(p) || Program.IsMatch(p) || Private.Contains(p.Split('/')[0])) return false;
            var inMods = p.StartsWith("mods/", StringComparison.OrdinalIgnoreCase);
            return inMods ? IsMod(p) : !p.EndsWith(".jar", StringComparison.OrdinalIgnoreCase);
        }

        private static string Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        private static bool IsHex(string s, int length) => s.Length == length && s.All(char.IsAsciiHexDigitLower);

        /// <summary>Code: ok | pack_unreadable (no es un .mrpack válido) | pack_forbidden (trae algo que no puede ir).</summary>
        public static (string Code, PackContent? Pack) Read(Stream input)
        {
            try { return ReadZip(input); }
            catch (Exception ex) when (ex is InvalidDataException or JsonException or EndOfStreamException or NotSupportedException or InvalidOperationException) { return ("pack_unreadable", null); }
        }

        private static (string, PackContent?) ReadZip(Stream input)
        {
            using var zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
            if (zip.Entries.Count > MaxEntries || zip.Entries.Count(e => e.FullName == "modrinth.index.json") != 1) return ("pack_unreadable", null);
            var indexEntry = zip.GetEntry("modrinth.index.json")!;
            if (indexEntry.Length > MaxIndexBytes) return ("pack_unreadable", null);
            using var doc = JsonDocument.Parse(ReadAll(indexEntry, MaxIndexBytes));
            var root = doc.RootElement;
            if (Str(root, "game") != "minecraft" || !root.TryGetProperty("dependencies", out var deps) || deps.ValueKind != JsonValueKind.Object || !root.TryGetProperty("files", out var list) || list.ValueKind != JsonValueKind.Array) return ("pack_unreadable", null);

            var mc = Str(deps, "minecraft");
            var loader = LoaderKeys.FirstOrDefault(k => Str(deps, k.Key).Length > 0);
            var loaderVersion = loader.Key == null ? "" : Str(deps, loader.Key);
            if (!SeriesRules.IsMcVersion(mc) || !Regex.IsMatch(loaderVersion, @"^[\w.+-]{1,40}$")) return ("pack_unreadable", null);

            var files = new List<PackFile>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (list.GetArrayLength() > MaxEntries) return ("pack_unreadable", null);
            foreach (var f in list.EnumerateArray())
            {
                var path = Str(f, "path");
                if (!f.TryGetProperty("hashes", out var hashes) || !f.TryGetProperty("fileSize", out var sizeEl) || !sizeEl.TryGetInt64(out var size) || size is < 0 or > MaxFileBytes) return ("pack_unreadable", null);
                if (!IsHex(Str(hashes, "sha1"), 40) || !IsHex(Str(hashes, "sha512"), 128)) return ("pack_unreadable", null);
                if (!f.TryGetProperty("downloads", out var urls) || urls.ValueKind != JsonValueKind.Array || urls.GetArrayLength() == 0) return ("pack_unreadable", null);
                if (!Allowed(path) || !seen.Add(path) || urls.EnumerateArray().Any(u => u.ValueKind != JsonValueKind.String || !u.GetString()!.StartsWith(Cdn, StringComparison.Ordinal))) return ("pack_forbidden", null);
                files.Add(new PackFile(path, Str(hashes, "sha1"), size, false));
            }

            long total = 0;
            foreach (var e in zip.Entries)
            {
                if (e == indexEntry || e.FullName.EndsWith('/')) continue;
                var slash = e.FullName.IndexOf('/');
                var side = slash < 0 ? "" : e.FullName[..slash];
                var path = e.FullName[(slash + 1)..];
                // Un enlace simbólico podría apuntar fuera de la carpeta del juego
                var link = ((e.ExternalAttributes >> 28) & 0xF) == 0xA;
                if (side is not ("overrides" or "client-overrides") || link || !Allowed(path) || (side == "overrides" && !seen.Add(path))) return ("pack_forbidden", null);
                total += e.Length;
                if (e.Length > MaxFileBytes || total > MaxTotalBytes) return ("pack_forbidden", null);
                if (IsMod(path) || Work.IsMatch(path)) files.Add(new PackFile(path, Hash(e), e.Length, true));
            }
            var name = SeriesRules.CleanText(Str(root, "name"), 80);
            return ("ok", new PackContent(name, mc, loader.Value, loaderVersion, files));
        }

        /// <summary>Lee como mucho lo que dice el índice del zip: uno hecho para llenar la memoria miente ahí.</summary>
        private static byte[] ReadAll(ZipArchiveEntry e, long max)
        {
            using var s = e.Open();
            using var to = new MemoryStream();
            Copy(s, to, Math.Min(max, e.Length));
            return to.ToArray();
        }

        private static string Hash(ZipArchiveEntry e)
        {
            using var s = e.Open();
            using var sha = SHA1.Create();
            using (var to = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write)) Copy(s, to, e.Length);
            return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
        }

        private static void Copy(Stream from, Stream to, long length)
        {
            var buffer = new byte[81920];
            long done = 0;
            for (int n; (n = from.Read(buffer, 0, buffer.Length)) > 0; done += n)
            {
                if (done + n > length) throw new InvalidDataException();
                to.Write(buffer, 0, n);
            }
            if (done != length) throw new InvalidDataException();
        }
    }
}
