// UserFunction.cs adaptado
using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using System.Collections.Generic;
using System.Linq;
using Decatron.Core.Helpers;
using Decatron.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace Decatron.Core.Functions
{
    public class UserFunction
    {
        private readonly IConfiguration _configuration;
        private readonly Decatron.Services.TwitchApiService _twitchApi;
        private readonly IBotListService _botList;
        private readonly ILogger<UserFunction> _logger;

        public UserFunction(IConfiguration configuration, Decatron.Services.TwitchApiService twitchApi,
            IBotListService botList, ILogger<UserFunction> logger)
        {
            _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
            _twitchApi = twitchApi;
            _botList = botList;
            _logger = logger;
        }

        public string Execute(string userName, string[] args)
        {
            if (args != null && args.Length > 0 && args[0].ToLower() == "touser")
            {
                if (args.Length > 1)
                {
                    return args[1];
                }
                return userName;
            }
            return userName;
        }

        /// <summary>Una persona al azar del chat; vacío si no se pudo leer o no hay nadie</summary>
        public async Task<string> GetRandomUser(string channelName)
        {
            var list = await GetRandomUsersAsync(channelName, 1);
            return list.Count > 0 ? list[0] : "";
        }

        /// <summary>
        /// Personas distintas al azar del chat de Twitch (todas las páginas de la lista), sin el bot
        /// de Decatron ni los bots de la lista del canal (globales y propios). Si hay menos personas
        /// que lugares, se repiten; si no se pudo leer el chat o no hay nadie, devuelve una lista vacía.
        /// </summary>
        public async Task<List<string>> GetRandomUsersAsync(string channelName, int count)
        {
            try
            {
                if (count <= 0 || string.IsNullOrWhiteSpace(channelName)) return new List<string>();

                var broadcasterId = await Utils.GetBroadcasterIdFromDatabaseAsync(_configuration, channelName);
                if (string.IsNullOrEmpty(broadcasterId)) return new List<string>();

                var (chatters, _) = await _twitchApi.GetAllChattersAsync(broadcasterId);
                if (chatters == null || chatters.Count == 0) return new List<string>();

                var botId = await Utils.GetBotIdFromDatabaseAsync(_configuration);
                var pool = chatters
                    .Where(c => !string.IsNullOrWhiteSpace(c.user_login) && (string.IsNullOrEmpty(botId) || c.user_id != botId))
                    .Select(c => c.user_login)
                    .ToList();

                return await RandomUserPicker.PickAsync(pool, count,
                    async login => await _botList.GetEffectsAsync("twitch", channelName, login) != null,
                    Random.Shared);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "No se pudo elegir personas al azar en {Channel}", channelName);
                return new List<string>();
            }
        }
    }
}
