using System.Text.Json;
using Decatron.Discord.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Decatron.Services.DiscordServer;

/// <summary>Cambios que hace el diseñador en un servidor. Borrar no tiene vuelta atrás: solo lo llama ServerDesignApplier con lo que la persona marcó y confirmó.</summary>
public interface IDiscordGuildWriter
{
    /// <summary>Devuelven el id de lo creado.</summary>
    Task<string> CreateRoleAsync(string guildId, object body, string reason);
    Task<string> CreateChannelAsync(string guildId, object body, string reason);
    Task ModifyRoleAsync(string guildId, string roleId, object body, string reason);
    Task ModifyChannelAsync(string channelId, object body, string reason);
    Task DeleteRoleAsync(string guildId, string roleId, string reason);
    /// <summary>También categorías: sus canales no se borran, quedan sin categoría.</summary>
    Task DeleteChannelAsync(string channelId, string reason);
    Task OrderRolesAsync(string guildId, List<(string Id, int Position)> positions, string reason);
    Task OrderChannelsAsync(string guildId, List<(string Id, int Position)> positions, string reason);
}

public class DiscordGuildWriter : IDiscordGuildWriter
{
    private readonly DiscordHttp _discord;
    public DiscordGuildWriter(IHttpClientFactory http, IOptions<DiscordSettings> settings, ILogger<DiscordGuildWriter> logger) => _discord = new DiscordHttp(http, settings.Value.BotToken, logger);

    public Task<string> CreateRoleAsync(string guildId, object body, string reason) => CreateAsync($"/guilds/{guildId}/roles", body, reason);
    public Task<string> CreateChannelAsync(string guildId, object body, string reason) => CreateAsync($"/guilds/{guildId}/channels", body, reason);
    public Task ModifyRoleAsync(string guildId, string roleId, object body, string reason) => PatchAsync($"/guilds/{guildId}/roles/{roleId}", body, reason);
    public Task ModifyChannelAsync(string channelId, object body, string reason) => PatchAsync($"/channels/{channelId}", body, reason);
    public Task DeleteRoleAsync(string guildId, string roleId, string reason) => DeleteAsync($"/guilds/{guildId}/roles/{roleId}", reason);
    public Task DeleteChannelAsync(string channelId, string reason) => DeleteAsync($"/channels/{channelId}", reason);
    public Task OrderRolesAsync(string guildId, List<(string Id, int Position)> positions, string reason) => PatchAsync($"/guilds/{guildId}/roles", Positions(positions), reason);
    public Task OrderChannelsAsync(string guildId, List<(string Id, int Position)> positions, string reason) => PatchAsync($"/guilds/{guildId}/channels", Positions(positions), reason);

    private static object Positions(List<(string Id, int Position)> list) => list.Select(p => new { id = p.Id, position = p.Position }).ToList();

    private async Task<string> CreateAsync(string path, object body, string reason)
    {
        using var d = await _discord.SendAsync(HttpMethod.Post, path, body, reason);
        return d.RootElement.GetProperty("id").GetString()!;
    }

    private async Task DeleteAsync(string path, string reason) { using var _ = await _discord.SendAsync(HttpMethod.Delete, path, null, reason); }
    private async Task PatchAsync(string path, object body, string reason) { using var _ = await _discord.SendAsync(HttpMethod.Patch, path, body, reason); }
}
