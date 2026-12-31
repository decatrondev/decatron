using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Decatron.Discord.Models;

/// <summary>Una vez que se pasó un borrador a Discord: copia previa, pasos e historial. SQL: Decatron.Data/Migrations/Add_Discord_Server_Applies.sql</summary>
[Table("discord_server_applies")]
public class DiscordServerApply
{
    [Key, Column("id")]
    public long Id { get; set; }

    [Column("guild_id"), MaxLength(32)]
    public string GuildId { get; set; } = "";

    [Column("user_id")]
    public long UserId { get; set; }

    [Column("channel_owner_id")]
    public long ChannelOwnerId { get; set; }

    [Column("user_name"), MaxLength(100)]
    public string UserName { get; set; } = "";

    /// <summary>running, done, partial (algo quedó sin aplicar) o stopped (no se pudo seguir).</summary>
    [Column("status"), MaxLength(16)]
    public string Status { get; set; } = "running";

    [Column("before", TypeName = "jsonb")]
    public string Before { get; set; } = "{}";

    [Column("design", TypeName = "jsonb")]
    public string Design { get; set; } = "{}";

    [Column("state", TypeName = "jsonb")]
    public string State { get; set; } = "{}";

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("finished_at")]
    public DateTime? FinishedAt { get; set; }
}
