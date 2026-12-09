using System;
using System.Collections.Generic;
using System.Linq;

namespace Decatron.Services.Watchtime
{
    /// <summary>
    /// Textos de !watchtime sin base ni red: formato del tiempo, lectura de argumentos y variables.
    /// Plan: .dev/plans/watchtime/PLAN.md (F3).
    /// </summary>
    public static class WatchtimeText
    {
        public enum Mode { Self, Top, Other }

        public const int TopCount = 5;

        /// <summary>
        /// "!watchtime" → yo; "!watchtime top" → top; "!watchtime usuario" o "@usuario" → otra persona (login en minúsculas).
        /// </summary>
        public static (Mode Mode, string? Target) ParseArgs(string? message, string selfLogin)
        {
            var parts = (message ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) return (Mode.Self, null);
            var arg = parts[1].Trim().TrimStart('@').ToLowerInvariant();
            if (arg.Length == 0) return (Mode.Self, null);
            if (arg is "top") return (Mode.Top, null);
            if (!IsLogin(arg) || arg == (selfLogin ?? "").ToLowerInvariant()) return (Mode.Self, null);
            return (Mode.Other, arg);
        }

        private static bool IsLogin(string s) => s.Length <= 25 && s.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

        /// <summary>
        /// Formato del panel: minutes = "90 minutos"; hours_minutes = "1 hora 30 minutos"; full = detallado como !followage
        /// ("1 mes, 1 semana, 3 días, 20 horas, 13 minutos, 5 segundos": año de 365 días y mes de 30).
        /// Las partes en cero se omiten (salvo que todo sea cero).
        /// </summary>
        public static string FormatDuration(long seconds, string? format, string? lang, bool withSeconds = true)
        {
            var en = lang == "en";
            seconds = Math.Max(0, seconds);
            string Unit(long n, string esOne, string esMany, string enOne, string enMany)
                => $"{n} {(en ? (n == 1 ? enOne : enMany) : (n == 1 ? esOne : esMany))}";
            string Min(long n) => Unit(n, "minuto", "minutos", "minute", "minutes");
            string Hour(long n) => Unit(n, "hora", "horas", "hour", "hours");
            string Sec(long n) => Unit(n, "segundo", "segundos", "second", "seconds");

            var totalMinutes = seconds / 60;
            switch (format)
            {
                case "minutes":
                    return Min(totalMinutes);
                case "hours_minutes":
                {
                    var h = totalMinutes / 60; var m = totalMinutes % 60;
                    if (h == 0) return Min(m);
                    return m == 0 ? Hour(h) : $"{Hour(h)} {Min(m)}";
                }
                default: // full
                {
                    var allDays = seconds / 86400;
                    var rest = allDays % 365 % 30;
                    var (y, mo, w, d) = (allDays / 365, allDays % 365 / 30, rest / 7, rest % 7);
                    var h = seconds % 86400 / 3600; var m = seconds % 3600 / 60; var s = seconds % 60;
                    var parts = new List<string>();
                    if (y > 0) parts.Add(Unit(y, "año", "años", "year", "years"));
                    if (mo > 0) parts.Add(Unit(mo, "mes", "meses", "month", "months"));
                    if (w > 0) parts.Add(Unit(w, "semana", "semanas", "week", "weeks"));
                    if (d > 0) parts.Add(Unit(d, "día", "días", "day", "days"));
                    if (h > 0) parts.Add(Hour(h));
                    if (m > 0) parts.Add(Min(m));
                    if (withSeconds ? s > 0 || parts.Count == 0 : parts.Count == 0) parts.Add(withSeconds ? Sec(s) : Min(0));
                    return string.Join(", ", parts);
                }
            }
        }

        /// <summary>
        /// Variables del mensaje. {total}/{stream} ya formateados; {hours}/{minutes}/{seconds}/{total_minutes} del histórico
        /// (como antes). Una posición vacía no deja "()" ni dobles espacios.
        /// </summary>
        public static string Apply(string template, string user, long totalSeconds, long streamSeconds, int? position, int? positionStream,
            string? format, string? lang)
        {
            var totalMinutes = totalSeconds / 60;
            var text = template
                .Replace("{user}", user)
                .Replace("{total}", FormatDuration(totalSeconds, format, lang))
                .Replace("{stream}", FormatDuration(streamSeconds, format, lang))
                .Replace("{hours}", (totalMinutes / 60).ToString())
                .Replace("{minutes}", (totalMinutes % 60).ToString())
                .Replace("{seconds}", (totalSeconds % 60).ToString())
                .Replace("{total_minutes}", totalMinutes.ToString());
            text = ReplacePosition(text, "{position_stream}", positionStream);
            text = ReplacePosition(text, "{position}", position);
            while (text.Contains("  ")) text = text.Replace("  ", " ");
            return text.Trim();
        }

        private static string ReplacePosition(string text, string variable, int? value)
        {
            if (value.HasValue) return text.Replace(variable, $"#{value}");
            return text.Replace($"({variable})", "").Replace(variable, "");
        }

        // Textos por defecto de top / otra persona; el streamer puede cambiarlos en el panel (vacío = estos).
        public static string DefaultTop(string? lang) => lang == "en" ? "Watch time top: {list}" : "Top watchtime: {list}";
        public static string DefaultTopEmpty(string? lang) => lang == "en" ? "No watch time recorded in this channel yet." : "Todavía no hay watchtime registrado en este canal.";
        public static string DefaultOther(string? lang) => lang == "en"
            ? "@{user} {target} has watched the channel for {total} ({position})"
            : "@{user} {target} lleva {total} viendo el canal ({position})";
        public static string DefaultNotFound(string? lang) => lang == "en"
            ? "@{user} {target} has no watch time in this channel yet."
            : "@{user} {target} todavía no tiene tiempo registrado en este canal.";

        private static string Or(string? template, string fallback) => string.IsNullOrWhiteSpace(template) ? fallback : template;

        public static string NotFound(string? template, string user, string target, string? lang)
            => Or(template, DefaultNotFound(lang)).Replace("{user}", user).Replace("{target}", target);

        public static string Other(string? template, string user, string target, long totalSeconds, int? position, string? format, string? lang)
            => Apply(Or(template, DefaultOther(lang)).Replace("{target}", target), user, totalSeconds, 0, position, null, format, lang);

        public static string Top(string? template, string? emptyTemplate, string user, IReadOnlyList<(string Name, long Seconds)> rows, string? format, string? lang)
        {
            if (rows.Count == 0) return Or(emptyTemplate, DefaultTopEmpty(lang)).Replace("{user}", user);
            var list = string.Join(" · ", rows.Select((r, i) => $"{i + 1}. {r.Name} ({FormatDuration(r.Seconds, format, lang, withSeconds: false)})"));
            return Or(template, DefaultTop(lang)).Replace("{user}", user).Replace("{list}", list);
        }
    }
}
