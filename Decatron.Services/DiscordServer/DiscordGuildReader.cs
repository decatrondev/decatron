using System.Globalization;
using System.Text.Json;
using Decatron.Discord.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Decatron.Services.DiscordServer;

// Lectura de un servidor de Discord para el panel del streamer (.dev/plans/DISCORD_SERVIDORES_PLAN.md, parte 1). Solo lee.

public record GuildSummary(string Id, string Name, string? IconUrl, string OwnerId, bool Community, int MemberCount)
{
    /// <summary>Canales que Discord no deja borrar mientras el servidor sea de comunidad: el de reglas y el de actualizaciones.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public HashSet<string> RequiredChannels { get; init; } = new();
}
public record GuildRole(string Id, string Name, int Color, int Position, ulong Permissions, bool Managed, bool Hoist, bool Mentionable);
/// <summary>Private: @everyone no lo ve.</summary>
public record GuildChannel(string Id, string Name, int Type, string? ParentId, int Position, string? Topic, bool Private)
{
    [System.Text.Json.Serialization.JsonIgnore] public int Slowmode { get; init; }
    /// <summary>Permisos propios del canal, con el formato del diseñador.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public List<DesignOverwrite> Overwrites { get; init; } = new();
}
public sealed record ChannelGroup(string? Id, string? Name, bool Private, List<GuildChannel> Channels);
public record GuildMember(string Id, string Username, string? GlobalName, string? Nick, string AvatarUrl, List<string> RoleIds,
    DateTimeOffset? JoinedAt, bool Bot, DateTimeOffset? TimeoutUntil)
{
    public string DisplayName => Nick ?? GlobalName ?? Username;
}
/// <summary>Partial: el servidor tiene más miembros de los que se leen de una vez.</summary>
public record GuildMemberList(List<GuildMember> Items, bool Partial);

public record GuildBan(string Id, string Name, string Username, string AvatarUrl, string? Reason);
public record GuildBanList(List<GuildBan> Items, bool Partial);

public interface IDiscordGuildReader
{
    Task<GuildSummary> GetGuildAsync(string guildId, bool fresh = false);
    Task<List<GuildRole>> GetRolesAsync(string guildId, bool fresh = false);
    Task<List<GuildChannel>> GetChannelsAsync(string guildId, bool fresh = false);
    /// <summary>null si esa persona no está en el servidor.</summary>
    Task<GuildMember?> GetMemberAsync(string guildId, string userId, bool fresh = false);
    Task<GuildMember> GetBotAsync(string guildId, bool fresh = false);
    /// <summary>Personas por rol (sin @everyone).</summary>
    Task<Dictionary<string, int>> GetRoleCountsAsync(string guildId, bool fresh = false);
    Task<GuildMemberList> GetMembersAsync(string guildId, bool fresh = false);
    /// <summary>Búsqueda de Discord: solo nombres o apodos que EMPIEZAN por el texto.</summary>
    Task<List<GuildMember>> SearchMembersAsync(string guildId, string query);
    /// <summary>Decatron acaba de cambiar a esta persona: la lista guardada se pone al día sin volver a leer el servidor entero.</summary>
    void Remember(string guildId, GuildMember member) { }
    /// <summary>Decatron acaba de expulsar, vetar o quitar el veto a esta persona.</summary>
    void Forget(string guildId, string userId) { }
    Task<GuildBanList> GetBansAsync(string guildId, bool fresh = false) => throw new NotSupportedException();
    /// <summary>Se pregunta a Discord en el momento.</summary>
    Task<bool> IsBannedAsync(string guildId, string userId) => throw new NotSupportedException();
}

public class DiscordGuildReader : IDiscordGuildReader
{
    /// <summary>Discord entrega 1000 por página; más allá de este tope la lista se marca como parcial.</summary>
    public const int PageSize = 1000, MaxPages = 10;
    private static readonly TimeSpan Short = TimeSpan.FromSeconds(30), Long = TimeSpan.FromMinutes(2);

    private readonly DiscordHttp _discord;
    private readonly IMemoryCache _cache;
    private readonly object _gate = new();

    public DiscordGuildReader(IHttpClientFactory http, IOptions<DiscordSettings> settings, IMemoryCache cache, ILogger<DiscordGuildReader> logger)
    {
        _discord = new DiscordHttp(http, settings.Value.BotToken, logger);
        _cache = cache;
    }

    public Task<GuildSummary> GetGuildAsync(string guildId, bool fresh = false) => Cached($"guild:{guildId}", Short, fresh, async () =>
    {
        using var d = await _discord.SendAsync(HttpMethod.Get, $"/guilds/{guildId}?with_counts=true");
        var g = d.RootElement;
        var id = Str(g, "id")!;
        var icon = Str(g, "icon");
        var community = g.TryGetProperty("features", out var f) && f.EnumerateArray().Any(x => x.GetString() == "COMMUNITY");
        return new GuildSummary(id, Str(g, "name") ?? "", icon == null ? null : $"https://cdn.discordapp.com/icons/{id}/{icon}.png", Str(g, "owner_id") ?? "",
            community, Int(g, "approximate_member_count"))
        { RequiredChannels = !community ? new() : new[] { Str(g, "rules_channel_id"), Str(g, "public_updates_channel_id") }.OfType<string>().ToHashSet() };
    });

    public Task<List<GuildRole>> GetRolesAsync(string guildId, bool fresh = false) => Cached($"roles:{guildId}", Short, fresh, async () =>
    {
        using var d = await _discord.SendAsync(HttpMethod.Get, $"/guilds/{guildId}/roles");
        return d.RootElement.EnumerateArray().Select(r => new GuildRole(Str(r, "id")!, Str(r, "name") ?? "",
            r.TryGetProperty("colors", out var c) && c.ValueKind == JsonValueKind.Object ? Int(c, "primary_color") : Int(r, "color"),
            Int(r, "position"), ulong.TryParse(Str(r, "permissions"), out var p) ? p : 0, Bool(r, "managed"), Bool(r, "hoist"), Bool(r, "mentionable"))).ToList();
    });

    public Task<List<GuildChannel>> GetChannelsAsync(string guildId, bool fresh = false) => Cached($"channels:{guildId}", Short, fresh, async () =>
    {
        using var d = await _discord.SendAsync(HttpMethod.Get, $"/guilds/{guildId}/channels");
        return d.RootElement.EnumerateArray().Select(c => new GuildChannel(Str(c, "id")!, Str(c, "name") ?? "", Int(c, "type"), Str(c, "parent_id"),
            Int(c, "position"), Str(c, "topic"), HiddenFromEveryone(c, guildId)) { Slowmode = Int(c, "rate_limit_per_user"), Overwrites = OverwritesOf(c) }).ToList();
    });

    public Task<GuildMember?> GetMemberAsync(string guildId, string userId, bool fresh = false) => Cached($"member:{guildId}:{userId}", Short, fresh, async () =>
    {
        try
        {
            using var d = await _discord.SendAsync(HttpMethod.Get, $"/guilds/{guildId}/members/{userId}");
            return Member(d.RootElement, guildId);
        }
        catch (DiscordApiException ex) when (ex.Code is 10007 or 10013) { return null; } // no es miembro / no existe
    });

    public async Task<GuildMember> GetBotAsync(string guildId, bool fresh = false)
    {
        var id = await Cached("bot", TimeSpan.FromHours(1), false, async () =>
        {
            using var me = await _discord.SendAsync(HttpMethod.Get, "/users/@me");
            return Str(me.RootElement, "id")!;
        });
        return await GetMemberAsync(guildId, id, fresh) ?? throw new DiscordApiException(404, 10007, "El bot no está en el servidor");
    }

    public Task<Dictionary<string, int>> GetRoleCountsAsync(string guildId, bool fresh = false) => Cached($"counts:{guildId}", Long, fresh, async () =>
    {
        using var d = await _discord.SendAsync(HttpMethod.Get, $"/guilds/{guildId}/roles/member-counts");
        return d.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());
    });

    public Task<GuildMemberList> GetMembersAsync(string guildId, bool fresh = false) => Cached($"members:{guildId}", Long, fresh, async () =>
    {
        var all = new List<GuildMember>();
        var after = "0";
        for (var page = 0; page < MaxPages; page++)
        {
            using var d = await _discord.SendAsync(HttpMethod.Get, $"/guilds/{guildId}/members?limit={PageSize}&after={after}");
            var items = d.RootElement.EnumerateArray().Select(m => Member(m, guildId)!).ToList();
            all.AddRange(items);
            if (items.Count < PageSize) return new GuildMemberList(all, false);
            after = items[^1].Id;
        }
        return new GuildMemberList(all, true);
    });

    public async Task<List<GuildMember>> SearchMembersAsync(string guildId, string query)
    {
        using var d = await _discord.SendAsync(HttpMethod.Get, $"/guilds/{guildId}/members/search?limit=100&query={Uri.EscapeDataString(query)}");
        return d.RootElement.EnumerateArray().Select(m => Member(m, guildId)!).ToList();
    }

    public void Remember(string guildId, GuildMember member)
    {
        lock (_gate)
        {
            _cache.Set($"discord_guild_reader:member:{guildId}:{member.Id}", Task.FromResult<GuildMember?>(member), Short);
            _cache.Remove($"discord_guild_reader:counts:{guildId}");
            var key = $"discord_guild_reader:members:{guildId}";
            if (_cache.TryGetValue(key, out Task<GuildMemberList>? list) && list is { IsCompletedSuccessfully: true } && list.Result.Items.Any(m => m.Id == member.Id))
                _cache.Set(key, Task.FromResult(list.Result with { Items = list.Result.Items.Select(m => m.Id == member.Id ? member : m).ToList() }), Long);
        }
    }

    public void Forget(string guildId, string userId)
    {
        lock (_gate)
        {
            foreach (var key in new[] { $"member:{guildId}:{userId}", $"counts:{guildId}", $"guild:{guildId}", $"bans:{guildId}" }) _cache.Remove("discord_guild_reader:" + key);
            var list = $"discord_guild_reader:members:{guildId}";
            if (_cache.TryGetValue(list, out Task<GuildMemberList>? members) && members is { IsCompletedSuccessfully: true } && members.Result.Items.Any(m => m.Id == userId))
                _cache.Set(list, Task.FromResult(members.Result with { Items = members.Result.Items.Where(m => m.Id != userId).ToList() }), Long);
        }
    }

    public Task<GuildBanList> GetBansAsync(string guildId, bool fresh = false) => Cached($"bans:{guildId}", Long, fresh, async () =>
    {
        var all = new List<GuildBan>();
        var after = "0";
        for (var page = 0; page < MaxPages; page++)
        {
            using var d = await _discord.SendAsync(HttpMethod.Get, $"/guilds/{guildId}/bans?limit={PageSize}&after={after}");
            var items = d.RootElement.EnumerateArray().Select(b =>
            {
                var u = b.GetProperty("user");
                return new GuildBan(Str(u, "id")!, Str(u, "global_name") ?? Str(u, "username") ?? "", Str(u, "username") ?? "", Avatar(u), Str(b, "reason"));
            }).ToList();
            all.AddRange(items);
            if (items.Count < PageSize) return new GuildBanList(all, false);
            after = items.MaxBy(b => ulong.Parse(b.Id))!.Id;
        }
        return new GuildBanList(all, true);
    });

    public async Task<bool> IsBannedAsync(string guildId, string userId)
    {
        try { using var _ = await _discord.SendAsync(HttpMethod.Get, $"/guilds/{guildId}/bans/{userId}"); return true; }
        catch (DiscordApiException ex) when (ex.Code is 10026 or 10013) { return false; } // sin veto / esa cuenta no existe
    }

    // Se guarda la tarea y no el resultado: dos personas mirando el mismo servidor comparten la lectura. Un fallo no se guarda.
    private async Task<T> Cached<T>(string key, TimeSpan ttl, bool fresh, Func<Task<T>> load)
    {
        key = "discord_guild_reader:" + key;
        Task<T>? task;
        lock (_gate)
        {
            if (fresh || !_cache.TryGetValue(key, out task) || task == null)
            {
                task = load();
                _cache.Set(key, task, ttl);
            }
        }
        try { return await task; }
        catch
        {
            lock (_gate) if (_cache.TryGetValue(key, out Task<T>? current) && current == task) _cache.Remove(key);
            throw;
        }
    }

    private static GuildMember? Member(JsonElement m, string guildId)
    {
        if (!m.TryGetProperty("user", out var u)) return null;
        var id = Str(u, "id")!;
        var own = Str(m, "avatar");
        var url = own != null ? $"https://cdn.discordapp.com/guilds/{guildId}/users/{id}/avatars/{own}.png?size=64" : Avatar(u);
        return new GuildMember(id, Str(u, "username") ?? "", Str(u, "global_name"), Str(m, "nick"), url,
            m.TryGetProperty("roles", out var r) ? r.EnumerateArray().Select(x => x.GetString()!).ToList() : new(),
            Date(m, "joined_at"), Bool(u, "bot"), Date(m, "communication_disabled_until"));
    }

    private static string Avatar(JsonElement user)
    {
        var id = Str(user, "id")!;
        return Str(user, "avatar") is { } avatar ? $"https://cdn.discordapp.com/avatars/{id}/{avatar}.png?size=64"
            : $"https://cdn.discordapp.com/embed/avatars/{(ulong.TryParse(id, out var n) ? (n >> 22) % 6 : 0)}.png";
    }

    private static bool HiddenFromEveryone(JsonElement channel, string guildId)
        => channel.TryGetProperty("permission_overwrites", out var list) && list.ValueKind == JsonValueKind.Array && list.EnumerateArray().Any(o =>
            Str(o, "id") == guildId && ulong.TryParse(Str(o, "deny"), out var deny) && (deny & DiscordPermissionBits.ViewChannel) != 0);

    private static List<DesignOverwrite> OverwritesOf(JsonElement channel)
        => channel.TryGetProperty("permission_overwrites", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(o => new DesignOverwrite { Target = (Int(o, "type") == 1 ? "m:" : "") + Str(o, "id"), Allow = Str(o, "allow") ?? "0", Deny = Str(o, "deny") ?? "0" })
                .Where(o => o.Allow != "0" || o.Deny != "0").ToList()
            : new();

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static int Int(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
    private static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    private static DateTimeOffset? Date(JsonElement e, string name)
        => DateTimeOffset.TryParse(Str(e, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
}

public static class GuildChannelTree
{
    /// <summary>Mismo orden que Discord: sueltos primero, categorías por posición y, dentro, los de voz al final.</summary>
    public static List<ChannelGroup> Build(List<GuildChannel> channels)
    {
        static bool Voice(GuildChannel c) => c.Type is 2 or 13;
        var categories = channels.Where(c => c.Type == 4).OrderBy(c => c.Position).ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
        List<GuildChannel> Of(string? parent) => channels.Where(c => c.Type != 4 && c.ParentId == parent)
            .OrderBy(Voice).ThenBy(c => c.Position).ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
        var known = categories.Select(c => c.Id).ToHashSet();
        var loose = channels.Where(c => c.Type != 4 && (c.ParentId == null || !known.Contains(c.ParentId))).OrderBy(Voice).ThenBy(c => c.Position).ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
        var groups = categories.Select(c => new ChannelGroup(c.Id, c.Name, c.Private, Of(c.Id))).ToList();
        if (loose.Count > 0) groups.Insert(0, new ChannelGroup(null, null, false, loose));
        return groups;
    }
}
