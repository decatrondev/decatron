using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>
    /// Mide y procesa archivos de la biblioteca con ffprobe/ffmpeg. Solo se usa con lo que se sube NUEVO a la biblioteca:
    /// los archivos que ya existen en las galerías nunca se modifican (cambiaría cómo suenan hoy las alertas).
    /// </summary>
    public class SoundMediaProcessor
    {
        private const int TimeoutMs = 60_000;
        private readonly ILogger<SoundMediaProcessor> _logger;

        public SoundMediaProcessor(ILogger<SoundMediaProcessor> logger) => _logger = logger;

        /// <summary>Duración en milisegundos (sonido o video), o null si ffprobe no la puede leer.</summary>
        public async Task<int?> ProbeDurationMsAsync(string path)
        {
            var (ok, stdout) = await RunAsync("ffprobe", new[] { "-v", "error", "-show_entries", "format=duration", "-of", "default=noprint_wrappers=1:nokey=1", path });
            if (!ok || !double.TryParse(stdout.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) || seconds <= 0) return null;
            return (int)Math.Round(seconds * 1000);
        }

        /// <summary>
        /// Iguala el volumen (EBU R128, -16 LUFS como el resto de las alertas web) y recorta el silencio del principio.
        /// Escribe en un archivo temporal y solo reemplaza el original si todo salió bien; si falla, el original queda intacto.
        /// Devuelve true si el archivo quedó procesado.
        /// </summary>
        public async Task<bool> NormalizeSoundAsync(string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            var tmp = Path.Combine(Path.GetDirectoryName(path)!, $".proc-{Guid.NewGuid():N}{ext}");
            try
            {
                var args = new System.Collections.Generic.List<string>
                {
                    "-hide_banner", "-nostdin", "-y", "-i", path, "-vn",
                    "-af", "silenceremove=start_periods=1:start_threshold=-50dB:start_silence=0.05,loudnorm=I=-16:TP=-1.5:LRA=11",
                };
                args.AddRange(CodecFor(ext));
                args.Add(tmp);
                var (ok, _) = await RunAsync("ffmpeg", args.ToArray());
                if (!ok || !File.Exists(tmp) || new FileInfo(tmp).Length == 0)
                {
                    _logger.LogWarning("[SoundLibrary] No se pudo procesar {File}: se deja el original", Path.GetFileName(path));
                    return false;
                }
                File.Move(tmp, path, overwrite: true);
                return true;
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* nada */ }
            }
        }

        private static string[] CodecFor(string ext) => ext switch
        {
            ".mp3" => new[] { "-c:a", "libmp3lame", "-b:a", "192k", "-ar", "48000" },
            ".ogg" => new[] { "-c:a", "libvorbis", "-q:a", "6", "-ar", "48000" },
            ".wav" => new[] { "-c:a", "pcm_s16le", "-ar", "48000" },
            _ => new[] { "-c:a", "aac", "-b:a", "192k", "-ar", "48000" }, // .m4a / .aac
        };

        private static async Task<(bool Ok, string Stdout)> RunAsync(string fileName, string[] args)
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var process = new Process { StartInfo = psi };
            try { process.Start(); }
            catch { return (false, ""); }
            // Drenar las salidas o el proceso se bloquea al llenarse el búfer
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(TimeoutMs);
            try { await process.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException)
            {
                try { process.Kill(true); } catch { /* nada */ }
                return (false, "");
            }
            await Task.WhenAll(stdoutTask, stderrTask);
            return (process.ExitCode == 0, stdoutTask.Result);
        }
    }
}
