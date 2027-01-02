using Decatron.Core.Models;
using Decatron.Core.Models.Economy;
using Decatron.Core.Models.Email;
using Decatron.Core.Models.Fortnite;
using Decatron.Core.Models.Gacha;
using Decatron.Core.Models.OAuth;
using Decatron.Core.Models.Tournament;
using Decatron.Core.Models.WheelOfLuck;
using Decatron.Data.Encryption;
using Decatron.Scripting.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TimerModel = Decatron.Core.Models.Timer;

namespace Decatron.Data
{
    public class DecatronDbContext : DbContext
    {
        private readonly string? _encryptionKey;

        private readonly Core.Interfaces.ITenantContext? _tenantContext;
        private readonly bool _tenantStrict;

        /// <summary>Tenant que usa el filtro estricto: el ambiente de la tarea (Fase 2) o el del request; sin ninguno, 1.</summary>
        /// <summary>Lo usa la clave de caché del modelo: el modo estricto construye un modelo distinto (con filtros).</summary>
        public bool TenantStrictMode => _tenantStrict;

        /// <summary>Platform:TenantContext:Rls = context: el interceptor fija app.tenant_id en cada conexión (se lee al crear el contexto).</summary>
        public bool RlsContextEnabled { get; }

        /// <summary>Tenant que se manda a PostgreSQL para RLS.</summary>
        public long CurrentTenantIdForRls => CurrentTenantId;

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            optionsBuilder.ReplaceService<Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory, TenantModelCacheKeyFactory>();
            optionsBuilder.AddInterceptors(TenantRlsConnectionInterceptor.Instance);
        }

        private long CurrentTenantId => Core.Interfaces.TenantAmbient.Current ?? _tenantContext?.TenantId ?? 1;

        public DecatronDbContext(DbContextOptions<DecatronDbContext> options, IConfiguration? configuration = null,
            Core.Interfaces.ITenantContext? tenantContext = null) : base(options)
        {
            _encryptionKey = configuration == null ? null : Decatron.Data.Encryption.TokenEncryption.KeyFrom(configuration);
            _tenantContext = tenantContext;
            _tenantStrict = Core.Interfaces.TenantMode.IsStrict(configuration?[Core.Interfaces.TenantMode.ConfigKey]);
            RlsContextEnabled = string.Equals(configuration?["Platform:TenantContext:Rls"], "context", StringComparison.OrdinalIgnoreCase);
        }

        public DbSet<User> Users { get; set; }
        public DbSet<TournamentCallPage> TournamentCallPages { get; set; }
        public DbSet<PersonalPage> PersonalPages { get; set; }
        public DbSet<PersonalPageHandleHistory> PersonalPageHandleHistory { get; set; }
        public DbSet<PersonalPageReservedHandle> PersonalPageReservedHandles { get; set; }
        public DbSet<PersonalPageHandleAppeal> PersonalPageHandleAppeals { get; set; }
        public DbSet<PersonalPageDomain> PersonalPageDomains { get; set; }
        public DbSet<PersonalPageReport> PersonalPageReports { get; set; }
        public DbSet<PersonalPageDailyStat> PersonalPageDailyStats { get; set; }
        public DbSet<PersonalPageClickStat> PersonalPageClickStats { get; set; }
        public DbSet<TournamentCallApplication> TournamentCallApplications { get; set; }
        public DbSet<TournamentCallContribution> TournamentCallContributions { get; set; }
        public DbSet<TournamentCallContributionEvent> TournamentCallContributionEvents { get; set; }
        public DbSet<TournamentCallDonationIntent> TournamentCallDonationIntents { get; set; }
        public DbSet<Account> Accounts { get; set; }
        // Game Overlays (ver .dev/plans/GAME_OVERLAYS_PLAN.md). linked_game_accounts
        // reemplaza a user_riot_accounts (migrada conservando ids el 18-09-2026).
        public DbSet<Decatron.Core.Models.GameOverlays.LinkedGameAccount> LinkedGameAccounts { get; set; }
        public DbSet<Decatron.Core.Models.GameOverlays.GameOverlayConfig> GameOverlayConfigs { get; set; }
        public DbSet<Decatron.Core.Models.GameOverlays.GameCategoryMapping> GameCategoryMappings { get; set; }
        public DbSet<Decatron.Core.Models.GameOverlays.GameSessionSnapshot> GameSessionSnapshots { get; set; }
        public DbSet<Decatron.Core.Models.GameOverlays.GameDataCacheEntry> GameDataCache { get; set; }
        public DbSet<SystemSettings> SystemSettings { get; set; }
        public DbSet<UserAccess> UserAccess { get; set; }
        public DbSet<ChatMessage> ChatMessages { get; set; }
        public DbSet<BotTokens> BotTokens { get; set; }
        public DbSet<CommandSettings> CommandSettings { get; set; }
        public DbSet<WatchtimeCommandConfig> WatchtimeCommandConfigs { get; set; }
        public DbSet<RuletaCommandConfig> RuletaCommandConfigs { get; set; }
        public DbSet<RuletaModRestore> RuletaModRestores { get; set; }
        public DbSet<PublicCommandOverride> PublicCommandOverrides { get; set; }
        public DbSet<TitleHistory> TitleHistory { get; set; }
        public DbSet<GameHistory> GameHistory { get; set; }
        public DbSet<MicroGameCommands> MicroGameCommands { get; set; }
        public DbSet<Categories> Categories { get; set; }
        public DbSet<UserChannelPermissions> UserChannelPermissions { get; set; }
        public DbSet<CustomCommand> CustomCommands { get; set; }
        public DbSet<ScriptCommand> ScriptedCommands { get; set; }
        public DbSet<GameCache> GameCache { get; set; }
        public DbSet<GameAlias> GameAliases { get; set; }
        public DbSet<KickCategoryCache> KickCategoryCache { get; set; }
        public DbSet<TitleGameSyncSetting> TitleGameSyncSettings { get; set; }
        public DbSet<Decatron.Discord.Models.DiscordTemplateBinding> DiscordTemplateBindings { get; set; }
        public DbSet<Decatron.Discord.Models.DiscordServerDraft> DiscordServerDrafts { get; set; }
        public DbSet<Decatron.Discord.Models.DiscordServerApply> DiscordServerApplies { get; set; }
        public DbSet<Decatron.Discord.Models.DiscordMemberAction> DiscordMemberActions { get; set; }
        public DbSet<Decatron.Discord.Models.DiscordMemberLog> DiscordMemberLogs { get; set; }
        public DbSet<Decatron.Discord.Models.DiscordDesignTemplate> DiscordDesignTemplates { get; set; }
        public DbSet<Decatron.Discord.Models.DiscordTemplatePublication> DiscordTemplatePublications { get; set; }
        public DbSet<Decatron.Discord.Models.DiscordTemplateUse> DiscordTemplateUses { get; set; }
        public DbSet<Decatron.Discord.Models.DiscordTemplateReport> DiscordTemplateReports { get; set; }
        public DbSet<CommandCounter> CommandCounters { get; set; }
        public DbSet<CommandUses> CommandUses { get; set; }
        public DbSet<ShoutoutConfig> ShoutoutConfigs { get; set; }
        public DbSet<ShoutoutHistory> ShoutoutHistories { get; set; }
        public DbSet<GachaLinkedAccount> GachaLinkedAccounts { get; set; }
        public DbSet<TimerModel> Timers { get; set; }
        public DbSet<BannedWord> BannedWords { get; set; }
        public DbSet<ModerationConfig> ModerationConfigs { get; set; }
        public DbSet<UserStrike> UserStrikes { get; set; }
        public DbSet<ModerationLog> ModerationLogs { get; set; }
        public DbSet<ModerationFilter> ModerationFilters { get; set; }
        public DbSet<BotCatalogEntry> BotCatalog { get; set; }
        public DbSet<ChannelBotEntry> ChannelBotEntries { get; set; }
        public DbSet<ChatOverlayConfig> ChatOverlayConfigs { get; set; }
        public DbSet<ChannelEmoteSettings> ChannelEmoteSettings { get; set; }
        public DbSet<ChannelEmoteUploader> ChannelEmoteUploaders { get; set; }
        public DbSet<ChannelEmote> ChannelEmotes { get; set; }
        public DbSet<ChannelEmoteReport> ChannelEmoteReports { get; set; }
        public DbSet<Decatron.Core.Models.Multiview.MultiviewLayout> MultiviewLayouts { get; set; }
        public DbSet<GlobalEmote> GlobalEmotes { get; set; }
        public DbSet<GlobalEmoteManager> GlobalEmoteManagers { get; set; }
        public DbSet<GlobalEmoteLog> GlobalEmoteLogs { get; set; }
        public DbSet<GlobalEmoteRequest> GlobalEmoteRequests { get; set; }
        public DbSet<SoundAlertConfig> SoundAlertConfigs { get; set; }
        public DbSet<SoundAlertFile> SoundAlertFiles { get; set; }
        public DbSet<SoundAlertHistory> SoundAlertHistories { get; set; }
        public DbSet<SoundAlertRewardFile> SoundAlertRewardFiles { get; set; }
        public DbSet<FollowAlertConfig> FollowAlertConfigs { get; set; }
        public DbSet<FollowAlertHistory> FollowAlertHistories { get; set; }
        public DbSet<ChannelFollower> ChannelFollowers { get; set; }
        public DbSet<FollowerHistory> FollowerHistories { get; set; }

        // Decatron IA
        public DbSet<SystemAdmin> SystemAdmins { get; set; }
        public DbSet<DecatronAIGlobalConfig> DecatronAIGlobalConfigs { get; set; }
        public DbSet<DecatronAIChannelPermission> DecatronAIChannelPermissions { get; set; }
        public DbSet<DecatronAIChannelConfig> DecatronAIChannelConfigs { get; set; }
        public DbSet<DecatronAIUsage> DecatronAIUsages { get; set; }
        public DbSet<AiUsageLog> AiUsageLogs { get; set; }

        // Decatron Chat
        public DbSet<DecatronChatPermission> DecatronChatPermissions { get; set; }
        public DbSet<DecatronChatConversation> DecatronChatConversations { get; set; }
        public DbSet<DecatronChatMessage> DecatronChatMessages { get; set; }
        public DbSet<DecatronChatConfig> DecatronChatConfigs { get; set; }

        // Timer Extension
        public DbSet<TimerConfig> TimerConfigs { get; set; }
        public DbSet<TimerState> TimerStates { get; set; }
        public DbSet<TimerMediaFile> TimerMediaFiles { get; set; }
        public DbSet<TimerEventLog> TimerEventLogs { get; set; }
        public DbSet<TimerSession> TimerSessions { get; set; }
        public DbSet<TimerEventCooldown> TimerEventCooldowns { get; set; }
        public DbSet<TimerTemplate> TimerTemplates { get; set; }
        public DbSet<TimerSchedule> TimerSchedules { get; set; }
        public DbSet<TimerHappyHour> TimerHappyHours { get; set; }
        public DbSet<TimerManualHappyHour> TimerManualHappyHours { get; set; } // Happy Hour activado a mano (persistente)
        public DbSet<TimerSessionBackup> TimerSessionBackups { get; set; } // Nuevo: Respaldos de emergencia

        // Raffles/Sorteos
        public DbSet<Raffle> Raffles { get; set; }
        public DbSet<RaffleParticipant> RaffleParticipants { get; set; }
        public DbSet<RaffleWinner> RaffleWinners { get; set; }

        // Giveaways System
        public DbSet<GiveawayConfig> GiveawayConfigs { get; set; }
        public DbSet<GiveawaySession> GiveawaySessions { get; set; }
        public DbSet<GiveawayParticipant> GiveawayParticipants { get; set; }
        public DbSet<GiveawayWinner> GiveawayWinners { get; set; }
        public DbSet<GiveawayWinnerCooldown> GiveawayWinnerCooldowns { get; set; }
        public DbSet<GiveawayBlacklist> GiveawayBlacklists { get; set; }

        // Stream Tracking (for giveaway requirements)
        public DbSet<StreamChatActivity> StreamChatActivities { get; set; }

        // Watchtime (histórico y por directo, en segundos) — .dev/plans/watchtime/PLAN.md
        public DbSet<WatchtimeTotal> WatchtimeTotals { get; set; }
        public DbSet<WatchtimeStream> WatchtimeStreams { get; set; }

        // Goals System
        public DbSet<GoalsConfig> GoalsConfigs { get; set; }
        public DbSet<GoalsProgressLog> GoalsProgressLogs { get; set; }

        // Event Alerts System
        public DbSet<EventAlertsConfig> EventAlertsConfigs { get; set; }
        public DbSet<TtsCacheEntry> TtsCacheEntries { get; set; }

        // Speak Chat System
        public DbSet<SpeakChatConfig> SpeakChatConfigs { get; set; }
        public DbSet<SpeakChatConfigHistory> SpeakChatConfigHistory { get; set; }
        public DbSet<SpeakChatUsageLog> SpeakChatUsageLog { get; set; }
        public DbSet<TtsCreditBalance> TtsCreditBalances { get; set; }
        public DbSet<TtsCreditLedgerEntry> TtsCreditLedger { get; set; }

        // Traducción en vivo (doblaje por espectador)
        public DbSet<Core.Models.LiveTranslation.LiveTranslationSettings> LiveTranslationSettings { get; set; }
        public DbSet<Core.Models.LiveTranslation.LiveTranslationAccess> LiveTranslationAccess { get; set; }
        public DbSet<Core.Models.LiveTranslation.ViewerTokenEpoch> ViewerTokenEpochs { get; set; }
        public DbSet<Core.Models.GameOverlays.LolCoachSettings> LolCoachSettings { get; set; }
        public DbSet<Core.Models.GameOverlays.LolPrediction> LolPredictions { get; set; }
        public DbSet<Core.Models.GameOverlays.LolPredictionBet> LolPredictionBets { get; set; }
        public DbSet<Core.Models.GameOverlays.LolPredictionPoints> LolPredictionPoints { get; set; }
        public DbSet<Core.Models.GameOverlays.GameOverlayPromo> GameOverlayPromos { get; set; }
        public DbSet<Core.Models.GameOverlays.LiveOverlayConfig> LiveOverlayConfigs { get; set; }
        public DbSet<Core.Models.Pets.PetConfig> PetConfigs { get; set; }
        public DbSet<Core.Models.Pets.PetSeenChatter> PetSeenChatters { get; set; }
        public DbSet<Core.Models.GameOverlays.GameOverlayPromoSettings> GameOverlayPromoSettings { get; set; }
        public DbSet<Core.Models.Promo.PromoTemplate> PromoTemplates { get; set; }
        public DbSet<Core.Models.Promo.PromoZone> PromoZones { get; set; }
        public DbSet<Core.Models.Promo.PromoPiece> PromoPieces { get; set; }
        public DbSet<Core.Models.Promo.PromoOverlayLimits> PromoLimits { get; set; }
        public DbSet<Core.Models.Promo.PromoChannelSettings> PromoChannelSettings { get; set; }
        public DbSet<Core.Models.Promo.PromoPieceOverride> PromoPieceOverrides { get; set; }
        public DbSet<Core.Models.Promo.PromoZoneOverride> PromoZoneOverrides { get; set; }
        public DbSet<Core.Models.Promo.PromoTemplateOverride> PromoTemplateOverrides { get; set; }
        public DbSet<Core.Models.Promo.PromoOwnCard> PromoOwnCards { get; set; }
        public DbSet<Core.Models.Promo.PromoOwnTemplate> PromoOwnTemplates { get; set; }
        public DbSet<Core.Models.Promo.PromoViewCount> PromoViewCounts { get; set; }
        public DbSet<Core.Models.Promo.PromoPieceDaily> PromoPieceDaily { get; set; }
        public DbSet<Core.Models.Promo.PromoOwnCardCount> PromoOwnCardCounts { get; set; }
        public DbSet<Core.Models.Brand.BrandAsset> BrandAssets { get; set; }
        public DbSet<Core.Models.Brand.BrandSlot> BrandSlots { get; set; }
        public DbSet<Core.Models.Design.DesignVersion> DesignVersions { get; set; }
        public DbSet<Core.Models.Integrations.IntegrationRequest> IntegrationRequests { get; set; }
        public DbSet<Core.Models.Integrations.IntegrationRequestVote> IntegrationRequestVotes { get; set; }
        public DbSet<Core.Models.Platform.PlatformWaitlistEntry> PlatformWaitlist { get; set; }
        public DbSet<Core.Models.Platform.PlatformWaitlistEmail> PlatformWaitlistEmails { get; set; }
        public DbSet<Core.Models.Platform.PlatformSignup> PlatformSignups { get; set; }
        public DbSet<Core.Models.Platform.PlatformApprovedEmail> PlatformApprovedEmails { get; set; }
        public DbSet<Core.Models.Platform.Tenant> Tenants { get; set; }
        public DbSet<Core.Models.Platform.TenantMember> TenantMembers { get; set; }
        public DbSet<Core.Models.Platform.Channel> PlatformChannels { get; set; }
        public DbSet<Core.Models.SongRequest.SongTrack> SongTracks { get; set; }
        public DbSet<Core.Models.ClipCommand.ClipCommandConfig> ClipCommandConfigs { get; set; }
        public DbSet<Core.Models.ClipCommand.ClipCommandBlock> ClipCommandBlocks { get; set; }
        public DbSet<Core.Models.ClipCommand.ClipCommandHistoryItem> ClipCommandHistory { get; set; }
        public DbSet<Core.Models.SongRequest.SongRequestConfig> SongRequestConfigs { get; set; }
        public DbSet<Core.Models.SongRequest.SongRequestQueueItem> SongRequestQueue { get; set; }
        public DbSet<Core.Models.SongRequest.SongRequestHistoryItem> SongRequestHistory { get; set; }
        public DbSet<Core.Models.SongRequest.SongRequestBan> SongRequestBans { get; set; }
        public DbSet<Core.Models.AdminModAction> AdminModActions { get; set; }
        public DbSet<Core.Models.SongRequest.SongRequestPlaylist> SongRequestPlaylists { get; set; }
        public DbSet<Core.Models.SongRequest.SongRequestPlaylistItem> SongRequestPlaylistItems { get; set; }
        public DbSet<Core.Models.SongRequest.SongRequestPending> SongRequestPending { get; set; }
        public DbSet<Core.Models.SongRequest.SongRequestTrusted> SongRequestTrusted { get; set; }
        public DbSet<Core.Models.SongRequest.SongRequestPlaylistVote> SongRequestPlaylistVotes { get; set; }
        public DbSet<Core.Models.Desktop.DesktopDevice> DesktopDevices { get; set; }
        public DbSet<Core.Models.LiveTranslation.LiveTranslationSession> LiveTranslationSessions { get; set; }

        // Tips/Donations System
        public DbSet<TipsConfig> TipsConfigs { get; set; }
        public DbSet<TipHistory> TipsHistory { get; set; }
        public DbSet<MercadoPagoConnection> MercadoPagoConnections { get; set; }
        public DbSet<MercadoPagoPayment> MercadoPagoPayments { get; set; }
        public DbSet<MercadoPagoTestChannel> MercadoPagoTestChannels { get; set; }

        // Árbol de regalos (Add_GiftTree.sql)
        public DbSet<GiftTreeEvent> GiftTreeEvents { get; set; }
        public DbSet<GiftTreeGift> GiftTreeGifts { get; set; }
        public DbSet<GiftTreeGoal> GiftTreeGoals { get; set; }
        public DbSet<GiftTreeReport> GiftTreeReports { get; set; }
        public DbSet<GiftTreeBlock> GiftTreeBlocks { get; set; }
        public DbSet<GiftTreeChatSent> GiftTreeChatSent { get; set; }

        // Biblioteca de sonidos (Add_SoundLibrary.sql)
        public DbSet<SoundLibraryTag> SoundLibraryTags { get; set; }
        public DbSet<SoundLibrarySound> SoundLibrarySounds { get; set; }
        public DbSet<SoundLibraryFavorite> SoundLibraryFavorites { get; set; }
        public DbSet<SoundBoardChannel> SoundBoardChannels { get; set; }
        public DbSet<SoundBoard> SoundBoards { get; set; }
        public DbSet<SoundBoardButton> SoundBoardButtons { get; set; }
        public DbSet<SoundBoardButtonMedia> SoundBoardButtonMedia { get; set; }
        public DbSet<SoundBoardButtonEffect> SoundBoardButtonEffects { get; set; }
        public DbSet<SoundBoardButtonReward> SoundBoardButtonRewards { get; set; }
        public DbSet<SoundBoardBitsTransaction> SoundBoardBitsTransactions { get; set; }
        public DbSet<SoundBoardPlay> SoundBoardPlays { get; set; }
        public DbSet<SoundBoardRedemption> SoundBoardRedemptions { get; set; }
        public DbSet<SoundBoardQueueEvent> SoundBoardQueueEvents { get; set; }
        public DbSet<SoundLibraryReport> SoundLibraryReports { get; set; }
        public DbSet<SoundLibrarySettings> SoundLibrarySettings { get; set; }
        public DbSet<SoundLibraryNotice> SoundLibraryNotices { get; set; }
        public DbSet<SoundLibraryTermsAcceptance> SoundLibraryTermsAcceptances { get; set; }

        // Cola de jugadores (Add_PlayerQueue.sql)
        public DbSet<PlayerQueueChannel> PlayerQueueChannels { get; set; }
        public DbSet<PlayerQueueMode> PlayerQueueModes { get; set; }
        public DbSet<PlayerQueueEntry> PlayerQueueEntries { get; set; }
        public DbSet<PlayerQueueProfile> PlayerQueueProfiles { get; set; }
        public DbSet<PlayerQueuePlay> PlayerQueuePlays { get; set; }
        public DbSet<PlayerQueueDesign> PlayerQueueDesigns { get; set; }

        // Series de Minecraft (Add_Series.sql)
        public DbSet<GameSeries> GameSeries { get; set; }
        public DbSet<GameSeriesMember> GameSeriesMembers { get; set; }
        public DbSet<GameSeriesBlock> GameSeriesBlocks { get; set; }
        public DbSet<GameSeriesGate> GameSeriesGates { get; set; }
        public DbSet<GameSeriesNews> GameSeriesNews { get; set; }
        public DbSet<GameSeriesEvent> GameSeriesEvents { get; set; }
        public DbSet<GameSeriesNotice> GameSeriesNotices { get; set; }
        public DbSet<GameSeriesTemplate> GameSeriesTemplates { get; set; }
        public DbSet<GameSeriesPack> GameSeriesPacks { get; set; }
        public DbSet<TwitchLeadModeratorSeen> TwitchLeadModeratorsSeen { get; set; }
        public DbSet<ViewerRoleChannel> ViewerRoleChannels { get; set; }
        public DbSet<ViewerRoleEntry> ViewerRoles { get; set; }

        // Now Playing / Music System
        public DbSet<NowPlayingConfig> NowPlayingConfigs { get; set; }

        // Supporters System
        public DbSet<DiscountCode> DiscountCodes { get; set; }
        public DbSet<SupporterPayment> SupporterPayments { get; set; }
        public DbSet<SupportersPageConfig> SupportersPageConfigs { get; set; }

        // Subscription Tiers
        public DbSet<UserSubscriptionTier> UserSubscriptionTiers { get; set; }
        public DbSet<TierFeature> TierFeatures { get; set; }
        public DbSet<TierHistory> TierHistories { get; set; }

        // DecaCoins Economy System
        public DbSet<CoinSettings> CoinSettings { get; set; }
        public DbSet<UserCoins> UserCoins { get; set; }
        public DbSet<CoinPackage> CoinPackages { get; set; }
        public DbSet<CoinPendingOrder> CoinPendingOrders { get; set; }
        public DbSet<CoinPurchase> CoinPurchases { get; set; }
        public DbSet<Decatron.Core.Models.Finance.FinanceSettings> FinanceSettings { get; set; }
        public DbSet<Decatron.Core.Models.Finance.FixedCost> FixedCosts { get; set; }
        public DbSet<Decatron.Core.Models.Finance.CreditRate> CreditRates { get; set; }
        public DbSet<Decatron.Core.Models.Tts.FishVoice> TtsFishVoices { get; set; }
        public DbSet<Decatron.Core.Models.Tts.FishVoiceRequest> TtsFishVoiceRequests { get; set; }
        public DbSet<Decatron.Core.Models.Tts.FishUserVoice> TtsFishUserVoices { get; set; }
        public DbSet<Decatron.Core.Models.Credits.CreditPackage> CreditPackages { get; set; }
        public DbSet<Decatron.Core.Models.Credits.CreditPurchase> CreditPurchases { get; set; }
        public DbSet<CoinTransaction> CoinTransactions { get; set; }
        public DbSet<CoinTransfer> CoinTransfers { get; set; }
        public DbSet<CoinDiscountCode> CoinDiscountCodes { get; set; }
        public DbSet<CoinDiscountUse> CoinDiscountUses { get; set; }
        public DbSet<CoinReferral> CoinReferrals { get; set; }
        public DbSet<CoinFlag> CoinFlags { get; set; }

        // TCG de cards coleccionables (.dev/plans/TCG_CARTAS_COLECCIONABLES_PLAN.md)
        public DbSet<Decatron.Core.Models.Tcg.Card> Cards { get; set; }
        public DbSet<Decatron.Core.Models.Tcg.PlayerCardInstance> PlayerCardInstances { get; set; }
        public DbSet<Decatron.Core.Models.Tcg.UpgradeAttemptLog> UpgradeAttemptLogs { get; set; }
        public DbSet<Decatron.Core.Models.Tcg.CardLevelArt> CardLevelArts { get; set; }
        public DbSet<Decatron.Core.Models.Tcg.CardSobreTier> CardSobreTiers { get; set; }
        public DbSet<Decatron.Core.Models.Tcg.PlayerPityCounter> PlayerPityCounters { get; set; }
        public DbSet<Decatron.Core.Models.Tcg.CardEventBanner> CardEventBanners { get; set; }
        public DbSet<Decatron.Core.Models.Tcg.PlayerPackInventory> PlayerPackInventories { get; set; }
        public DbSet<Decatron.Core.Models.Tcg.TcgFreePackClaim> TcgFreePackClaims { get; set; }

        // Torneos (Milestone 0 — ver .dev/torneos/01-modelo-de-datos.md)
        public DbSet<TournamentEdition> TournamentEditions { get; set; }
        public DbSet<TournamentDivision> TournamentDivisions { get; set; }
        public DbSet<TournamentTeam> TournamentTeams { get; set; }
        public DbSet<TournamentParticipant> TournamentParticipants { get; set; }
        public DbSet<TournamentLpSnapshot> TournamentLpSnapshots { get; set; }
        public DbSet<TournamentRiotConfig> TournamentRiotConfigs { get; set; }
        public DbSet<TournamentPunishmentType> TournamentPunishmentTypes { get; set; }
        public DbSet<TournamentShellTrigger> TournamentShellTriggers { get; set; }
        public DbSet<TournamentBlueShellRules> TournamentBlueShellRules { get; set; }
        public DbSet<TournamentShellInventory> TournamentShellInventories { get; set; }
        public DbSet<TournamentShellEvent> TournamentShellEvents { get; set; }
        public DbSet<TournamentPrizeTier> TournamentPrizeTiers { get; set; }
        public DbSet<TournamentRuleDocument> TournamentRuleDocuments { get; set; }
        public DbSet<TournamentSponsor> TournamentSponsors { get; set; }
        public DbSet<TournamentOverlayConfig> TournamentOverlayConfigs { get; set; }
        public DbSet<TournamentMatch> TournamentMatches { get; set; }
        public DbSet<TournamentGame> TournamentGames { get; set; }
        public DbSet<TournamentWinCondition> TournamentWinConditions { get; set; }
        public DbSet<TournamentFortniteConfig> TournamentFortniteConfigs { get; set; }
        public DbSet<TournamentFortniteGroup> TournamentFortniteGroups { get; set; }
        public DbSet<TournamentFortniteGroupTeam> TournamentFortniteGroupTeams { get; set; }
        public DbSet<TournamentFortniteSession> TournamentFortniteSessions { get; set; }
        public DbSet<TournamentFortniteGame> TournamentFortniteGames { get; set; }
        public DbSet<TournamentFortniteSessionCheckin> TournamentFortniteSessionCheckins { get; set; }
        public DbSet<TournamentFortniteFile> TournamentFortniteFiles { get; set; }
        public DbSet<TournamentFortniteReport> TournamentFortniteReports { get; set; }
        public DbSet<TournamentFortniteResult> TournamentFortniteResults { get; set; }
        public DbSet<TournamentFortniteResultAudit> TournamentFortniteResultAudits { get; set; }

        // OAuth2 System (API Pública)
        public DbSet<OAuthApplication> OAuthApplications { get; set; }
        public DbSet<OAuthAuthorizationCode> OAuthAuthorizationCodes { get; set; }
        public DbSet<OAuthAccessToken> OAuthAccessTokens { get; set; }
        public DbSet<OAuthRefreshToken> OAuthRefreshTokens { get; set; }

        // Discord Integration
        public DbSet<Decatron.Discord.Models.DiscordGuildConfig> DiscordGuildConfigs { get; set; }
        public DbSet<Decatron.Discord.Models.DiscordLiveAlert> DiscordLiveAlerts { get; set; }
        public DbSet<Decatron.Discord.Models.DiscordAlertMessage> DiscordAlertMessages { get; set; }
        public DbSet<Decatron.Discord.Models.DiscordWelcomeConfig> DiscordWelcomeConfigs { get; set; }

        // Gamification (XP/Levels)
        public DbSet<Decatron.Discord.Models.XpConfig> XpConfigs { get; set; }
        public DbSet<Decatron.Discord.Models.UserXp> UserXps { get; set; }
        public DbSet<Decatron.Discord.Models.UserXpGlobal> UserXpGlobals { get; set; }
        public DbSet<Decatron.Discord.Models.XpTransaction> XpTransactions { get; set; }
        public DbSet<Decatron.Discord.Models.XpRole> XpRoles { get; set; }
        public DbSet<Decatron.Discord.Models.XpBoost> XpBoosts { get; set; }
        public DbSet<Decatron.Discord.Models.XpAchievement> XpAchievements { get; set; }
        public DbSet<Decatron.Discord.Models.UserAchievement> UserAchievements { get; set; }
        public DbSet<Decatron.Discord.Models.XpSeasonal> XpSeasonals { get; set; }
        public DbSet<Decatron.Discord.Models.XpStoreItem> XpStoreItems { get; set; }
        public DbSet<Decatron.Discord.Models.XpStorePurchase> XpStorePurchases { get; set; }
        public DbSet<Decatron.Discord.Models.RankCardConfig> RankCardConfigs { get; set; }
        public DbSet<Decatron.Discord.Models.RankCardLevelConfig> RankCardLevelConfigs { get; set; }

        // Email Campaign System
        public DbSet<EmailTemplate> EmailTemplates { get; set; }
        public DbSet<EmailCampaign> EmailCampaigns { get; set; }
        public DbSet<EmailLog> EmailLogs { get; set; }

        // Gacha System
        public DbSet<GachaItem> GachaItems { get; set; }
        public DbSet<GachaParticipant> GachaParticipants { get; set; }
        public DbSet<GachaInventory> GachaInventories { get; set; }
        public DbSet<GachaRarityConfig> GachaRarityConfigs { get; set; }
        public DbSet<GachaItemRestriction> GachaItemRestrictions { get; set; }
        public DbSet<GachaPreference> GachaPreferences { get; set; }
        public DbSet<GachaRarityRestriction> GachaRarityRestrictions { get; set; }
        public DbSet<GachaBanner> GachaBanners { get; set; }
        public DbSet<GachaOverlayConfig> GachaOverlayConfigs { get; set; }
        public DbSet<GachaPullLog> GachaPullLogs { get; set; }
        public DbSet<GachaIntegrationConfig> GachaIntegrationConfigs { get; set; }
        public DbSet<GachaViewerSettings> GachaViewerSettings { get; set; }
        public DbSet<GachaAchievement> GachaAchievements { get; set; }
        public DbSet<GachaUserAchievement> GachaUserAchievements { get; set; }
        public DbSet<GachaShowcase> GachaShowcases { get; set; }
        public DbSet<GachaWishlist> GachaWishlists { get; set; }
        public DbSet<GachaCommandConfig> GachaCommandConfigs { get; set; }
        public DbSet<GachaSoundConfig> GachaSoundConfigs { get; set; }
        public DbSet<GachaCommandAlias> GachaCommandAliases { get; set; }

        // Username History (track Twitch name changes)
        public DbSet<UsernameHistory> UsernameHistory { get; set; }

        // Fortnite Spirit Tracker
        public DbSet<FortniteSprite> FortniteSprites { get; set; }
        public DbSet<UserFortniteSprite> UserFortniteSprites { get; set; }
        public DbSet<UserSpiritNotificationPref> UserSpiritNotificationPrefs { get; set; }
        public DbSet<Decatron.Core.Models.Fortnite.FortniteSettings> FortniteSettings { get; set; }

        // Rueda de la Suerte
        public DbSet<Wheel> Wheels { get; set; }
        public DbSet<WheelSegment> WheelSegments { get; set; }
        public DbSet<WheelWallet> WheelWallets { get; set; }
        public DbSet<WheelWalletSource> WheelWalletSources { get; set; }
        public DbSet<WheelSpin> WheelSpins { get; set; }
        public DbSet<WheelPendingDelivery> WheelPendingDeliveries { get; set; }
        public DbSet<WheelRaffleEntry> WheelRaffleEntries { get; set; }
        public DbSet<WheelRaffleConfig> WheelRaffleConfigs { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Core.Models.Promo.PromoPieceDaily>().HasKey(x => new { x.PieceId, x.Day });
            modelBuilder.Entity<Core.Models.Integrations.IntegrationRequestVote>().HasKey(x => new { x.RequestId, x.UserId });
            modelBuilder.Entity<PersonalPageDailyStat>().HasKey(x => new { x.PageId, x.Day });
            modelBuilder.Entity<PersonalPageClickStat>().HasKey(x => new { x.PageId, x.Day, x.Target });
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Core.Models.Tts.FishUserVoice>().HasKey(v => new { v.UserId, v.ReferenceId });

            modelBuilder.Entity<Core.Models.Platform.TenantMember>().HasKey(m => new { m.TenantId, m.UserId });

            // Apply encryption converter to sensitive token columns
            EncryptedStringConverter? encConverter = null;
            if (!string.IsNullOrEmpty(_encryptionKey))
            {
                encConverter = new EncryptedStringConverter(_encryptionKey);
            }

            // Users Configuration
            modelBuilder.Entity<User>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.TwitchId).HasMaxLength(50).HasColumnName("twitch_id");
                entity.Property(e => e.Login).IsRequired().HasMaxLength(100).HasColumnName("login");
                entity.Property(e => e.DisplayName).HasMaxLength(150).HasColumnName("display_name");
                entity.Property(e => e.Email).HasMaxLength(255).HasColumnName("email");
                entity.Property(e => e.ProfileImageUrl).HasMaxLength(500).HasColumnName("profile_image_url");
                entity.Property(e => e.OfflineImageUrl).HasMaxLength(500).HasColumnName("offline_image_url");
                entity.Property(e => e.BroadcasterType).HasMaxLength(50).HasColumnName("broadcaster_type");
                entity.Property(e => e.ViewCount).HasColumnName("view_count");
                entity.Property(e => e.Description).HasMaxLength(500).HasColumnName("description");
                entity.Property(e => e.AccessToken).IsRequired().HasMaxLength(2000).HasColumnName("access_token");
                entity.Property(e => e.RefreshToken).HasMaxLength(2000).HasColumnName("refresh_token");
                if (encConverter != null) { entity.Property(e => e.AccessToken).HasConversion(encConverter); entity.Property(e => e.RefreshToken).HasConversion(encConverter); entity.Property(e => e.DiscordAccessToken).HasConversion(encConverter); entity.Property(e => e.DiscordRefreshToken).HasConversion(encConverter); entity.Property(e => e.KickAccessToken).HasConversion(encConverter); entity.Property(e => e.KickRefreshToken).HasConversion(encConverter); }
                entity.Property(e => e.TokenExpiration).IsRequired().HasColumnName("token_expiration");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");
                entity.Property(e => e.IsActive).IsRequired().HasColumnName("is_active");
                entity.Property(e => e.UniqueId).HasMaxLength(50).HasColumnName("unique_id");

                entity.HasIndex(e => e.TwitchId).IsUnique();
                entity.HasIndex(e => e.Login).IsUnique();
                entity.HasIndex(e => e.Email);
                entity.HasIndex(e => e.UniqueId).IsUnique();

                entity.Property(e => e.AccountId).HasColumnName("account_id");
                entity.HasIndex(e => e.AccountId);

                entity.ToTable("users");
            });

            // Accounts Configuration
            modelBuilder.Entity<Account>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.ToTable("accounts");
            });

            // UsernameHistory Configuration
            modelBuilder.Entity<UsernameHistory>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.UserId).IsRequired().HasColumnName("user_id");
                entity.Property(e => e.OldLogin).IsRequired().HasMaxLength(100).HasColumnName("old_login");
                entity.Property(e => e.NewLogin).IsRequired().HasMaxLength(100).HasColumnName("new_login");
                entity.Property(e => e.ChangedAt).IsRequired().HasColumnName("changed_at");
                entity.Property(e => e.DetectedBy).IsRequired().HasMaxLength(50).HasColumnName("detected_by");

                entity.HasIndex(e => e.UserId);
                entity.HasIndex(e => e.OldLogin);
                entity.HasIndex(e => e.ChangedAt).IsDescending();

                entity.HasOne(e => e.User)
                    .WithMany()
                    .HasForeignKey(e => e.UserId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.ToTable("username_history");
            });

            // SystemSettings Configuration
            modelBuilder.Entity<SystemSettings>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.UserId).IsRequired().HasColumnName("user_id");
                entity.Property(e => e.BotEnabled).IsRequired().HasDefaultValue(true).HasColumnName("bot_enabled");
                entity.Property(e => e.CommandsEnabled).IsRequired().HasDefaultValue(true).HasColumnName("commands_enabled");
                entity.Property(e => e.CommandCooldown).IsRequired().HasDefaultValue(5).HasColumnName("command_cooldown");
                entity.Property(e => e.TimersEnabled).IsRequired().HasDefaultValue(true).HasColumnName("timers_enabled");
                entity.Property(e => e.TimerMinMessages).IsRequired().HasDefaultValue(5).HasColumnName("timer_min_messages");
                entity.Property(e => e.TimerGlobalCooldownSeconds).IsRequired().HasDefaultValue(30).HasColumnName("timer_global_cooldown_seconds");
                entity.Property(e => e.MessageCountSinceLastTimer).IsRequired().HasDefaultValue(0).HasColumnName("message_count_since_last_timer");
                entity.Property(e => e.AutoModerationEnabled).IsRequired().HasDefaultValue(true).HasColumnName("auto_moderation_enabled");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.HasIndex(e => e.UserId).IsUnique();
                entity.ToTable("system_settings");
            });

            // UserAccess Configuration
            modelBuilder.Entity<UserAccess>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.UserId).IsRequired().HasColumnName("user_id");
                entity.Property(e => e.AuthorizedUserId).IsRequired().HasColumnName("authorized_user_id");
                entity.Property(e => e.PermissionLevel).IsRequired().HasMaxLength(50).HasColumnName("permission_level");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");

                entity.HasIndex(e => e.UserId);
                entity.ToTable("user_access");
            });

            // ChatMessages Configuration
            modelBuilder.Entity<ChatMessage>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Channel).IsRequired().HasMaxLength(100).HasColumnName("channel");
                entity.Property(e => e.Username).IsRequired().HasMaxLength(100).HasColumnName("username");
                entity.Property(e => e.UserId).HasMaxLength(50).HasColumnName("user_id");
                entity.Property(e => e.Message).IsRequired().HasColumnName("message");
                entity.Property(e => e.Timestamp).IsRequired().HasColumnName("timestamp");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");

                entity.HasIndex(e => new { e.Channel, e.Timestamp });
                entity.HasIndex(e => e.Username);
                entity.ToTable("chat_messages");
            });

            modelBuilder.Entity<BotTokens>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.BotUsername).IsRequired().HasMaxLength(100).HasColumnName("bot_username");
                entity.Property(e => e.BotTwitchId).HasMaxLength(50).HasColumnName("bot_twitch_id");
                entity.Property(e => e.AccessToken).IsRequired().HasMaxLength(2000).HasColumnName("access_token");
                entity.Property(e => e.RefreshToken).HasMaxLength(2000).HasColumnName("refresh_token");
                entity.Property(e => e.ChatToken).IsRequired().HasMaxLength(2000).HasColumnName("chat_token");
                if (encConverter != null) { entity.Property(e => e.AccessToken).HasConversion(encConverter); entity.Property(e => e.RefreshToken).HasConversion(encConverter); entity.Property(e => e.ChatToken).HasConversion(encConverter); }
                entity.Property(e => e.TokenExpiration).HasColumnName("token_expiration");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");
                entity.Property(e => e.IsActive).IsRequired().HasColumnName("is_active");

                entity.HasIndex(e => e.BotUsername).IsUnique();
                entity.ToTable("bot_tokens");
            });

            // CommandSettings Configuration
            modelBuilder.Entity<CommandSettings>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.UserId).IsRequired().HasColumnName("user_id");
                entity.Property(e => e.CommandName).IsRequired().HasMaxLength(100).HasColumnName("command_name");
                entity.Property(e => e.IsEnabled).IsRequired().HasDefaultValue(true).HasColumnName("is_enabled");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.HasIndex(e => new { e.UserId, e.CommandName }).IsUnique();
                entity.HasIndex(e => e.CommandName);
                entity.ToTable("command_settings");

                entity.HasOne(e => e.User)
                    .WithMany()
                    .HasForeignKey(e => e.UserId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            // TitleHistory Configuration
            modelBuilder.Entity<TitleHistory>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.ChannelLogin).IsRequired().HasMaxLength(100).HasColumnName("channel_login");
                entity.Property(e => e.Title).IsRequired().HasMaxLength(500).HasColumnName("title");
                entity.Property(e => e.ChangedBy).IsRequired().HasMaxLength(100).HasColumnName("changed_by");
                entity.Property(e => e.ChangedAt).IsRequired().HasColumnName("changed_at");

                entity.HasIndex(e => e.ChannelLogin).HasDatabaseName("idx_title_channel");
                entity.HasIndex(e => e.ChangedAt).HasDatabaseName("idx_title_date");
                entity.ToTable("title_history");
            });

            // GameHistory Configuration
            modelBuilder.Entity<GameHistory>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.ChannelLogin).IsRequired().HasMaxLength(100).HasColumnName("channel_login");
                entity.Property(e => e.CategoryName).IsRequired().HasMaxLength(500).HasColumnName("category_name");
                entity.Property(e => e.ChangedBy).IsRequired().HasMaxLength(100).HasColumnName("changed_by");
                entity.Property(e => e.ChangedAt).IsRequired().HasColumnName("changed_at");

                entity.HasIndex(e => e.ChannelLogin).HasDatabaseName("idx_game_channel");
                entity.HasIndex(e => e.ChangedAt).HasDatabaseName("idx_game_date");
                entity.ToTable("game_history");
            });

            // MicroGameCommands Configuration
            modelBuilder.Entity<MicroGameCommands>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.ShortCommand).IsRequired().HasMaxLength(100).HasColumnName("short_command");
                entity.Property(e => e.CategoryName).IsRequired().HasMaxLength(500).HasColumnName("category_name");
                entity.Property(e => e.CreatedBy).IsRequired().HasMaxLength(100).HasColumnName("created_by");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.HasIndex(e => new { e.ChannelName, e.ShortCommand }).IsUnique().HasDatabaseName("idx_micro_channel_command");
                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_micro_channel");
                entity.ToTable("micro_game_commands");
            });

            // Categories Configuration
            modelBuilder.Entity<Categories>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Name).IsRequired().HasMaxLength(255).HasColumnName("name");
                entity.Property(e => e.Priority).IsRequired().HasDefaultValue(0).HasColumnName("priority");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.HasIndex(e => e.Name).IsUnique().HasDatabaseName("idx_name");
                entity.HasIndex(e => e.Priority).HasDatabaseName("idx_priority");
                entity.ToTable("categories");
            });

            modelBuilder.Entity<UserChannelPermissions>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.ChannelOwnerId).IsRequired().HasColumnName("channel_owner_id");
                entity.Property(e => e.GrantedUserId).IsRequired().HasColumnName("granted_user_id");
                entity.Property(e => e.AccessLevel).IsRequired().HasMaxLength(50).HasColumnName("access_level");
                entity.Property(e => e.IsActive).IsRequired().HasDefaultValue(true).HasColumnName("is_active");
                entity.Property(e => e.IsHidden).IsRequired().HasDefaultValue(false).HasColumnName("is_hidden");
                entity.Property(e => e.Alias).HasMaxLength(30).HasColumnName("alias");
                entity.Property(e => e.GrantedBy).IsRequired().HasColumnName("granted_by");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.HasOne(e => e.ChannelOwner)
                    .WithMany()
                    .HasForeignKey(e => e.ChannelOwnerId)
                    .HasConstraintName("fk_user_channel_permissions_channel_owner")
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(e => e.GrantedUser)
                    .WithMany()
                    .HasForeignKey(e => e.GrantedUserId)
                    .HasConstraintName("fk_user_channel_permissions_granted_user")
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(e => e.GrantedByUser)
                    .WithMany()
                    .HasForeignKey(e => e.GrantedBy)
                    .HasConstraintName("fk_user_channel_permissions_granted_by")
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(e => new { e.ChannelOwnerId, e.GrantedUserId })
                    .IsUnique()
                    .HasDatabaseName("idx_channel_granted_user");

                entity.HasIndex(e => e.ChannelOwnerId).HasDatabaseName("idx_channel_owner");
                entity.HasIndex(e => e.GrantedUserId).HasDatabaseName("idx_granted_user");
                entity.HasIndex(e => e.AccessLevel).HasDatabaseName("idx_access_level");

                entity.ToTable("user_channel_permissions");
            });

            // CustomCommands Configuration
            modelBuilder.Entity<CustomCommand>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.CommandName).IsRequired().HasMaxLength(100).HasColumnName("command_name");
                entity.Property(e => e.Response).IsRequired().HasColumnName("response");
                entity.Property(e => e.Restriction).IsRequired().HasMaxLength(50).HasDefaultValue("all").HasColumnName("restriction");
                entity.Property(e => e.IsActive).IsRequired().HasDefaultValue(true).HasColumnName("is_active");
                entity.Property(e => e.CreatedBy).IsRequired().HasMaxLength(100).HasColumnName("created_by");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");
                entity.Property(e => e.IsScripted).IsRequired().HasDefaultValue(false).HasColumnName("is_scripted");
                entity.Property(e => e.ScriptContent).HasColumnName("script_content");

                entity.HasIndex(e => new { e.ChannelName, e.CommandName })
                    .IsUnique()
                    .HasDatabaseName("idx_channel_command");

                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_channel_name");
                entity.HasIndex(e => e.CommandName).HasDatabaseName("idx_command_name");
                entity.HasIndex(e => e.IsActive).HasDatabaseName("idx_is_active");

                entity.ToTable("custom_commands");
            });

            modelBuilder.Entity<ScriptCommand>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.UserId).IsRequired().HasColumnName("user_id");
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.CommandName).IsRequired().HasMaxLength(100).HasColumnName("command_name");
                entity.Property(e => e.ScriptContent).IsRequired().HasColumnName("script_content");
                entity.Property(e => e.IsActive).IsRequired().HasDefaultValue(true).HasColumnName("is_active");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.HasIndex(e => new { e.ChannelName, e.CommandName }).IsUnique();
                entity.ToTable("scripted_commands");
            });

            // GameCache Configuration
            modelBuilder.Entity<GameCache>(entity =>
            {
                entity.HasKey(e => e.GameId);
                entity.Property(e => e.GameId).IsRequired().HasMaxLength(50).HasColumnName("game_id");
                entity.Property(e => e.Name).IsRequired().HasMaxLength(255).HasColumnName("name");
                entity.Property(e => e.BoxArtUrl).HasMaxLength(500).HasColumnName("box_art_url");
                entity.Property(e => e.PopularityRank).IsRequired().HasColumnName("popularity_rank");
                entity.Property(e => e.UsageCount).IsRequired().HasDefaultValue(0).HasColumnName("usage_count");
                entity.Property(e => e.LastUpdated).IsRequired().HasColumnName("last_updated");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");

                entity.HasIndex(e => e.Name).HasDatabaseName("idx_game_cache_name");
                entity.HasIndex(e => e.PopularityRank).HasDatabaseName("idx_game_cache_popularity");
                entity.HasIndex(e => e.UsageCount).HasDatabaseName("idx_game_cache_usage");
                entity.ToTable("game_cache");
            });

            // GameAlias Configuration
            modelBuilder.Entity<GameAlias>(entity =>
            {
                entity.HasKey(e => e.Alias);
                entity.Property(e => e.Alias).IsRequired().HasMaxLength(100).HasColumnName("alias");
                entity.Property(e => e.GameId).IsRequired().HasMaxLength(50).HasColumnName("game_id");
                entity.Property(e => e.GameName).IsRequired().HasMaxLength(255).HasColumnName("game_name");
                entity.Property(e => e.AliasType).IsRequired().HasMaxLength(20).HasDefaultValue("system").HasColumnName("alias_type");
                entity.Property(e => e.CreatedByUserId).HasColumnName("created_by_user_id");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");

                entity.HasIndex(e => e.GameId).HasDatabaseName("idx_game_alias_game_id");
                entity.HasIndex(e => e.AliasType).HasDatabaseName("idx_game_alias_type");

                entity.HasOne(e => e.Game)
                    .WithMany()
                    .HasForeignKey(e => e.GameId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.ToTable("game_aliases");
            });

            // CommandCounter Configuration
            modelBuilder.Entity<CommandCounter>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.CommandName).IsRequired().HasMaxLength(100).HasColumnName("command_name");
                entity.Property(e => e.CounterValue).IsRequired().HasDefaultValue(0).HasColumnName("counter_value");
                entity.Property(e => e.LastModifiedBy).HasMaxLength(100).HasColumnName("last_modified_by");
                entity.Property(e => e.LastModifiedAt).IsRequired().HasColumnName("last_modified_at");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");

                entity.HasIndex(e => new { e.ChannelName, e.CommandName })
                    .IsUnique()
                    .HasDatabaseName("idx_counter_channel_command");

                entity.ToTable("command_counters");
            });

            // CommandUses Configuration
            modelBuilder.Entity<CommandUses>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.CommandName).IsRequired().HasMaxLength(100).HasColumnName("command_name");
                entity.Property(e => e.UseCount).IsRequired().HasDefaultValue(0).HasColumnName("use_count");
                entity.Property(e => e.LastUsedAt).IsRequired().HasColumnName("last_used_at");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");

                entity.HasIndex(e => new { e.ChannelName, e.CommandName })
                    .IsUnique()
                    .HasDatabaseName("idx_uses_channel_command");

                entity.ToTable("command_uses");
            });

            // ShoutoutConfig Configuration
            modelBuilder.Entity<ShoutoutConfig>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Username).IsRequired().HasMaxLength(100).HasColumnName("username");
                entity.Property(e => e.Duration).IsRequired().HasColumnName("duration");
                entity.Property(e => e.Cooldown).IsRequired().HasColumnName("cooldown");
                entity.Property(e => e.ShowDebugTimer).IsRequired().HasColumnName("show_debug_timer");
                entity.Property(e => e.ShoutoutText).HasMaxLength(500).HasColumnName("shoutout_text");
                entity.Property(e => e.TextLines).IsRequired().HasColumnName("text_lines").HasColumnType("jsonb");
                entity.Property(e => e.Styles).IsRequired().HasColumnName("styles").HasColumnType("jsonb");
                entity.Property(e => e.Layout).IsRequired().HasColumnName("layout").HasColumnType("jsonb");
                entity.Property(e => e.AnimationType).IsRequired().HasMaxLength(50).HasColumnName("animation_type");
                entity.Property(e => e.AnimationSpeed).IsRequired().HasMaxLength(50).HasColumnName("animation_speed");
                entity.Property(e => e.TextOutlineEnabled).IsRequired().HasColumnName("text_outline_enabled");
                entity.Property(e => e.TextOutlineColor).IsRequired().HasMaxLength(50).HasColumnName("text_outline_color");
                entity.Property(e => e.TextOutlineWidth).IsRequired().HasColumnName("text_outline_width");
                entity.Property(e => e.ContainerBorderEnabled).IsRequired().HasColumnName("container_border_enabled");
                entity.Property(e => e.ContainerBorderColor).IsRequired().HasMaxLength(50).HasColumnName("container_border_color");
                entity.Property(e => e.ContainerBorderWidth).IsRequired().HasColumnName("container_border_width");
                entity.Property(e => e.Blacklist).IsRequired().HasColumnName("blacklist").HasColumnType("jsonb");
                entity.Property(e => e.Whitelist).IsRequired().HasColumnName("whitelist").HasColumnType("jsonb");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.ToTable("shoutout_configs");
            });

            // TCG — Card (tabla base, ver .dev/plans/TCG_CARTAS_COLECCIONABLES_PLAN.md)
            modelBuilder.Entity<Decatron.Core.Models.Tcg.Card>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.AbilitiesJson).HasColumnName("abilities").HasColumnType("jsonb");
            });

            // TCG — cooldown del sobre gratis. Clave compuesta (cuenta, tier): no tiene
            // Id propio porque una cuenta tiene exactamente una fila por tier.
            modelBuilder.Entity<Decatron.Core.Models.Tcg.TcgFreePackClaim>(entity =>
            {
                entity.HasKey(e => new { e.OwnerAccountId, e.SobreTierId });
            });

            // ShoutoutHistory Configuration
            modelBuilder.Entity<ShoutoutHistory>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.TargetUser).IsRequired().HasMaxLength(100).HasColumnName("target_user");
                entity.Property(e => e.ExecutedBy).IsRequired().HasMaxLength(100).HasColumnName("executed_by");
                entity.Property(e => e.ClipUrl).HasMaxLength(500).HasColumnName("clip_url");
                entity.Property(e => e.ClipId).HasMaxLength(100).HasColumnName("clip_id");
                entity.Property(e => e.ClipLocalPath).HasMaxLength(500).HasColumnName("clip_local_path");
                entity.Property(e => e.ProfileImageUrl).HasMaxLength(500).HasColumnName("profile_image_url");
                entity.Property(e => e.GameName).HasMaxLength(200).HasColumnName("game_name");
                entity.Property(e => e.ExecutedAt).IsRequired().HasColumnName("executed_at");

                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_shoutout_channel");
                entity.HasIndex(e => e.TargetUser).HasDatabaseName("idx_shoutout_target");
                entity.HasIndex(e => e.ExecutedAt).HasDatabaseName("idx_shoutout_date");

                entity.ToTable("shoutout_history");
            });

            // Timer Configuration
            modelBuilder.Entity<TimerModel>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.Name).IsRequired().HasMaxLength(100).HasColumnName("name");
                entity.Property(e => e.Message).IsRequired().HasMaxLength(500).HasColumnName("message");
                entity.Property(e => e.IntervalMinutes).IsRequired().HasColumnName("interval_minutes");
                entity.Property(e => e.IntervalMessages).IsRequired().HasColumnName("interval_messages");
                entity.Property(e => e.StreamStatus).IsRequired().HasMaxLength(20).HasColumnName("stream_status");
                entity.Property(e => e.Priority).IsRequired().HasColumnName("priority");
                entity.Property(e => e.IsActive).IsRequired().HasColumnName("is_active");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");
                entity.Property(e => e.CreatedBy).IsRequired().HasColumnName("created_by");
                entity.Property(e => e.LastExecutedAt).HasColumnName("last_executed_at");
                entity.Property(e => e.ExecutionCount).IsRequired().HasColumnName("execution_count");
                entity.Property(e => e.MessagesSinceLastExecution).IsRequired().HasColumnName("messages_since_last_execution");
                entity.Property(e => e.CategoryName).HasMaxLength(255).HasColumnName("category_name");

                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_timer_channel");
                entity.HasIndex(e => e.IsActive).HasDatabaseName("idx_timer_active");
                entity.HasIndex(e => e.Priority).HasDatabaseName("idx_timer_priority");
                entity.HasIndex(e => new { e.ChannelName, e.IsActive }).HasDatabaseName("idx_timer_channel_active");

                entity.HasOne(e => e.CreatedByUser)
                    .WithMany()
                    .HasForeignKey(e => e.CreatedBy)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.ToTable("timers");
            });

            // BannedWord Configuration
            modelBuilder.Entity<BannedWord>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.UserId).IsRequired().HasColumnName("user_id");
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.Word).IsRequired().HasMaxLength(500).HasColumnName("word");
                entity.Property(e => e.Severity).IsRequired().HasMaxLength(20).HasColumnName("severity");
                entity.Property(e => e.Detections).IsRequired().HasColumnName("detections");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.HasIndex(e => new { e.ChannelName, e.Word })
                    .IsUnique()
                    .HasDatabaseName("idx_banned_word_channel_word");
                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_banned_word_channel");

                entity.ToTable("banned_words");
            });

            // ModerationConfig Configuration
            modelBuilder.Entity<ModerationConfig>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.UserId).IsRequired().HasColumnName("user_id");
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.VipImmunity).IsRequired().HasMaxLength(20).HasColumnName("vip_immunity");
                entity.Property(e => e.SubImmunity).IsRequired().HasMaxLength(20).HasColumnName("sub_immunity");
                entity.Property(e => e.WhitelistUsers).IsRequired().HasColumnName("whitelist_users").HasColumnType("jsonb");
                entity.Property(e => e.WarningMessage).IsRequired().HasMaxLength(500).HasColumnName("warning_message");
                entity.Property(e => e.StrikeExpiration).IsRequired().HasMaxLength(20).HasColumnName("strike_expiration");
                entity.Property(e => e.Strike1Action).IsRequired().HasMaxLength(20).HasColumnName("strike1_action");
                entity.Property(e => e.Strike2Action).IsRequired().HasMaxLength(20).HasColumnName("strike2_action");
                entity.Property(e => e.Strike3Action).IsRequired().HasMaxLength(20).HasColumnName("strike3_action");
                entity.Property(e => e.Strike4Action).IsRequired().HasMaxLength(20).HasColumnName("strike4_action");
                entity.Property(e => e.Strike5Action).IsRequired().HasMaxLength(20).HasColumnName("strike5_action");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.HasIndex(e => e.ChannelName)
                    .IsUnique()
                    .HasDatabaseName("idx_moderation_config_channel");

                entity.ToTable("moderation_configs");
            });

            // UserStrike Configuration
            modelBuilder.Entity<UserStrike>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.Username).IsRequired().HasMaxLength(100).HasColumnName("username");
                entity.Property(e => e.StrikeLevel).IsRequired().HasColumnName("strike_level");
                entity.Property(e => e.LastInfractionAt).IsRequired().HasColumnName("last_infraction_at");
                entity.Property(e => e.ExpiresAt).HasColumnName("expires_at");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.HasIndex(e => new { e.ChannelName, e.Username })
                    .IsUnique()
                    .HasDatabaseName("idx_user_strike_channel_user");
                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_user_strike_channel");

                entity.ToTable("user_strikes");
            });

            // ModerationLog Configuration
            modelBuilder.Entity<ModerationLog>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.Username).IsRequired().HasMaxLength(100).HasColumnName("username");
                entity.Property(e => e.DetectedWord).IsRequired().HasMaxLength(500).HasColumnName("detected_word");
                entity.Property(e => e.Severity).IsRequired().HasMaxLength(20).HasColumnName("severity");
                entity.Property(e => e.ActionTaken).IsRequired().HasMaxLength(50).HasColumnName("action_taken");
                entity.Property(e => e.StrikeLevel).IsRequired().HasColumnName("strike_level");
                entity.Property(e => e.FullMessage).HasColumnName("full_message");
                entity.Property(e => e.FilterKey).IsRequired().HasMaxLength(30).HasColumnName("filter_key");
                entity.Property(e => e.ExecutedBy).HasMaxLength(100).HasColumnName("executed_by");
                entity.Property(e => e.UndoneAt).HasColumnName("undone_at");
                entity.Property(e => e.UndoneBy).HasMaxLength(100).HasColumnName("undone_by");
                entity.Property(e => e.TargetUserId).HasMaxLength(50).HasColumnName("target_user_id");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");

                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_moderation_log_channel");
                entity.HasIndex(e => e.CreatedAt).HasDatabaseName("idx_moderation_log_date");
                entity.HasIndex(e => new { e.ChannelName, e.CreatedAt }).HasDatabaseName("idx_moderation_log_channel_date");

                entity.ToTable("moderation_logs");
            });

            modelBuilder.Entity<ModerationFilter>(entity =>
            {
                entity.HasIndex(e => new { e.ChannelName, e.FilterKey })
                    .IsUnique()
                    .HasDatabaseName("uq_moderation_filter_channel_key");
                entity.ToTable("moderation_filters");
            });

            // Song Request (.dev/plans/SONG_REQUEST_PLAN.md)
            modelBuilder.Entity<Core.Models.SongRequest.SongTrack>(entity =>
            {
                entity.HasIndex(e => new { e.Source, e.SourceId })
                    .IsUnique()
                    .HasDatabaseName("uq_song_request_tracks_source");
            });
            modelBuilder.Entity<Core.Models.ClipCommand.ClipCommandConfig>(entity =>
            {
                entity.HasIndex(e => e.UserId).IsUnique().HasDatabaseName("uq_clip_command_configs_user");
            });
            modelBuilder.Entity<Core.Models.ClipCommand.ClipCommandBlock>(entity =>
            {
                entity.HasIndex(e => new { e.UserId, e.TwitchUserId }).IsUnique().HasDatabaseName("uq_clip_command_blocks");
            });
            modelBuilder.Entity<Core.Models.SongRequest.SongRequestConfig>(entity =>
            {
                entity.HasIndex(e => e.UserId).IsUnique().HasDatabaseName("uq_song_request_configs_user");
            });
            modelBuilder.Entity<Core.Models.SongRequest.SongRequestQueueItem>(entity =>
            {
                entity.HasOne(e => e.Track).WithMany().HasForeignKey(e => e.TrackId);
            });
            modelBuilder.Entity<Core.Models.SongRequest.SongRequestHistoryItem>(entity =>
            {
                entity.HasOne(e => e.Track).WithMany().HasForeignKey(e => e.TrackId);
            });
            modelBuilder.Entity<Core.Models.SongRequest.SongRequestPlaylistItem>(entity =>
            {
                entity.HasOne(e => e.Track).WithMany().HasForeignKey(e => e.TrackId);
                entity.HasOne<Core.Models.SongRequest.SongRequestPlaylist>().WithMany().HasForeignKey(e => e.PlaylistId).OnDelete(DeleteBehavior.Cascade);
                entity.HasIndex(e => new { e.PlaylistId, e.TrackId }).IsUnique().HasDatabaseName("uq_song_request_playlist_items");
            });
            modelBuilder.Entity<Core.Models.SongRequest.SongRequestPending>(entity =>
            {
                entity.HasOne(e => e.Track).WithMany().HasForeignKey(e => e.TrackId);
            });
            modelBuilder.Entity<Core.Models.SongRequest.SongRequestPlaylistVote>(entity =>
            {
                entity.HasIndex(e => new { e.ItemId, e.Platform, e.Login }).IsUnique().HasDatabaseName("uq_song_request_playlist_votes");
            });
            modelBuilder.Entity<Core.Models.SongRequest.SongRequestTrusted>(entity =>
            {
                entity.HasIndex(e => new { e.UserId, e.Platform, e.Login }).IsUnique().HasDatabaseName("uq_song_request_trusted");
            });
            modelBuilder.Entity<Core.Models.SongRequest.SongRequestBan>(entity =>
            {
                entity.HasIndex(e => new { e.UserId, e.BanType, e.Value })
                    .IsUnique()
                    .HasDatabaseName("uq_song_request_bans");
            });

            // SoundAlertConfig Configuration
            modelBuilder.Entity<SoundAlertConfig>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Username).IsRequired().HasMaxLength(100).HasColumnName("username");
                entity.Property(e => e.GlobalVolume).IsRequired().HasColumnName("global_volume");
                entity.Property(e => e.GlobalEnabled).IsRequired().HasColumnName("global_enabled");
                entity.Property(e => e.Duration).IsRequired().HasColumnName("duration");
                entity.Property(e => e.TextLines).IsRequired().HasColumnName("text_lines").HasColumnType("jsonb");
                entity.Property(e => e.Styles).IsRequired().HasColumnName("styles").HasColumnType("jsonb");
                entity.Property(e => e.Layout).IsRequired().HasColumnName("layout").HasColumnType("jsonb");
                entity.Property(e => e.AnimationType).IsRequired().HasMaxLength(50).HasColumnName("animation_type");
                entity.Property(e => e.AnimationSpeed).IsRequired().HasMaxLength(50).HasColumnName("animation_speed");
                entity.Property(e => e.TextOutlineEnabled).IsRequired().HasColumnName("text_outline_enabled");
                entity.Property(e => e.TextOutlineColor).IsRequired().HasMaxLength(50).HasColumnName("text_outline_color");
                entity.Property(e => e.TextOutlineWidth).IsRequired().HasColumnName("text_outline_width");
                entity.Property(e => e.CooldownMs).IsRequired().HasColumnName("cooldown_ms");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.HasIndex(e => e.Username)
                    .IsUnique()
                    .HasDatabaseName("idx_sound_alert_config_username");

                entity.ToTable("sound_alert_configs");
            });

            // SoundAlertFile Configuration
            modelBuilder.Entity<SoundAlertFile>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Username).IsRequired().HasMaxLength(100).HasColumnName("username");
                entity.Property(e => e.RewardId).IsRequired().HasMaxLength(100).HasColumnName("reward_id");
                entity.Property(e => e.RewardTitle).IsRequired().HasMaxLength(200).HasColumnName("reward_title");
                entity.Property(e => e.FileType).IsRequired().HasMaxLength(20).HasColumnName("file_type");
                entity.Property(e => e.FilePath).IsRequired().HasMaxLength(500).HasColumnName("file_path");
                entity.Property(e => e.FileName).IsRequired().HasMaxLength(255).HasColumnName("file_name");
                entity.Property(e => e.FileSize).IsRequired().HasColumnName("file_size");
                entity.Property(e => e.DurationSeconds).IsRequired().HasColumnName("duration_seconds");
                entity.Property(e => e.Volume).HasColumnName("volume");
                entity.Property(e => e.Enabled).IsRequired().HasColumnName("enabled");
                entity.Property(e => e.PlayCount).IsRequired().HasColumnName("play_count");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.HasIndex(e => new { e.Username, e.RewardId })
                    .IsUnique()
                    .HasDatabaseName("idx_sound_alert_file_username_reward");
                entity.HasIndex(e => e.Username).HasDatabaseName("idx_sound_alert_file_username");
                entity.HasIndex(e => e.RewardId).HasDatabaseName("idx_sound_alert_file_reward");

                entity.ToTable("sound_alert_files");
            });

            // SoundAlertHistory Configuration
            modelBuilder.Entity<SoundAlertHistory>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.RewardId).IsRequired().HasMaxLength(100).HasColumnName("reward_id");
                entity.Property(e => e.RewardTitle).IsRequired().HasMaxLength(200).HasColumnName("reward_title");
                entity.Property(e => e.FilePath).HasMaxLength(500).HasColumnName("file_path");
                entity.Property(e => e.RedeemedBy).IsRequired().HasMaxLength(100).HasColumnName("redeemed_by");
                entity.Property(e => e.RedeemedById).HasMaxLength(100).HasColumnName("redeemed_by_id");
                entity.Property(e => e.RedeemedAt).IsRequired().HasColumnName("redeemed_at");
                entity.Property(e => e.PlayedSuccessfully).IsRequired().HasColumnName("played_successfully");
                entity.Property(e => e.ErrorMessage).HasMaxLength(500).HasColumnName("error_message");

                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_sound_alert_history_channel");
                entity.HasIndex(e => e.RedeemedAt).HasDatabaseName("idx_sound_alert_history_date");
                entity.HasIndex(e => new { e.ChannelName, e.RedeemedAt }).HasDatabaseName("idx_sound_alert_history_channel_date");

                entity.ToTable("sound_alert_history");
            });

            // SoundAlertRewardFile Configuration
            modelBuilder.Entity<SoundAlertRewardFile>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.UserId).IsRequired().HasColumnName("user_id");
                entity.Property(e => e.RewardId).IsRequired().HasMaxLength(100).HasColumnName("reward_id");
                entity.Property(e => e.RewardTitle).HasMaxLength(200).HasColumnName("reward_title");
                entity.Property(e => e.MediaFileId).HasColumnName("media_file_id");
                entity.Property(e => e.SystemFilePath).HasMaxLength(500).HasColumnName("system_file_path");
                entity.Property(e => e.Volume).HasColumnName("volume");
                entity.Property(e => e.Enabled).IsRequired().HasColumnName("enabled");
                entity.Property(e => e.ImagePath).HasMaxLength(500).HasColumnName("image_path");
                entity.Property(e => e.ImageName).HasMaxLength(255).HasColumnName("image_name");
                entity.Property(e => e.ShowImage).IsRequired().HasColumnName("show_image");
                entity.Property(e => e.ImageUrl).HasMaxLength(1000).HasColumnName("image_url");
                entity.Property(e => e.ImageSource).IsRequired().HasMaxLength(20).HasColumnName("image_source");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.HasIndex(e => new { e.UserId, e.RewardId })
                    .IsUnique()
                    .HasDatabaseName("uq_sound_alert_reward_files_userid_reward");
                entity.HasIndex(e => e.MediaFileId).HasDatabaseName("idx_sound_alert_reward_files_media_file");

                entity.ToTable("sound_alert_reward_files");
            });

            // SystemAdmin Configuration
            modelBuilder.Entity<SystemAdmin>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.UserId).IsRequired().HasColumnName("user_id");
                entity.Property(e => e.Username).IsRequired().HasMaxLength(100).HasColumnName("username");
                entity.Property(e => e.Role).IsRequired().HasMaxLength(50).HasColumnName("role");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");

                entity.HasIndex(e => e.UserId).IsUnique();
                entity.HasIndex(e => e.Username);

                entity.ToTable("system_admins");
            });

            // DecatronAIGlobalConfig Configuration
            modelBuilder.Entity<DecatronAIGlobalConfig>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Enabled).IsRequired().HasColumnName("enabled");
                entity.Property(e => e.Model).IsRequired().HasMaxLength(100).HasColumnName("model");
                entity.Property(e => e.MaxTokens).IsRequired().HasColumnName("max_tokens");
                entity.Property(e => e.SystemPrompt).IsRequired().HasColumnName("system_prompt");
                entity.Property(e => e.ResponsePrefix).IsRequired().HasMaxLength(100).HasColumnName("response_prefix");
                entity.Property(e => e.GlobalCooldownSeconds).IsRequired().HasColumnName("global_cooldown_seconds");
                entity.Property(e => e.MinChannelCooldownSeconds).IsRequired().HasColumnName("min_channel_cooldown_seconds");
                entity.Property(e => e.DefaultChannelCooldownSeconds).IsRequired().HasColumnName("default_channel_cooldown_seconds");
                entity.Property(e => e.MaxPromptLength).IsRequired().HasColumnName("max_prompt_length");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.ToTable("decatron_ai_global_config");
            });

            // DecatronAIChannelPermission Configuration
            modelBuilder.Entity<DecatronAIChannelPermission>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.Enabled).IsRequired().HasColumnName("enabled");
                entity.Property(e => e.CanConfigure).IsRequired().HasColumnName("can_configure");
                entity.Property(e => e.Notes).HasColumnName("notes");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.HasIndex(e => e.ChannelName).IsUnique();

                entity.ToTable("decatron_ai_channel_permissions");
            });

            // DecatronAIChannelConfig Configuration
            modelBuilder.Entity<DecatronAIChannelConfig>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.PermissionLevel).IsRequired().HasMaxLength(50).HasColumnName("permission_level");
                entity.Property(e => e.WhitelistEnabled).IsRequired().HasColumnName("whitelist_enabled");
                entity.Property(e => e.WhitelistUsers).HasColumnName("whitelist_users");
                entity.Property(e => e.BlacklistUsers).HasColumnName("blacklist_users");
                entity.Property(e => e.ChannelCooldownSeconds).IsRequired().HasColumnName("channel_cooldown_seconds");
                entity.Property(e => e.UserCooldownSeconds).HasColumnName("user_cooldown_seconds");
                entity.Property(e => e.CustomPrefix).HasMaxLength(100).HasColumnName("custom_prefix");
                entity.Property(e => e.CustomSystemPrompt).HasColumnName("custom_system_prompt");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.HasIndex(e => e.ChannelName).IsUnique();

                entity.ToTable("decatron_ai_channel_config");
            });

            // DecatronAIUsage Configuration
            modelBuilder.Entity<DecatronAIUsage>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.Username).IsRequired().HasMaxLength(100).HasColumnName("username");
                entity.Property(e => e.Prompt).IsRequired().HasColumnName("prompt");
                entity.Property(e => e.Response).HasColumnName("response");
                entity.Property(e => e.TokensUsed).IsRequired().HasColumnName("tokens_used");
                entity.Property(e => e.ResponseTimeMs).IsRequired().HasColumnName("response_time_ms");
                entity.Property(e => e.Success).IsRequired().HasColumnName("success");
                entity.Property(e => e.ErrorMessage).HasColumnName("error_message");
                entity.Property(e => e.UsedAt).IsRequired().HasColumnName("used_at");

                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_decatron_ai_usage_channel");
                entity.HasIndex(e => e.UsedAt).HasDatabaseName("idx_decatron_ai_usage_date");
                entity.HasIndex(e => new { e.ChannelName, e.UsedAt }).HasDatabaseName("idx_decatron_ai_usage_channel_date");

                entity.ToTable("decatron_ai_usage");
            });

            // AiUsageLog: una fila por llamada a un LLM, de cualquier módulo
            modelBuilder.Entity<AiUsageLog>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Module).HasColumnName("module");
                entity.Property(e => e.Provider).HasColumnName("provider");
                entity.Property(e => e.Model).HasColumnName("model");
                entity.Property(e => e.UserId).HasColumnName("user_id");
                entity.Property(e => e.ChannelName).HasColumnName("channel_name");
                entity.Property(e => e.PromptTokens).HasColumnName("prompt_tokens");
                entity.Property(e => e.CompletionTokens).HasColumnName("completion_tokens");
                entity.Property(e => e.EstimatedCostUsd).HasColumnName("estimated_cost_usd");
                entity.Property(e => e.ResponseTimeMs).HasColumnName("response_time_ms");
                entity.Property(e => e.Success).HasColumnName("success");
                entity.Property(e => e.ErrorMessage).HasColumnName("error_message");
                entity.Property(e => e.UsedAt).HasColumnName("used_at");
                entity.Property(e => e.CreditsCharged).HasColumnName("credits_charged");

                entity.HasIndex(e => e.UsedAt).HasDatabaseName("idx_ai_usage_logs_used_at");
                entity.HasIndex(e => new { e.Module, e.UsedAt }).HasDatabaseName("idx_ai_usage_logs_module_date");
                entity.HasIndex(e => new { e.UserId, e.UsedAt }).HasDatabaseName("idx_ai_usage_logs_user_date");

                entity.ToTable("ai_usage_logs");
            });

            // DecatronChatPermission Configuration
            modelBuilder.Entity<DecatronChatPermission>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.UserId).IsRequired().HasColumnName("user_id");
                entity.Property(e => e.ChannelOwnerId).IsRequired().HasColumnName("channel_owner_id");
                entity.Property(e => e.CanView).IsRequired().HasColumnName("can_view");
                entity.Property(e => e.CanChat).IsRequired().HasColumnName("can_chat");
                entity.Property(e => e.GrantedBy).IsRequired().HasColumnName("granted_by");
                entity.Property(e => e.Notes).HasColumnName("notes");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.HasIndex(e => new { e.ChannelOwnerId, e.UserId })
                    .IsUnique()
                    .HasDatabaseName("idx_chat_permission_channel_user");
                entity.HasIndex(e => e.ChannelOwnerId).HasDatabaseName("idx_chat_permission_channel");

                entity.ToTable("decatron_chat_permissions");
            });

            // DecatronChatConversation Configuration
            modelBuilder.Entity<DecatronChatConversation>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.UserId).IsRequired().HasColumnName("user_id");
                entity.Property(e => e.ChannelOwnerId).IsRequired().HasColumnName("channel_owner_id");
                entity.Property(e => e.Title).IsRequired().HasMaxLength(200).HasColumnName("title");
                entity.Property(e => e.MessageCount).IsRequired().HasColumnName("message_count");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.HasIndex(e => new { e.ChannelOwnerId, e.UserId, e.CreatedAt })
                    .HasDatabaseName("idx_chat_conversation_channel_user_date");
                entity.HasIndex(e => e.UserId).HasDatabaseName("idx_chat_conversation_user");

                entity.ToTable("decatron_chat_conversations");
            });

            // DecatronChatMessage Configuration
            modelBuilder.Entity<DecatronChatMessage>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ConversationId).IsRequired().HasColumnName("conversation_id");
                entity.Property(e => e.UserId).IsRequired().HasColumnName("user_id");
                entity.Property(e => e.Role).IsRequired().HasMaxLength(20).HasColumnName("role");
                entity.Property(e => e.Content).IsRequired().HasColumnName("content");
                entity.Property(e => e.TokensUsed).IsRequired().HasColumnName("tokens_used");
                entity.Property(e => e.ResponseTimeMs).IsRequired().HasColumnName("response_time_ms");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");

                entity.HasIndex(e => new { e.ConversationId, e.CreatedAt })
                    .HasDatabaseName("idx_chat_message_conversation_date");
                entity.HasIndex(e => e.ConversationId).HasDatabaseName("idx_chat_message_conversation");

                entity.ToTable("decatron_chat_messages");
            });

            // DecatronChatConfig Configuration
            modelBuilder.Entity<DecatronChatConfig>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Enabled).IsRequired().HasColumnName("enabled");
                entity.Property(e => e.AIProvider).IsRequired().HasMaxLength(50).HasColumnName("ai_provider");
                entity.Property(e => e.FallbackEnabled).IsRequired().HasColumnName("fallback_enabled");
                entity.Property(e => e.Model).IsRequired().HasMaxLength(100).HasColumnName("model");
                entity.Property(e => e.OpenRouterModel).HasMaxLength(100).HasColumnName("openrouter_model");
                entity.Property(e => e.MaxTokens).IsRequired().HasColumnName("max_tokens");
                entity.Property(e => e.SystemPrompt).IsRequired().HasColumnName("system_prompt");
                entity.Property(e => e.MaxConversationsPerUser).IsRequired().HasColumnName("max_conversations_per_user");
                entity.Property(e => e.MaxMessagesPerConversation).IsRequired().HasColumnName("max_messages_per_conversation");
                entity.Property(e => e.ContextMessages).IsRequired().HasColumnName("context_messages");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.ToTable("decatron_chat_config");
            });

            // FollowAlertConfig Configuration
            modelBuilder.Entity<FollowAlertConfig>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.UserId).IsRequired().HasColumnName("user_id");
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.Enabled).IsRequired().HasColumnName("enabled");
                entity.Property(e => e.Message).IsRequired().HasMaxLength(500).HasColumnName("message");
                entity.Property(e => e.CooldownMinutes).IsRequired().HasColumnName("cooldown_minutes");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.HasIndex(e => e.ChannelName)
                    .IsUnique()
                    .HasDatabaseName("idx_follow_alert_config_channel");

                entity.ToTable("follow_alert_configs");
            });

            // FollowAlertHistory Configuration
            modelBuilder.Entity<FollowAlertHistory>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.FollowerUsername).IsRequired().HasMaxLength(100).HasColumnName("follower_username");
                entity.Property(e => e.FollowedAt).IsRequired().HasColumnName("followed_at");
                entity.Property(e => e.MessageSent).IsRequired().HasColumnName("message_sent");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");

                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_follow_alert_history_channel");
                entity.HasIndex(e => e.FollowedAt).HasDatabaseName("idx_follow_alert_history_date");
                entity.HasIndex(e => new { e.ChannelName, e.FollowedAt }).HasDatabaseName("idx_follow_alert_history_channel_date");

                entity.ToTable("follow_alert_history");
            });

            // ChannelFollower Configuration
            modelBuilder.Entity<ChannelFollower>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.BroadcasterId).IsRequired().HasMaxLength(50).HasColumnName("broadcaster_id");
                entity.Property(e => e.BroadcasterName).IsRequired().HasMaxLength(100).HasColumnName("broadcaster_name");
                entity.Property(e => e.UserId).IsRequired().HasMaxLength(50).HasColumnName("user_id");
                entity.Property(e => e.UserName).IsRequired().HasMaxLength(150).HasColumnName("user_name");
                entity.Property(e => e.UserLogin).IsRequired().HasMaxLength(100).HasColumnName("user_login");
                entity.Property(e => e.FollowedAt).IsRequired().HasColumnName("followed_at");
                entity.Property(e => e.AccountCreatedAt).HasColumnName("account_created_at");
                entity.Property(e => e.IsFollowing).IsRequired().HasDefaultValue(0).HasColumnName("is_following");
                entity.Property(e => e.UnfollowedAt).HasColumnName("unfollowed_at");
                entity.Property(e => e.IsBlocked).IsRequired().HasDefaultValue(0).HasColumnName("is_blocked");
                entity.Property(e => e.WasBlocked).IsRequired().HasDefaultValue(0).HasColumnName("was_blocked");
                entity.Property(e => e.Platform).IsRequired().HasMaxLength(10).HasDefaultValue("twitch").HasColumnName("platform");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                // Índice único para evitar duplicados (un id de Kick y uno de Twitch no tienen relación)
                entity.HasIndex(e => new { e.Platform, e.BroadcasterId, e.UserId })
                    .IsUnique()
                    .HasDatabaseName("idx_channel_followers_broadcaster_user");

                // Índices para búsquedas
                entity.HasIndex(e => e.BroadcasterId).HasDatabaseName("idx_channel_followers_broadcaster");
                entity.HasIndex(e => e.UserId).HasDatabaseName("idx_channel_followers_user");
                entity.HasIndex(e => e.IsFollowing).HasDatabaseName("idx_channel_followers_status");
                entity.HasIndex(e => e.FollowedAt).HasDatabaseName("idx_channel_followers_date");

                entity.ToTable("channel_followers");
            });

            // FollowerHistory Configuration
            modelBuilder.Entity<FollowerHistory>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.BroadcasterId).IsRequired().HasMaxLength(50).HasColumnName("broadcaster_id");
                entity.Property(e => e.UserId).IsRequired().HasMaxLength(50).HasColumnName("user_id");
                entity.Property(e => e.Action).IsRequired().HasColumnName("action");
                entity.Property(e => e.ActionTimestamp).IsRequired().HasColumnName("action_timestamp");
                entity.Property(e => e.Platform).IsRequired().HasMaxLength(10).HasDefaultValue("twitch").HasColumnName("platform");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");

                // Índices para búsquedas
                entity.HasIndex(e => new { e.BroadcasterId, e.UserId })
                    .HasDatabaseName("idx_follower_history_broadcaster_user");

                entity.HasIndex(e => e.BroadcasterId).HasDatabaseName("idx_follower_history_broadcaster");
                entity.HasIndex(e => e.ActionTimestamp).HasDatabaseName("idx_follower_history_timestamp");

                entity.ToTable("follower_history");
            });

            // TimerConfig Configuration
            modelBuilder.Entity<TimerConfig>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.UserId).IsRequired().HasColumnName("user_id");
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.DefaultDuration).IsRequired().HasColumnName("default_duration");
                entity.Property(e => e.AutoStart).IsRequired().HasColumnName("auto_start");
                entity.Property(e => e.DisplayConfig).IsRequired().HasColumnName("display_config").HasColumnType("jsonb");
                entity.Property(e => e.ProgressBarConfig).IsRequired().HasColumnName("progressbar_config").HasColumnType("jsonb");
                entity.Property(e => e.StyleConfig).IsRequired().HasColumnName("style_config").HasColumnType("jsonb");
                entity.Property(e => e.AnimationConfig).IsRequired().HasColumnName("animation_config").HasColumnType("jsonb");
                entity.Property(e => e.ThemeConfig).IsRequired().HasColumnName("theme_config").HasColumnType("jsonb");
                entity.Property(e => e.EventsConfig).IsRequired().HasColumnName("events_config").HasColumnType("jsonb");
                entity.Property(e => e.CommandsConfig).IsRequired().HasColumnName("commands_config").HasColumnType("jsonb");
                entity.Property(e => e.AlertsConfig).IsRequired().HasColumnName("alerts_config").HasColumnType("jsonb");
                entity.Property(e => e.GoalConfig).IsRequired().HasColumnName("goal_config").HasColumnType("jsonb");
                entity.Property(e => e.AdvancedConfig).IsRequired().HasColumnName("advanced_config").HasColumnType("jsonb");
                entity.Property(e => e.HistoryConfig).IsRequired().HasColumnName("history_config").HasColumnType("jsonb");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.HasIndex(e => e.ChannelName).IsUnique().HasDatabaseName("idx_timer_config_channel");
                entity.HasIndex(e => e.UserId).HasDatabaseName("idx_timer_config_user");

                entity.HasOne(e => e.User)
                    .WithMany()
                    .HasForeignKey(e => e.UserId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.ToTable("timer_configs");
            });

            // TimerState Configuration
            modelBuilder.Entity<TimerState>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.Status).IsRequired().HasMaxLength(20).HasColumnName("status");
                entity.Property(e => e.CurrentTime).IsRequired().HasColumnName("time_remaining");
                entity.Property(e => e.TotalTime).IsRequired().HasColumnName("total_time");
                entity.Property(e => e.StartedAt).HasColumnName("started_at");
                entity.Property(e => e.PausedAt).HasColumnName("paused_at");
                entity.Property(e => e.StoppedAt).HasColumnName("stopped_at");
                entity.Property(e => e.ElapsedPausedTime).IsRequired().HasColumnName("elapsed_paused_time");
                entity.Property(e => e.IsVisible).IsRequired().HasColumnName("is_visible");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.HasIndex(e => e.ChannelName).IsUnique().HasDatabaseName("idx_timer_state_channel");
                entity.HasIndex(e => e.Status).HasDatabaseName("idx_timer_state_status");

                entity.ToTable("timer_states");
            });

            // TimerMediaFile Configuration
            modelBuilder.Entity<TimerMediaFile>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.FileType).IsRequired().HasMaxLength(20).HasColumnName("file_type");
                entity.Property(e => e.FilePath).IsRequired().HasMaxLength(500).HasColumnName("file_path");
                entity.Property(e => e.FileName).IsRequired().HasMaxLength(255).HasColumnName("file_name");
                entity.Property(e => e.FileSize).IsRequired().HasColumnName("file_size");
                entity.Property(e => e.DurationSeconds).HasColumnName("duration_seconds");
                entity.Property(e => e.UploadedAt).IsRequired().HasColumnName("uploaded_at");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");

                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_timer_media_channel");
                entity.HasIndex(e => e.FileType).HasDatabaseName("idx_timer_media_type");
                entity.HasIndex(e => new { e.ChannelName, e.FileType }).HasDatabaseName("idx_timer_media_channel_type");

                entity.ToTable("timer_media_files");
            });

            // TimerEventLog Configuration
            modelBuilder.Entity<TimerEventLog>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.EventType).IsRequired().HasMaxLength(50).HasColumnName("event_type");
                entity.Property(e => e.Username).IsRequired().HasMaxLength(100).HasColumnName("username");
                entity.Property(e => e.UserId).HasMaxLength(50).HasColumnName("user_id");
                entity.Property(e => e.TimeAdded).IsRequired().HasColumnName("time_added");
                entity.Property(e => e.Details).HasMaxLength(500).HasColumnName("details");
                entity.Property(e => e.EventData).HasColumnName("event_data").HasColumnType("jsonb");
                entity.Property(e => e.OccurredAt).IsRequired().HasColumnName("occurred_at");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");

                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_timer_event_log_channel");
                entity.HasIndex(e => e.EventType).HasDatabaseName("idx_timer_event_log_type");
                entity.HasIndex(e => e.OccurredAt).HasDatabaseName("idx_timer_event_log_date");
                entity.HasIndex(e => new { e.ChannelName, e.OccurredAt }).HasDatabaseName("idx_timer_event_log_channel_date");
                entity.HasIndex(e => e.TimerSessionId).HasDatabaseName("idx_timer_event_log_session");

                entity.HasOne(e => e.TimerSession)
                    .WithMany(s => s.Logs)
                    .HasForeignKey(e => e.TimerSessionId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.ToTable("timer_event_logs");
            });

            // TimerSession Configuration
            modelBuilder.Entity<TimerSession>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.StartedAt).IsRequired().HasColumnName("started_at");
                entity.Property(e => e.EndedAt).HasColumnName("ended_at");
                entity.Property(e => e.InitialDuration).IsRequired().HasColumnName("initial_duration");
                entity.Property(e => e.TotalAddedTime).IsRequired().HasDefaultValue(0).HasColumnName("total_added_time");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");

                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_timer_session_channel");
                entity.HasIndex(e => e.StartedAt).HasDatabaseName("idx_timer_session_start");
                entity.HasIndex(e => new { e.ChannelName, e.StartedAt }).HasDatabaseName("idx_timer_session_channel_start");

                entity.ToTable("timer_sessions");
            });
            // Raffle Configuration
            modelBuilder.Entity<Raffle>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.Name).IsRequired().HasMaxLength(200).HasColumnName("name");
                entity.Property(e => e.Description).HasMaxLength(500).HasColumnName("description");
                entity.Property(e => e.WinnersCount).IsRequired().HasDefaultValue(1).HasColumnName("winners_count");
                entity.Property(e => e.Status).IsRequired().HasMaxLength(20).HasDefaultValue("open").HasColumnName("status");
                entity.Property(e => e.ConfigJson).IsRequired().HasColumnName("config_json").HasColumnType("jsonb");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");
                entity.Property(e => e.ClosedAt).HasColumnName("closed_at");
                entity.Property(e => e.DrawnAt).HasColumnName("drawn_at");
                entity.Property(e => e.CreatedBy).IsRequired().HasColumnName("created_by");
                entity.Property(e => e.TotalParticipants).IsRequired().HasDefaultValue(0).HasColumnName("total_participants");
                entity.Property(e => e.TotalTickets).IsRequired().HasDefaultValue(0).HasColumnName("total_tickets");

                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_raffles_channel_name");
                entity.HasIndex(e => e.Status).HasDatabaseName("idx_raffles_status");
                entity.HasIndex(e => e.CreatedAt).HasDatabaseName("idx_raffles_created_at");
                entity.HasIndex(e => e.CreatedBy).HasDatabaseName("idx_raffles_created_by");

                entity.ToTable("raffles");
            });

            // RaffleParticipant Configuration
            modelBuilder.Entity<RaffleParticipant>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.RaffleId).IsRequired().HasColumnName("raffle_id");
                entity.Property(e => e.Username).IsRequired().HasMaxLength(100).HasColumnName("username");
                entity.Property(e => e.TwitchUserId).HasColumnName("twitch_user_id");
                entity.Property(e => e.Tickets).IsRequired().HasDefaultValue(1).HasColumnName("tickets");
                entity.Property(e => e.EntryMethod).IsRequired().HasMaxLength(50).HasDefaultValue("command").HasColumnName("entry_method");
                entity.Property(e => e.MetadataJson).HasColumnName("metadata_json").HasColumnType("jsonb");
                entity.Property(e => e.JoinedAt).IsRequired().HasColumnName("joined_at");
                entity.Property(e => e.IsDisqualified).IsRequired().HasDefaultValue(false).HasColumnName("is_disqualified");
                entity.Property(e => e.DisqualificationReason).HasMaxLength(255).HasColumnName("disqualification_reason");

                entity.HasIndex(e => e.RaffleId).HasDatabaseName("idx_raffle_participants_raffle_id");
                entity.HasIndex(e => e.Username).HasDatabaseName("idx_raffle_participants_username");

                entity.HasOne(e => e.Raffle)
                    .WithMany(r => r.Participants)
                    .HasForeignKey(e => e.RaffleId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.ToTable("raffle_participants");
            });

            // RaffleWinner Configuration
            modelBuilder.Entity<RaffleWinner>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.RaffleId).IsRequired().HasColumnName("raffle_id");
                entity.Property(e => e.ParticipantId).IsRequired().HasColumnName("participant_id");
                entity.Property(e => e.Username).IsRequired().HasMaxLength(100).HasColumnName("username");
                entity.Property(e => e.Position).IsRequired().HasColumnName("position");
                entity.Property(e => e.WonAt).IsRequired().HasColumnName("won_at");
                entity.Property(e => e.HasConfirmed).IsRequired().HasDefaultValue(false).HasColumnName("has_confirmed");
                entity.Property(e => e.ConfirmedAt).HasColumnName("confirmed_at");
                entity.Property(e => e.WasRerolled).IsRequired().HasDefaultValue(false).HasColumnName("was_rerolled");
                entity.Property(e => e.RerollReason).HasMaxLength(255).HasColumnName("reroll_reason");

                entity.HasIndex(e => e.RaffleId).HasDatabaseName("idx_raffle_winners_raffle_id");
                entity.HasIndex(e => e.ParticipantId).HasDatabaseName("idx_raffle_winners_participant_id");

                entity.HasOne(e => e.Raffle)
                    .WithMany(r => r.Winners)
                    .HasForeignKey(e => e.RaffleId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(e => e.Participant)
                    .WithMany()
                    .HasForeignKey(e => e.ParticipantId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.ToTable("raffle_winners");
            });

            // Mercado Pago: cuenta conectada por canal (Add_MercadoPago_Connections.sql)
            modelBuilder.Entity<MercadoPagoConnection>(entity =>
            {
                entity.ToTable("mercadopago_connections");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.MpUserId).HasColumnName("mp_user_id");
                entity.Property(e => e.Nickname).HasMaxLength(200).HasColumnName("nickname");
                entity.Property(e => e.SiteId).HasMaxLength(10).HasColumnName("site_id");
                entity.Property(e => e.Currency).HasMaxLength(10).HasColumnName("currency");
                entity.Property(e => e.AccessToken).HasColumnName("access_token");
                entity.Property(e => e.RefreshToken).HasColumnName("refresh_token");
                if (encConverter != null) { entity.Property(e => e.AccessToken).HasConversion(encConverter); entity.Property(e => e.RefreshToken).HasConversion(encConverter); }
                entity.Property(e => e.PublicKey).HasMaxLength(200).HasColumnName("public_key");
                entity.Property(e => e.LiveMode).HasColumnName("live_mode");
                entity.Property(e => e.TestMode).HasColumnName("test_mode");
                entity.Property(e => e.AuthMode).HasMaxLength(10).HasColumnName("auth_mode");
                entity.Property(e => e.OwnClientId).HasMaxLength(100).HasColumnName("own_client_id");
                entity.Property(e => e.OwnClientSecret).HasColumnName("own_client_secret");
                if (encConverter != null) entity.Property(e => e.OwnClientSecret).HasConversion(encConverter);
                entity.Property(e => e.ExpiresAt).HasColumnName("expires_at");
                entity.Property(e => e.Status).HasMaxLength(20).HasColumnName("status");
                entity.Property(e => e.LastError).HasMaxLength(500).HasColumnName("last_error");
                entity.Property(e => e.ConnectedAt).HasColumnName("connected_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
                entity.HasIndex(e => e.ChannelOwnerId).IsUnique();
            });

            modelBuilder.Entity<MercadoPagoTestChannel>(entity =>
            {
                entity.ToTable("mercadopago_test_channels");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.CreatedBy).HasColumnName("created_by");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.HasIndex(e => e.ChannelOwnerId).IsUnique();
            });

            modelBuilder.Entity<MercadoPagoPayment>(entity =>
            {
                entity.ToTable("mercadopago_payments");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.ChannelName).HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.ExternalReference).HasMaxLength(64).HasColumnName("external_reference");
                entity.Property(e => e.PreferenceId).HasMaxLength(100).HasColumnName("preference_id");
                entity.Property(e => e.Purpose).HasMaxLength(20).HasColumnName("purpose");
                entity.Property(e => e.DonorName).HasMaxLength(100).HasColumnName("donor_name");
                entity.Property(e => e.Message).HasMaxLength(500).HasColumnName("message");
                entity.Property(e => e.Amount).HasColumnName("amount");
                entity.Property(e => e.Currency).HasMaxLength(10).HasColumnName("currency");
                entity.Property(e => e.LocalAmount).HasColumnName("local_amount");
                entity.Property(e => e.LocalCurrency).HasMaxLength(10).HasColumnName("local_currency");
                entity.Property(e => e.Rate).HasColumnName("rate");
                entity.Property(e => e.Status).HasMaxLength(30).HasColumnName("status");
                entity.Property(e => e.MpPaymentId).HasColumnName("mp_payment_id");
                entity.Property(e => e.TipId).HasColumnName("tip_id");
                entity.Property(e => e.GiftId).HasColumnName("gift_id");
                entity.Property(e => e.TestMode).HasColumnName("test_mode");
                entity.Property(e => e.SoundButtonId).HasColumnName("sound_button_id");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
                entity.HasIndex(e => e.ExternalReference).IsUnique();
            });

            // Árbol de regalos (Add_GiftTree.sql)
            modelBuilder.Entity<GiftTreeEvent>(entity =>
            {
                entity.ToTable("gift_tree_events");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.ChannelName).HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.Occasion).HasMaxLength(20).HasColumnName("occasion");
                entity.Property(e => e.Year).HasColumnName("year");
                entity.Property(e => e.Month).HasColumnName("month");
                entity.Property(e => e.FirstDay).HasColumnName("first_day");
                entity.Property(e => e.LastDay).HasColumnName("last_day");
                entity.Property(e => e.Status).HasMaxLength(20).HasColumnName("status");
                entity.Property(e => e.TimeZone).HasMaxLength(64).HasColumnName("time_zone");
                entity.Property(e => e.UnlockMinute).HasColumnName("unlock_minute");
                entity.Property(e => e.Currency).HasMaxLength(10).HasColumnName("currency");
                entity.Property(e => e.MinAmountUsd).HasColumnName("min_amount_usd");
                entity.Property(e => e.SizeMediumUsd).HasColumnName("size_medium_usd");
                entity.Property(e => e.SizeLargeUsd).HasColumnName("size_large_usd");
                entity.Property(e => e.SizeGiantUsd).HasColumnName("size_giant_usd");
                entity.Property(e => e.StarEnabled).HasColumnName("star_enabled");
                entity.Property(e => e.TreeVariant).HasMaxLength(50).HasColumnName("tree_variant");
                entity.Property(e => e.Scene).HasMaxLength(50).HasColumnName("scene");
                entity.Property(e => e.TreeSlots).HasColumnName("tree_slots");
                entity.Property(e => e.UnderSlots).HasColumnName("under_slots");
                entity.Property(e => e.Settings).HasColumnName("settings").HasColumnType("jsonb");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            });

            modelBuilder.Entity<GiftTreeGift>(entity =>
            {
                entity.ToTable("gift_tree_gifts");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.EventId).HasColumnName("event_id");
                entity.Property(e => e.Day).HasColumnName("day");
                entity.Property(e => e.RequestedZone).HasMaxLength(10).HasColumnName("requested_zone");
                entity.Property(e => e.RequestedSlot).HasColumnName("requested_slot");
                entity.Property(e => e.Zone).HasMaxLength(10).HasColumnName("zone");
                entity.Property(e => e.Slot).HasColumnName("slot");
                entity.Property(e => e.OrnamentKey).HasMaxLength(50).HasColumnName("ornament_key");
                entity.Property(e => e.DonorPlatform).HasMaxLength(10).HasColumnName("donor_platform");
                entity.Property(e => e.DonorUserId).HasMaxLength(64).HasColumnName("donor_user_id");
                entity.Property(e => e.DonorLogin).HasMaxLength(100).HasColumnName("donor_login");
                entity.Property(e => e.DonorDisplay).HasMaxLength(100).HasColumnName("donor_display");
                entity.Property(e => e.DonorAvatar).HasMaxLength(500).HasColumnName("donor_avatar");
                entity.Property(e => e.Anonymous).HasColumnName("anonymous");
                entity.Property(e => e.NotifyEmail).HasMaxLength(320).HasColumnName("notify_email");
                entity.Property(e => e.Message).HasMaxLength(2000).HasColumnName("message");
                entity.Property(e => e.DrawingPath).HasMaxLength(300).HasColumnName("drawing_path");
                entity.Property(e => e.DrawingStatus).HasMaxLength(10).HasColumnName("drawing_status");
                entity.Property(e => e.Amount).HasColumnName("amount");
                entity.Property(e => e.Currency).HasMaxLength(10).HasColumnName("currency");
                entity.Property(e => e.AmountUsd).HasColumnName("amount_usd");
                entity.Property(e => e.PaymentProvider).HasMaxLength(20).HasColumnName("payment_provider");
                entity.Property(e => e.PaymentRef).HasMaxLength(100).HasColumnName("payment_ref");
                entity.Property(e => e.Status).HasMaxLength(20).HasColumnName("status");
                entity.Property(e => e.Hidden).HasColumnName("hidden");
                entity.Property(e => e.HiddenBy).HasColumnName("hidden_by");
                entity.Property(e => e.HiddenAt).HasColumnName("hidden_at");
                entity.Property(e => e.DrawingReviewedBy).HasColumnName("drawing_reviewed_by");
                entity.Property(e => e.DrawingReviewedAt).HasColumnName("drawing_reviewed_at");
                entity.Property(e => e.TestMode).HasColumnName("test_mode");
                entity.Property(e => e.HoldUntil).HasColumnName("hold_until");
                entity.Property(e => e.PaidAt).HasColumnName("paid_at");
                entity.Property(e => e.OpenedAt).HasColumnName("opened_at");
                entity.Property(e => e.NotifyStatus).HasColumnName("notify_status").HasMaxLength(12);
                entity.Property(e => e.NotifiedAt).HasColumnName("notified_at");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            });

            modelBuilder.Entity<GiftTreeGoal>(entity =>
            {
                entity.ToTable("gift_tree_goals");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.EventId).HasColumnName("event_id");
                entity.Property(e => e.Threshold).HasColumnName("threshold");
                entity.Property(e => e.DecorationKey).HasMaxLength(50).HasColumnName("decoration_key");
                entity.Property(e => e.Label).HasMaxLength(100).HasColumnName("label");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            });

            modelBuilder.Entity<GiftTreeReport>(entity =>
            {
                entity.ToTable("gift_tree_reports");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.GiftId).HasColumnName("gift_id");
                entity.Property(e => e.ReporterPlatform).HasMaxLength(10).HasColumnName("reporter_platform");
                entity.Property(e => e.ReporterUserId).HasMaxLength(64).HasColumnName("reporter_user_id");
                entity.Property(e => e.Reason).HasMaxLength(300).HasColumnName("reason");
                entity.Property(e => e.Status).HasMaxLength(20).HasColumnName("status");
                entity.Property(e => e.ReviewedBy).HasColumnName("reviewed_by");
                entity.Property(e => e.ReviewedAt).HasColumnName("reviewed_at");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            });

            modelBuilder.Entity<GiftTreeBlock>(entity =>
            {
                entity.ToTable("gift_tree_blocks");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.DonorPlatform).HasMaxLength(10).HasColumnName("donor_platform");
                entity.Property(e => e.DonorUserId).HasMaxLength(64).HasColumnName("donor_user_id");
                entity.Property(e => e.DonorDisplay).HasMaxLength(100).HasColumnName("donor_display");
                entity.Property(e => e.Reason).HasMaxLength(300).HasColumnName("reason");
                entity.Property(e => e.CreatedBy).HasColumnName("created_by");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            });

            modelBuilder.Entity<GiftTreeChatSent>(entity =>
            {
                entity.ToTable("gift_tree_chat_sent");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.EventId).HasColumnName("event_id");
                entity.Property(e => e.Kind).HasMaxLength(20).HasColumnName("kind");
                entity.Property(e => e.Platform).HasMaxLength(10).HasColumnName("platform");
                entity.Property(e => e.RefKey).HasMaxLength(80).HasColumnName("ref_key");
                entity.Property(e => e.SentAt).HasColumnName("sent_at");
            });

            // Biblioteca de sonidos (Add_SoundLibrary.sql)
            modelBuilder.Entity<SoundLibraryTag>(entity =>
            {
                entity.ToTable("sound_library_tags");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Kind).HasColumnName("kind");
                entity.Property(e => e.Slug).HasColumnName("slug");
                entity.Property(e => e.NameEs).HasColumnName("name_es");
                entity.Property(e => e.NameEn).HasColumnName("name_en");
                entity.Property(e => e.SortOrder).HasColumnName("sort_order");
                entity.Property(e => e.Active).HasColumnName("active");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            });

            modelBuilder.Entity<SoundLibrarySound>(entity =>
            {
                entity.ToTable("sound_library_sounds");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Origin).HasColumnName("origin");
                entity.Property(e => e.OwnerUserId).HasColumnName("owner_user_id");
                entity.Property(e => e.MediaFileId).HasColumnName("media_file_id");
                entity.Property(e => e.FilePath).HasColumnName("file_path");
                entity.Property(e => e.MediaType).HasColumnName("media_type");
                entity.Property(e => e.Name).HasColumnName("name");
                entity.Property(e => e.Category).HasColumnName("category");
                entity.Property(e => e.Moods).HasColumnName("moods").HasColumnType("jsonb");
                entity.Property(e => e.Tags).HasColumnName("tags").HasColumnType("jsonb");
                entity.Property(e => e.Adult).HasColumnName("adult");
                entity.Property(e => e.Visibility).HasColumnName("visibility");
                entity.Property(e => e.Status).HasColumnName("status");
                entity.Property(e => e.DurationMs).HasColumnName("duration_ms");
                entity.Property(e => e.SizeBytes).HasColumnName("size_bytes");
                entity.Property(e => e.Processed).HasColumnName("processed");
                entity.Property(e => e.RightsConfirmed).HasColumnName("rights_confirmed");
                entity.Property(e => e.License).HasColumnName("license");
                entity.Property(e => e.SourceUrl).HasColumnName("source_url");
                entity.Property(e => e.PlaysCount).HasColumnName("plays_count");
                entity.Property(e => e.AddsCount).HasColumnName("adds_count");
                entity.Property(e => e.FavoritesCount).HasColumnName("favorites_count");
                entity.Property(e => e.Featured).HasColumnName("featured");
                entity.Property(e => e.PublishedAt).HasColumnName("published_at");
                entity.Property(e => e.RemovedAt).HasColumnName("removed_at");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
                entity.HasOne(e => e.MediaFile).WithMany().HasForeignKey(e => e.MediaFileId);
            });

            modelBuilder.Entity<SoundLibraryFavorite>(entity =>
            {
                entity.ToTable("sound_library_favorites");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.UserId).HasColumnName("user_id");
                entity.Property(e => e.SoundId).HasColumnName("sound_id");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            });

            modelBuilder.Entity<SoundBoardChannel>(entity =>
            {
                entity.ToTable("sound_board_channels");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.Enabled).HasColumnName("enabled");
                entity.Property(e => e.ActiveBoardId).HasColumnName("active_board_id");
                entity.Property(e => e.QueuePaused).HasColumnName("queue_paused");
                entity.Property(e => e.Settings).HasColumnName("settings").HasColumnType("jsonb");
                entity.Property(e => e.MigratedAt).HasColumnName("migrated_at");
                entity.Property(e => e.Access).HasMaxLength(10).HasColumnName("access");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            });

            modelBuilder.Entity<SoundBoard>(entity =>
            {
                entity.ToTable("sound_boards");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.Name).HasColumnName("name");
                entity.Property(e => e.SortOrder).HasColumnName("sort_order");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            });

            modelBuilder.Entity<SoundBoardButton>(entity =>
            {
                entity.ToTable("sound_board_buttons");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.BoardId).HasColumnName("board_id");
                entity.Property(e => e.Name).HasColumnName("name");
                entity.Property(e => e.Enabled).HasColumnName("enabled");
                entity.Property(e => e.SortOrder).HasColumnName("sort_order");
                entity.Property(e => e.AllowedRole).HasColumnName("allowed_role");
                entity.Property(e => e.Command).HasColumnName("command");
                entity.Property(e => e.CommandEnabled).HasColumnName("command_enabled");
                entity.Property(e => e.ExtensionFree).HasColumnName("extension_free");
                entity.Property(e => e.TipMin).HasColumnName("tip_min");
                entity.Property(e => e.BitsAmount).HasColumnName("bits_amount");
                entity.Property(e => e.CooldownS).HasColumnName("cooldown_s");
                entity.Property(e => e.UserCooldownS).HasColumnName("user_cooldown_s");
                entity.Property(e => e.PerStreamLimit).HasColumnName("per_stream_limit");
                entity.Property(e => e.Volume).HasColumnName("volume");
                entity.Property(e => e.Settings).HasColumnName("settings").HasColumnType("jsonb");
                entity.Property(e => e.ThumbnailPath).HasColumnName("thumbnail_path");
                entity.Property(e => e.LegacyRewardFileId).HasColumnName("legacy_reward_file_id");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            });

            modelBuilder.Entity<SoundBoardButtonMedia>(entity =>
            {
                entity.ToTable("sound_board_button_media");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ButtonId).HasColumnName("button_id");
                entity.Property(e => e.SoundId).HasColumnName("sound_id");
                entity.Property(e => e.Volume).HasColumnName("volume");
                entity.Property(e => e.SortOrder).HasColumnName("sort_order");
            });

            modelBuilder.Entity<SoundBoardButtonEffect>(entity =>
            {
                entity.ToTable("sound_board_button_effects");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ButtonId).HasColumnName("button_id");
                entity.Property(e => e.SoundId).HasColumnName("sound_id");
                entity.Property(e => e.WithSound).HasColumnName("with_sound");
                entity.Property(e => e.Volume).HasColumnName("volume");
                entity.Property(e => e.Layer).HasColumnName("layer");
                entity.Property(e => e.Fit).HasColumnName("fit");
            });

            modelBuilder.Entity<SoundBoardButtonReward>(entity =>
            {
                entity.ToTable("sound_board_button_rewards");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.ButtonId).HasColumnName("button_id");
                entity.Property(e => e.BoardId).HasColumnName("board_id");
                entity.Property(e => e.Platform).HasColumnName("platform");
                entity.Property(e => e.RewardId).HasColumnName("reward_id");
                entity.Property(e => e.RewardTitle).HasColumnName("reward_title");
            });

            modelBuilder.Entity<SoundBoardBitsTransaction>(entity =>
            {
                entity.ToTable("sound_board_bits_transactions");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.TransactionId).HasColumnName("transaction_id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.ChannelTwitchId).HasColumnName("channel_twitch_id");
                entity.Property(e => e.ButtonId).HasColumnName("button_id");
                entity.Property(e => e.ButtonName).HasColumnName("button_name");
                entity.Property(e => e.ViewerId).HasColumnName("viewer_id");
                entity.Property(e => e.ViewerLogin).HasColumnName("viewer_login");
                entity.Property(e => e.Sku).HasColumnName("sku");
                entity.Property(e => e.Bits).HasColumnName("bits");
                entity.Property(e => e.Status).HasColumnName("status");
                entity.Property(e => e.Reason).HasColumnName("reason");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            });

            modelBuilder.Entity<SoundBoardRedemption>(entity =>
            {
                entity.ToTable("sound_board_redemptions");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.ChannelUserId).HasColumnName("channel_user_id");
                entity.Property(e => e.OverlayKey).HasColumnName("overlay_key");
                entity.Property(e => e.Platform).HasColumnName("platform");
                entity.Property(e => e.RedemptionId).HasColumnName("redemption_id");
                entity.Property(e => e.RewardId).HasColumnName("reward_id");
                entity.Property(e => e.RewardTitle).HasColumnName("reward_title");
                entity.Property(e => e.ButtonId).HasColumnName("button_id");
                entity.Property(e => e.ButtonName).HasColumnName("button_name");
                entity.Property(e => e.ViewerId).HasColumnName("viewer_id");
                entity.Property(e => e.ViewerLogin).HasColumnName("viewer_login");
                entity.Property(e => e.State).HasColumnName("state");
                entity.Property(e => e.Reason).HasColumnName("reason");
                entity.Property(e => e.AlertId).HasColumnName("alert_id");
                entity.Property(e => e.PlayId).HasColumnName("play_id");
                entity.Property(e => e.PointsRule).HasColumnName("points_rule");
                entity.Property(e => e.Points).HasColumnName("points");
                entity.Property(e => e.PointsError).HasColumnName("points_error");
                entity.Property(e => e.Tries).HasColumnName("tries");
                entity.Property(e => e.DueAt).HasColumnName("due_at");
                entity.Property(e => e.ExpiresAt).HasColumnName("expires_at");
                entity.Property(e => e.SentAt).HasColumnName("sent_at");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            });

            modelBuilder.Entity<SoundBoardPlay>(entity =>
            {
                entity.ToTable("sound_board_plays");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.ButtonId).HasColumnName("button_id");
                entity.Property(e => e.SoundId).HasColumnName("sound_id");
                entity.Property(e => e.ButtonName).HasColumnName("button_name");
                entity.Property(e => e.Platform).HasColumnName("platform");
                entity.Property(e => e.Via).HasColumnName("via");
                entity.Property(e => e.ViewerId).HasColumnName("viewer_id");
                entity.Property(e => e.ViewerLogin).HasColumnName("viewer_login");
                entity.Property(e => e.Amount).HasColumnName("amount");
                entity.Property(e => e.Currency).HasColumnName("currency");
                entity.Property(e => e.Provider).HasMaxLength(20).HasColumnName("provider");
                entity.Property(e => e.Status).HasColumnName("status");
                entity.Property(e => e.Reason).HasColumnName("reason");
                entity.Property(e => e.ViewerRole).HasMaxLength(10).HasColumnName("viewer_role");
                entity.Property(e => e.ViewerRoleExact).HasColumnName("viewer_role_exact");
                entity.Property(e => e.WaitLeftS).HasColumnName("wait_left_s");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            });

            modelBuilder.Entity<SoundBoardQueueEvent>(entity =>
            {
                entity.ToTable("sound_board_queue_events");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.Action).HasColumnName("action");
                entity.Property(e => e.Via).HasColumnName("via");
                entity.Property(e => e.Platform).HasColumnName("platform");
                entity.Property(e => e.ActorId).HasColumnName("actor_id");
                entity.Property(e => e.ActorLogin).HasColumnName("actor_login");
                entity.Property(e => e.Affected).HasColumnName("affected");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            });

            modelBuilder.Entity<SoundLibraryReport>(entity =>
            {
                entity.ToTable("sound_library_reports");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.SoundId).HasColumnName("sound_id");
                entity.Property(e => e.Kind).HasColumnName("kind");
                entity.Property(e => e.Reason).HasColumnName("reason");
                entity.Property(e => e.Detail).HasColumnName("detail");
                entity.Property(e => e.ReporterUserId).HasColumnName("reporter_user_id");
                entity.Property(e => e.ClaimantName).HasColumnName("claimant_name");
                entity.Property(e => e.ClaimantEmail).HasColumnName("claimant_email");
                entity.Property(e => e.Status).HasColumnName("status");
                entity.Property(e => e.AppealText).HasColumnName("appeal_text");
                entity.Property(e => e.AppealDeadline).HasColumnName("appeal_deadline");
                entity.Property(e => e.DecidedBy).HasColumnName("decided_by");
                entity.Property(e => e.DecidedAt).HasColumnName("decided_at");
                entity.Property(e => e.StrikeExpiresAt).HasColumnName("strike_expires_at");
                entity.Property(e => e.OriginalUrl).HasMaxLength(500).HasColumnName("original_url");
                entity.Property(e => e.StatementAt).HasColumnName("statement_at");
                entity.Property(e => e.ConfirmTokenHash).HasMaxLength(64).HasColumnName("confirm_token_hash");
                entity.Property(e => e.ConfirmExpiresAt).HasColumnName("confirm_expires_at");
                entity.Property(e => e.ConfirmedAt).HasColumnName("confirmed_at");
                entity.Property(e => e.IpHash).HasMaxLength(64).HasColumnName("ip_hash");
                entity.Property(e => e.Locale).HasMaxLength(5).HasColumnName("locale");
                entity.Property(e => e.DecisionEmailAt).HasColumnName("decision_email_at");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            });

            modelBuilder.Entity<SoundLibraryNotice>(entity =>
            {
                entity.ToTable("sound_library_notices");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.Kind).HasMaxLength(30).HasColumnName("kind");
                entity.Property(e => e.SoundId).HasColumnName("sound_id");
                entity.Property(e => e.ReportId).HasColumnName("report_id");
                entity.Property(e => e.SoundName).HasMaxLength(100).HasColumnName("sound_name");
                entity.Property(e => e.Detail).HasColumnType("jsonb").HasColumnName("detail");
                entity.Property(e => e.SeenAt).HasColumnName("seen_at");
                entity.Property(e => e.DmStatus).HasMaxLength(10).HasColumnName("dm_status");
                entity.Property(e => e.DmAt).HasColumnName("dm_at");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            });

            modelBuilder.Entity<SoundLibrarySettings>(entity =>
            {
                entity.ToTable("sound_library_settings");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.TakedownsEnabled).HasColumnName("takedowns_enabled");
                entity.Property(e => e.OpenToAll).HasColumnName("open_to_all");
                entity.Property(e => e.TakedownMaxPerEmailDay).HasColumnName("takedown_max_per_email_day");
                entity.Property(e => e.TakedownMaxPerIpDay).HasColumnName("takedown_max_per_ip_day");
                entity.Property(e => e.TakedownMaxEmailsDay).HasColumnName("takedown_max_emails_day");
                entity.Property(e => e.ReportMaxPerUserDay).HasColumnName("report_max_per_user_day");
                entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            });

            modelBuilder.Entity<SoundLibraryTermsAcceptance>(entity =>
            {
                entity.ToTable("sound_library_terms_acceptances");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.UserId).HasColumnName("user_id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.Version).HasMaxLength(20).HasColumnName("version");
                entity.Property(e => e.Language).HasMaxLength(5).HasColumnName("language");
                entity.Property(e => e.AcceptedAt).HasColumnName("accepted_at");
            });

            // Series de Minecraft (Add_Series.sql)
            modelBuilder.Entity<GameSeries>(entity =>
            {
                entity.ToTable("game_series");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.Code).HasMaxLength(16).HasColumnName("code");
                entity.Property(e => e.Name).HasMaxLength(60).HasColumnName("name");
                entity.Property(e => e.Description).HasMaxLength(600).HasColumnName("description");
                entity.Property(e => e.ImageUrl).HasMaxLength(200).HasColumnName("image_url");
                entity.Property(e => e.BannerUrl).HasMaxLength(200).HasColumnName("banner_url");
                entity.Property(e => e.BannerDesign).HasColumnType("jsonb").HasColumnName("banner_design");
                entity.Property(e => e.LogoUrl).HasMaxLength(200).HasColumnName("logo_url");
                entity.Property(e => e.BackgroundUrl).HasMaxLength(200).HasColumnName("background_url");
                entity.Property(e => e.Accent).HasMaxLength(7).HasColumnName("accent");
                entity.Property(e => e.Links).HasColumnType("jsonb").HasColumnName("links");
                entity.Property(e => e.Sponsors).HasColumnType("jsonb").HasColumnName("sponsors");
                entity.Property(e => e.Status).HasMaxLength(10).HasColumnName("status");
                entity.Property(e => e.Visibility).HasMaxLength(10).HasColumnName("visibility");
                entity.Property(e => e.MaxPlayers).HasColumnName("max_players");
                entity.Property(e => e.StartsAt).HasColumnName("starts_at");
                entity.Property(e => e.EndsAt).HasColumnName("ends_at");
                entity.Property(e => e.McVersion).HasMaxLength(20).HasColumnName("mc_version");
                entity.Property(e => e.Loader).HasMaxLength(10).HasColumnName("loader");
                entity.Property(e => e.PackProjectId).HasMaxLength(20).HasColumnName("pack_project_id");
                entity.Property(e => e.PackVersionId).HasMaxLength(20).HasColumnName("pack_version_id");
                entity.Property(e => e.PackTitle).HasMaxLength(120).HasColumnName("pack_title");
                entity.Property(e => e.PackVersionName).HasMaxLength(120).HasColumnName("pack_version_name");
                entity.Property(e => e.OwnPackId).HasColumnName("own_pack_id");
                entity.Property(e => e.ServerAddress).HasMaxLength(260).HasColumnName("server_address");
                entity.Property(e => e.Rules).HasMaxLength(3000).HasColumnName("rules");
                entity.Property(e => e.Question).HasMaxLength(200).HasColumnName("question");
                entity.Property(e => e.Entry).HasColumnName("entry").HasColumnType("jsonb");
                entity.Property(e => e.GateMessages).HasColumnName("gate_messages").HasColumnType("jsonb");
                entity.Property(e => e.GameLook).HasColumnName("game_look").HasColumnType("jsonb");
                entity.Property(e => e.PublicPlayers).HasColumnName("public_players");
                entity.Property(e => e.LivesAt).HasColumnName("lives_at");
                entity.Property(e => e.LivesSent).HasColumnName("lives_sent");
                entity.Property(e => e.Notices).HasColumnName("notices").HasColumnType("jsonb");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            });

            modelBuilder.Entity<GameSeriesMember>(entity =>
            {
                entity.ToTable("game_series_members");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.SeriesId).HasColumnName("series_id");
                entity.Property(e => e.PersonId).HasColumnName("person_id");
                entity.Property(e => e.Platform).HasMaxLength(10).HasColumnName("platform");
                entity.Property(e => e.Login).HasMaxLength(100).HasColumnName("login");
                entity.Property(e => e.DisplayName).HasMaxLength(100).HasColumnName("display_name");
                entity.Property(e => e.McUuid).HasMaxLength(32).HasColumnName("mc_uuid");
                entity.Property(e => e.McName).HasMaxLength(16).HasColumnName("mc_name");
                entity.Property(e => e.Answer).HasMaxLength(300).HasColumnName("answer");
                entity.Property(e => e.NeedsCheck).HasColumnName("needs_check");
                entity.Property(e => e.Status).HasMaxLength(10).HasColumnName("status");
                entity.Property(e => e.RequestedAt).HasColumnName("requested_at");
                entity.Property(e => e.DecidedAt).HasColumnName("decided_at");
                entity.Property(e => e.DecidedBy).HasColumnName("decided_by");
                entity.Property(e => e.Lives).HasColumnName("lives");
                entity.Property(e => e.Deaths).HasColumnName("deaths");
                entity.Property(e => e.OutSince).HasColumnName("out_since");
                entity.Property(e => e.Recovered).HasColumnName("recovered");
                entity.Property(e => e.HideChannel).HasColumnName("hide_channel");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            });

            modelBuilder.Entity<GameSeriesBlock>(entity =>
            {
                entity.ToTable("game_series_blocks");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.SeriesId).HasColumnName("series_id");
                entity.Property(e => e.PersonId).HasColumnName("person_id");
                entity.Property(e => e.Login).HasMaxLength(100).HasColumnName("login");
                entity.Property(e => e.McUuid).HasMaxLength(32).HasColumnName("mc_uuid");
                entity.Property(e => e.McName).HasMaxLength(16).HasColumnName("mc_name");
                entity.Property(e => e.Note).HasMaxLength(200).HasColumnName("note");
                entity.Property(e => e.CreatedBy).HasColumnName("created_by");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            });

            modelBuilder.Entity<GameSeriesNews>(entity =>
            {
                entity.ToTable("game_series_news");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.SeriesId).HasColumnName("series_id");
                entity.Property(e => e.Title).HasMaxLength(80).HasColumnName("title");
                entity.Property(e => e.Body).HasMaxLength(1500).HasColumnName("body");
                entity.Property(e => e.ImageUrl).HasMaxLength(200).HasColumnName("image_url");
                entity.Property(e => e.Pinned).HasColumnName("pinned");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            });

            modelBuilder.Entity<GameSeriesEvent>(entity =>
            {
                entity.ToTable("game_series_events");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.SeriesId).HasColumnName("series_id");
                entity.Property(e => e.Title).HasMaxLength(80).HasColumnName("title");
                entity.Property(e => e.Note).HasMaxLength(300).HasColumnName("note");
                entity.Property(e => e.LocalStart).HasColumnType("timestamp without time zone").HasColumnName("local_start");
                entity.Property(e => e.TimeZone).HasMaxLength(64).HasColumnName("time_zone");
                entity.Property(e => e.Minutes).HasColumnName("minutes");
                entity.Property(e => e.Weekly).HasColumnName("weekly");
                entity.Property(e => e.UntilDay).HasColumnName("until_day");
                entity.Property(e => e.Changes).HasColumnType("jsonb").HasColumnName("changes");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            });

            modelBuilder.Entity<GameSeriesNotice>(entity =>
            {
                entity.ToTable("game_series_notices");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.SeriesId).HasColumnName("series_id");
                entity.Property(e => e.Target).HasMaxLength(10).HasColumnName("target");
                entity.Property(e => e.Kind).HasMaxLength(10).HasColumnName("kind");
                entity.Property(e => e.RefKey).HasMaxLength(80).HasColumnName("ref_key");
                entity.Property(e => e.Was).HasMaxLength(40).HasColumnName("was");
                entity.Property(e => e.Title).HasMaxLength(80).HasColumnName("title");
                entity.Property(e => e.State).HasMaxLength(10).HasColumnName("state");
                entity.Property(e => e.Error).HasMaxLength(30).HasColumnName("error");
                entity.Property(e => e.DueAt).HasColumnName("due_at");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.DoneAt).HasColumnName("done_at");
            });

            modelBuilder.Entity<GameSeriesPack>(entity =>
            {
                entity.ToTable("game_series_packs");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.SeriesId).HasColumnName("series_id");
                entity.Property(e => e.Number).HasColumnName("number");
                entity.Property(e => e.Name).HasMaxLength(80).HasColumnName("name");
                entity.Property(e => e.Note).HasMaxLength(500).HasColumnName("note");
                entity.Property(e => e.McVersion).HasMaxLength(20).HasColumnName("mc_version");
                entity.Property(e => e.Loader).HasMaxLength(10).HasColumnName("loader");
                entity.Property(e => e.LoaderVersion).HasMaxLength(40).HasColumnName("loader_version");
                entity.Property(e => e.File).HasMaxLength(60).HasColumnName("file");
                entity.Property(e => e.Size).HasColumnName("size");
                entity.Property(e => e.Sha1).HasMaxLength(40).HasColumnName("sha1");
                entity.Property(e => e.Files).HasColumnType("jsonb").HasColumnName("files");
                entity.Property(e => e.Problems).HasColumnType("jsonb").HasColumnName("problems");
                entity.Property(e => e.Blocking).HasColumnName("blocking");
                entity.Property(e => e.UploadedBy).HasColumnName("uploaded_by");
                entity.Property(e => e.TestedAt).HasColumnName("tested_at");
                entity.Property(e => e.PublishedAt).HasColumnName("published_at");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            });

            modelBuilder.Entity<GameSeriesTemplate>(entity =>
            {
                entity.ToTable("game_series_templates");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.Name).HasMaxLength(40).HasColumnName("name");
                entity.Property(e => e.Design).HasColumnType("jsonb").HasColumnName("design");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            });

            modelBuilder.Entity<GameSeriesGate>(entity =>
            {
                entity.ToTable("game_series_gates");
                entity.HasKey(e => e.SeriesId);
                entity.Property(e => e.SeriesId).HasColumnName("series_id").ValueGeneratedNever();
                entity.Property(e => e.KeyHash).HasMaxLength(64).HasColumnName("key_hash");
                entity.Property(e => e.KeyHint).HasMaxLength(4).HasColumnName("key_hint");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.LastSeenAt).HasColumnName("last_seen_at");
                entity.Property(e => e.ModVersion).HasMaxLength(20).HasColumnName("mod_version");
                entity.Property(e => e.McVersion).HasMaxLength(20).HasColumnName("mc_version");
                entity.Property(e => e.Loader).HasMaxLength(10).HasColumnName("loader");
                entity.Property(e => e.Online).HasColumnName("online");
            });

            // Cola de jugadores (Add_PlayerQueue.sql)
            modelBuilder.Entity<PlayerQueueChannel>(entity =>
            {
                entity.ToTable("player_queue_channels");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.IsOpen).HasColumnName("is_open");
                entity.Property(e => e.ActiveModeId).HasColumnName("active_mode_id");
                entity.Property(e => e.MatchCounter).HasColumnName("match_counter");
                entity.Property(e => e.MissingRoles).HasColumnName("missing_roles").HasColumnType("jsonb");
                entity.Property(e => e.Settings).HasColumnName("settings").HasColumnType("jsonb");
                entity.Property(e => e.OpenedAt).HasColumnName("opened_at");
                entity.Property(e => e.TwitchRewardId).HasMaxLength(64).HasColumnName("twitch_reward_id");
                entity.Property(e => e.KickRewardId).HasMaxLength(64).HasColumnName("kick_reward_id");
                entity.Property(e => e.OverlayShowPromo).HasColumnName("overlay_show_promo");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            });

            modelBuilder.Entity<PlayerQueueDesign>(entity =>
            {
                entity.ToTable("player_queue_designs");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.Name).HasMaxLength(60).HasColumnName("name");
                entity.Property(e => e.IsActive).HasColumnName("is_active");
                entity.Property(e => e.Data).HasColumnName("data").HasColumnType("jsonb");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            });

            modelBuilder.Entity<PlayerQueueMode>(entity =>
            {
                entity.ToTable("player_queue_modes");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.Game).HasMaxLength(30).HasColumnName("game");
                entity.Property(e => e.TemplateKey).HasMaxLength(30).HasColumnName("template_key");
                entity.Property(e => e.Name).HasMaxLength(50).HasColumnName("name");
                entity.Property(e => e.Slots).HasColumnName("slots");
                entity.Property(e => e.UsesRoles).HasColumnName("uses_roles");
                entity.Property(e => e.Roles).HasColumnName("roles").HasColumnType("jsonb");
                entity.Property(e => e.AsksGameAccount).HasColumnName("asks_game_account");
                entity.Property(e => e.SortOrder).HasColumnName("sort_order");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            });

            modelBuilder.Entity<PlayerQueueEntry>(entity =>
            {
                entity.ToTable("player_queue_entries");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.Platform).HasMaxLength(10).HasColumnName("platform");
                entity.Property(e => e.PlatformUserId).HasMaxLength(64).HasColumnName("platform_user_id");
                entity.Property(e => e.Login).HasMaxLength(100).HasColumnName("login");
                entity.Property(e => e.DisplayName).HasMaxLength(100).HasColumnName("display_name");
                entity.Property(e => e.GameAccount).HasMaxLength(100).HasColumnName("game_account");
                entity.Property(e => e.Role).HasMaxLength(30).HasColumnName("role");
                entity.Property(e => e.Prioritized).HasColumnName("prioritized");
                entity.Property(e => e.Source).HasMaxLength(10).HasColumnName("source");
                entity.Property(e => e.RedemptionId).HasMaxLength(64).HasColumnName("redemption_id");
                entity.Property(e => e.RedemptionState).HasMaxLength(12).HasColumnName("redemption_state");
                entity.Property(e => e.RedemptionRewardId).HasMaxLength(64).HasColumnName("redemption_reward_id");
                entity.Property(e => e.RedemptionTries).HasColumnName("redemption_tries");
                entity.Property(e => e.Status).HasMaxLength(12).HasColumnName("status");
                entity.Property(e => e.SortKey).HasColumnName("sort_key");
                entity.Property(e => e.GamesThisTurn).HasColumnName("games_this_turn");
                entity.Property(e => e.MissedCalls).HasColumnName("missed_calls");
                entity.Property(e => e.JoinedAt).HasColumnName("joined_at");
                entity.Property(e => e.CalledAt).HasColumnName("called_at");
                entity.Property(e => e.CallDeadline).HasColumnName("call_deadline");
                entity.Property(e => e.StartedAt).HasColumnName("started_at");
                entity.Property(e => e.EndedAt).HasColumnName("ended_at");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            });

            modelBuilder.Entity<PlayerQueueProfile>(entity =>
            {
                entity.ToTable("player_queue_profiles");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.Platform).HasMaxLength(10).HasColumnName("platform");
                entity.Property(e => e.PlatformUserId).HasMaxLength(64).HasColumnName("platform_user_id");
                entity.Property(e => e.Game).HasMaxLength(30).HasColumnName("game");
                entity.Property(e => e.GameAccount).HasMaxLength(100).HasColumnName("game_account");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            });

            modelBuilder.Entity<PlayerQueuePlay>(entity =>
            {
                entity.ToTable("player_queue_plays");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelOwnerId).HasColumnName("channel_owner_id");
                entity.Property(e => e.Platform).HasMaxLength(10).HasColumnName("platform");
                entity.Property(e => e.PlatformUserId).HasMaxLength(64).HasColumnName("platform_user_id");
                entity.Property(e => e.Login).HasMaxLength(100).HasColumnName("login");
                entity.Property(e => e.DisplayName).HasMaxLength(100).HasColumnName("display_name");
                entity.Property(e => e.ModeName).HasMaxLength(50).HasColumnName("mode_name");
                entity.Property(e => e.MatchNumber).HasColumnName("match_number");
                entity.Property(e => e.PlayedAt).HasColumnName("played_at");
            });

            modelBuilder.Entity<TwitchLeadModeratorSeen>(entity =>
            {
                entity.ToTable("twitch_lead_moderators_seen");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.BroadcasterTwitchId).HasMaxLength(64).HasColumnName("broadcaster_twitch_id");
                entity.Property(e => e.UserTwitchId).HasMaxLength(64).HasColumnName("user_twitch_id");
                entity.Property(e => e.LastSeenAt).HasColumnName("last_seen_at");
            });

            modelBuilder.Entity<ViewerRoleChannel>(entity =>
            {
                entity.ToTable("viewer_role_channels");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Platform).HasMaxLength(10).HasColumnName("platform");
                entity.Property(e => e.BroadcasterId).HasMaxLength(64).HasColumnName("broadcaster_id");
                entity.Property(e => e.OwnerUserId).HasColumnName("owner_user_id");
                entity.Property(e => e.Enabled).HasColumnName("enabled");
                entity.Property(e => e.SubsStatus).HasMaxLength(20).HasColumnName("subs_status");
                entity.Property(e => e.SubsSyncedAt).HasColumnName("subs_synced_at");
                entity.Property(e => e.SubsCount).HasColumnName("subs_count");
                entity.Property(e => e.VipsStatus).HasMaxLength(20).HasColumnName("vips_status");
                entity.Property(e => e.VipsSyncedAt).HasColumnName("vips_synced_at");
                entity.Property(e => e.VipsCount).HasColumnName("vips_count");
                entity.Property(e => e.ModsStatus).HasMaxLength(20).HasColumnName("mods_status");
                entity.Property(e => e.ModsSyncedAt).HasColumnName("mods_synced_at");
                entity.Property(e => e.ModsCount).HasColumnName("mods_count");
                entity.Property(e => e.EventsStatus).HasMaxLength(20).HasColumnName("events_status");
                entity.Property(e => e.EventsMissing).HasMaxLength(300).HasColumnName("events_missing");
                entity.Property(e => e.EventsCheckedAt).HasColumnName("events_checked_at");
                entity.Property(e => e.LastError).HasMaxLength(300).HasColumnName("last_error");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            });

            modelBuilder.Entity<ViewerRoleEntry>(entity =>
            {
                entity.ToTable("viewer_roles");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Platform).HasMaxLength(10).HasColumnName("platform");
                entity.Property(e => e.BroadcasterId).HasMaxLength(64).HasColumnName("broadcaster_id");
                entity.Property(e => e.UserId).HasMaxLength(64).HasColumnName("user_id");
                entity.Property(e => e.UserLogin).HasMaxLength(100).HasColumnName("user_login");
                entity.Property(e => e.SubTier).HasColumnName("sub_tier");
                entity.Property(e => e.SubIsGift).HasColumnName("sub_is_gift");
                entity.Property(e => e.SubSource).HasMaxLength(10).HasColumnName("sub_source");
                entity.Property(e => e.SubAt).HasColumnName("sub_at");
                entity.Property(e => e.IsVip).HasColumnName("is_vip");
                entity.Property(e => e.VipSource).HasMaxLength(10).HasColumnName("vip_source");
                entity.Property(e => e.VipAt).HasColumnName("vip_at");
                entity.Property(e => e.IsMod).HasColumnName("is_mod");
                entity.Property(e => e.ModSource).HasMaxLength(10).HasColumnName("mod_source");
                entity.Property(e => e.ModAt).HasColumnName("mod_at");
                entity.Property(e => e.IsLeadMod).HasColumnName("is_lead_mod");
                entity.Property(e => e.LeadAt).HasColumnName("lead_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            });

            // TipsConfig Configuration
            modelBuilder.Entity<TipsConfig>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.UserId).IsRequired().HasColumnName("user_id");
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.IsEnabled).IsRequired().HasColumnName("is_enabled");
                entity.Property(e => e.PayPalEmail).HasMaxLength(2000).HasColumnName("paypal_email");
                if (encConverter != null) { entity.Property(e => e.PayPalEmail).HasConversion(encConverter); }
                entity.Property(e => e.PayPalConnected).IsRequired().HasColumnName("paypal_connected");
                entity.Property(e => e.Currency).IsRequired().HasMaxLength(10).HasColumnName("currency");
                entity.Property(e => e.MinAmount).IsRequired().HasColumnName("min_amount");
                entity.Property(e => e.MaxAmount).IsRequired().HasColumnName("max_amount");
                entity.Property(e => e.SuggestedAmounts).IsRequired().HasMaxLength(100).HasColumnName("suggested_amounts");
                entity.Property(e => e.PageTitle).IsRequired().HasMaxLength(200).HasColumnName("page_title");
                entity.Property(e => e.PageDescription).HasMaxLength(1000).HasColumnName("page_description");
                entity.Property(e => e.PageAccentColor).IsRequired().HasMaxLength(50).HasColumnName("page_accent_color");
                entity.Property(e => e.PageBackgroundImage).HasMaxLength(500).HasColumnName("page_background_image");
                entity.Property(e => e.AlertConfig).IsRequired().HasColumnName("alert_config").HasColumnType("jsonb");
                entity.Property(e => e.TimerIntegrationEnabled).IsRequired().HasColumnName("timer_integration_enabled");
                entity.Property(e => e.SecondsPerCurrency).IsRequired().HasColumnName("seconds_per_currency");
                entity.Property(e => e.TimeUnit).IsRequired().HasMaxLength(20).HasColumnName("time_unit").HasDefaultValue("seconds");
                entity.Property(e => e.MaxMessageLength).IsRequired().HasColumnName("max_message_length");
                entity.Property(e => e.CooldownSeconds).IsRequired().HasColumnName("cooldown_seconds");
                entity.Property(e => e.BadWordsFilter).IsRequired().HasColumnName("bad_words_filter");
                entity.Property(e => e.RequireMessage).IsRequired().HasColumnName("require_message");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).IsRequired().HasColumnName("updated_at");

                entity.HasIndex(e => e.ChannelName).IsUnique().HasDatabaseName("idx_tips_config_channel");
                entity.HasIndex(e => e.UserId).HasDatabaseName("idx_tips_config_user");

                entity.HasOne(e => e.User)
                    .WithMany()
                    .HasForeignKey(e => e.UserId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.ToTable("tips_configs");
            });

            // TipHistory Configuration
            modelBuilder.Entity<TipHistory>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.ChannelName).IsRequired().HasMaxLength(100).HasColumnName("channel_name");
                entity.Property(e => e.DonorName).IsRequired().HasMaxLength(100).HasColumnName("donor_name");
                entity.Property(e => e.DonorEmail).HasMaxLength(255).HasColumnName("donor_email");
                entity.Property(e => e.Amount).IsRequired().HasColumnName("amount");
                entity.Property(e => e.Currency).IsRequired().HasMaxLength(10).HasColumnName("currency");
                entity.Property(e => e.Message).HasMaxLength(500).HasColumnName("message");
                entity.Property(e => e.PayPalTransactionId).HasMaxLength(100).HasColumnName("paypal_transaction_id");
                entity.Property(e => e.PaymentProvider).HasMaxLength(20).HasColumnName("payment_provider");
                entity.Property(e => e.Status).IsRequired().HasMaxLength(50).HasColumnName("status");
                entity.Property(e => e.TimeAdded).IsRequired().HasColumnName("time_added");
                entity.Property(e => e.AlertShown).IsRequired().HasColumnName("alert_shown");
                entity.Property(e => e.DonatedAt).IsRequired().HasColumnName("donated_at");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");

                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_tips_history_channel");
                entity.HasIndex(e => e.DonatedAt).HasDatabaseName("idx_tips_history_date");
                entity.HasIndex(e => new { e.ChannelName, e.DonatedAt }).HasDatabaseName("idx_tips_history_channel_date");
                entity.HasIndex(e => e.PayPalTransactionId).HasDatabaseName("idx_tips_history_transaction");

                entity.ToTable("tips_history");
            });

            // ═══════════════════════════════════════════════════════════════════
            // OAuth2 System Configurations
            // ═══════════════════════════════════════════════════════════════════

            // OAuthApplication Configuration
            modelBuilder.Entity<OAuthApplication>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.OwnerId).IsRequired().HasColumnName("owner_id");
                entity.Property(e => e.Name).IsRequired().HasMaxLength(100).HasColumnName("name");
                entity.Property(e => e.Description).HasMaxLength(1000).HasColumnName("description");
                entity.Property(e => e.ClientId).IsRequired().HasMaxLength(50).HasColumnName("client_id");
                entity.Property(e => e.ClientSecretHash).IsRequired().HasMaxLength(255).HasColumnName("client_secret_hash");
                entity.Property(e => e.RedirectUris).IsRequired().HasColumnName("redirect_uris");
                entity.Property(e => e.Scopes).IsRequired().HasColumnName("scopes");
                entity.Property(e => e.IconUrl).HasMaxLength(500).HasColumnName("icon_url");
                entity.Property(e => e.WebsiteUrl).HasMaxLength(500).HasColumnName("website_url");
                entity.Property(e => e.IsActive).IsRequired().HasDefaultValue(true).HasColumnName("is_active");
                entity.Property(e => e.IsVerified).IsRequired().HasDefaultValue(false).HasColumnName("is_verified");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

                entity.HasIndex(e => e.ClientId).IsUnique().HasDatabaseName("idx_oauth_apps_client_id");
                entity.HasIndex(e => e.OwnerId).HasDatabaseName("idx_oauth_apps_owner");

                entity.HasOne(e => e.Owner)
                    .WithMany()
                    .HasForeignKey(e => e.OwnerId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.ToTable("oauth_applications");
            });

            // OAuthAuthorizationCode Configuration
            modelBuilder.Entity<OAuthAuthorizationCode>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Code).IsRequired().HasMaxLength(64).HasColumnName("code");
                entity.Property(e => e.ApplicationId).IsRequired().HasColumnName("application_id");
                entity.Property(e => e.UserId).IsRequired().HasColumnName("user_id");
                entity.Property(e => e.Scopes).IsRequired().HasColumnName("scopes");
                entity.Property(e => e.RedirectUri).IsRequired().HasMaxLength(500).HasColumnName("redirect_uri");
                entity.Property(e => e.CodeChallenge).HasMaxLength(128).HasColumnName("code_challenge");
                entity.Property(e => e.CodeChallengeMethod).HasMaxLength(10).HasColumnName("code_challenge_method");
                entity.Property(e => e.State).HasMaxLength(128).HasColumnName("state");
                entity.Property(e => e.ExpiresAt).IsRequired().HasColumnName("expires_at");
                entity.Property(e => e.Used).IsRequired().HasDefaultValue(false).HasColumnName("used");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");

                entity.HasIndex(e => e.Code).IsUnique().HasDatabaseName("idx_oauth_codes_code");
                entity.HasIndex(e => e.ExpiresAt).HasDatabaseName("idx_oauth_codes_expires");

                entity.HasOne(e => e.Application)
                    .WithMany(a => a.AuthorizationCodes)
                    .HasForeignKey(e => e.ApplicationId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(e => e.User)
                    .WithMany()
                    .HasForeignKey(e => e.UserId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.ToTable("oauth_authorization_codes");
            });

            // OAuthAccessToken Configuration
            modelBuilder.Entity<OAuthAccessToken>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Token).IsRequired().HasMaxLength(64).HasColumnName("token");
                entity.Property(e => e.ApplicationId).IsRequired().HasColumnName("application_id");
                entity.Property(e => e.UserId).IsRequired().HasColumnName("user_id");
                entity.Property(e => e.Scopes).IsRequired().HasColumnName("scopes");
                entity.Property(e => e.ExpiresAt).IsRequired().HasColumnName("expires_at");
                entity.Property(e => e.Revoked).IsRequired().HasDefaultValue(false).HasColumnName("revoked");
                entity.Property(e => e.RevokedReason).HasMaxLength(255).HasColumnName("revoked_reason");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.IpAddress).HasMaxLength(45).HasColumnName("ip_address");
                entity.Property(e => e.UserAgent).HasMaxLength(500).HasColumnName("user_agent");

                entity.HasIndex(e => e.Token).IsUnique().HasDatabaseName("idx_oauth_tokens_token");
                entity.HasIndex(e => e.UserId).HasDatabaseName("idx_oauth_tokens_user");
                entity.HasIndex(e => e.ApplicationId).HasDatabaseName("idx_oauth_tokens_app");

                entity.HasOne(e => e.Application)
                    .WithMany(a => a.AccessTokens)
                    .HasForeignKey(e => e.ApplicationId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(e => e.User)
                    .WithMany()
                    .HasForeignKey(e => e.UserId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.ToTable("oauth_access_tokens");
            });

            // OAuthRefreshToken Configuration
            modelBuilder.Entity<OAuthRefreshToken>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Token).IsRequired().HasMaxLength(64).HasColumnName("token");
                entity.Property(e => e.AccessTokenId).IsRequired().HasColumnName("access_token_id");
                entity.Property(e => e.ExpiresAt).IsRequired().HasColumnName("expires_at");
                entity.Property(e => e.Revoked).IsRequired().HasDefaultValue(false).HasColumnName("revoked");
                entity.Property(e => e.CreatedAt).IsRequired().HasColumnName("created_at");
                entity.Property(e => e.UsedAt).HasColumnName("used_at");

                entity.HasIndex(e => e.Token).IsUnique().HasDatabaseName("idx_oauth_refresh_token");
                entity.HasIndex(e => e.AccessTokenId).HasDatabaseName("idx_oauth_refresh_access");

                entity.HasOne(e => e.AccessToken)
                    .WithMany()
                    .HasForeignKey(e => e.AccessTokenId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.ToTable("oauth_refresh_tokens");
            });

            // Supporters System
            modelBuilder.Entity<DiscountCode>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Code).IsRequired().HasMaxLength(50).HasColumnName("code");
                entity.Property(e => e.DiscountType).IsRequired().HasMaxLength(10).HasColumnName("discount_type");
                entity.Property(e => e.DiscountValue).HasColumnType("decimal(10,2)").HasColumnName("discount_value");
                entity.Property(e => e.AppliesTo).HasMaxLength(20).HasColumnName("applies_to");
                entity.Property(e => e.MaxUses).HasColumnName("max_uses");
                entity.Property(e => e.UsedCount).HasDefaultValue(0).HasColumnName("used_count");
                entity.Property(e => e.ExpiresAt).HasColumnName("expires_at");
                entity.Property(e => e.Active).HasDefaultValue(true).HasColumnName("active");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.HasIndex(e => e.Code).IsUnique().HasDatabaseName("idx_discount_codes_code");
                entity.ToTable("discount_codes");
            });

            // Encrypt Spotify tokens in NowPlayingConfigs
            if (encConverter != null)
            {
                modelBuilder.Entity<NowPlayingConfig>(entity =>
                {
                    entity.Property(e => e.SpotifyAccessToken).HasConversion(encConverter);
                    entity.Property(e => e.SpotifyRefreshToken).HasConversion(encConverter);
                });
            }

            // Supporter Payments
            modelBuilder.Entity<SupporterPayment>(entity =>
            {
                entity.HasIndex(e => e.UserId).HasDatabaseName("idx_supporter_payments_user");
                entity.HasIndex(e => e.CapturedAt).HasDatabaseName("idx_supporter_payments_captured");
            });

            // User Subscription Tiers
            modelBuilder.Entity<UserSubscriptionTier>(entity =>
            {
                entity.HasIndex(e => e.UserId).IsUnique();
                entity.HasIndex(e => e.Tier).HasDatabaseName("idx_user_tier");
                entity.HasIndex(e => e.TierExpiresAt).HasDatabaseName("idx_tier_expires");
                entity.HasIndex(e => e.Source).HasDatabaseName("idx_tier_source");
                entity.HasOne(e => e.User).WithOne().HasForeignKey<UserSubscriptionTier>(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.GrantedByUser).WithMany().HasForeignKey(e => e.GrantedBy).OnDelete(DeleteBehavior.SetNull);
            });

            // Tier Features
            modelBuilder.Entity<TierFeature>(entity =>
            {
                entity.HasIndex(e => e.Tier).HasDatabaseName("idx_tier_feature_tier");
                entity.HasIndex(e => e.FeatureKey).HasDatabaseName("idx_tier_feature_key");
                entity.HasIndex(e => new { e.Tier, e.FeatureKey }).IsUnique();
            });

            // Tier History
            modelBuilder.Entity<TierHistory>(entity =>
            {
                entity.HasIndex(e => e.UserId).HasDatabaseName("idx_tier_history_user");
                entity.HasIndex(e => e.ChangedAt).HasDatabaseName("idx_tier_history_date");
                entity.HasOne(e => e.User).WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.ChangedByUser).WithMany().HasForeignKey(e => e.ChangedBy).OnDelete(DeleteBehavior.SetNull);
            });

            // ========================================================================
            // GACHA SYSTEM
            // ========================================================================

            modelBuilder.Entity<GachaItem>(entity =>
            {
                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_gacha_items_channel");
                entity.HasIndex(e => new { e.ChannelName, e.Rarity }).HasDatabaseName("idx_gacha_items_channel_rarity");
            });

            modelBuilder.Entity<GachaParticipant>(entity =>
            {
                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_gacha_participants_channel");
                entity.HasIndex(e => new { e.ChannelName, e.Name }).IsUnique().HasDatabaseName("uq_gacha_participant_channel_name");
            });

            modelBuilder.Entity<GachaInventory>(entity =>
            {
                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_gacha_inventory_channel");
                entity.HasIndex(e => e.ParticipantId).HasDatabaseName("idx_gacha_inventory_participant");
                entity.HasIndex(e => e.ItemId).HasDatabaseName("idx_gacha_inventory_item");
                entity.HasOne(e => e.Participant).WithMany().HasForeignKey(e => e.ParticipantId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.Item).WithMany().HasForeignKey(e => e.ItemId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<GachaRarityConfig>(entity =>
            {
                entity.HasIndex(e => new { e.ChannelName, e.Rarity }).IsUnique().HasDatabaseName("uq_gacha_rarity_channel");
            });

            modelBuilder.Entity<GachaItemRestriction>(entity =>
            {
                entity.HasIndex(e => new { e.ChannelName, e.ItemId }).IsUnique().HasDatabaseName("uq_gacha_restriction_channel_item");
                entity.HasOne(e => e.Item).WithMany().HasForeignKey(e => e.ItemId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<GachaPreference>(entity =>
            {
                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_gacha_preferences_channel");
                entity.HasIndex(e => new { e.ChannelName, e.ItemId, e.ParticipantId }).IsUnique().HasDatabaseName("uq_gacha_preference_channel_item_participant");
                entity.HasOne(e => e.Item).WithMany().HasForeignKey(e => e.ItemId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.Participant).WithMany().HasForeignKey(e => e.ParticipantId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<GachaRarityRestriction>(entity =>
            {
                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_gacha_rarity_restrictions_channel");
                entity.HasOne(e => e.Item).WithMany().HasForeignKey(e => e.ItemId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.Participant).WithMany().HasForeignKey(e => e.ParticipantId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<GachaBanner>(entity =>
            {
                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_gacha_banners_channel");
            });

            modelBuilder.Entity<GachaOverlayConfig>(entity =>
            {
                entity.HasIndex(e => e.ChannelName).IsUnique().HasDatabaseName("uq_gacha_overlay_channel");
            });

            modelBuilder.Entity<GachaSoundConfig>(entity =>
            {
                entity.HasIndex(e => e.ChannelName).IsUnique().HasDatabaseName("uq_gacha_sound_config_channel");
            });

            modelBuilder.Entity<GachaPullLog>(entity =>
            {
                entity.HasIndex(e => e.ChannelName).HasDatabaseName("idx_gacha_pull_logs_channel");
                entity.HasIndex(e => e.ParticipantId).HasDatabaseName("idx_gacha_pull_logs_participant");
                entity.HasIndex(e => e.OccurredAt).HasDatabaseName("idx_gacha_pull_logs_date");
                entity.HasOne(e => e.Participant).WithMany().HasForeignKey(e => e.ParticipantId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.Item).WithMany().HasForeignKey(e => e.ItemId).IsRequired(false).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<GachaIntegrationConfig>(entity =>
            {
                entity.HasIndex(e => e.ChannelName).IsUnique().HasDatabaseName("uq_gacha_integration_channel");
            });

            modelBuilder.Entity<GachaViewerSettings>(entity =>
            {
                entity.HasIndex(e => e.UserId).IsUnique().HasDatabaseName("uq_gacha_viewer_user");
                entity.HasIndex(e => e.TwitchUsername).HasDatabaseName("idx_gacha_viewer_twitch");
                entity.HasOne(e => e.User).WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<GachaAchievement>(entity =>
            {
                entity.HasIndex(e => new { e.ChannelName, e.Code }).IsUnique().HasDatabaseName("uq_gacha_achievement_channel_code");
            });

            modelBuilder.Entity<GachaUserAchievement>(entity =>
            {
                entity.HasIndex(e => new { e.ParticipantId, e.AchievementId }).IsUnique().HasDatabaseName("uq_gacha_user_achievement");
                entity.HasOne(e => e.Participant).WithMany().HasForeignKey(e => e.ParticipantId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.Achievement).WithMany().HasForeignKey(e => e.AchievementId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<GachaShowcase>(entity =>
            {
                entity.HasIndex(e => e.ParticipantId).HasDatabaseName("idx_gacha_showcase_participant");
                entity.HasOne(e => e.Participant).WithMany().HasForeignKey(e => e.ParticipantId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.Item).WithMany().HasForeignKey(e => e.ItemId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<GachaWishlist>(entity =>
            {
                entity.HasIndex(e => new { e.ParticipantId, e.ItemId }).IsUnique().HasDatabaseName("uq_gacha_wishlist");
                entity.HasOne(e => e.Participant).WithMany().HasForeignKey(e => e.ParticipantId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.Item).WithMany().HasForeignKey(e => e.ItemId).OnDelete(DeleteBehavior.Cascade);
            });

            // ─── Email Campaign System ───────────────────────────────────────────────
            modelBuilder.Entity<EmailTemplate>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Name).IsRequired().HasMaxLength(200).HasColumnName("name");
                entity.Property(e => e.Subject).IsRequired().HasMaxLength(500).HasColumnName("subject");
                entity.Property(e => e.HtmlContent).HasColumnName("html_content");
                entity.Property(e => e.DesignJson).HasColumnName("design_json");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
                entity.ToTable("email_templates");
            });

            modelBuilder.Entity<EmailCampaign>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.TemplateId).HasColumnName("template_id");
                entity.Property(e => e.Name).IsRequired().HasMaxLength(200).HasColumnName("name");
                entity.Property(e => e.RecipientsFilter).HasColumnName("recipients_filter");
                entity.Property(e => e.Status).IsRequired().HasMaxLength(50).HasColumnName("status");
                entity.Property(e => e.TotalSent).HasColumnName("total_sent");
                entity.Property(e => e.TotalFailed).HasColumnName("total_failed");
                entity.Property(e => e.SentAt).HasColumnName("sent_at");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.HasOne(e => e.Template).WithMany().HasForeignKey(e => e.TemplateId).OnDelete(DeleteBehavior.Restrict);
                entity.HasIndex(e => e.TemplateId).HasDatabaseName("idx_email_campaigns_template");
                entity.ToTable("email_campaigns");
            });

            modelBuilder.Entity<EmailLog>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.CampaignId).HasColumnName("campaign_id");
                entity.Property(e => e.RecipientEmail).IsRequired().HasMaxLength(255).HasColumnName("recipient_email");
                entity.Property(e => e.RecipientUserId).HasColumnName("recipient_user_id");
                entity.Property(e => e.Status).IsRequired().HasMaxLength(50).HasColumnName("status");
                entity.Property(e => e.SentAt).HasColumnName("sent_at");
                entity.Property(e => e.ResendId).HasMaxLength(100).HasColumnName("resend_id");
                entity.Property(e => e.ErrorMessage).HasMaxLength(1000).HasColumnName("error_message");
                entity.HasOne(e => e.Campaign).WithMany().HasForeignKey(e => e.CampaignId).OnDelete(DeleteBehavior.Cascade);
                entity.HasIndex(e => e.CampaignId).HasDatabaseName("idx_email_logs_campaign");
                entity.HasIndex(e => e.RecipientUserId).HasDatabaseName("idx_email_logs_recipient");
                entity.ToTable("email_logs");
            });

            // ─── Torneos (Milestone 0) ────────────────────────────────────────────────
            modelBuilder.Entity<TournamentEdition>(entity =>
            {
                entity.HasIndex(e => new { e.ChannelOwnerId, e.Slug }).IsUnique().HasDatabaseName("uq_tournament_editions_channel_slug");
                entity.HasIndex(e => e.ChannelOwnerId).HasDatabaseName("idx_tournament_editions_channel");
            });

            modelBuilder.Entity<TournamentParticipant>(entity =>
            {
                entity.HasIndex(e => new { e.TournamentEditionId, e.RiotPuuid }).IsUnique().HasDatabaseName("uq_tournament_participants_edition_puuid");
                entity.HasIndex(e => new { e.TournamentEditionId, e.AccountId }).IsUnique()
                    .HasFilter("account_id IS NOT NULL")
                    .HasDatabaseName("uq_tournament_participants_edition_account");
                entity.HasIndex(e => e.DiscordUserId).HasDatabaseName("idx_tournament_participants_discord");
            });

            modelBuilder.Entity<TournamentLpSnapshot>(entity =>
            {
                entity.HasIndex(e => new { e.TournamentParticipantId, e.RiotMatchId }).IsUnique().HasDatabaseName("uq_tournament_lp_snapshots_participant_match");
                entity.HasIndex(e => new { e.TournamentParticipantId, e.OccurredAt }).HasDatabaseName("idx_tournament_lp_snapshots_participant");
            });

            modelBuilder.Entity<TournamentRiotConfig>(entity =>
            {
                entity.HasIndex(e => e.ChannelOwnerId).IsUnique().HasDatabaseName("uq_tournament_riot_configs_channel");
                // La Riot API key la trae cada tenant — se cifra igual que los tokens OAuth
                // ya existentes, ver .dev/torneos/03-riot-api-integracion.md #1.
                if (encConverter != null) { entity.Property(e => e.ApiKey).HasConversion(encConverter); }
            });

            // ─── Torneos: motor Blue Shell / Aegis (Milestone 1) ──────────────────────
            modelBuilder.Entity<TournamentPunishmentType>(entity =>
            {
                entity.HasIndex(e => e.TournamentEditionId).HasDatabaseName("idx_tournament_punishment_types_edition");
            });

            modelBuilder.Entity<TournamentShellTrigger>(entity =>
            {
                entity.HasIndex(e => new { e.TournamentEditionId, e.IsActive }).HasDatabaseName("idx_tournament_shell_triggers_edition");
            });

            modelBuilder.Entity<TournamentBlueShellRules>(entity =>
            {
                entity.HasIndex(e => e.TournamentEditionId).IsUnique().HasDatabaseName("uq_tournament_blue_shell_rules_edition");
                entity.Property(e => e.CooldownByRank).HasColumnType("jsonb");
                entity.Property(e => e.ReverseChanceByRank).HasColumnType("jsonb");
            });

            modelBuilder.Entity<TournamentFortniteConfig>(entity =>
            {
                entity.HasIndex(e => e.TournamentEditionId).IsUnique();
                entity.Property(e => e.PlacementPoints).HasColumnType("jsonb");
            });

            modelBuilder.Entity<TournamentFortniteGroupTeam>(entity =>
            {
                entity.HasIndex(e => new { e.GroupId, e.TeamId }).IsUnique();
            });

            modelBuilder.Entity<TournamentFortniteReport>(entity =>
            {
                entity.HasIndex(e => new { e.GameId, e.ParticipantId }).IsUnique();
            });

            modelBuilder.Entity<TournamentFortniteResult>(entity =>
            {
                entity.HasIndex(e => new { e.GameId, e.TeamId }).IsUnique();
            });

            modelBuilder.Entity<TournamentFortniteResultAudit>(entity =>
            {
                entity.Property(e => e.BeforeJson).HasColumnType("jsonb");
                entity.Property(e => e.AfterJson).HasColumnType("jsonb");
            });

            modelBuilder.Entity<TournamentFortniteSessionCheckin>(entity =>
            {
                entity.HasIndex(e => new { e.SessionId, e.ParticipantId }).IsUnique();
            });

            modelBuilder.Entity<TournamentFortniteGame>(entity =>
            {
                entity.HasIndex(e => new { e.SessionId, e.GameNumber }).IsUnique();
            });

            modelBuilder.Entity<TournamentWinCondition>(entity =>
            {
                entity.HasIndex(e => new { e.TournamentEditionId, e.IsActive }).HasDatabaseName("idx_tournament_win_conditions_edition");
            });

            modelBuilder.Entity<TournamentShellInventory>(entity =>
            {
                entity.HasIndex(e => e.TournamentParticipantId).IsUnique().HasDatabaseName("uq_tournament_shell_inventories_participant");
            });

            modelBuilder.Entity<TournamentShellEvent>(entity =>
            {
                entity.HasIndex(e => new { e.TournamentEditionId, e.CreatedAt }).HasDatabaseName("idx_tournament_shell_events_edition");
                entity.HasIndex(e => e.SourceParticipantId).HasDatabaseName("idx_tournament_shell_events_source");
                entity.HasIndex(e => e.TargetParticipantId).HasDatabaseName("idx_tournament_shell_events_target");
            });

            modelBuilder.Entity<TournamentPrizeTier>(entity =>
            {
                entity.HasIndex(e => new { e.TournamentEditionId, e.SortOrder }).HasDatabaseName("idx_tournament_prize_tiers_edition");
            });

            modelBuilder.Entity<TournamentRuleDocument>(entity =>
            {
                entity.HasIndex(e => new { e.TournamentEditionId, e.Type }).IsUnique().HasDatabaseName("uq_tournament_rule_documents_edition_type");
            });

            modelBuilder.Entity<TournamentSponsor>(entity =>
            {
                entity.HasIndex(e => new { e.TournamentEditionId, e.Status }).HasDatabaseName("idx_tournament_sponsors_edition");
                entity.Property(e => e.Slots).HasColumnType("jsonb");
            });

            modelBuilder.Entity<TournamentOverlayConfig>(entity =>
            {
                entity.HasIndex(e => e.TournamentParticipantId).IsUnique().HasDatabaseName("uq_tournament_overlay_configs_participant");
                entity.HasIndex(e => e.Token).IsUnique().HasDatabaseName("uq_tournament_overlay_configs_token");
                entity.Property(e => e.EnabledWidgets).HasColumnType("jsonb");
            });

            modelBuilder.Entity<TournamentMatch>(entity =>
            {
                entity.HasIndex(e => new { e.TournamentEditionId, e.RoundNumber }).HasDatabaseName("idx_tournament_matches_edition");
            });

            modelBuilder.Entity<TournamentGame>(entity =>
            {
                entity.HasIndex(e => new { e.TournamentMatchId, e.GameNumber }).IsUnique().HasDatabaseName("uq_tournament_games_match_number");
            });

            modelBuilder.Entity<TournamentTeam>(entity =>
            {
                entity.HasIndex(e => e.JoinCode).IsUnique().HasFilter("join_code IS NOT NULL").HasDatabaseName("uq_tournament_teams_join_code");
            });

            // ========================================================================
            // RUEDA DE LA SUERTE
            // ========================================================================

            modelBuilder.Entity<Wheel>(entity =>
            {
                entity.HasIndex(e => e.ChannelId).HasDatabaseName("idx_wheels_channel");
                entity.HasIndex(e => new { e.ChannelId, e.Slug }).IsUnique().HasDatabaseName("uq_wheels_channel_slug");
                entity.HasOne(e => e.Channel).WithMany().HasForeignKey(e => e.ChannelId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<WheelSegment>(entity =>
            {
                entity.HasIndex(e => e.WheelId).HasDatabaseName("idx_wheel_segments_wheel");
                entity.HasIndex(e => new { e.WheelId, e.DisplayOrder }).HasDatabaseName("idx_wheel_segments_wheel_order");
                entity.HasOne(e => e.Wheel).WithMany().HasForeignKey(e => e.WheelId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<WheelWallet>(entity =>
            {
                entity.HasIndex(e => e.ChannelId).HasDatabaseName("idx_wheel_wallets_channel");
                entity.HasIndex(e => e.ViewerUserId).HasDatabaseName("idx_wheel_wallets_viewer");
                entity.HasIndex(e => new { e.ChannelId, e.ViewerLogin }).IsUnique().HasDatabaseName("uq_wheel_wallets_channel_viewer");
                entity.HasOne(e => e.Channel).WithMany().HasForeignKey(e => e.ChannelId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<WheelWalletSource>(entity =>
            {
                entity.HasIndex(e => e.WheelId).HasDatabaseName("idx_wheel_wallet_sources_wheel");
                entity.HasIndex(e => new { e.WheelId, e.Source }).IsUnique().HasDatabaseName("uq_wheel_wallet_sources");
                entity.HasOne(e => e.Wheel).WithMany().HasForeignKey(e => e.WheelId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<WheelSpin>(entity =>
            {
                entity.HasIndex(e => new { e.WheelId, e.CreatedAt }).HasDatabaseName("idx_wheel_spins_wheel");
                entity.HasIndex(e => e.SpinnerLogin).HasDatabaseName("idx_wheel_spins_spinner");
                entity.HasOne(e => e.Wheel).WithMany().HasForeignKey(e => e.WheelId).OnDelete(DeleteBehavior.Cascade);
                // Borrar un gajo no puede llevarse los giros que lo ganaron: el premio
                // real ya quedo copiado en result_prize.
                entity.HasOne(e => e.ResultSegment).WithMany().HasForeignKey(e => e.ResultSegmentId).OnDelete(DeleteBehavior.SetNull);
            });

            modelBuilder.Entity<WheelPendingDelivery>(entity =>
            {
                entity.HasIndex(e => new { e.WheelId, e.Status }).HasDatabaseName("idx_wheel_deliveries_wheel");
                entity.HasOne(e => e.Wheel).WithMany().HasForeignKey(e => e.WheelId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.Spin).WithMany().HasForeignKey(e => e.SpinId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<WheelRaffleEntry>(entity =>
            {
                entity.HasIndex(e => e.WheelId).HasDatabaseName("idx_wheel_raffle_entries_wheel");
                entity.HasIndex(e => new { e.WheelId, e.ViewerLogin }).IsUnique().HasDatabaseName("uq_wheel_raffle_entry");
                entity.HasOne(e => e.Wheel).WithMany().HasForeignKey(e => e.WheelId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<WheelRaffleConfig>(entity =>
            {
                entity.HasIndex(e => e.WheelId).IsUnique().HasDatabaseName("uq_wheel_raffle_configs_wheel");
                entity.HasOne(e => e.Wheel).WithMany().HasForeignKey(e => e.WheelId).OnDelete(DeleteBehavior.Cascade);
            });

            // Game Overlays — los [Column] ya estan en los modelos; aca solo indices/uniques.
            modelBuilder.Entity<Decatron.Core.Models.GameOverlays.LinkedGameAccount>(entity =>
            {
                entity.HasIndex(e => new { e.AccountId, e.Game });
            });
            modelBuilder.Entity<Decatron.Core.Models.GameOverlays.GameOverlayConfig>(entity =>
            {
                entity.HasIndex(e => new { e.UserId, e.Slug }).IsUnique();
            });
            modelBuilder.Entity<Decatron.Core.Models.GameOverlays.LiveOverlayConfig>(entity =>
            {
                entity.HasIndex(e => new { e.UserId, e.Slug }).IsUnique();
            });
            modelBuilder.Entity<Decatron.Core.Models.Pets.PetConfig>(entity =>
            {
                entity.HasIndex(e => e.UserId).IsUnique();
            });
            modelBuilder.Entity<Decatron.Core.Models.Pets.PetSeenChatter>(entity =>
            {
                entity.HasKey(e => new { e.ChannelUserId, e.ChatterLogin });
            });
            modelBuilder.Entity<Decatron.Core.Models.GameOverlays.GameCategoryMapping>(entity =>
            {
                entity.HasIndex(e => new { e.Platform, e.CategoryId }).IsUnique();
            });
            modelBuilder.Entity<Decatron.Core.Models.GameOverlays.GameDataCacheEntry>(entity =>
            {
                entity.HasIndex(e => new { e.Provider, e.ExternalId, e.Kind }).IsUnique();
            });

            // Plataforma, Fase 3: las tablas con tenant_id exponen la propiedad sombra "TenantId" (sin tocar las entidades).
            // HasDefaultValueSql("app_tenant_id()") + ValueGeneratedOnAdd: EF no envía la columna al insertar; la fija el DEFAULT de la columna (P9)
            // con el tenant de la conexión, y falla cerrado (NOT NULL) si no hay tenant.
            foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(t => t.BaseType == null && !t.IsOwned()).ToList())
            {
                var table = entityType.GetTableName();
                if (table == null || !TenantTables.Names.Contains(table) || entityType.FindProperty("TenantId") != null) continue;
                if (entityType.GetProperties().Any(p => p.GetColumnName() == "tenant_id")) continue;
                modelBuilder.Entity(entityType.ClrType).Property<long>("TenantId")
                    .HasColumnName("tenant_id").HasDefaultValueSql("app_tenant_id()").ValueGeneratedOnAdd();
            }

            // Modo estricto (Platform:TenantContext:Mode = strict): filtro global por tenant en toda entidad con tenant_id.
            // Con el modo apagado no se registra ningún filtro, así que las consultas son idénticas a las de hoy.
            if (_tenantStrict)
            {
                foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(t => t.BaseType == null && !t.IsOwned()).ToList())
                {
                    var prop = entityType.GetProperties().FirstOrDefault(p => p.GetColumnName() == "tenant_id");
                    if (prop == null || entityType.GetTableName() == null || !TenantTables.Names.Contains(entityType.GetTableName()!)) continue;
                    var param = System.Linq.Expressions.Expression.Parameter(entityType.ClrType, "e");
                    var left = System.Linq.Expressions.Expression.Call(typeof(EF), nameof(EF.Property), new[] { typeof(long) },
                        param, System.Linq.Expressions.Expression.Constant(prop.Name));
                    var right = System.Linq.Expressions.Expression.Property(
                        System.Linq.Expressions.Expression.Constant(this), nameof(CurrentTenantId));
                    modelBuilder.Entity(entityType.ClrType).HasQueryFilter(System.Linq.Expressions.Expression.Lambda(
                        System.Linq.Expressions.Expression.Equal(left, right), param));
                }
            }
        }
    }
}
