using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Decatron.Core.Models.Integrations;

/// <summary>
/// Pedido de integración de /integraciones (.dev/plans/TWITCH_API_PUBLICO_PLAN.md, F4): algo que el bot podría hacer con la API
/// de Twitch o Kick. Tabla global (no es de un canal). El autor cuenta como el primer voto.
/// </summary>
[Table("integration_requests")]
public class IntegrationRequest
{
    public const string StatusReceived = "received";
    public const string StatusPlanned = "planned";
    public const string StatusDone = "done";
    public const string StatusDeclined = "declined";
    public static readonly string[] Statuses = { StatusReceived, StatusPlanned, StatusDone, StatusDeclined };
    public static readonly string[] Platforms = { "twitch", "kick", "other" };

    [Key, Column("id")]
    public long Id { get; set; }

    [Column("user_id")]
    public long UserId { get; set; }

    /// <summary>Nombre y avatar de quien pidió, copiados al crear (users tiene RLS por canal y las visitas anónimas no lo leen).</summary>
    [Column("author_name"), MaxLength(100)]
    public string AuthorName { get; set; } = "";

    [Column("author_avatar"), MaxLength(500)]
    public string AuthorAvatar { get; set; } = "";

    /// <summary>twitch | kick | other</summary>
    [Column("platform"), MaxLength(12)]
    public string Platform { get; set; } = "other";

    /// <summary>Id de una entrada del catálogo (catalog.json), si el pedido es sobre una en concreto.</summary>
    [Column("catalog_id"), MaxLength(120)]
    public string? CatalogId { get; set; }

    [Column("title"), MaxLength(120)]
    public string Title { get; set; } = "";

    [Column("body"), MaxLength(1000)]
    public string Body { get; set; } = "";

    /// <summary>received | planned | done | declined</summary>
    [Column("status"), MaxLength(12)]
    public string Status { get; set; } = StatusReceived;

    /// <summary>Respuesta pública del dueño (por qué se planifica o se descarta).</summary>
    [Column("admin_note"), MaxLength(500)]
    public string AdminNote { get; set; } = "";

    [Column("hidden")]
    public bool Hidden { get; set; }

    /// <summary>Si es duplicado de otro, a cuál se fusionó (sus votos se movieron allí).</summary>
    [Column("merged_into")]
    public long? MergedInto { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

[Table("integration_request_votes")]
public class IntegrationRequestVote
{
    [Column("request_id")]
    public long RequestId { get; set; }

    [Column("user_id")]
    public long UserId { get; set; }

    [Column("voter_name"), MaxLength(100)]
    public string VoterName { get; set; } = "";

    [Column("voter_avatar"), MaxLength(500)]
    public string VoterAvatar { get; set; } = "";

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
