using System;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.Series
{
    /// <summary>
    /// Comprueba que la cuenta de Minecraft es de quien pide entrar, igual que lo hace un servidor de Minecraft: el bot da un número al azar,
    /// el launcher lo presenta a Mojang con la sesión de la persona («join») y el bot le pregunta a Mojang quién lo presentó («hasJoined»).
    /// El bot nunca recibe la llave de Minecraft. Cada número sirve una vez, para una persona y por cinco minutos.
    /// </summary>
    public sealed class MinecraftProof
    {
        private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);

        private readonly IHttpClientFactory _http;
        private readonly IMemoryCache _cache;
        private readonly ILogger<MinecraftProof> _logger;

        public MinecraftProof(IHttpClientFactory http, IMemoryCache cache, ILogger<MinecraftProof> logger) { _http = http; _cache = cache; _logger = logger; }

        private static string Key(long personId) => "series-mc-proof:" + personId;

        /// <summary>Un número nuevo para esta persona; anula el anterior.</summary>
        public string Start(long personId)
        {
            var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(20)).ToLowerInvariant();
            _cache.Set(Key(personId), id, Ttl);
            return id;
        }

        /// <summary>Code: ok | proof_expired (pedir otro número) | proof_failed (Mojang no lo reconoce) | mojang_down.</summary>
        public async Task<(string Code, string Uuid, string Name)> CheckAsync(long personId, string? name, CancellationToken ct = default)
        {
            if (!SeriesRules.IsMcName(name)) return ("invalid_mc", "", "");
            if (!_cache.TryGetValue(Key(personId), out string? id) || id == null) return ("proof_expired", "", "");
            _cache.Remove(Key(personId));
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(TimeSpan.FromSeconds(10));
                using var res = await _http.CreateClient().GetAsync($"https://sessionserver.mojang.com/session/minecraft/hasJoined?username={Uri.EscapeDataString(name!)}&serverId={id}", limit.Token);
                if (res.StatusCode == HttpStatusCode.NoContent) return ("proof_failed", "", "");
                if (!res.IsSuccessStatusCode)
                {
                    _logger.LogWarning("[Series] Mojang respondió {Status} al comprobar una cuenta", (int)res.StatusCode);
                    return ("mojang_down", "", "");
                }
                return Read(await res.Content.ReadAsStringAsync(limit.Token));
            }
            catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
            {
                _logger.LogWarning(ex, "[Series] Mojang no respondió al comprobar una cuenta");
                return ("mojang_down", "", "");
            }
        }

        /// <summary>La respuesta de Mojang: { id, name }. Cualquier otra cosa no prueba nada.</summary>
        public static (string Code, string Uuid, string Name) Read(string body)
        {
            try
            {
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return ("proof_failed", "", "");
                var uuid = SeriesRules.NormalizeUuid(root.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null);
                var name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                return uuid != null && SeriesRules.IsMcName(name) ? ("ok", uuid, name!) : ("proof_failed", "", "");
            }
            catch (JsonException) { return ("proof_failed", "", ""); }
        }
    }
}
