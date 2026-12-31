using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Decatron.Discord.Models;

/// <summary>Una acción sobre uno o varios miembros de un servidor de Discord, con el resultado de cada persona. SQL: Decatron.Data/Migrations/Add_Discord_Member_Actions.sql</summary>
[Table("discord_member_actions")]
public class DiscordMemberAction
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

    /// <summary>role_add, role_remove, nick, timeout o untimeout (expulsar y vetar llegan con la entrega 7B).</summary>
    [Column("action"), MaxLength(16)]
    public string Action { get; set; } = "";

    [Column("params", TypeName = "jsonb")]
    public string Params { get; set; } = "{}";

    [Column("reason"), MaxLength(300)]
    public string? Reason { get; set; }

    [Column("targets", TypeName = "jsonb")]
    public string Targets { get; set; } = "[]";

    /// <summary>running, done, partial (con alguna persona no se pudo) o stopped (no se pudo seguir).</summary>
    [Column("status"), MaxLength(16)]
    public string Status { get; set; } = "running";

    /// <summary>La acción que esta deshace.</summary>
    [Column("undo_of")]
    public long? UndoOf { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("finished_at")]
    public DateTime? FinishedAt { get; set; }
}
