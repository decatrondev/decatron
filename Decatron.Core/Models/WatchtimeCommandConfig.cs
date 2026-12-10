using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Decatron.Core.Models
{
    [Table("watchtime_command_configs")]
    public class WatchtimeCommandConfig
    {
        [Key]
        [Column("id")]
        public int Id { get; set; }

        [Column("user_id")]
        public long UserId { get; set; }

        [ForeignKey("UserId")]
        public User? ChannelUser { get; set; }

        [Column("enabled")]
        public bool Enabled { get; set; } = true;

        [Required]
        [Column("command_name")]
        [MaxLength(50)]
        public string CommandName { get; set; } = "!watchtime";

        [Column("cooldown_global")]
        public int CooldownGlobal { get; set; } = 5;

        [Column("cooldown_user")]
        public int CooldownUser { get; set; } = 30;

        // Nivel mínimo requerido: everyone, subscriber, vip, moderator, lead_moderator, broadcaster
        [Column("permission")]
        [MaxLength(20)]
        public string Permission { get; set; } = "everyone";

        [Column("track_lurkers")]
        public bool TrackLurkers { get; set; } = true;

        [Column("min_minutes_to_respond")]
        public int MinMinutesToRespond { get; set; } = 0;

        // minutes, hours_minutes, full
        [Column("time_format")]
        [MaxLength(20)]
        public string TimeFormat { get; set; } = "full";

        [Column("show_position")]
        public bool ShowPosition { get; set; } = true;

        [Column("only_when_live")]
        public bool OnlyWhenLive { get; set; } = false;

        [Column("custom_message")]
        public string CustomMessage { get; set; } = "@{user} llevas {total} viendo el canal ({position})";

        [Column("use_first_time_message")]
        public bool UseFirstTimeMessage { get; set; } = true;

        [Column("first_time_message")]
        public string FirstTimeMessage { get; set; } = "@{user} ¡es tu primera vez en el canal! Ya llevas {total} — ¡bienvenido/a!";

        [Column("use_not_enough_time_message")]
        public bool UseNotEnoughTimeMessage { get; set; } = true;

        [Column("not_enough_time_message")]
        public string NotEnoughTimeMessage { get; set; } = "@{user} aún llevas muy poco tiempo, ¡sigue viendo el stream!";

        [Column("use_offline_message")]
        public bool UseOfflineMessage { get; set; } = false;

        [Column("offline_message")]
        public string OfflineMessage { get; set; } = "@{user} el stream no está en vivo ahora mismo";

        // Textos de "!watchtime top" y "!watchtime usuario". Vacío = el de Decatron en el idioma del canal (WatchtimeText).
        [Column("top_message")]
        public string TopMessage { get; set; } = "";

        [Column("top_empty_message")]
        public string TopEmptyMessage { get; set; } = "";

        [Column("other_message")]
        public string OtherMessage { get; set; } = "";

        [Column("not_found_message")]
        public string NotFoundMessage { get; set; } = "";

        /// <summary>Página pública del ranking (/watchtime/{canal}). Apagada hasta que el streamer la active.</summary>
        [Column("public_ranking")]
        public bool PublicRanking { get; set; } = false;

        // Avisos de hitos en el chat (WatchtimeMilestones). Vacío = la lista o el texto de Decatron.
        [Column("milestones_enabled")]
        public bool MilestonesEnabled { get; set; } = false;

        [Column("milestones")]
        public string Milestones { get; set; } = "";

        /// <summary>Después del último hito, avisar cada tantas horas (0 = no).</summary>
        [Column("milestone_every_hours")]
        public int MilestoneEveryHours { get; set; } = 1000;

        [Column("milestone_message")]
        public string MilestoneMessage { get; set; } = "";

        /// <summary>Avisar también de quien no escribió hace poco.</summary>
        [Column("milestone_lurkers")]
        public bool MilestoneLurkers { get; set; } = false;

        // Rangos por horas (WatchtimeRanks). Vacío = los de Decatron en el idioma del canal.
        [Column("ranks_enabled")]
        public bool RanksEnabled { get; set; } = false;

        [Column("ranks")]
        public string Ranks { get; set; } = "";

        [Column("created_at")]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [Column("updated_at")]
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
