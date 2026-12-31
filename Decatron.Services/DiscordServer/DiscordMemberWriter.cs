using Decatron.Discord.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Decatron.Services.DiscordServer;

/// <summary>Cambios sobre una persona de un servidor. Repetir cualquiera de ellos deja lo mismo, así que se pueden reintentar.</summary>
public interface IDiscordMemberWriter
{
    Task AddRoleAsync(string guildId, string userId, string roleId, string reason);
    Task RemoveRoleAsync(string guildId, string userId, string roleId, string reason);
    /// <summary>null quita el apodo.</summary>
    Task SetNickAsync(string guildId, string userId, string? nick, string reason);
    /// <summary>null quita el silencio.</summary>
    Task SetTimeoutAsync(string guildId, string userId, DateTimeOffset? until, string reason);
}

public class DiscordMemberWriter : IDiscordMemberWriter
{
    private readonly DiscordHttp _discord;
    public DiscordMemberWriter(IHttpClientFactory http, IOptions<DiscordSettings> settings, ILogger<DiscordMemberWriter> logger) => _discord = new DiscordHttp(http, settings.Value.BotToken, logger);

    public Task AddRoleAsync(string g, string u, string role, string reason) => SendAsync(HttpMethod.Put, $"/guilds/{g}/members/{u}/roles/{role}", null, reason);
    public Task RemoveRoleAsync(string g, string u, string role, string reason) => SendAsync(HttpMethod.Delete, $"/guilds/{g}/members/{u}/roles/{role}", null, reason);
    public Task SetNickAsync(string g, string u, string? nick, string reason) => SendAsync(HttpMethod.Patch, $"/guilds/{g}/members/{u}", new { nick }, reason);
    public Task SetTimeoutAsync(string g, string u, DateTimeOffset? until, string reason) => SendAsync(HttpMethod.Patch, $"/guilds/{g}/members/{u}", new { communication_disabled_until = until?.UtcDateTime.ToString("o") }, reason);

    private async Task SendAsync(HttpMethod method, string path, object? body, string reason) { using var _ = await _discord.SendAsync(method, path, body, reason); }
}
