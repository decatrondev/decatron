using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Processing;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>Variables {usuario}, {sonido}, {monto} y {plataforma} (también en inglés) de los textos propios de un botón y del chat.</summary>
    public static class SoundTextVars
    {
        public const int MaxChars = 200, ChatMaxChars = 400;
        private static readonly Regex Var = new(@"\{(usuario|user|sonido|sound|monto|amount|plataforma|platform)\}", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Una sola pasada: un nombre que contenga llaves no se vuelve a interpretar.</summary>
        public static string Fill(string text, string? user, string sound, decimal? amount, string? currency, string platform) => Var.Replace(text, m => m.Groups[1].Value.ToLowerInvariant() switch
        {
            "usuario" or "user" => user ?? "",
            "sonido" or "sound" => sound,
            "monto" or "amount" => amount is decimal a ? $"{a.ToString("0.##", CultureInfo.InvariantCulture)} {currency}".Trim() : "",
            _ => platform switch { "twitch" => "Twitch", "kick" => "Kick", _ => "Tips" },
        });

        /// <summary>Una línea, sin empezar por / . ! (ni por un nombre que los traiga): el bot nunca debe ejecutar un comando así. Null = no se manda.</summary>
        public static string? ForChat(string? text)
        {
            var one = Regex.Replace(text ?? "", @"[\s\p{Cc}\p{Cf}]+", " ").TrimStart(' ', '/', '.', '!', '\\').Trim();
            if (one.Length > ChatMaxChars) one = one[..ChatMaxChars];
            return one.Length == 0 ? null : one;
        }
    }

    /// <summary>
    /// Mensaje del bot cuando empieza un sonido (sound_board_channels.settings → "chat"). Apagado de base. Cada botón usa el general,
    /// uno propio (aunque el general esté apagado) o ninguno.
    /// </summary>
    public sealed record BoardChatMessage(bool Enabled, string Text)
    {
        public static readonly BoardChatMessage Default = new(false, "🔊 {usuario} pidió «{sonido}»");

        public static BoardChatMessage Parse(string? settingsJson)
        {
            if (SoundButtonLook.Root(settingsJson) is not JsonElement root || !root.TryGetProperty("chat", out var c) || c.ValueKind != JsonValueKind.Object) return Default;
            var text = SoundButtonLook.Str(c, "text");
            return new(c.TryGetProperty("enabled", out var on) && on.ValueKind == JsonValueKind.True, string.IsNullOrWhiteSpace(text) ? Default.Text : text!);
        }

        public Dictionary<string, object> ToJson() => new() { ["enabled"] = Enabled, ["text"] = Text };

        /// <summary>La plantilla que usa ese botón, o null si no se escribe nada.</summary>
        public string? For(string? buttonSettings)
        {
            var root = SoundButtonLook.Root(buttonSettings);
            var own = root is JsonElement r ? SoundButtonLook.Str(r, "chatText") : null;
            return (root is JsonElement x ? SoundButtonLook.Str(x, "chat") : null) switch
            {
                "none" => null,
                "custom" when !string.IsNullOrWhiteSpace(own) => own,
                _ => Enabled ? Text : null,
            };
        }
    }

    /// <summary>«Personalizar este botón»: lo que reemplaza al diseño general. Null = lo general.</summary>
    public sealed record SoundButtonLook(string? Text, string? AnimationType, string? AnimationSpeed)
    {
        public static readonly string[] AnimationTypes = { "none", "fade", "slide", "bounce", "zoom" };
        public static readonly string[] AnimationSpeeds = { "slow", "normal", "fast" };
        public static readonly SoundButtonLook General = new(null, null, null);

        public static JsonElement? Root(string? json)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(json)) return null;
                using var doc = JsonDocument.Parse(json);
                return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : null;
            }
            catch (JsonException) { return null; }
        }

        public static string? Str(JsonElement o, string key) => o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        public static SoundButtonLook Parse(string? buttonSettings)
        {
            if (Root(buttonSettings) is not JsonElement r || !r.TryGetProperty("custom", out var on) || on.ValueKind != JsonValueKind.True) return General;
            var text = Str(r, "animationText");
            var own = Str(r, "animation") == "animation";
            return new(string.IsNullOrWhiteSpace(text) ? null : text.Length > SoundTextVars.MaxChars ? text[..SoundTextVars.MaxChars] : text,
                own && Str(r, "animationType") is string t && AnimationTypes.Contains(t) ? t : null,
                own && Str(r, "animationSpeed") is string s && AnimationSpeeds.Contains(s) ? s : null);
        }

        /// <summary>
        /// Las líneas de la alerta con el texto del botón: una sola, en el lugar y con el estilo de la primera visible (o la primera, si
        /// todas están ocultas). La misma regla está en LiveDesign.tsx (designForButton).
        /// </summary>
        public static string OwnLines(string? generalLines, string text)
        {
            JsonObject? line = null;
            try
            {
                var all = (string.IsNullOrWhiteSpace(generalLines) ? null : JsonNode.Parse(generalLines) as JsonArray)?.OfType<JsonObject>().ToList() ?? new();
                static bool Off(JsonObject o) => o.Any(p => p.Key.Equals("enabled", StringComparison.OrdinalIgnoreCase) && p.Value?.GetValueKind() == JsonValueKind.False);
                line = (all.FirstOrDefault(o => !Off(o)) ?? all.FirstOrDefault())?.DeepClone() as JsonObject;
            }
            catch (JsonException) { }
            line ??= new JsonObject { ["fontSize"] = 48, ["fontWeight"] = "bold" };
            foreach (var key in line.Select(p => p.Key).Where(k => k.Equals("text", StringComparison.OrdinalIgnoreCase) || k.Equals("enabled", StringComparison.OrdinalIgnoreCase)).ToList())
                line.Remove(key);
            line["text"] = text; line["enabled"] = true;
            return new JsonArray(line).ToJsonString();
        }
    }

    /// <summary>
    /// Imágenes que el streamer sube para un botón: la que se ve en OBS (PNG, JPG o GIF, tal cual, para no romper la animación) y la
    /// miniatura (se achica y se guarda en WebP). Se mira el contenido, no la extensión. El nombre es la huella del archivo: subir la
    /// misma dos veces no ocupa el doble.
    /// </summary>
    public static class SoundButtonImage
    {
        public const long MaxBytes = 10 * 1024 * 1024;
        public const int MaxSide = 4096, ThumbSide = 320;
        public const string UrlRoot = "/uploads/soundalerts/lib/";

        public static string Folder(long ownerId) => $"{UrlRoot}{ownerId}/";

        /// <summary>Path público o código de error: empty | image_too_large | not_image | image_too_big.</summary>
        public static (string? Path, string? Error) Save(byte[] bytes, bool thumb, long ownerId, string publicRoot)
        {
            if (bytes.Length == 0) return (null, "empty");
            if (bytes.Length > MaxBytes) return (null, "image_too_large");
            string ext;
            try
            {
                var format = Image.DetectFormat(bytes);
                var info = Image.Identify(bytes);
                if (info.Width > MaxSide || info.Height > MaxSide) return (null, "image_too_big");
                ext = format switch { PngFormat => "png", JpegFormat => "jpg", GifFormat => "gif", _ => "" };
                if (ext == "") return (null, "not_image");
                if (thumb)
                {
                    using var image = Image.Load(new SixLabors.ImageSharp.Formats.DecoderOptions { MaxFrames = 1 }, bytes);
                    image.Mutate(c => c.AutoOrient());
                    if (image.Width > ThumbSide || image.Height > ThumbSide)
                        image.Mutate(c => c.Resize(new ResizeOptions { Mode = ResizeMode.Max, Size = new Size(ThumbSide, ThumbSide) }));
                    image.Metadata.ExifProfile = null; image.Metadata.XmpProfile = null; image.Metadata.IptcProfile = null;
                    using var output = new MemoryStream();
                    image.Save(output, new WebpEncoder { Quality = 85 });
                    bytes = output.ToArray(); ext = "webp";
                }
            }
            catch (Exception ex) when (ex is UnknownImageFormatException or InvalidImageContentException or NotSupportedException or ImageFormatException)
            {
                return (null, "not_image");
            }
            var url = $"{Folder(ownerId)}{Convert.ToHexString(SHA256.HashData(bytes))[..32].ToLowerInvariant()}.{ext}";
            var file = Path.Combine(publicRoot, url.TrimStart('/'));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            if (!File.Exists(file)) File.WriteAllBytes(file, bytes);
            return (url, null);
        }
    }
}
