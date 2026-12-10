namespace Decatron.Services
{
    /// <summary>
    /// Reglas puras del botón «Darle moderador» del inicio del panel: cómo se traduce la respuesta de Twitch a lo que se le muestra
    /// al streamer.
    /// </summary>
    public static class BotModRules
    {
        public const string Mod = "mod";
        public const string NotMod = "not_mod";
        public const string Unknown = "unknown";
        /// <summary>Canal sin Twitch, o el canal del propio bot.</summary>
        public const string Unavailable = "unavailable";

        /// <summary>Estado del bot en el canal. Si Twitch no responde no se afirma nada.</summary>
        public static string State(TwitchApiService.ModeratorCallResult result, string botId) =>
            !result.Success ? Unknown : result.ModeratorIds.Contains(botId) ? Mod : NotMod;

        /// <summary>
        /// Resultado de dar moderador: ok, needs_login (falta el permiso del streamer), banned, vip o failed. Que ya fuera moderador
        /// cuenta como ok.
        /// </summary>
        public static string Outcome(TwitchApiService.ModeratorCallResult result) => result.Success ? "ok" : result.Error switch
        {
            "already_mod" => "ok",
            "missing_scope" or "token_expired" or "token_invalid" => "needs_login",
            "user_banned" => "banned",
            "is_vip" => "vip",
            _ => "failed"
        };
    }
}
