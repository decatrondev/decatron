using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Decatron.Core.Models
{
    /// <summary>
    /// Watchtime de una persona en un directo concreto, en segundos. De aquí salen "stream actual" y el ranking del mes
    /// (suma de los directos que empezaron en ese mes). Plan: .dev/plans/watchtime/PLAN.md
    /// </summary>
    [Table("watchtime_streams")]
    public class WatchtimeStream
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
        [Column("stream_id")]
        public string StreamId { get; set; } = string.Empty;

        /// <summary>Inicio del directo en UTC.</summary>
        [Column("stream_started_at")]
        public DateTime StreamStartedAt { get; set; }

        [Required, MaxLength(50)]
        [Column("user_id")]
        public string UserId { get; set; } = string.Empty;

        [Required, MaxLength(100)]
        [Column("username")]
        public string Username { get; set; } = string.Empty;

        [Column("seconds")]
        public int Seconds { get; set; }

        [Column("first_seen_at")]
        public DateTime FirstSeenAt { get; set; } = DateTime.UtcNow;

        [Column("last_seen_at")]
        public DateTime LastSeenAt { get; set; } = DateTime.UtcNow;
    }
}
