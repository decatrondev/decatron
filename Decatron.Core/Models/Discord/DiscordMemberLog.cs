using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Decatron.Discord.Models;

/// <summary>Canal donde se publican las acciones sobre miembros; sin fila, no se publica nada. SQL: Decatron.Data/Migrations/Add_Discord_Member_Log.sql</summary>
[Table("discord_member_logs")]
public class DiscordMemberLog
{
    [Key, Column("id")]
    public long Id { get; set; }

    [Column("guild_id"), MaxLength(32)]
    public string GuildId { get; set; } = "";

    [Column("channel_id"), MaxLength(32)]
    public string ChannelId { get; set; } = "";

    /// <summary>También roles y apodos.</summary>
    [Column("everything")]
    public bool Everything { get; set; }

    [Column("lang"), MaxLength(2)]
    public string Lang { get; set; } = "es";

    [Column("updated_by_user_id")]
    public long UpdatedByUserId { get; set; }

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
