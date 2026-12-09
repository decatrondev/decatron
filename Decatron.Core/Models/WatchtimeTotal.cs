using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Decatron.Core.Models
{
    /// <summary>
    /// Watchtime histórico de una persona en un canal, en segundos. Nunca se reinicia.
    /// Clave real: (plataforma, canal, user_id); el nombre solo se muestra. Plan: .dev/plans/watchtime/PLAN.md
    /// </summary>
    [Table("watchtime_totals")]
    public class WatchtimeTotal
    {
        [Key]
        [Column("id")]
        public long Id { get; set; }

        [Required, MaxLength(10)]
        [Column("platform")]
        public string Platform { get; set; } = "twitch";

        [Required, MaxLength(50)]
        [Column("channel_id")]
        public string ChannelId { get; set; } = string.Empty;

        [Required, MaxLength(50)]
        [Column("user_id")]
        public string UserId { get; set; } = string.Empty;

        [Required, MaxLength(100)]
        [Column("username")]
        public string Username { get; set; } = string.Empty;

        [Column("total_seconds")]
        public long TotalSeconds { get; set; }

        [Column("first_seen_at")]
        public DateTime FirstSeenAt { get; set; } = DateTime.UtcNow;

        [Column("last_seen_at")]
        public DateTime LastSeenAt { get; set; } = DateTime.UtcNow;

        [Column("updated_at")]
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
