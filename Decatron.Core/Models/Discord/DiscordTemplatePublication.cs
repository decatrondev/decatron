using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Decatron.Discord.Models;

/// <summary>
/// Copia de una plantilla enviada a la galería. La galería solo enseña la aprobada: si el autor cambia la suya, se crea otra copia pendiente y la
/// aprobada sigue igual hasta que se revise. Una por plantilla y estado. SQL: Decatron.Data/Migrations/Add_Discord_Template_Gallery.sql
/// </summary>
[Table("discord_template_publications")]
public class DiscordTemplatePublication
{
    public const string Pending = "pending", Approved = "approved", Rejected = "rejected", Removed = "removed";

    [Key, Column("id")]
    public long Id { get; set; }

    [Column("template_id")]
    public long TemplateId { get; set; }

    [Column("user_id")]
    public long UserId { get; set; }

    [Column("status"), MaxLength(10)]
    public string Status { get; set; } = Pending;

    [Column("name"), MaxLength(60)]
    public string Name { get; set; } = "";

    [Column("description"), MaxLength(300)]
    public string? Description { get; set; }

    [Column("design")]
    public string Design { get; set; } = "{}";

    [Column("categories")]
    public int Categories { get; set; }

    [Column("channels")]
    public int Channels { get; set; }

    [Column("roles")]
    public int Roles { get; set; }

    /// <summary>Motivo del rechazo o de la retirada; lo lee el autor.</summary>
    [Column("note"), MaxLength(300)]
    public string? Note { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("reviewed_at")]
    public DateTime? ReviewedAt { get; set; }
}

/// <summary>Una fila por persona que añadió una plantilla de la galería a un borrador.</summary>
[Table("discord_template_uses")]
public class DiscordTemplateUse
{
    [Key, Column("id")]
    public long Id { get; set; }

    [Column("template_id")]
    public long TemplateId { get; set; }

    [Column("user_id")]
    public long UserId { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Reporte de una plantilla de la galería. Uno por persona y plantilla; se borran al resolverlos.</summary>
[Table("discord_template_reports")]
public class DiscordTemplateReport
{
    [Key, Column("id")]
    public long Id { get; set; }

    [Column("template_id")]
    public long TemplateId { get; set; }

    [Column("user_id")]
    public long UserId { get; set; }

    [Column("reason"), MaxLength(20)]
    public string Reason { get; set; } = "";

    [Column("detail"), MaxLength(500)]
    public string? Detail { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
