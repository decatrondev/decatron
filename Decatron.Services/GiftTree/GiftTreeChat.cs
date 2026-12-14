using System;
using System.Collections.Generic;
using System.Linq;
using Decatron.Core.Models;

namespace Decatron.Services.GiftTree
{
    /// <summary>
    /// Mensajes del bot en el chat (A7), dentro de settings.chat del evento. Los recordatorios y los avisos de apertura y metas
    /// que ya existían quedan en la raíz de los ajustes (RemindersEnabled, ReminderHours, ReminderMessage, AnnounceOpenings, AnnounceGoals).
    /// Todo mensaje sale solo con el directo en vivo en esa plataforma (la prueba del panel es la excepción). Texto vacío = el texto por defecto del idioma del canal.
    /// </summary>
    public sealed class GiftTreeChatSettings
    {
        public bool Twitch { get; set; } = true;
        public bool Kick { get; set; } = true;
        /// <summary>Espera entre dos mensajes seguidos del árbol en el mismo canal.</summary>
        public int CooldownSeconds { get; set; } = 3;

        /// <summary>Si el directo empieza después de la hora de un recordatorio, se manda igual dentro de este margen.</summary>
        public int ReminderGraceMinutes { get; set; } = 15;
        /// <summary>Solo recordar los días que tienen regalos por abrir.</summary>
        public bool ReminderOnlyWithGifts { get; set; }

        /// <summary>Recordatorio una vez por directo, unos minutos después de empezar (no al instante: casi nadie llegó todavía).</summary>
        public bool StartEnabled { get; set; }
        public int StartDelayMinutes { get; set; } = 10;
        public string StartMessage { get; set; } = "";

        /// <summary>Aviso cuando alguien deja (paga) un regalo.</summary>
        public bool GiftEnabled { get; set; } = true;
        /// <summary>Solo regalos desde este monto (equivalente en USD); 0 = todos.</summary>
        public decimal GiftMinUsd { get; set; }
        public string GiftMessage { get; set; } = "";

        /// <summary>Aviso cuando alguien se queda con la estrella (o se la roba a otro).</summary>
        public bool StarEnabled { get; set; } = true;
        public string StarMessage { get; set; } = "";

        public string OpeningMessage { get; set; } = "";
        /// <summary>Si se abren a la vez esta cantidad de regalos o más (apertura automática), sale un solo resumen por día.</summary>
        public int OpeningSummaryFrom { get; set; } = 5;
        public string OpeningSummaryMessage { get; set; } = "";

        public string GoalMessage { get; set; } = "";
    }

    /// <summary>Qué mensaje es (para el texto por defecto, las variables y la prueba del panel).</summary>
    public static class GiftTreeChatKinds
    {
        public const string Reminder = "reminder";
        public const string Start = "start";
        public const string Gift = "gift";
        public const string Star = "star";
        public const string Opening = "opening";
        public const string OpeningSummary = "openingSummary";
        public const string Goal = "goal";
        public static readonly string[] All = { Reminder, Start, Gift, Star, Opening, OpeningSummary, Goal };
    }

    /// <summary>Reglas puras de los mensajes al chat (sin red ni base; reloj por parámetro).</summary>
    public static class GiftTreeChatRules
    {
        public const int MaxMessage = 300;
        public const int MaxCooldownSeconds = 60;
        public const int MaxGraceMinutes = 120;
        public const int MinStartDelay = 1;
        public const int MaxStartDelay = 240;
        public const int MinSummaryFrom = 2;
        public const int MaxSummaryFrom = 100;
        /// <summary>Twitch y Kick cortan en 500; se deja margen.</summary>
        public const int MaxChatLength = 480;
        /// <summary>El servicio revisa cada minuto: una ventana más corta podría saltarse un aviso.</summary>
        public static readonly TimeSpan MinWindow = TimeSpan.FromMinutes(2);

        /// <summary>Variables de cada mensaje (las mismas que muestra el panel).</summary>
        public static readonly Dictionary<string, string[]> Variables = new()
        {
            [GiftTreeChatKinds.Reminder] = new[] { "hours", "day", "url" },
            [GiftTreeChatKinds.Start] = new[] { "count", "day", "url" },
            [GiftTreeChatKinds.Gift] = new[] { "user", "amount", "day", "url" },
            [GiftTreeChatKinds.Star] = new[] { "user", "amount", "url" },
            [GiftTreeChatKinds.Opening] = new[] { "user", "amount", "day", "url" },
            [GiftTreeChatKinds.OpeningSummary] = new[] { "count", "day", "url" },
            [GiftTreeChatKinds.Goal] = new[] { "count", "decoration", "url" },
        };

        private static readonly Dictionary<string, (string Es, string En)> Defaults = new()
        {
            [GiftTreeChatKinds.Reminder] = ("🎄 En {hours} horas se abren los regalos del día {day}. Deja el tuyo: {url}",
                                            "🎄 Gifts for day {day} open in {hours} hours. Leave yours: {url}"),
            [GiftTreeChatKinds.Start] = ("🎄 ¡El árbol de regalos está abierto! Ya hay {count} regalos. Deja el tuyo: {url}",
                                         "🎄 The gift tree is open! There are already {count} gifts. Leave yours: {url}"),
            [GiftTreeChatKinds.Gift] = ("🎁 {user} dejó un regalo de {amount} para el día {day}. ¡Gracias! {url}",
                                        "🎁 {user} left a {amount} gift for day {day}. Thank you! {url}"),
            [GiftTreeChatKinds.Star] = ("⭐ {user} se quedó con la estrella del árbol con {amount}. ¿Alguien se la quita? {url}",
                                        "⭐ {user} took the tree's star with {amount}. Can anyone take it? {url}"),
            [GiftTreeChatKinds.Opening] = ("🎁 Se abrió el regalo de {user} del día {day}.",
                                           "🎁 {user}'s gift for day {day} was opened."),
            [GiftTreeChatKinds.OpeningSummary] = ("🎁 Se abrieron {count} regalos del día {day}. Míralos en {url}",
                                                  "🎁 {count} gifts for day {day} were opened. See them at {url}"),
            [GiftTreeChatKinds.Goal] = ("🎉 ¡Llegamos a {count} regalos! Apareció: {decoration}.",
                                        "🎉 We reached {count} gifts! Unlocked: {decoration}."),
        };

        private static readonly Dictionary<string, (string Es, string En)> DecorationNames = new()
        {
            ["garland"] = ("Guirnalda", "Garland"), ["stockings"] = ("Calcetines", "Stockings"), ["candles"] = ("Velas", "Candles"),
            ["wreath"] = ("Corona", "Wreath"), ["snowman"] = ("Muñeco de nieve", "Snowman"), ["reindeer"] = ("Reno", "Reindeer"),
            ["elf"] = ("Elfo", "Elf"), ["train"] = ("Tren de juguete", "Toy train"), ["gingerbread"] = ("Casita de jengibre", "Gingerbread house"),
            ["fireplace"] = ("Chimenea encendida", "Lit fireplace"), ["lights"] = ("Luces", "Lights"), ["snow"] = ("Nieve", "Snow"),
        };

        public static bool IsEnglish(string? lang) => (lang ?? "").StartsWith("en", StringComparison.OrdinalIgnoreCase);

        public static string DefaultText(string kind, string? lang) =>
            Defaults.TryGetValue(kind, out var d) ? (IsEnglish(lang) ? d.En : d.Es) : "";

        public static string Anonymous(string? lang) => IsEnglish(lang) ? "anonymous" : "anónimo";

        /// <summary>Nombre de la decoración de una meta: la etiqueta del streamer si la puso, si no el nombre del catálogo.</summary>
        public static string DecorationName(GiftTreeGoal goal, string? lang)
        {
            if (!string.IsNullOrWhiteSpace(goal.Label)) return goal.Label!.Trim();
            return DecorationNames.TryGetValue(goal.DecorationKey, out var n) ? (IsEnglish(lang) ? n.En : n.Es) : goal.DecorationKey;
        }

        /// <summary>El texto guardado del mensaje (vacío = el de por defecto).</summary>
        public static string Template(GiftTreeSettings s, string kind)
        {
            var c = s.Chat ?? new GiftTreeChatSettings();
            return kind switch
            {
                GiftTreeChatKinds.Reminder => s.ReminderMessage,
                GiftTreeChatKinds.Start => c.StartMessage,
                GiftTreeChatKinds.Gift => c.GiftMessage,
                GiftTreeChatKinds.Star => c.StarMessage,
                GiftTreeChatKinds.Opening => c.OpeningMessage,
                GiftTreeChatKinds.OpeningSummary => c.OpeningSummaryMessage,
                GiftTreeChatKinds.Goal => c.GoalMessage,
                _ => "",
            } ?? "";
        }

        /// <summary>
        /// Arma el mensaje: plantilla (o la de por defecto) con las variables reemplazadas, en una sola línea y recortado al largo del chat.
        /// Solo se reemplazan las variables de ese mensaje; lo demás queda tal cual.
        /// </summary>
        public static string Render(string? template, string kind, string? lang, IReadOnlyDictionary<string, string> values)
        {
            var text = string.IsNullOrWhiteSpace(template) ? DefaultText(kind, lang) : template!;
            if (Variables.TryGetValue(kind, out var vars))
                foreach (var v in vars)
                    text = text.Replace("{" + v + "}", values.TryGetValue(v, out var val) ? val : "", StringComparison.OrdinalIgnoreCase);
            text = string.Join(' ', text.Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)).Trim();
            while (text.Contains("  ")) text = text.Replace("  ", " ");
            return text.Length > MaxChatLength ? text[..MaxChatLength].TrimEnd() : text;
        }

        // ---------------------------------------------------------------- Recordatorios

        public sealed record ReminderDue(int Day, int Hours)
        {
            public string RefKey => $"{Day}:{Hours}";
        }

        /// <summary>
        /// Recordatorios que tocan ahora: «h horas antes del desbloqueo del día d», desde esa hora hasta el margen configurado
        /// (como mínimo 2 minutos, porque el servicio revisa cada minuto). Si dos coinciden en el mismo día, solo el más cercano al desbloqueo.
        /// </summary>
        public static List<ReminderDue> DueReminders(GiftTreeEvent ev, GiftTreeSettings s, DateTime nowUtc)
        {
            var result = new List<ReminderDue>();
            if (!s.RemindersEnabled || s.ReminderHours.Count == 0) return result;
            var window = Window((s.Chat ?? new GiftTreeChatSettings()).ReminderGraceMinutes);
            for (var day = (int)ev.FirstDay; day <= ev.LastDay; day++)
            {
                var unlock = GiftTreeRules.UnlockAtUtc(ev, day);
                if (nowUtc >= unlock) continue;
                var due = s.ReminderHours
                    .Where(h => { var at = unlock.AddHours(-h); return nowUtc >= at && nowUtc < at + window; })
                    .OrderBy(h => h).FirstOrDefault();
                if (due > 0) result.Add(new ReminderDue(day, due));
            }
            return result;
        }

        private static TimeSpan Window(int graceMinutes)
        {
            var w = TimeSpan.FromMinutes(Math.Clamp(graceMinutes, 0, MaxGraceMinutes));
            return w < MinWindow ? MinWindow : w;
        }

        /// <summary>Horas que faltan para el desbloqueo, redondeadas (para {hours} de un recordatorio que sale con atraso).</summary>
        public static int HoursLeft(GiftTreeEvent ev, int day, DateTime nowUtc) =>
            Math.Max(1, (int)Math.Round((GiftTreeRules.UnlockAtUtc(ev, day) - nowUtc).TotalHours, MidpointRounding.AwayFromZero));

        // ---------------------------------------------------------------- Al empezar el directo

        /// <summary>
        /// ¿Toca el recordatorio de inicio de este directo? Desde «inicio + espera» hasta el margen. Solo mientras quede algún día por
        /// desbloquear (después del último día el árbol ya cerró).
        /// </summary>
        public static bool StartDue(GiftTreeEvent ev, GiftTreeSettings s, DateTime? streamStartedUtc, DateTime nowUtc)
        {
            var c = s.Chat ?? new GiftTreeChatSettings();
            if (!c.StartEnabled || streamStartedUtc is not DateTime started) return false;
            if (nowUtc >= GiftTreeRules.UnlockAtUtc(ev, ev.LastDay)) return false;
            var at = started.AddMinutes(Math.Clamp(c.StartDelayMinutes, MinStartDelay, MaxStartDelay));
            return nowUtc >= at && nowUtc < at + Window(c.ReminderGraceMinutes);
        }

        public static string StartRefKey(DateTime streamStartedUtc) => streamStartedUtc.ToString("yyyyMMddHHmm");

        // ---------------------------------------------------------------- Regalos, estrella, aperturas

        /// <summary>¿Se anuncia este regalo pagado? Nunca uno oculto ni de prueba; desde el monto mínimo.</summary>
        public static bool ShouldAnnounceGift(GiftTreeChatSettings c, GiftTreeGift g) =>
            c.GiftEnabled && !g.Hidden && !g.TestMode && g.AmountUsd >= Math.Max(0, c.GiftMinUsd);

        /// <summary>Un mensaje de apertura: o uno por regalo, o un resumen por día si se abrieron muchos a la vez.</summary>
        public sealed record OpeningLine(GiftTreeGift? Gift, int Day, int Count);

        /// <summary>
        /// Qué decir de un grupo de regalos abiertos a la vez (de un mismo evento). Los ocultos y los de prueba no se anuncian.
        /// Desde «OpeningSummaryFrom» regalos, un resumen por día en lugar de uno por regalo.
        /// </summary>
        public static List<OpeningLine> PlanOpenings(GiftTreeChatSettings c, IEnumerable<GiftTreeGift> opened)
        {
            var list = opened.Where(g => !g.Hidden && !g.TestMode).OrderBy(g => g.Day).ThenBy(g => g.PaidAt).ToList();
            var from = Math.Clamp(c.OpeningSummaryFrom, MinSummaryFrom, MaxSummaryFrom);
            if (list.Count < from) return list.Select(g => new OpeningLine(g, g.Day, 1)).ToList();
            return list.GroupBy(g => g.Day).OrderBy(x => x.Key).Select(x => new OpeningLine(null, x.Key, x.Count())).ToList();
        }

        // ---------------------------------------------------------------- Validación

        /// <summary>Devuelve la clave del error o null.</summary>
        public static string? Validate(GiftTreeChatSettings c)
        {
            if (c.CooldownSeconds < 0 || c.CooldownSeconds > MaxCooldownSeconds) return "invalid_chat_cooldown";
            if (c.ReminderGraceMinutes < 0 || c.ReminderGraceMinutes > MaxGraceMinutes) return "invalid_chat_grace";
            if (c.StartDelayMinutes < MinStartDelay || c.StartDelayMinutes > MaxStartDelay) return "invalid_chat_start_delay";
            if (c.OpeningSummaryFrom < MinSummaryFrom || c.OpeningSummaryFrom > MaxSummaryFrom) return "invalid_chat_summary";
            if (c.GiftMinUsd < 0 || c.GiftMinUsd > GiftTreeSettingsRules.MaxUsd) return "invalid_chat_min";
            var texts = new[] { c.StartMessage, c.GiftMessage, c.StarMessage, c.OpeningMessage, c.OpeningSummaryMessage, c.GoalMessage };
            if (texts.Any(t => (t ?? "").Length > MaxMessage)) return "chat_message_too_long";
            return null;
        }

        public static GiftTreeChatSettings Normalize(GiftTreeChatSettings c)
        {
            c.StartMessage = (c.StartMessage ?? "").Trim();
            c.GiftMessage = (c.GiftMessage ?? "").Trim();
            c.StarMessage = (c.StarMessage ?? "").Trim();
            c.OpeningMessage = (c.OpeningMessage ?? "").Trim();
            c.OpeningSummaryMessage = (c.OpeningSummaryMessage ?? "").Trim();
            c.GoalMessage = (c.GoalMessage ?? "").Trim();
            return c;
        }
    }
}
