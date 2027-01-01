using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Metadata;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Decatron.Services.Series
{
    /// <summary>Una imagen lista para Minecraft. Si es animada, todos los cuadros en una sola hoja; Width y Height son los de un cuadro.</summary>
    public sealed record GameImage(byte[] Png, int Width, int Height, int Frames, int Columns, int FrameMs);

    /// <summary>Convierte lo que sube el streamer a lo que el juego dibuja sin esfuerzo: PNG, y los GIF como hoja de cuadros.</summary>
    public static class SeriesGameImages
    {
        /// <summary>Una animación ocupa como mucho 24 MB dentro del juego y su hoja mide hasta 4096 puntos de lado.</summary>
        public const int MaxFrames = 60, MaxSheetPixels = 6_000_000, MaxSheetSide = 4096;
        /// <summary>Abrir una animación ocupa 4 bytes por punto y cuadro: más que esto no se abre.</summary>
        private const long MaxDecodedPixels = 60_000_000;
        private static readonly System.Threading.SemaphoreSlim One = new(1, 1);

        /// <summary>Error: ok | file_too_big | file_not_image | animation_too_big.</summary>
        public static async Task<(string Error, GameImage? Image)> ConvertAsync(Stream input, bool background)
        {
            await One.WaitAsync();   // de a una: una animación puede ocupar cientos de MB mientras se convierte
            try
            {
                var info = await Image.IdentifyAsync(input);
                long one = (long)info.Width * info.Height;
                if (one > 40_000_000) return ("file_too_big", null);
                var frames = Math.Max(1, info.FrameMetadataCollection.Count);
                input.Position = 0;
                if (background || frames == 1)
                {
                    using var still = await Image.LoadAsync(new DecoderOptions { MaxFrames = 1 }, input);
                    // El fondo lleva un margen para moverse; las demás, lo que mide la pantalla
                    var (w, h) = background ? (2048, 1152) : (SeriesGameLook.Width, SeriesGameLook.Height);
                    if (still.Width > w || still.Height > h) still.Mutate(x => x.Resize(new ResizeOptions { Size = new Size(w, h), Mode = background ? ResizeMode.Min : ResizeMode.Max }));
                    if (background && (still.Width > w || still.Height > h)) still.Mutate(x => x.Crop(new Rectangle(Math.Max(0, (still.Width - w) / 2), Math.Max(0, (still.Height - h) / 2), Math.Min(w, still.Width), Math.Min(h, still.Height))));
                    return ("ok", new GameImage(await PngAsync(still), still.Width, still.Height, 1, 1, 0));
                }
                if (one * frames > MaxDecodedPixels) return ("animation_too_big", null);
                using var movie = await Image.LoadAsync<Rgba32>(input);
                return ("ok", await SheetAsync(movie));
            }
            catch (Exception ex) when (ex is ImageFormatException or NotSupportedException) { return ("file_not_image", null); }
            finally { One.Release(); }
        }

        private static async Task<GameImage> SheetAsync(Image<Rgba32> movie)
        {
            int total = movie.Frames.Count, count = Math.Min(total, MaxFrames);
            var length = Enumerable.Range(0, total).Sum(i => Delay(movie.Frames[i].Metadata));
            // Con demasiados cuadros se saltan algunos, pero dura lo mismo
            var ms = Math.Clamp((int)Math.Round((double)length / count), 20, 5000);
            var k = Math.Min(1, Math.Min(Math.Min((double)SeriesGameLook.Width / movie.Width, (double)SeriesGameLook.Height / movie.Height), Math.Sqrt((double)MaxSheetPixels / ((double)movie.Width * movie.Height * count))));
            int w, h, columns;
            for (; ; k *= .95)
            {
                w = Math.Max(1, (int)(movie.Width * k));
                h = Math.Max(1, (int)(movie.Height * k));
                // Lo más cuadrada posible: así entran más cuadros sin pasar del lado máximo
                columns = Math.Clamp((int)Math.Ceiling(Math.Sqrt((double)count * h / w)), 1, Math.Min(count, Math.Max(1, MaxSheetSide / w)));
                if (w * columns <= MaxSheetSide && h * ((count + columns - 1) / columns) <= MaxSheetSide) break;
            }
            using var sheet = new Image<Rgba32>(w * columns, h * ((count + columns - 1) / columns));
            for (var i = 0; i < count; i++)
            {
                using var frame = movie.Frames.CloneFrame((int)((long)i * total / count));
                if (frame.Width != w || frame.Height != h) frame.Mutate(x => x.Resize(w, h));
                var at = new Point(i % columns * w, i / columns * h);
                sheet.Mutate(x => x.DrawImage(frame, at, 1));
            }
            return new GameImage(await PngAsync(sheet), w, h, count, columns, ms);
        }

        /// <summary>Lo que dura un cuadro en milisegundos. Como en los navegadores, 10 o menos cuenta como 100.</summary>
        private static int Delay(ImageFrameMetadata m)
        {
            var ms = m.TryGetGifMetadata(out var gif) ? gif.FrameDelay * 10 : m.TryGetWebpFrameMetadata(out var webp) ? (int)webp.FrameDelay : m.TryGetPngMetadata(out var png) ? (int)(png.FrameDelay.ToDouble() * 1000) : 100;
            return ms <= 10 ? 100 : Math.Min(ms, 5000);
        }

        private static async Task<byte[]> PngAsync(Image image)
        {
            (image.Metadata.ExifProfile, image.Metadata.XmpProfile, image.Metadata.IccProfile) = (null, null, null);
            using var o = new MemoryStream();
            await image.SaveAsPngAsync(o, new PngEncoder { BitDepth = PngBitDepth.Bit8, ColorType = image is Image<Rgba32> ? PngColorType.RgbWithAlpha : null, InterlaceMethod = PngInterlaceMode.None });
            return o.ToArray();
        }
    }
}
