namespace Decatron.Services.Tenancy;

/// <summary>
/// Fuente unica de los permisos de Twitch que pide la plataforma: cada uno con su motivo (es/en) y el modulo del plan que lo necesita.
/// Alimenta la pantalla de transparencia del comprador y el aviso del login del subdominio. Una prueba comprueba que todo scope que
/// se pide (appsettings, moderacion, bot) tenga entrada aqui.
/// </summary>
public static class TwitchScopeCatalog
{
    /// <summary>Permiso de la API v5 (retirada en 2022): las apps nuevas de Twitch lo rechazan con «No se han podido cargar los datos de autorización». Solo el #1 lo conserva.</summary>
    public const string DeprecatedScope = "channel_editor";

    public sealed record Entry(string Scope, string? Module, string Es, string En);

    public static readonly IReadOnlyList<Entry> Streamer = new Entry[]
    {
        new("user:read:email", null, "Identificar tu cuenta y tu correo al iniciar sesión.", "Identify your account and email when you sign in."),
        new("chat:read", "module.cmd_custom", "Leer el chat para detectar comandos.", "Read chat to detect commands."),
        new("chat:edit", "module.cmd_custom", "Escribir en el chat desde tu cuenta.", "Write in chat from your account."),
        new("user:write:chat", "module.cmd_custom", "Enviar mensajes al chat (respuestas, timers, avisos).", "Send chat messages (replies, timers, notices)."),
        new("channel:bot", "module.cmd_custom", "Permitir que el bot de tu marca hable en tu canal.", "Let your brand's bot speak in your channel."),
        new("clips:edit", "module.clips", "Crear clips con el comando.", "Create clips with the command."),
        new("channel:manage:broadcast", "module.cmd_title", "Cambiar título y categoría del directo (!title, !game).", "Change stream title and category (!title, !game)."),
        new("user:edit:broadcast", "module.cmd_title", "Leer y editar la configuración del directo.", "Read and edit your broadcast settings."),
        new("channel:edit:commercial", "module.timers", "Lanzar anuncios publicitarios (comerciales).", "Run ad breaks (commercials)."),
        new("channel:manage:redemptions", "module.ov_event_alerts", "Crear y gestionar recompensas de puntos de canal.", "Create and manage channel point rewards."),
        new("channel:read:redemptions", "module.ov_event_alerts", "Ver cuando alguien canjea una recompensa.", "See when someone redeems a reward."),
        new("channel:manage:moderators", "module.mod_commands", "Agregar o quitar moderadores desde el panel.", "Add or remove moderators from the panel."),
        new("channel:read:editors", "module.mod_commands", "Ver quiénes son editores de tu canal.", "See who your channel editors are."),
        new("channel:read:vips", "module.mod_commands", "Ver la lista de VIP para permisos de comandos.", "See the VIP list for command permissions."),
        new("moderation:read", "module.mod_commands", "Leer tu configuración de moderación y bloqueos.", "Read your moderation settings and bans."),
        new("user:manage:blocked_users", "module.mod_commands", "Gestionar usuarios bloqueados.", "Manage blocked users."),
        new("moderator:read:followers", "module.ov_event_alerts", "Ver seguidores nuevos para alertas y comandos.", "See new followers for alerts and commands."),
        new("moderator:read:chatters", "module.cmd_watchtime", "Ver quién está conectado a tu chat para contar el watchtime de quienes miran sin escribir.", "See who is connected to your chat to count watch time for viewers who don't type."),
        new("channel:read:subscriptions", "module.ov_event_alerts", "Ver suscripciones para alertas y permisos.", "See subscriptions for alerts and permissions."),
        new("bits:read", "module.ov_event_alerts", "Ver bits para las alertas.", "See bits for alerts."),
        new("channel:read:hype_train", "module.ov_event_alerts", "Mostrar el Hype Train en overlays.", "Show the Hype Train in overlays."),
    };

    /// <summary>Se piden solo a quien activa el Multi-view con moderación, y también a la cuenta del bot.</summary>
    public static readonly IReadOnlyList<Entry> Moderation = new Entry[]
    {
        new("moderator:manage:chat_messages", "module.mod_spam", "Borrar mensajes del chat (filtros, pánico).", "Delete chat messages (filters, panic mode)."),
        new("moderator:manage:banned_users", "module.mod_spam", "Aplicar timeouts y bans (!ruleta, filtros).", "Apply timeouts and bans (!ruleta, filters)."),
    };

    /// <summary>Cuenta del bot del tenant: lo minimo para hablar y moderar.</summary>
    public static readonly IReadOnlyList<Entry> Bot = new Entry[]
    {
        new("user:read:chat", "module.cmd_custom", "Leer el chat como bot.", "Read chat as the bot."),
        new("user:write:chat", "module.cmd_custom", "Escribir en el chat como bot.", "Write in chat as the bot."),
        new("user:bot", "module.cmd_custom", "Identificar la cuenta como bot de chat.", "Identify the account as a chat bot."),
        new("moderator:manage:chat_messages", "module.mod_spam", "Borrar mensajes del chat.", "Delete chat messages."),
        new("moderator:manage:banned_users", "module.mod_spam", "Aplicar timeouts y bans.", "Apply timeouts and bans."),
    };

    public static IEnumerable<string> All() => Streamer.Concat(Moderation).Concat(Bot).Select(e => e.Scope).Distinct();

    /// <summary>Quita el permiso retirado de una lista separada por espacios (para tenants distintos del #1).</summary>
    public static string StripDeprecated(string? scopes)
        => string.Join(' ', (scopes ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(s => s != DeprecatedScope));
}
