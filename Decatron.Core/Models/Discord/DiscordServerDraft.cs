using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Decatron.Discord.Models;

/// <summary>Borrador del diseñador de servidores: uno por servidor. SQL: Decatron.Data/Migrations/Add_Discord_Server_Drafts.sql</summary>
[Table("discord_server_drafts")]
public class DiscordServerDraft
{
    [Key, Column("id")]
    public long Id { get; set; }

    [Column("guild_id"), MaxLength(32)]
    public string GuildId { get; set; } = "";

    [Column("base", TypeName = "jsonb")]
    public string Base { get; set; } = "{}";

    [Column("design", TypeName = "jsonb")]
    public string Design { get; set; } = "{}";

    [Column("revision")]
    public int Revision { get; set; } = 1;

    [Column("updated_by_user_id")]
    public long UpdatedByUserId { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
