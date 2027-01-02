using System;

namespace Decatron.Core.Models
{
    /// <summary>Una serie de Minecraft de un canal (Add_Series.sql). Se juega con Decatron Launcher.</summary>
    public class GameSeries
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        /// <summary>Identificador público de la serie (va en su enlace).</summary>
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string? ImageUrl { get; set; }
        /// <summary>Banner de la ficha (1920×480), ya dibujado; null = se usa la imagen.</summary>
        public string? BannerUrl { get; set; }
        /// <summary>JSON: diseño del banner para volver a editarlo (SeriesBannerDesign).</summary>
        public string? BannerDesign { get; set; }
        /// <summary>Logo cuadrado; null = sin logo.</summary>
        public string? LogoUrl { get; set; }
        /// <summary>Fondo del Inicio del launcher; null = la miniatura.</summary>
        public string? BackgroundUrl { get; set; }
        /// <summary>Color propio (#rrggbb); null = el del launcher.</summary>
        public string? Accent { get; set; }
        /// <summary>JSON: redes de la serie (SeriesLook).</summary>
        public string? Links { get; set; }
        /// <summary>JSON: patrocinadores (SeriesSponsors).</summary>
        public string? Sponsors { get; set; }
        /// <summary>draft | open | closed | ended</summary>
        public string Status { get; set; } = "draft";
        /// <summary>public | link</summary>
        public string Visibility { get; set; } = "link";
        public short MaxPlayers { get; set; } = 20;
        public DateTime? StartsAt { get; set; }
        public DateTime? EndsAt { get; set; }
        public string McVersion { get; set; } = string.Empty;
        /// <summary>vanilla | fabric | quilt | forge | neoforge</summary>
        public string Loader { get; set; } = "vanilla";
        /// <summary>Modpack de Modrinth; null = serie sin modpack.</summary>
        public string? PackProjectId { get; set; }
        public string? PackVersionId { get; set; }
        public string? PackTitle { get; set; }
        public string? PackVersionName { get; set; }
        /// <summary>Modpack propio publicado (GameSeriesPack); si hay, no hay PackProjectId, y PackTitle y PackVersionName son los suyos.</summary>
        public long? OwnPackId { get; set; }
        /// <summary>Solo la ven quienes manejan la serie y los aceptados.</summary>
        public string? ServerAddress { get; set; }
        public string Rules { get; set; } = string.Empty;
        public string Question { get; set; } = string.Empty;
        /// <summary>JSON: quién entra (SeriesEntry).</summary>
        public string Entry { get; set; } = "{}";
        /// <summary>JSON: mensajes propios de la puerta (SeriesGateMessages); null = los de fábrica.</summary>
        public string? GateMessages { get; set; }
        /// <summary>JSON: pantallas de Minecraft con el aspecto de la serie (SeriesGameLook); null = sin diseño.</summary>
        public string? GameLook { get; set; }
        /// <summary>Cualquiera puede leer la lista de jugadores y sus vidas (web propia de la serie).</summary>
        public bool PublicPlayers { get; set; }
        /// <summary>Cuándo llegaron las vidas del servidor; null = nunca.</summary>
        public DateTime? LivesAt { get; set; }
        /// <summary>Hora del servidor en ese envío, en milisegundos.</summary>
        public long LivesSent { get; set; }
        /// <summary>JSON: avisos por Discord y por el chat (SeriesNoticeSettings); null = todos apagados.</summary>
        public string? Notices { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>Una noticia de la serie (Add_Series_News.sql), que el launcher muestra en su ficha.</summary>
    public class GameSeriesNews
    {
        public long Id { get; set; }
        public long SeriesId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Body { get; set; } = string.Empty;
        public string? ImageUrl { get; set; }
        public bool Pinned { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>Un evento del calendario de la serie (Add_Series_Events.sql), una vez o cada semana. Las fechas se calculan en SeriesEvents.</summary>
    public class GameSeriesEvent
    {
        public long Id { get; set; }
        public long SeriesId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Note { get; set; } = string.Empty;
        /// <summary>Primera fecha, en la hora de TimeZone (no en UTC).</summary>
        public DateTime LocalStart { get; set; }
        public string TimeZone { get; set; } = "UTC";
        public int? Minutes { get; set; }
        public bool Weekly { get; set; }
        public DateOnly? UntilDay { get; set; }
        /// <summary>JSON: fechas sueltas canceladas o movidas (EventChange).</summary>
        public string Changes { get; set; } = "[]";
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>Un aviso de la serie que espera, salió o falló (Add_Series_Notices.sql). Reglas en SeriesNotices.</summary>
    public class GameSeriesNotice
    {
        public long Id { get; set; }
        public long SeriesId { get; set; }
        /// <summary>discord | twitch | kick</summary>
        public string Target { get; set; } = string.Empty;
        /// <summary>before | change | news</summary>
        public string Kind { get; set; } = string.Empty;
        /// <summary>De qué es: no sale dos veces.</summary>
        public string RefKey { get; set; } = string.Empty;
        /// <summary>En un cambio, cómo estaba antes.</summary>
        public string? Was { get; set; }
        public string Title { get; set; } = string.Empty;
        /// <summary>pending | sent | failed</summary>
        public string State { get; set; } = "pending";
        public string? Error { get; set; }
        public DateTime DueAt { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? DoneAt { get; set; }
    }

    /// <summary>Una versión del modpack propio de la serie (Add_Series_Packs.sql). El archivo vive en disco, en una carpeta privada.</summary>
    public class GameSeriesPack
    {
        public long Id { get; set; }
        public long SeriesId { get; set; }
        /// <summary>1, 2, 3… dentro de la serie.</summary>
        public int Number { get; set; }
        public string Name { get; set; } = string.Empty;
        /// <summary>Qué cambió.</summary>
        public string Note { get; set; } = string.Empty;
        public string McVersion { get; set; } = string.Empty;
        public string Loader { get; set; } = string.Empty;
        public string LoaderVersion { get; set; } = string.Empty;
        public string File { get; set; } = string.Empty;
        public long Size { get; set; }
        public string Sha1 { get; set; } = string.Empty;
        /// <summary>JSON: mods, texturas y shaders (PackFile).</summary>
        public string Files { get; set; } = "[]";
        /// <summary>JSON: lo que encontró la revisión del panel (PackProblem).</summary>
        public string Problems { get; set; } = "[]";
        /// <summary>Problemas que impiden abrir el juego.</summary>
        public int Blocking { get; set; }
        /// <summary>Quien la subió y confirmó que puede repartir lo que no está en Modrinth.</summary>
        public long UploadedBy { get; set; }
        /// <summary>El streamer abrió esta versión en su launcher y funcionó.</summary>
        public DateTime? TestedAt { get; set; }
        /// <summary>null = borrador.</summary>
        public DateTime? PublishedAt { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>Plantilla propia del canal para las pantallas de Minecraft (Add_Series_Game_Look.sql).</summary>
    public class GameSeriesTemplate
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        public string Name { get; set; } = string.Empty;
        /// <summary>JSON: SeriesGameLook.</summary>
        public string Design { get; set; } = "{}";
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>Una persona en una serie. Status: pending | accepted | rejected | removed | left.</summary>
    public class GameSeriesMember
    {
        public long Id { get; set; }
        public long SeriesId { get; set; }
        public long PersonId { get; set; }
        public string Platform { get; set; } = "twitch";
        public string Login { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string McUuid { get; set; } = string.Empty;
        public string McName { get; set; } = string.Empty;
        public string Answer { get; set; } = string.Empty;
        /// <summary>No se pudo comprobar el requisito (por ejemplo, el rol en Kick): decide el streamer.</summary>
        public bool NeedsCheck { get; set; }
        public string Status { get; set; } = "pending";
        public DateTime RequestedAt { get; set; }
        public DateTime? DecidedAt { get; set; }
        public long? DecidedBy { get; set; }
        /// <summary>Copia de lo que lleva el servidor de Minecraft (SeriesLives); null = todavía no ha entrado.</summary>
        public short? Lives { get; set; }
        public int? Deaths { get; set; }
        public DateTime? OutSince { get; set; }
        public bool Recovered { get; set; }
        /// <summary>La lista pública no dice cuál es su canal.</summary>
        public bool HideChannel { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>Puerta del servidor de una serie (game_series_gates): la huella de su clave y la última vez que el servidor dio señales.</summary>
    public class GameSeriesGate
    {
        public long SeriesId { get; set; }
        public string KeyHash { get; set; } = string.Empty;
        public string KeyHint { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public DateTime? LastSeenAt { get; set; }
        public string? ModVersion { get; set; }
        public string? McVersion { get; set; }
        public string? Loader { get; set; }
        public short Online { get; set; }
    }

    /// <summary>Alguien bloqueado por el streamer. SeriesId null = en todas sus series.</summary>
    public class GameSeriesBlock
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        public long? SeriesId { get; set; }
        public long? PersonId { get; set; }
        public string Login { get; set; } = string.Empty;
        public string? McUuid { get; set; }
        public string? McName { get; set; }
        public string Note { get; set; } = string.Empty;
        public long? CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
