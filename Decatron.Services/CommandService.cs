using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Decatron.Core.Functions;
using Decatron.Core.Helpers;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Core.Resolvers;
using Decatron.Data;
using Decatron.Default.Commands;
using Decatron.Default.Helpers;
using Decatron.Scripting.Services;
using Decatron.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Decatron.Services
{
    public class CommandService
    {
        private static int _instanceCount = 0;
        private readonly int _instanceId;
        private readonly ILogger<CommandService> _logger;
        private readonly IMessageSender _messageSender;
        private readonly IConfiguration _configuration;
        private readonly ILoggerFactory _loggerFactory;
        // Entrada al giveaway: se invoca directo desde ProcessMessageAsync, no como comando registrado
        private Decatron.Services.Commands.GiveawayCommand _giveawayEntry = null!;
        private Decatron.Services.Commands.GiveawayChatCommands _giveawayChat = null!;
        private readonly ICommandStateService _commandStateService;
        private readonly IServiceScopeFactory _serviceScopeFactory;
        private readonly Dictionary<string, ICommand> _commands;
        private readonly Decatron.Services.SongRequest.SongRequestChatHandler _songRequestHandler;
        private readonly Decatron.Services.ClipCommand.ClipCommandService _clipCommand;
        private readonly Decatron.Services.Promo.PromoCommandService _promoCommand;
        private readonly Decatron.Services.PlayerQueue.PlayerQueueChatHandler _playerQueueChat;
        private readonly Decatron.Services.Platforms.Kick.KickTitleCategoryHandler _kickTitleCategory;
        private readonly Dictionary<string, Dictionary<string, string>> _microCommandsCache;
        private readonly Decatron.Services.Pets.PetEventBridge _petEventBridge;
        private readonly IBotListService _botList;

        private readonly Decatron.Services.Tenancy.TenantShadow _tenantShadow;
        private readonly Decatron.Core.Interfaces.IEntitlements? _entitlements;

        // Plataforma, Fase 5.4: módulo del plan que habilita cada comando del servidor. Lo que no está aquí es base (siempre disponible).
        private static readonly Dictionary<string, string> ModuleByCommand = new(StringComparer.OrdinalIgnoreCase)
        {
            ["!dtimer"] = "module.timers", ["!dpause"] = "module.timers", ["!dplay"] = "module.timers", ["!dstart"] = "module.timers",
            ["!dreset"] = "module.timers", ["!dstop"] = "module.timers", ["!dtiempo"] = "module.timers", ["!dcuando"] = "module.timers",
            ["!drecord"] = "module.timers", ["!dstats"] = "module.timers", ["!dtop"] = "module.timers",
            ["!ruleta"] = "module.roulette", ["!dgirar"] = "module.roulette", ["!dcomprar"] = "module.roulette", ["!dcreditos"] = "module.roulette",
            ["!djoin"] = "module.roulette", ["!drueda"] = "module.roulette",
            ["!raffle"] = "module.giveaways", ["!join"] = "module.giveaways",
            ["!spirit"] = "module.spirits", ["!spirits"] = "module.spirits",
            ["!strikes"] = "module.mod_commands", ["!resetstrikes"] = "module.mod_commands", ["!permit"] = "module.mod_commands", ["!nuke"] = "module.mod_commands",
            ["!addword"] = "module.mod_banned_words", ["!delword"] = "module.mod_banned_words",
            ["!addlink"] = "module.mod_links", ["!dellink"] = "module.mod_links",
            ["!panico"] = "module.mod_raids", ["!pánico"] = "module.mod_raids", ["!panic"] = "module.mod_raids",
            ["!commands"] = "module.cmd_public",
            ["!title"] = "module.cmd_title", ["!t"] = "module.cmd_title",
            ["!game"] = "module.cmd_game", ["!g"] = "module.cmd_game",
            ["!followage"] = "module.cmd_followage", ["!watchtime"] = "module.cmd_watchtime",
            ["!gacha"] = "module.gacha", ["!gc"] = "module.gacha",
            ["!ia"] = "module.decatron_ai", ["!so"] = "module.ov_shoutout",
        };

        /// <summary>El tenant ambiente tiene el módulo. El #1 siempre; si la base no responde, el chat en vivo sigue (live: true).</summary>
        private async Task<bool> ModuleOnAsync(string module) =>
            _entitlements is null || await _entitlements.HasAsync(module, null, live: true);

        // Comandos de Game Overlays y del Coach de LoL: se llenan al registrarlos (cada alias es una instancia con su Name).
        private readonly Dictionary<string, string> _overlayCommandModule = new(StringComparer.OrdinalIgnoreCase);

        // Comandos que se atienden por su cuenta (no están en _commands): el panel no deja usar su nombre para otro comando.
        private static readonly HashSet<string> SpecialCommandNames = new(StringComparer.OrdinalIgnoreCase)
        { "!crear", "!editcom", "!delcom", "!join", "!clip", "!so", "!sr", "!playlist", "!commands" };

        /// <summary>true si el nombre (con "!") ya lo usa un comando del bot, de un módulo o de Song Request.</summary>
        public bool IsReservedCommandName(string commandName) =>
            _commands.ContainsKey(commandName) || ModuleByCommand.ContainsKey(commandName) || _overlayCommandModule.ContainsKey(commandName)
            || SpecialCommandNames.Contains(commandName) || commandName.StartsWith("!gc", StringComparison.OrdinalIgnoreCase)
            || Decatron.Services.SongRequest.SongRequestChatHandler.IsSongRequestCommand(commandName);

        private Task<bool> CommandModuleOnAsync(string commandName) =>
            ModuleByCommand.TryGetValue(commandName, out var module) || _overlayCommandModule.TryGetValue(commandName, out module)
                ? ModuleOnAsync(module) : Task.FromResult(true);

        public CommandService(
            ILogger<CommandService> logger,
            IMessageSender messageSender,
            IConfiguration configuration,
            ILoggerFactory loggerFactory,
            ICommandStateService commandStateService,
            IServiceScopeFactory serviceScopeFactory,
            Decatron.Services.Pets.PetEventBridge petEventBridge,
            Decatron.Services.SongRequest.SongRequestChatHandler songRequestHandler,
            IBotListService botList,
            Decatron.Services.ClipCommand.ClipCommandService clipCommand,
            Decatron.Services.Promo.PromoCommandService promoCommand,
            Decatron.Services.PlayerQueue.PlayerQueueChatHandler playerQueueChat,
            Decatron.Services.Platforms.Kick.KickTitleCategoryHandler kickTitleCategory,
            Decatron.Services.Tenancy.TenantShadow tenantShadow,
            Decatron.Core.Interfaces.IEntitlements? entitlements = null)
        {
            _entitlements = entitlements;
            _tenantShadow = tenantShadow;
            _botList = botList;
            _kickTitleCategory = kickTitleCategory;
            // Tras un !g set / !g remove en Kick, el caché de micro comandos se recarga (el handler no puede depender de CommandService)
            _kickTitleCategory.OnMicroCommandsChanged = RefreshMicroCommandsForChannelAsync;
            _clipCommand = clipCommand;
            _promoCommand = promoCommand;
            _playerQueueChat = playerQueueChat;
            _songRequestHandler = songRequestHandler;
            _instanceId = ++_instanceCount;
            _petEventBridge = petEventBridge;
            _logger = logger;
            _messageSender = messageSender;
            _configuration = configuration;
            _loggerFactory = loggerFactory;
            _commandStateService = commandStateService;
            _serviceScopeFactory = serviceScopeFactory;
            _commands = new Dictionary<string, ICommand>();
            _microCommandsCache = new Dictionary<string, Dictionary<string, string>>();

            _logger.LogWarning($"🏗️ [CommandService#{_instanceId}] Constructor llamado. Instancias totales: {_instanceCount}");
            LoadCommands();
        }

        private void LoadCommands()
        {
            // Comandos básicos
            // Comandos con servicios de traducción
            using (var scope = _serviceScopeFactory.CreateScope())
            {
                var messagesService = scope.ServiceProvider.GetRequiredService<ICommandMessagesService>();

                // HolaCommand (comando de prueba) queda desactivado: no se registra para que !hola no exista de cara al usuario

                // Comandos por defecto
                RegisterCommand(new TitleCommand(_configuration, _loggerFactory.CreateLogger<TitleCommand>(), _commandStateService, messagesService));
                RegisterCommand(new TCommand(_configuration, _loggerFactory.CreateLogger<TCommand>(), _commandStateService, messagesService));
                RegisterCommand(new GameCommand(_configuration, _loggerFactory.CreateLogger<GameCommand>(), _commandStateService, messagesService));
            }

            _giveawayEntry = new Decatron.Services.Commands.GiveawayCommand(_serviceScopeFactory, _loggerFactory.CreateLogger<Decatron.Services.Commands.GiveawayCommand>());
            _giveawayChat = new Decatron.Services.Commands.GiveawayChatCommands(_serviceScopeFactory, _loggerFactory.CreateLogger<Decatron.Services.Commands.GiveawayChatCommands>());

            RegisterShoutoutCommand();


            // Registrar DecatronAICommand (necesita resolver dependencias del scope)
            RegisterDecatronAICommand();

            // Registrar comandos del Timer
            RegisterTimerCommands();

            // Registrar comando Followage
            RegisterFollowageCommand();

            // Registrar comando Watchtime
            RegisterWatchtimeCommand();
            RegisterRuletaCommand();
            RegisterModerationCommands();
            RegisterGameOverlayCommands();

            // Registrar comando de link a vista pública de comandos
            RegisterCommandsLinkCommand();

            // Cargar micro comandos asíncronamente
            _ = Task.Run(LoadMicroCommandsAsync);

            _logger.LogInformation($"Comandos base cargados: {_commands.Count}");
            foreach (var cmd in _commands.Keys)
            {
                _logger.LogDebug($"  - {cmd}");
            }
        }

        private void RegisterShoutoutCommand()
        {
            try
            {
                using var scope = _serviceScopeFactory.CreateScope();
                var serviceProvider = scope.ServiceProvider;
                var messagesService = serviceProvider.GetRequiredService<ICommandMessagesService>();
                var shoutoutService = serviceProvider.GetRequiredService<ShoutoutService>();

                // Pasar IServiceProvider en vez de DbContext para que cree su propio scope
                var shoutoutCommand = new ShoutoutCommand(
                    _configuration,
                    _loggerFactory.CreateLogger<ShoutoutCommand>(),
                    _commandStateService,
                    _serviceScopeFactory.CreateScope().ServiceProvider,
                    messagesService,
                    shoutoutService
                );

                RegisterCommand(shoutoutCommand);
                _logger.LogInformation("✅ ShoutoutCommand registrado correctamente");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "❌ Error registrando ShoutoutCommand");
            }
        }

        private void RegisterDecatronAICommand()
        {
            try
            {
                using var scope = _serviceScopeFactory.CreateScope();
                var messagesService = scope.ServiceProvider.GetRequiredService<ICommandMessagesService>();

                // Pasar IServiceScopeFactory para que el comando cree su propio scope en cada ejecución
                var decatronAICommand = new Decatron.Default.Commands.DecatronAICommand(
                    _serviceScopeFactory,
                    _loggerFactory.CreateLogger<Decatron.Default.Commands.DecatronAICommand>(),
                    messagesService
                );

                RegisterCommand(decatronAICommand);
                _logger.LogInformation("✅ DecatronAICommand (!ia) registrado correctamente");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "❌ Error registrando DecatronAICommand");
            }
        }

        private void RegisterFollowageCommand()
        {
            try
            {
                using var scope = _serviceScopeFactory.CreateScope();
                var httpClientFactory = scope.ServiceProvider.GetRequiredService<IHttpClientFactory>();
                var messagesService = scope.ServiceProvider.GetRequiredService<ICommandMessagesService>();

                var followageCommand = new FollowageCommand(
                    _configuration,
                    _loggerFactory.CreateLogger<FollowageCommand>(),
                    _commandStateService,
                    httpClientFactory,
                    messagesService,
                    _serviceScopeFactory
                );

                RegisterCommand(followageCommand);
                _logger.LogInformation("✅ FollowageCommand (!followage) registrado correctamente");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "❌ Error registrando FollowageCommand");
            }
        }

        private void RegisterWatchtimeCommand()
        {
            try
            {
                var watchtimeCommand = new Commands.WatchtimeCommand(
                    _loggerFactory.CreateLogger<Commands.WatchtimeCommand>(),
                    _serviceScopeFactory
                );

                RegisterCommand(watchtimeCommand);
                _logger.LogInformation("✅ WatchtimeCommand (!watchtime) registrado correctamente");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "❌ Error registrando WatchtimeCommand");
            }
        }

        /// <summary>Comandos de Game Overlays (plan §3). Cada alias es una instancia con otro Name.</summary>
        private void RegisterGameOverlayCommands()
        {
            try
            {
                var log = _loggerFactory.CreateLogger("GameOverlayCommands");
                foreach (var name in new[] { "rango", "rank" }) RegisterCommand(new Commands.RangoCommand(name, log, _serviceScopeFactory));
                foreach (var name in new[] { "lp", "puntos" }) RegisterCommand(new Commands.LpCommand(name, log, _serviceScopeFactory));
                foreach (var name in new[] { "sesion", "session" }) RegisterCommand(new Commands.SesionCommand(name, log, _serviceScopeFactory));
                foreach (var name in new[] { "ultimas", "recent" }) RegisterCommand(new Commands.UltimasCommand(name, log, _serviceScopeFactory));
                foreach (var name in new[] { "cuentas", "accounts" }) RegisterCommand(new Commands.CuentasCommand(name, log, _serviceScopeFactory));
                RegisterCommand(new Commands.JuegoCommand("juego", log, _serviceScopeFactory));
                // Coach de LoL (leen lo último que dijo el coach; no llaman a la IA desde el chat)
                RegisterCommand(new Commands.MatchupCommand("matchup", log, _serviceScopeFactory));
                foreach (var name in new[] { "build", "runas" }) RegisterCommand(new Commands.BuildCommand(name, log, _serviceScopeFactory));
                RegisterCommand(new Commands.CoachCommand("coach", log, _serviceScopeFactory));
                RegisterCommand(new Commands.VsCommand("vs", log, _serviceScopeFactory));
                RegisterCommand(new Commands.DuoCommand("duo", log, _serviceScopeFactory));
                RegisterCommand(new Commands.PoolCommand("pool", log, _serviceScopeFactory));
                RegisterCommand(new Commands.MetaCommand("meta", log, _serviceScopeFactory));
                RegisterCommand(new Commands.PredCommand("pred", log, _serviceScopeFactory));
                RegisterCommand(new Commands.PredTopCommand("predtop", log, _serviceScopeFactory));
                RegisterCommand(new Commands.SetRangoCommand("setrango", log, _serviceScopeFactory));
                RegisterCommand(new Commands.RankStepCommand("rankup", +1, log, _serviceScopeFactory));
                RegisterCommand(new Commands.RankStepCommand("rankdown", -1, log, _serviceScopeFactory));
                RegisterCommand(new Commands.WinLossCommand("win", true, log, _serviceScopeFactory));
                RegisterCommand(new Commands.WinLossCommand("loss", false, log, _serviceScopeFactory));
                foreach (var cmd in _commands.Values.OfType<Commands.GameOverlayCommandBase>())
                    _overlayCommandModule[cmd.Name] = cmd is Commands.LolCoachCommandBase ? "module.lol_coach" : "module.game_overlays";
                _logger.LogInformation("✅ Comandos de Game Overlays registrados (!rango !lp !sesion !ultimas !cuentas !juego !setrango !rankup !rankdown !win !loss)");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error registrando comandos de Game Overlays");
            }
        }

        private void RegisterModerationCommands()
        {
            RegisterCommand(new Commands.PermitCommand(_loggerFactory.CreateLogger<Commands.PermitCommand>(), _serviceScopeFactory));
            RegisterCommand(new Commands.StrikesCommand(_loggerFactory.CreateLogger<Commands.StrikesCommand>(), _serviceScopeFactory));
            RegisterCommand(new Commands.ResetStrikesCommand(_loggerFactory.CreateLogger<Commands.ResetStrikesCommand>(), _serviceScopeFactory));
            RegisterCommand(new Commands.AddWordCommand(_loggerFactory.CreateLogger<Commands.AddWordCommand>(), _serviceScopeFactory));
            RegisterCommand(new Commands.DelWordCommand(_loggerFactory.CreateLogger<Commands.DelWordCommand>(), _serviceScopeFactory));
            RegisterCommand(new Commands.LinkDomainCommand(true, _loggerFactory.CreateLogger<Commands.LinkDomainCommand>(), _serviceScopeFactory));
            RegisterCommand(new Commands.LinkDomainCommand(false, _loggerFactory.CreateLogger<Commands.LinkDomainCommand>(), _serviceScopeFactory));
            RegisterCommand(new Commands.NukeCommand(_loggerFactory.CreateLogger<Commands.NukeCommand>(), _serviceScopeFactory));
            foreach (var name in new[] { "!panico", "!pánico", "!panic" })
                RegisterCommand(new Commands.PanicCommand(name, _loggerFactory.CreateLogger<Commands.PanicCommand>(), _serviceScopeFactory));
        }

        private void RegisterRuletaCommand()
        {
            try
            {
                var ruletaCommand = new Commands.RuletaCommand(
                    _loggerFactory.CreateLogger<Commands.RuletaCommand>(),
                    _serviceScopeFactory
                );

                RegisterCommand(ruletaCommand);
                _logger.LogInformation("✅ RuletaCommand (!ruleta) registrado correctamente");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "❌ Error registrando RuletaCommand");
            }
        }

        private void RegisterCommandsLinkCommand()
        {
            try
            {
                var commandsLinkCommand = new Commands.CommandsLinkCommand(
                    _loggerFactory.CreateLogger<Commands.CommandsLinkCommand>(),
                    _serviceScopeFactory
                );

                RegisterCommand(commandsLinkCommand);
                _logger.LogInformation("✅ CommandsLinkCommand (!commands) registrado correctamente");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "❌ Error registrando CommandsLinkCommand");
            }
        }

        private void RegisterTimerCommands()
        {
            try
            {
                using var scope = _serviceScopeFactory.CreateScope();
                var serviceProvider = scope.ServiceProvider;
                var overlayNotificationService = serviceProvider.GetRequiredService<OverlayNotificationService>();
                var messagesService = serviceProvider.GetRequiredService<ICommandMessagesService>();

                // Registrar DStartCommand
                var dStartCommand = new DStartCommand(
                    _configuration,
                    _loggerFactory.CreateLogger<DStartCommand>(),
                    _commandStateService,
                    _serviceScopeFactory.CreateScope().ServiceProvider,
                    overlayNotificationService,
                    messagesService
                );
                RegisterCommand(dStartCommand);

                // Registrar DPauseCommand
                var dPauseCommand = new DPauseCommand(
                    _configuration,
                    _loggerFactory.CreateLogger<DPauseCommand>(),
                    _commandStateService,
                    _serviceScopeFactory.CreateScope().ServiceProvider,
                    overlayNotificationService,
                    messagesService
                );
                RegisterCommand(dPauseCommand);

                // Registrar DPlayCommand
                var dPlayCommand = new DPlayCommand(
                    _configuration,
                    _loggerFactory.CreateLogger<DPlayCommand>(),
                    _commandStateService,
                    _serviceScopeFactory.CreateScope().ServiceProvider,
                    overlayNotificationService,
                    messagesService
                );
                RegisterCommand(dPlayCommand);

                // Registrar DResetCommand
                var dResetCommand = new DResetCommand(
                    _configuration,
                    _loggerFactory.CreateLogger<DResetCommand>(),
                    _commandStateService,
                    _serviceScopeFactory.CreateScope().ServiceProvider,
                    overlayNotificationService,
                    messagesService
                );
                RegisterCommand(dResetCommand);

                // Registrar DStopCommand
                var dStopCommand = new DStopCommand(
                    _configuration,
                    _loggerFactory.CreateLogger<DStopCommand>(),
                    _commandStateService,
                    _serviceScopeFactory.CreateScope().ServiceProvider,
                    overlayNotificationService,
                    messagesService
                );
                RegisterCommand(dStopCommand);

                // Registrar DTimerCommand
                var dTimerCommand = new DTimerCommand(
                    _configuration,
                    _loggerFactory.CreateLogger<DTimerCommand>(),
                    _commandStateService,
                    _serviceScopeFactory.CreateScope().ServiceProvider,
                    overlayNotificationService,
                    messagesService
                );
                RegisterCommand(dTimerCommand);

                // Registrar DtiempoCommand
                var dTiempoCommand = new DtiempoCommand(
                    _configuration,
                    _loggerFactory.CreateLogger<DtiempoCommand>(),
                    _commandStateService,
                    _serviceScopeFactory.CreateScope().ServiceProvider,
                    overlayNotificationService
                );
                RegisterCommand(dTiempoCommand);

                // Registrar DcuandoCommand
                var dCuandoCommand = new DcuandoCommand(
                    _configuration,
                    _loggerFactory.CreateLogger<DcuandoCommand>(),
                    _commandStateService,
                    _serviceScopeFactory.CreateScope().ServiceProvider,
                    overlayNotificationService
                );
                RegisterCommand(dCuandoCommand);

                // Registrar DstatsCommand
                var dStatsCommand = new DstatsCommand(
                    _configuration,
                    _loggerFactory.CreateLogger<DstatsCommand>(),
                    _commandStateService,
                    _serviceScopeFactory.CreateScope().ServiceProvider,
                    overlayNotificationService,
                    messagesService
                );
                RegisterCommand(dStatsCommand);

                // Registrar DrecordCommand
                var dRecordCommand = new DrecordCommand(
                    _configuration,
                    _loggerFactory.CreateLogger<DrecordCommand>(),
                    _commandStateService,
                    _serviceScopeFactory.CreateScope().ServiceProvider,
                    overlayNotificationService,
                    messagesService
                );
                RegisterCommand(dRecordCommand);

                // Registrar DtopCommand
                var dTopCommand = new DtopCommand(
                    _configuration,
                    _loggerFactory.CreateLogger<DtopCommand>(),
                    _commandStateService,
                    _serviceScopeFactory.CreateScope().ServiceProvider,
                    overlayNotificationService,
                    messagesService
                );
                RegisterCommand(dTopCommand);

                _logger.LogInformation("✅ Comandos del Timer registrados correctamente: !dstart, !dpause, !dplay, !dreset, !dstop, !dtimer, !dtiempo, !dcuando, !dstats, !drecord, !dtop");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "❌ Error registrando comandos del Timer");
            }

            // Gacha commands
            try
            {
                using var gachaScope = _serviceScopeFactory.CreateScope();
                var gachaMessagesService = gachaScope.ServiceProvider.GetRequiredService<ICommandMessagesService>();
                var gachaCommand = new GachaCommand(
                    _loggerFactory.CreateLogger<GachaCommand>(),
                    _serviceScopeFactory,
                    gachaMessagesService
                );
                RegisterCommand(gachaCommand);
                RegisterCommand(new GcCommand(gachaCommand));
                _logger.LogInformation("✅ Comandos Gacha registrados: !gacha, !gc");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "❌ Error registrando comandos Gacha");
            }

            // Rueda de la Suerte
            try
            {
                RegisterCommand(new WheelSpinCommand(
                    _loggerFactory.CreateLogger<WheelSpinCommand>(), _serviceScopeFactory));
                RegisterCommand(new WheelBalanceCommand(
                    _loggerFactory.CreateLogger<WheelBalanceCommand>(), _serviceScopeFactory));
                RegisterCommand(new WheelBuyCommand(
                    _loggerFactory.CreateLogger<WheelBuyCommand>(), _serviceScopeFactory));
                RegisterCommand(new WheelJoinCommand(
                    _loggerFactory.CreateLogger<WheelJoinCommand>(), _serviceScopeFactory));
                RegisterCommand(new WheelRaffleModCommand(
                    _loggerFactory.CreateLogger<WheelRaffleModCommand>(), _serviceScopeFactory));
                _logger.LogInformation("✅ Comandos de la Rueda registrados: !dgirar, !dcreditos, !dcomprar, !djoin, !drueda");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "❌ Error registrando comandos de la Rueda");
            }

            // Fortnite Spirits commands
            try
            {
                RegisterCommand(new SpiritsCommand(
                    _loggerFactory.CreateLogger<SpiritsCommand>(),
                    _serviceScopeFactory
                ));
                RegisterCommand(new SpiritCommand(
                    _loggerFactory.CreateLogger<SpiritCommand>(),
                    _serviceScopeFactory
                ));
                _logger.LogInformation("✅ Comandos Spirits registrados: !spirits, !spirit");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "❌ Error registrando comandos Spirits");
            }
        }

        private async Task LoadMicroCommandsAsync()
        {
            try
            {
                using var scope = _serviceScopeFactory.CreateScope();
                var dbContext = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();

                var microCommands = await dbContext.MicroGameCommands
                    .Select(mc => new { mc.ChannelName, mc.ShortCommand, mc.CategoryName })
                    .ToListAsync();

                foreach (var mc in microCommands)
                {
                    await RegisterMicroCommand(mc.ChannelName, mc.ShortCommand, mc.CategoryName);
                }

                _logger.LogInformation($"Micro comandos cargados: {microCommands.Count}");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error cargando micro comandos");
            }
        }

        private async Task RegisterMicroCommand(string channelName, string commandName, string categoryName)
        {
            try
            {
                var normalizedCommand = commandName.StartsWith("!") ? commandName.Substring(1) : commandName;

                if (!_microCommandsCache.ContainsKey(channelName))
                {
                    _microCommandsCache[channelName] = new Dictionary<string, string>();
                }
                _microCommandsCache[channelName][normalizedCommand] = categoryName;

                _logger.LogDebug($"Micro comando registrado: {commandName} -> {categoryName} para canal {channelName}");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error registrando micro comando {commandName}");
            }
        }

        private void RegisterCommand(ICommand command)
        {
            _commands[command.Name.ToLower()] = command;
        }

        public async Task ProcessMessageAsync(string username, string channel, string chatMessage, string userId = "", string? messageId = null,
            bool isModerator = false, bool isLeadModerator = false, bool isVip = false, bool isSubscriber = false, bool isBroadcaster = false, Dictionary<string, object>? metadata = null)
        {
            _tenantShadow.Observe("CommandService.ProcessMessage", channel);
            try
            {
                _logger.LogWarning($"🎯 [CommandService#{_instanceId}] ProcessMessageAsync llamado: [{channel}] [{username}] {chatMessage}");

                // =====================================================
                // SISTEMA DE MODERACIÓN - Verificar palabras prohibidas
                // Debe ejecutarse ANTES de procesar comandos
                // =====================================================
                // Lista de bots: un bot (Nightbot, StreamElements...) no se sanciona ni dispara comandos,
                // cada efecto según lo que el canal tenga configurado
                var platform = metadata != null && metadata.TryGetValue("platform", out var platformValue)
                    ? platformValue?.ToString() ?? "twitch"
                    : "twitch";
                var botFx = await _botList.GetEffectsAsync(platform, channel, username);

                // Si el mensaje salió del chat (borrado, timeout, ban), el comando que traía no se ejecuta
                if (botFx is not { SkipModeration: true } &&
                    await CheckMessageModerationAsync(username, channel, chatMessage, userId, messageId,
                        isModerator, isLeadModerator, isVip, isSubscriber, isBroadcaster, metadata))
                    return;

                if (botFx is { SkipCommands: true })
                {
                    _logger.LogDebug("🤖 [BotList] {Bot} es un bot en [{Channel}], no se ejecutan comandos", username, channel);
                    return;
                }

                var parts = chatMessage.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0)
                    return;

                var commandName = parts[0].ToLower();

                // Resolve channel userId once for all commands
                long? channelUserId = null;
                string? channelTwitchId = null;
                try
                {
                    using var resolveScope = _serviceScopeFactory.CreateScope();
                    var resolveDb = resolveScope.ServiceProvider.GetRequiredService<Decatron.Data.DecatronDbContext>();
                    var chInfo = await Decatron.Core.Helpers.ChannelResolver.ResolveChannelInfoAsync(resolveDb, channel);
                    if (chInfo != null)
                    {
                        channelUserId = chInfo.UserId;
                        channelTwitchId = chInfo.TwitchId;
                    }
                }
                catch { /* non-blocking */ }

                // Log para debug: ver qué comandos están registrados
                if (commandName.StartsWith("!"))
                {
                    _logger.LogDebug($"[Instance#{_instanceId}] Buscando comando '{commandName}'. Comandos registrados: {string.Join(", ", _commands.Keys)}");
                }

                // El giveaway vive en la fila principal de la cuenta (la de Twitch): un mensaje de Kick se asocia a ella
                string? giveawayChannelId = platform == "twitch" ? channelTwitchId : null;
                if (platform == "kick" && channelUserId != null)
                {
                    try
                    {
                        using var kickScope = _serviceScopeFactory.CreateScope();
                        var kickAccount = await kickScope.ServiceProvider.GetRequiredService<Decatron.Services.Accounts.AccountChannelResolver>().ResolveKickIdAsync(channel);
                        giveawayChannelId = kickAccount?.Account.TwitchId;
                    }
                    catch { /* non-blocking */ }
                }

                // 0a. GIVEAWAY — si quien escribe es un ganador esperando respuesta, cualquier mensaje suyo cuenta como respuesta
                // (los mensajes llegan por EventSub: el registro que había en el manejador de IRC nunca se ejecutaba)
                if (giveawayChannelId != null && GiveawayService.HasPendingWinners(giveawayChannelId))
                {
                    try
                    {
                        using var respScope = _serviceScopeFactory.CreateScope();
                        var respService = respScope.ServiceProvider.GetRequiredService<GiveawayService>();
                        await respService.MarkWinnerAsResponded(giveawayChannelId, username, chatMessage, platform);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error registrando la respuesta del ganador del giveaway en {Channel}", channel);
                    }
                }

                // 0. GIVEAWAY — comando de entrada configurable y entrada automática (Twitch y Kick)
                // El comando de entrada NO está en _commands: se atiende aquí con el comando configurado del sorteo (por defecto !join)
                if (giveawayChannelId != null && platform is "twitch" or "kick")
                {
                    try
                    {
                        using var gwScope = _serviceScopeFactory.CreateScope();
                        var gwService = gwScope.ServiceProvider.GetRequiredService<GiveawayService>();
                        var rules = await gwService.GetEntryRules(giveawayChannelId);
                        if (rules != null)
                        {
                            var isEntryCommand = commandName == rules.Command;
                            // La clave de entrada automática distingue plataformas: los ids numéricos de Twitch y Kick pueden coincidir
                            var entryKey = platform == "twitch" ? userId : $"{platform}:{userId}";
                            // Plataforma apagada: el comando explícito llega al servicio (queda en «rechazos recientes»); lo automático se ignora
                            if ((isEntryCommand || (rules.Platforms.IsEnabled(platform) && rules.AutoEntry && !commandName.StartsWith("!") && GiveawayService.ShouldTryAutoEntry(rules.SessionId, entryKey)))
                                && await CommandModuleOnAsync("!join"))
                            {
                                var ctx = new CommandContext(username, channel, "!join", userId) { MessageId = messageId, IsModerator = isModerator, IsLeadModerator = isLeadModerator, IsVip = isVip, IsSubscriber = isSubscriber, IsBroadcaster = isBroadcaster, Metadata = metadata, ChannelUserId = channelUserId, ChannelTwitchId = giveawayChannelId };
                                // «<entrada> salir» y «<entrada> yo» (comandos de los viewers, se pueden apagar en Ajustes)
                                if (isEntryCommand && await _giveawayChat.TryHandleEntrySubcommandAsync(ctx, platform, giveawayChannelId, chatMessage, _messageSender)) return;
                                await _giveawayEntry.ExecuteAsync(ctx, _messageSender);
                                if (!isEntryCommand && await gwService.IsParticipant(rules.SessionId, userId, platform)) GiveawayService.MarkAutoEntered(rules.SessionId, entryKey);
                                if (isEntryCommand) return;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error en la entrada del giveaway para {Cmd} en {Channel}", commandName, channel);
                    }
                }

                // 0c. GIVEAWAY — comandos de control («!giveaway start|end|cancel|reroll|pick|status») y «!ganadores»; funcionan
                // sin giveaway en curso. Los nombres se configuran por canal, así que se pregunta al servicio (con caché corta)
                if (giveawayChannelId != null && platform is "twitch" or "kick" && commandName.StartsWith("!"))
                {
                    var gwCtx = new CommandContext(username, channel, chatMessage, userId) { MessageId = messageId, IsModerator = isModerator, IsLeadModerator = isLeadModerator, IsVip = isVip, IsSubscriber = isSubscriber, IsBroadcaster = isBroadcaster, Metadata = metadata, ChannelUserId = channelUserId, ChannelTwitchId = giveawayChannelId };
                    if (await _giveawayChat.TryHandleAsync(gwCtx, platform, giveawayChannelId, commandName, chatMessage, _messageSender, () => CommandModuleOnAsync("!join"))) return;
                }

                // 0b. KICK: !title / !t / !game / !g (los de Twitch hablan con la API de Twitch; en Kick los atiende su propio manejador)
                if (platform == "kick" && commandName is "!title" or "!t" or "!game" or "!g" && channelUserId != null)
                {
                    var kickCtx = new CommandContext(username, channel, chatMessage, userId) { MessageId = messageId, IsModerator = isModerator, IsLeadModerator = isLeadModerator, IsVip = isVip, IsSubscriber = isSubscriber, IsBroadcaster = isBroadcaster, Metadata = metadata, ChannelUserId = channelUserId, ChannelTwitchId = channelTwitchId };
                    // Plataforma: el mismo módulo del plan que en Twitch (cmd_title / cmd_game)
                    if (await CommandModuleOnAsync(commandName) && await _kickTitleCategory.TryHandleAsync(kickCtx, _messageSender))
                        return;
                }

                // 1. COMANDOS DEL SERVIDOR (registrados en _commands)
                if (_commands.TryGetValue(commandName, out var command) && await CommandModuleOnAsync(commandName))
                {
                    _logger.LogInformation($"✅ Ejecutando comando del servidor {commandName} por {username} en {channel}");
                    var ctx = new CommandContext(username, channel, chatMessage, userId) { MessageId = messageId, IsModerator = isModerator, IsLeadModerator = isLeadModerator, IsVip = isVip, IsSubscriber = isSubscriber, IsBroadcaster = isBroadcaster, Metadata = metadata, ChannelUserId = channelUserId, ChannelTwitchId = channelTwitchId };
                    await command.ExecuteAsync(ctx, _messageSender);
                    return;
                }

                // 1b. GACHA SHORTHAND — !gcpull, !gcpulls, !gccol, etc. → rutear a !gc
                if (commandName.StartsWith("!gc") && commandName != "!gc" && _commands.TryGetValue("!gc", out var gcCommand))
                {
                    _logger.LogInformation($"✅ Ruteando {commandName} a !gc por {username} en {channel}");
                    var ctx = new CommandContext(username, channel, chatMessage, userId) { MessageId = messageId, IsModerator = isModerator, IsLeadModerator = isLeadModerator, IsVip = isVip, IsSubscriber = isSubscriber, IsBroadcaster = isBroadcaster, Metadata = metadata, ChannelUserId = channelUserId, ChannelTwitchId = channelTwitchId };
                    await gcCommand.ExecuteAsync(ctx, _messageSender);
                    return;
                }

                // 1c. GACHA CUSTOM ALIASES — !go, !tirar, etc. → rutear a !gacha
                if (commandName.StartsWith("!") && _commands.TryGetValue("!gacha", out var gachaCmd))
                {
                    try
                    {
                        using var aliasScope = _serviceScopeFactory.CreateScope();
                        var aliasDb = aliasScope.ServiceProvider.GetRequiredService<Decatron.Data.DecatronDbContext>();
                        var aliasName = commandName.Substring(1).ToLower();
                        var gachaAlias = await aliasDb.GachaCommandAliases
                            .FirstOrDefaultAsync(a => (channelUserId != null ? a.UserId == channelUserId : a.ChannelName == channel.ToLower()) && a.Alias == aliasName);

                        if (gachaAlias != null)
                        {
                            // Rewrite message to !gacha <targetCommand> <rest of args>
                            var restOfMessage = chatMessage.Contains(' ') ? chatMessage.Substring(chatMessage.IndexOf(' ')) : "";
                            var rewrittenMessage = $"!gacha {gachaAlias.TargetCommand}{restOfMessage}";
                            _logger.LogInformation($"✅ Alias gacha: !{aliasName} → {rewrittenMessage} por {username} en {channel}");
                            var ctx = new CommandContext(username, channel, rewrittenMessage, userId) { MessageId = messageId, IsModerator = isModerator, IsLeadModerator = isLeadModerator, IsVip = isVip, IsSubscriber = isSubscriber, IsBroadcaster = isBroadcaster, Metadata = metadata, ChannelUserId = channelUserId, ChannelTwitchId = channelTwitchId };
                            await gachaCmd.ExecuteAsync(ctx, _messageSender);
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "Error checking gacha alias for {Cmd}", commandName);
                    }
                }

                // 1d. WATCHTIME CUSTOM ALIAS — permite renombrar !watchtime (ej. !tiempo) por streamer
                if (commandName.StartsWith("!") && commandName != "!watchtime" && channelUserId != null
                    && _commands.TryGetValue("!watchtime", out var watchtimeCmd))
                {
                    try
                    {
                        using var wtAliasScope = _serviceScopeFactory.CreateScope();
                        var wtAliasDb = wtAliasScope.ServiceProvider.GetRequiredService<Decatron.Data.DecatronDbContext>();
                        var wtConfig = await wtAliasDb.WatchtimeCommandConfigs
                            .FirstOrDefaultAsync(c => c.UserId == channelUserId && c.CommandName.ToLower() == commandName);

                        if (wtConfig != null)
                        {
                            _logger.LogInformation($"✅ Alias watchtime: {commandName} → !watchtime por {username} en {channel}");
                            // Los argumentos (top, usuario) viajan igual que con !watchtime
                            var wtArgs = chatMessage.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                            var ctx = new CommandContext(username, channel, wtArgs.Length > 1 ? "!watchtime " + wtArgs[1] : "!watchtime", userId) { MessageId = messageId, IsModerator = isModerator, IsLeadModerator = isLeadModerator, IsVip = isVip, IsSubscriber = isSubscriber, IsBroadcaster = isBroadcaster, Metadata = metadata, ChannelUserId = channelUserId, ChannelTwitchId = channelTwitchId };
                            await watchtimeCmd.ExecuteAsync(ctx, _messageSender);
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "Error checking watchtime alias for {Cmd}", commandName);
                    }
                }

                // 1e. SONG REQUEST — solo si el módulo está activo en el canal; si no, sigue de largo
                // (un !song custom del streamer no se pierde por no usar el módulo)
                if (Decatron.Services.SongRequest.SongRequestChatHandler.IsSongRequestCommand(commandName) && await ModuleOnAsync("module.song_request"))
                {
                    var ctx = new CommandContext(username, channel, chatMessage, userId) { MessageId = messageId, IsModerator = isModerator, IsLeadModerator = isLeadModerator, IsVip = isVip, IsSubscriber = isSubscriber, IsBroadcaster = isBroadcaster, Metadata = metadata, ChannelUserId = channelUserId, ChannelTwitchId = channelTwitchId };
                    if (await _songRequestHandler.TryHandleAsync(ctx, _messageSender))
                        return;
                }

                // 1f. !clip — solo si el canal lo activó (con sus alias); si no, sigue de largo
                // (un !clip propio del streamer no se pierde por no usar el módulo)
                if (commandName.StartsWith("!") && channelUserId != null && await ModuleOnAsync("module.clips"))
                {
                    var clipCtx = new CommandContext(username, channel, chatMessage, userId) { MessageId = messageId, IsModerator = isModerator, IsLeadModerator = isLeadModerator, IsVip = isVip, IsSubscriber = isSubscriber, IsBroadcaster = isBroadcaster, Metadata = metadata, ChannelUserId = channelUserId, ChannelTwitchId = channelTwitchId };
                    if (await _clipCommand.TryHandleAsync(clipCtx, _messageSender))
                        return;
                }

                // 1g. Comando de Promociones (por defecto !dpromo) — solo si el canal lo activó y tiene el módulo
                if (commandName.StartsWith("!") && channelUserId != null && await ModuleOnAsync("module.ov_promo"))
                {
                    var promoCtx = new CommandContext(username, channel, chatMessage, userId) { MessageId = messageId, IsModerator = isModerator, IsLeadModerator = isLeadModerator, IsVip = isVip, IsSubscriber = isSubscriber, IsBroadcaster = isBroadcaster, Metadata = metadata, ChannelUserId = channelUserId, ChannelTwitchId = channelTwitchId };
                    if (await _promoCommand.TryHandleAsync(promoCtx, _messageSender))
                        return;
                }

                // 1h. Cola de jugadores — nombres configurables por canal; solo si el canal la configuró y la tiene encendida
                // (si no, sigue de largo: un !lista propio del streamer no se pierde por no usar el módulo)
                if (commandName.StartsWith("!") && channelUserId != null && await ModuleOnAsync("module.player_queue"))
                {
                    var queueCtx = new CommandContext(username, channel, chatMessage, userId) { MessageId = messageId, IsModerator = isModerator, IsLeadModerator = isLeadModerator, IsVip = isVip, IsSubscriber = isSubscriber, IsBroadcaster = isBroadcaster, Metadata = metadata, ChannelUserId = channelUserId, ChannelTwitchId = channelTwitchId };
                    if (await _playerQueueChat.TryHandleAsync(queueCtx, _messageSender))
                        return;
                }

                if (commandName.StartsWith("!") && !commandName.StartsWith("!gc"))
                {
                    _logger.LogDebug($"❌ Comando '{commandName}' no encontrado en _commands");
                }

                // Fase 5.4: sin el módulo de comandos del plan no hay comandos propios (crear/editar/borrar, micro y custom)
                var customOn = await ModuleOnAsync("module.cmd_custom");
                var microOn = await ModuleOnAsync("module.cmd_micro");

                // 2. COMANDOS ESPECIALES del servidor
                if (commandName == "!crear" && customOn)
                {
                    _logger.LogInformation($"Ejecutando comando !crear por {username} en {channel}");
                    await ProcessCreateCommand(username, channel, chatMessage, userId, isModerator, isLeadModerator, isVip, isSubscriber, isBroadcaster);
                    return;
                }

                if (commandName == "!editcom" && customOn)
                {
                    _logger.LogInformation($"Ejecutando comando !editcom por {username} en {channel}");
                    await ProcessEditCommand(username, channel, chatMessage, userId, isModerator, isLeadModerator, isVip, isSubscriber, isBroadcaster);
                    return;
                }

                if (commandName == "!delcom" && customOn)
                {
                    _logger.LogInformation($"Ejecutando comando !delcom por {username} en {channel}");
                    await ProcessDeleteCommand(username, channel, chatMessage, userId, isModerator, isLeadModerator, isVip, isSubscriber, isBroadcaster);
                    return;
                }

                if (commandName == "!g" && microOn)
                {
                    _logger.LogInformation($"Ejecutando comando !g por {username} en {channel}");
                    await ProcessGCommand(username, channel, chatMessage);
                    return;
                }

                // 3a. MICRO COMANDOS EN KICK: se guardan por cuenta (login de la fila principal), no por el id numérico del chat de Kick
                if (microOn && platform == "kick" && commandName.StartsWith("!") && channelUserId != null)
                {
                    var microOwner = await _kickTitleCategory.MicroOwnerLoginAsync(channelUserId.Value);
                    if (microOwner != null && _microCommandsCache.TryGetValue(microOwner, out var kickMicros)
                        && kickMicros.TryGetValue(commandName.Substring(1), out var kickCategory))
                    {
                        var microCtx = new CommandContext(username, channel, chatMessage, userId) { MessageId = messageId, IsModerator = isModerator, IsLeadModerator = isLeadModerator, IsVip = isVip, IsSubscriber = isSubscriber, IsBroadcaster = isBroadcaster, Metadata = metadata, ChannelUserId = channelUserId, ChannelTwitchId = channelTwitchId };
                        await _kickTitleCategory.RunMicroAsync(microCtx, _messageSender, commandName, kickCategory);
                        return;
                    }
                }

                // 3. MICRO COMANDOS (requieren !)
                if (microOn && commandName.StartsWith("!"))
                {
                    var baseCommand = commandName.Substring(1);
                    if (_microCommandsCache.ContainsKey(channel) &&
                        _microCommandsCache[channel].ContainsKey(baseCommand))
                    {
                        await ProcessMicroCommand(username, channel, commandName, _microCommandsCache[channel][baseCommand]);
                        return;
                    }
                }

                // 3b. COMANDOS DE LA MASCOTA (definidos por el streamer en /overlays/pets)
                if (commandName.StartsWith("!") && await ModuleOnAsync("module.pets"))
                {
                    if (await _petEventBridge.TryHandleCommandAsync(channel, username, commandName.Substring(1), isBroadcaster, isModerator || isLeadModerator, isVip, isSubscriber))
                        return;
                }

                // 4. COMANDOS CUSTOM del streamer (de la BD)
                if (customOn && await ProcessCustomCommandAsync(username, channel, commandName, chatMessage)) return;

                // 5. BIBLIOTECA DE SONIDOS (F4.2): !sonido, !sonidos y el comando propio de cada botón (!pedo). Va al final para
                // que un comando que ya existe siempre gane; solo responde si la cuenta tiene el tablero prendido y armado.
                if (commandName.StartsWith("!") && channelUserId != null)
                {
                    var boardCtx = new CommandContext(username, channel, chatMessage, userId) { MessageId = messageId, IsModerator = isModerator, IsLeadModerator = isLeadModerator, IsVip = isVip, IsSubscriber = isSubscriber, IsBroadcaster = isBroadcaster, Metadata = metadata, ChannelUserId = channelUserId, ChannelTwitchId = channelTwitchId };
                    using var boardScope = _serviceScopeFactory.CreateScope();
                    if (await boardScope.ServiceProvider.GetRequiredService<Decatron.Services.SoundLibrary.SoundBoardChatHandler>().TryHandleAsync(boardCtx, _messageSender))
                        return;
                }

                _logger.LogDebug($"Comando desconocido: {commandName} por {username} en {channel}");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error procesando comando de {username} en {channel}: {chatMessage}");
            }
        }

        /// <summary>true si el mensaje era un comando propio del canal (con script o normal) y se atendió.</summary>
        public async Task<bool> ProcessCustomCommandAsync(string username, string channel, string commandName, string fullMessage)
        {
            try
            {
                using var scope = _serviceScopeFactory.CreateScope();
                var dbContext = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                var scriptingService = scope.ServiceProvider.GetRequiredService<ScriptingService>();

                // Verificar si es un comando con script
                _logger.LogInformation("[DEBUG] Checking scripted command: channel={Channel}, cmd={Cmd}", channel, commandName);
                var isScripted = await scriptingService.IsScriptedCommandAsync(channel, commandName);
                if (isScripted)
                {
                    // Sin el módulo de scripting del plan, el script no corre (ni se cae a un comando normal con ese nombre)
                    if (await ModuleOnAsync("module.cmd_scripting"))
                    {
                        _logger.LogInformation("[DEBUG] Executing scripted command {Cmd}", commandName);
                        await ExecuteScriptedCommand(commandName, username, channel, fullMessage, scriptingService);
                    }
                    return true;
                }

                // Comparar por ChannelName (string) nunca fue confiable entre
                // plataformas: CustomCommandsController.GetActiveChannelContext
                // guarda el "Login" crudo de la fila (para Kick eso es el
                // placeholder "kick_<id>", no el username real), mientras que
                // "channel" que llega aca es el kick_id numerico (via
                // KickConnector.ParseChatMessage) y ChannelResolver devuelve el
                // KickUsername real — tres formas de texto distintas para el mismo
                // canal, ninguna garantizada a coincidir con las otras. En vez de
                // perseguir cual convencion de texto es la correcta, se compara por
                // "user_id": CustomCommand ya tiene esa columna con FK real a
                // Users, poblada siempre (ver custom_commands.user_id, NOT NULL).
                // Es el mismo identificador sin importar la plataforma, asi que
                // tambien queda listo para YouTube sin tocar esta linea.
                var channelInfo = await ChannelResolver.ResolveChannelInfoAsync(dbContext, channel);
                if (channelInfo == null)
                    return false;

                // Verificar comando normal en la base de datos
                var customCommand = await dbContext.CustomCommands
                    .FirstOrDefaultAsync(c => c.CommandName == commandName && c.UserId == channelInfo.UserId && c.IsActive);

                if (customCommand != null)
                {
                    await ExecuteNormalCustomCommand(customCommand, username, channel, fullMessage);
                    return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error procesando comando personalizado {commandName} en {channel}");
                return false;
            }
        }

        private async Task ExecuteScriptedCommand(string commandName, string username, string channel, string fullMessage, ScriptingService scriptingService)
        {
            try
            {
                var commandArgs = fullMessage.Split(' ').Skip(1).ToArray();
                _logger.LogInformation("[DEBUG-SCRIPT] Calling ExecuteScriptedCommandAsync for {Cmd} in {Channel}", commandName, channel);
                var result = await scriptingService.ExecuteScriptedCommandAsync(channel, commandName, username, commandArgs);
                _logger.LogInformation("[DEBUG-SCRIPT] Result: Success={Success}, Messages={Count}, Error={Error}",
                    result.Success, result.OutputMessages?.Count ?? 0, result.ErrorMessage ?? "none");

                if (result.Success && result.OutputMessages != null && result.OutputMessages.Any())
                {
                    foreach (var message in result.OutputMessages)
                    {
                        if (!string.IsNullOrEmpty(message))
                        {
                            _logger.LogInformation("[DEBUG-SCRIPT] Sending message: {Msg}", message);
                            await _messageSender.SendMessageAsync(channel, message);
                        }
                    }
                }
                else if (!result.Success)
                {
                    _logger.LogWarning("[DEBUG-SCRIPT] Script failed: {Error}", result.ErrorMessage);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error ejecutando comando con script {commandName}");
            }
        }

        private async Task ExecuteNormalCustomCommand(CustomCommand command, string username, string channel, string fullMessage)
        {
            try
            {
                var commandArgs = fullMessage.Split(' ').Skip(1).ToArray();
                var processedResponse = await ProcessCustomFunctions(command.Response, channel, command.CommandName, username, commandArgs);
                await _messageSender.SendMessageAsync(channel, processedResponse);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error ejecutando comando normal {command.CommandName}");
                using var scope = _serviceScopeFactory.CreateScope();
                var messagesService = scope.ServiceProvider.GetRequiredService<ICommandMessagesService>();
                var lang = await GetChannelLanguageAsync(channel);
                await _messageSender.SendMessageAsync(channel, messagesService.GetMessage("command_service", "error_generic", lang));
            }
        }

        private async Task<string> ProcessCustomFunctions(string response, string channelName, string commandName, string username, string[] args)
        {
            if (string.IsNullOrEmpty(response)) return response;

            try
            {
                using var scope = _serviceScopeFactory.CreateScope();
                var variableResolver = scope.ServiceProvider.GetRequiredService<VariableResolver>();

                var context = new VariableContext(channelName, commandName, username)
                {
                    Args = args
                };

                return await variableResolver.ResolveAsync(response, context);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error procesando funciones personalizadas");
                return response;
            }
        }

        private async Task ProcessGCommand(string username, string channel, string chatMessage)
        {
            try
            {
                using var scope = _serviceScopeFactory.CreateScope();
                var dbContext = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                var messagesService = scope.ServiceProvider.GetRequiredService<ICommandMessagesService>();

                var gCommand = new GCommand(
                    _configuration,
                    _loggerFactory.CreateLogger<GCommand>(),
                    _commandStateService,
                    messagesService,
                    dbContext);

                var ctx = new CommandContext(username, channel, chatMessage, "");
                await gCommand.ExecuteAsync(ctx, _messageSender);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error procesando comando !g de {username} en {channel}: {chatMessage}");
            }
        }

        private async Task ProcessMicroCommand(string username, string channel, string commandName, string categoryName)
        {
            try
            {
                _logger.LogInformation($"Ejecutando micro comando {commandName} por {username} en {channel}");

                // NOTA: La verificación de bot habilitado ya se hace en TwitchBotService ANTES de llamar a este comando

                var userInfo = await Utils.GetUserInfoFromDatabaseAsync(_configuration, channel);
                if (userInfo == null)
                {
                    using var scopeErr = _serviceScopeFactory.CreateScope();
                    var messagesServiceErr = scopeErr.ServiceProvider.GetRequiredService<ICommandMessagesService>();
                    await _messageSender.SendMessageAsync(channel, messagesServiceErr.GetMessage("micro", "error_channel_info", "es"));
                    return;
                }

                // Obtener idioma del canal
                var userLang = userInfo.PreferredLanguage ?? "es";

                using var scope = _serviceScopeFactory.CreateScope();
                var messagesService = scope.ServiceProvider.GetRequiredService<ICommandMessagesService>();

                var isCommandEnabled = await _commandStateService.IsCommandEnabledAsync(userInfo.Id, "game");
                if (!isCommandEnabled)
                {
                    _logger.LogDebug($"Comando !game (micro comandos) deshabilitado para el canal {channel}");
                    return;
                }

                var hasPermission = await GameUtils.HasPermissionToChangeCategoryAsync(_configuration, username, channel, _logger);
                if (!hasPermission)
                {
                    await _messageSender.SendMessageAsync(channel, messagesService.GetMessage("micro", "permission_denied", userLang, commandName));
                    return;
                }

                var validationResult = GameUtils.ValidateCategory(categoryName);
                if (!validationResult.isValid)
                {
                    await _messageSender.SendMessageAsync(channel, messagesService.GetMessage("micro", "error_validation", userLang, categoryName));
                    return;
                }

                var realCategoryName = await GameUtils.UpdateCategoryAsync(_configuration, userInfo.TwitchId, categoryName, userInfo.AccessToken, _logger);
                if (realCategoryName != null)
                {
                    await _messageSender.SendMessageAsync(channel, messagesService.GetMessage("micro", "success", userLang, realCategoryName, commandName));
                    await GameUtils.SaveCategoryToHistoryAsync(_configuration, channel, realCategoryName, username);
                    _logger.LogInformation($"Categoría cambiada por {username} en {channel} usando micro comando {commandName}: {realCategoryName}");
                }
                else
                {
                    await _messageSender.SendMessageAsync(channel, messagesService.GetMessage("micro", "error_change", userLang, commandName));
                    _logger.LogWarning($"Error al cambiar categoría en {channel} por {username} con micro comando {commandName}");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error procesando micro comando {commandName} para {channel}");
                using var scopeEx = _serviceScopeFactory.CreateScope();
                var messagesServiceEx = scopeEx.ServiceProvider.GetRequiredService<ICommandMessagesService>();
                await _messageSender.SendMessageAsync(channel, messagesServiceEx.GetMessage("micro", "error_generic", "es"));
            }
        }

        public async Task RefreshMicroCommandsForChannelAsync(string channelName)
        {
            try
            {
                using var scope = _serviceScopeFactory.CreateScope();
                var dbContext = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();

                var microCommands = await dbContext.MicroGameCommands
                    .Where(mc => mc.ChannelName == channelName)
                    .Select(mc => new { mc.ShortCommand, mc.CategoryName })
                    .ToListAsync();

                if (_microCommandsCache.ContainsKey(channelName))
                {
                    _microCommandsCache[channelName].Clear();
                }
                else
                {
                    _microCommandsCache[channelName] = new Dictionary<string, string>();
                }

                foreach (var mc in microCommands)
                {
                    await RegisterMicroCommand(channelName, mc.ShortCommand, mc.CategoryName);
                }

                _logger.LogInformation($"Micro comandos refrescados para canal {channelName}: {microCommands.Count}");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error refrescando micro comandos para canal {channelName}");
            }
        }

        private async Task ProcessCreateCommand(string username, string channel, string chatMessage, string userId, bool isModerator, bool isLeadModerator, bool isVip, bool isSubscriber, bool isBroadcaster)
        {
            try
            {
                using var scope = _serviceScopeFactory.CreateScope();
                var dbContext = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                var scriptingService = scope.ServiceProvider.GetRequiredService<ScriptingService>();

                var messagesService = scope.ServiceProvider.GetRequiredService<ICommandMessagesService>();
                var createCommand = new Decatron.Custom.Commands.CreateCommand(dbContext, _configuration, scriptingService, messagesService);
                // Antes se armaba con el constructor corto, sin badges — IsBroadcaster/
                // IsModerator quedaban siempre en false, asi que !crear solo funcionaba
                // para system admins. Encontrado el 6 ago 2026 al construir !editcom/!delcom
                // sobre el mismo patron y notar que heredaban el mismo bug.
                var ctx = new CommandContext(username, channel, chatMessage, userId)
                {
                    IsModerator = isModerator,
                    IsLeadModerator = isLeadModerator,
                    IsVip = isVip,
                    IsSubscriber = isSubscriber,
                    IsBroadcaster = isBroadcaster
                };
                await createCommand.ExecuteAsync(ctx, _messageSender);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error procesando comando !crear de {username} en {channel}");
                using var errScope = _serviceScopeFactory.CreateScope();
                var messagesService = errScope.ServiceProvider.GetRequiredService<ICommandMessagesService>();
                var lang = await GetChannelLanguageAsync(channel);
                await _messageSender.SendMessageAsync(channel, messagesService.GetMessage("command_service", "error_generic", lang));
            }
        }

        private async Task ProcessEditCommand(string username, string channel, string chatMessage, string userId, bool isModerator, bool isLeadModerator, bool isVip, bool isSubscriber, bool isBroadcaster)
        {
            try
            {
                using var scope = _serviceScopeFactory.CreateScope();
                var dbContext = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                var messagesService = scope.ServiceProvider.GetRequiredService<ICommandMessagesService>();
                var editCommand = new Decatron.Custom.Commands.EditCommand(dbContext, messagesService);
                var ctx = new CommandContext(username, channel, chatMessage, userId)
                {
                    IsModerator = isModerator,
                    IsLeadModerator = isLeadModerator,
                    IsVip = isVip,
                    IsSubscriber = isSubscriber,
                    IsBroadcaster = isBroadcaster
                };
                await editCommand.ExecuteAsync(ctx, _messageSender);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error procesando comando !editcom de {username} en {channel}");
                using var errScope = _serviceScopeFactory.CreateScope();
                var messagesService = errScope.ServiceProvider.GetRequiredService<ICommandMessagesService>();
                var lang = await GetChannelLanguageAsync(channel);
                await _messageSender.SendMessageAsync(channel, messagesService.GetMessage("command_service", "error_generic", lang));
            }
        }

        private async Task ProcessDeleteCommand(string username, string channel, string chatMessage, string userId, bool isModerator, bool isLeadModerator, bool isVip, bool isSubscriber, bool isBroadcaster)
        {
            try
            {
                using var scope = _serviceScopeFactory.CreateScope();
                var dbContext = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                var messagesService = scope.ServiceProvider.GetRequiredService<ICommandMessagesService>();
                var deleteCommand = new Decatron.Custom.Commands.DeleteCommand(dbContext, messagesService);
                var ctx = new CommandContext(username, channel, chatMessage, userId)
                {
                    IsModerator = isModerator,
                    IsLeadModerator = isLeadModerator,
                    IsVip = isVip,
                    IsSubscriber = isSubscriber,
                    IsBroadcaster = isBroadcaster
                };
                await deleteCommand.ExecuteAsync(ctx, _messageSender);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error procesando comando !delcom de {username} en {channel}");
                using var errScope = _serviceScopeFactory.CreateScope();
                var messagesService = errScope.ServiceProvider.GetRequiredService<ICommandMessagesService>();
                var lang = await GetChannelLanguageAsync(channel);
                await _messageSender.SendMessageAsync(channel, messagesService.GetMessage("command_service", "error_generic", lang));
            }
        }

        public List<string> GetAvailableCommands()
        {
            var commands = _commands.Keys.ToList();
            commands.Add("!g"); // Agregar !g manualmente
            commands.Add("!crear"); // Agregar !crear manualmente
            commands.Add("!editcom");
            commands.Add("!delcom");
            return commands;
        }

        public List<string> GetAvailableMicroCommands(string channel)
        {
            if (_microCommandsCache.ContainsKey(channel))
            {
                return _microCommandsCache[channel].Keys.ToList();
            }
            return new List<string>();
        }

        public ICommand GetCommand(string name)
        {
            _commands.TryGetValue(name.ToLower(), out var command);
            return command;
        }

        /// <summary>
        /// Pasa el mensaje por la cadena de moderación y ejecuta la acción en su plataforma
        /// (Twitch o Kick). Devuelve true si el mensaje salió del chat (borrado, timeout o ban):
        /// ahí no se ejecuta el comando que traía.
        /// </summary>
        private async Task<bool> CheckMessageModerationAsync(string username, string channel, string message, string userId, string? messageId,
            bool isModerator, bool isLeadModerator, bool isVip, bool isSubscriber, bool isBroadcaster, Dictionary<string, object>? metadata)
        {
            try
            {
                using var scope = _serviceScopeFactory.CreateScope();
                var factory = scope.ServiceProvider.GetRequiredService<Moderation.ChatModeratorFactory>();

                // Filtros, strikes e historial se guardan con el nombre del canal en el dashboard
                // (el login de Twitch, o "kick_<id>" en Kick), no con el kick_id que llega del webhook
                var modChannel = await factory.ResolveAsync(channel);
                if (modChannel == null)
                    return false;

                if (!isBroadcaster && !isLeadModerator && !isModerator)
                {
                    // Búfer para !nuke, repetidos y copypasta: solo quien puede ser sancionado
                    Decatron.Core.Services.Moderation.RecentChatBuffer.Add(modChannel.Key, username, message, userId);

                    // Disparo automático del pánico por cuentas nuevas escribiendo (solo Twitch; nunca frena el mensaje)
                    if (!modChannel.IsKick)
                    {
                        var panic = scope.ServiceProvider.GetRequiredService<Moderation.PanicModeService>();
                        try { await panic.OnChatAsync(modChannel.Key, userId); }
                        catch (Exception panicEx) { _logger.LogWarning(panicEx, "[PÁNICO] Error contando cuentas nuevas en {Channel}", channel); }
                    }
                }
                var moderationService = scope.ServiceProvider.GetRequiredService<Decatron.Core.Services.ModerationService>();

                var verdict = await moderationService.EvaluateAsync(
                    new Decatron.Core.Services.Moderation.ModerationMessage
                    {
                        Channel = modChannel.Key,
                        Platform = modChannel.Platform,
                        Username = username,
                        ChatterUserId = userId,
                        Text = message,
                        TextWithoutEmotes = metadata != null && metadata.TryGetValue("text-without-emotes", out var plain) ? plain?.ToString() : null,
                        EmoteCount = metadata != null && metadata.TryGetValue("emote-count", out var emotes) && emotes is int n ? n : 0,
                        MessageId = messageId,
                        IsBroadcaster = isBroadcaster,
                        IsLeadModerator = isLeadModerator,
                        IsModerator = isModerator,
                        IsVip = isVip,
                        IsSubscriber = isSubscriber
                    },
                    () => Moderation.ModerationPermissions.HasControlTotalAsync(scope.ServiceProvider, modChannel, userId));

                if (verdict == null)
                    return false;

                await ExecuteModerationActionAsync(factory.For(modChannel), channel, new Moderation.ModerationTarget(username, userId), messageId, verdict);
                return verdict.RemovesMessage;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error verificando moderación para mensaje de {username} en {channel}");
                return false;
            }
        }

        /// <summary>
        /// Ejecuta la acción que decidió la moderación y avisa en el chat
        /// </summary>
        private async Task ExecuteModerationActionAsync(Moderation.IChatModerator moderator, string channel, Moderation.ModerationTarget target, string? messageId,
            Decatron.Core.Services.Moderation.ModerationVerdict verdict)
        {
            var action = verdict.Action;
            try
            {
                var config = verdict.Config;

                string Prepare(string template) => template
                    .Replace("$(user)", target.Username)
                    .Replace("$(strike)", verdict.StrikeLevel.ToString())
                    .Replace("$(word)", verdict.Hit.Detail);

                // Un filtro con mensaje propio lo usa para cualquier acción; si no, el de cada acción
                string ChatMessage(string actionMessage) => Prepare(verdict.FilterMessage ?? actionMessage);

                switch (action)
                {
                    case "warning":
                        await _messageSender.SendMessageAsync(channel, ChatMessage(config.WarningMessage));
                        break;

                    case "delete":
                        if (!string.IsNullOrEmpty(messageId))
                            await moderator.DeleteMessageAsync(messageId);
                        else
                            _logger.LogWarning($"⚠️ [MODERACIÓN] No se puede borrar mensaje de {target.Username}: messageId no disponible");
                        await _messageSender.SendMessageAsync(channel, ChatMessage(config.DeleteMessage));
                        break;

                    case "timeout_30s":
                    case "timeout_1m":
                    case "timeout_5m":
                    case "timeout_10m":
                    case "timeout_30m":
                    case "timeout_1h":
                        int duration = action switch
                        {
                            "timeout_30s" => 30,
                            "timeout_1m" => 60,
                            "timeout_5m" => 300,
                            "timeout_10m" => 600,
                            "timeout_30m" => 1800,
                            "timeout_1h" => 3600,
                            _ => 60
                        };
                        await moderator.TimeoutAsync(target, duration, verdict.Hit.Reason);
                        await _messageSender.SendMessageAsync(channel, ChatMessage(config.TimeoutMessage));
                        break;

                    case "ban":
                        await moderator.BanAsync(target, verdict.Hit.Reason);
                        // Ban directo por severidad "severo" (sin strikes) tiene su propio mensaje
                        await _messageSender.SendMessageAsync(channel,
                            ChatMessage(verdict.StrikeLevel == 0 ? config.SeveroMessage : config.BanMessage));
                        break;

                    default:
                        _logger.LogWarning($"⚠️ [MODERACIÓN] Acción desconocida: {action}");
                        break;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error ejecutando acción de moderación {action} para {target.Username} en {channel}");
            }
        }

        private async Task<string> GetChannelLanguageAsync(string channel)
        {
            try
            {
                using var scope = _serviceScopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                var lang = await db.Users
                    .Where(u => u.Login == channel.ToLower())
                    .Select(u => u.PreferredLanguage)
                    .FirstOrDefaultAsync();
                return lang ?? "es";
            }
            catch { return "es"; }
        }
    }
}