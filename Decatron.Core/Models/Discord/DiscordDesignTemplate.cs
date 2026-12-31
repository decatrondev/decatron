using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Decatron.Discord.Models;

/// <summary>Plantilla guardada desde el diseñador de servidores. Sin código de enlace solo la ve su autor. SQL: Decatron.Data/Migrations/Add_Discord_Design_Templates.sql</summary>
[Table("discord_design_templates")]
public class DiscordDesignTemplate
{
    [Key, Column("id")]
    public long Id { get; set; }

    [Column("user_id")]
    public long UserId { get; set; }

    [Column("name"), MaxLength(60)]
    public string Name { get; set; } = "";

    [Column("description"), MaxLength(300)]
    public string? Description { get; set; }

    /// <summary>ServerDesign sin ids de Discord (DesignTemplates.Extract).</summary>
    [Column("design")]
    public string Design { get; set; } = "{}";

    [Column("categories")]
    public int Categories { get; set; }

    [Column("channels")]
    public int Channels { get; set; }

    [Column("roles")]
    public int Roles { get; set; }

    /// <summary>null = privada; si no, quien tenga el enlace la puede usar.</summary>
    [Column("link_code"), MaxLength(32)]
    public string? LinkCode { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
