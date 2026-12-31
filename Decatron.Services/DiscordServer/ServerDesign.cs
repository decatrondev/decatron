using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Decatron.Services.DiscordServer;

// Borrador del diseñador (.dev/plans/DISCORD_SERVIDORES_PLAN.md, parte 2). Lo existente lleva su id de Discord también como clave;
// lo nuevo, una clave «n…». Los permisos viajan como texto porque no caben con seguridad en un número de JavaScript.

/// <summary>Permisos propios de un rol en un canal. Target: clave del rol o «m:id» si en Discord se pusieron a una persona.</summary>
public class DesignOverwrite { public string Target { get; set; } = ""; public string Allow { get; set; } = "0"; public string Deny { get; set; } = "0"; }

public class DesignRole
{
    public string Key { get; set; } = "";
    public string? Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>#rrggbb, o null si no tiene color.</summary>
    public string? Color { get; set; }
    public bool Hoist { get; set; }
    public bool Mentionable { get; set; }
    public string Permissions { get; set; } = "0";
    public bool Managed { get; set; }
    /// <summary>Marcado para borrar en Discord. Solo en lo que ya existe; se puede desmarcar hasta aplicar.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Delete { get; set; }
}

public class DesignChannel
{
    public string Key { get; set; } = "";
    public string? Id { get; set; }
    public string Name { get; set; } = "";
    public int Type { get; set; }
    public string? Topic { get; set; }
    public int Slowmode { get; set; }
    /// <summary>Usa los permisos de su categoría (Overwrites va vacío).</summary>
    public bool Sync { get; set; }
    public List<DesignOverwrite> Overwrites { get; set; } = new();
    /// <summary>Marcado para borrar en Discord. Solo en lo que ya existe; se puede desmarcar hasta aplicar.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Delete { get; set; }
}

public class DesignCategory
{
    public string Key { get; set; } = "";
    public string? Id { get; set; }
    public string Name { get; set; } = "";
    public List<DesignOverwrite> Overwrites { get; set; } = new();
    public List<DesignChannel> Channels { get; set; } = new();
    /// <summary>Marcada para borrar en Discord: sus canales quedan sin categoría, salvo los que también estén marcados. Solo en lo que ya existe; se puede desmarcar hasta aplicar.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Delete { get; set; }
}

public class ServerDesign
{
    /// <summary>Canales sin categoría.</summary>
    public const string Loose = "loose";
    public bool Community { get; set; }
    /// <summary>Del más alto al más bajo; @everyone va el último.</summary>
    public List<DesignRole> Roles { get; set; } = new();
    /// <summary>La primera es siempre «loose».</summary>
    public List<DesignCategory> Categories { get; set; } = new();

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    public string ToJson() => JsonSerializer.Serialize(this, Json);
    public static ServerDesign Parse(string json) => JsonSerializer.Deserialize<ServerDesign>(json, Json) ?? new();
}

public sealed record DesignError(string Code, string? Key = null);

public static class ServerDesignRules
{
    public const int MaxRoles = 250, MaxChannels = 500, MaxPerCategory = 50, MaxName = 100, MaxTopic = 1024, MaxForumTopic = 4096, MaxSlowmode = 21600, MaxBytes = 2_000_000;
    private static readonly HashSet<int> Types = new() { 0, 2, 5, 13, 15 };
    private static readonly Regex NewKey = new("^n[a-z0-9]{4,24}$", RegexOptions.Compiled), Hex = new("^#[0-9a-f]{6}$", RegexOptions.Compiled);

    /// <summary>El servidor tal como está hoy, en forma de borrador.</summary>
    public static ServerDesign FromGuild(GuildSummary guild, List<GuildRole> roles, List<GuildChannel> channels)
    {
        static List<DesignOverwrite> Own(GuildChannel c) => c.Overwrites.OrderBy(o => o.Target, StringComparer.Ordinal).ToList();
        static bool Same(List<DesignOverwrite> a, List<DesignOverwrite> b)
            => a.Count == b.Count && a.Zip(b).All(p => (p.First.Target, p.First.Allow, p.First.Deny) == (p.Second.Target, p.Second.Allow, p.Second.Deny));
        var byId = channels.ToDictionary(c => c.Id);
        var design = new ServerDesign
        {
            Community = guild.Community,
            Roles = roles.OrderBy(r => r.Id == guild.Id).ThenByDescending(r => r.Position).ThenBy(r => r.Id, StringComparer.Ordinal).Select(r => new DesignRole
            {
                Key = r.Id, Id = r.Id, Name = r.Name, Color = r.Color == 0 ? null : $"#{r.Color:x6}", Hoist = r.Hoist, Mentionable = r.Mentionable,
                Permissions = r.Permissions.ToString(CultureInfo.InvariantCulture), Managed = r.Managed
            }).ToList()
        };
        foreach (var g in GuildChannelTree.Build(channels))
        {
            var parent = g.Id == null ? new List<DesignOverwrite>() : Own(byId[g.Id]);
            design.Categories.Add(new DesignCategory
            {
                Key = g.Id ?? ServerDesign.Loose, Id = g.Id, Name = g.Name ?? "", Overwrites = parent,
                Channels = g.Channels.Select(c =>
                {
                    var own = Own(c);
                    var sync = g.Id != null && Same(own, parent);
                    return new DesignChannel { Key = c.Id, Id = c.Id, Name = c.Name, Type = c.Type, Topic = c.Topic, Slowmode = c.Slowmode, Sync = sync, Overwrites = sync ? new() : own };
                }).ToList()
            });
        }
        if (design.Categories.FirstOrDefault()?.Key != ServerDesign.Loose) design.Categories.Insert(0, new DesignCategory { Key = ServerDesign.Loose });
        return design;
    }

    /// <summary>
    /// Roles que esta persona no puede tocar: los de su altura o más (salvo el dueño) y los de la altura del bot o más, porque Discord
    /// tampoco lo dejaría. Los gestionados por integraciones se pueden mover pero no editar.
    /// </summary>
    public static HashSet<string> LockedRoles(GuildSummary guild, List<GuildRole> roles, int personTop, bool isOwner, int botTop)
        => roles.Where(r => r.Id != guild.Id && (r.Position >= botTop || (!isOwner && r.Position >= personTop))).Select(r => r.Id).ToHashSet();

    /// <summary>
    /// null si el borrador es válido. baseDesign: el servidor al empezar; de él sale qué existe y qué no se puede cambiar.
    /// required: canales que Discord no deja borrar (GuildSummary.RequiredChannels).
    /// </summary>
    public static DesignError? Validate(ServerDesign baseDesign, ServerDesign d, ISet<string> locked, ISet<string>? required = null)
    {
        if (d.Roles == null || d.Categories == null || d.Roles.Any(r => r == null) || d.Categories.Any(c => c?.Channels == null || c.Overwrites == null || c.Channels.Any(x => x?.Overwrites == null)))
            return new("invalid");
        var channels = d.Categories.SelectMany(c => c.Channels).ToList();
        if (d.Roles.Count > MaxRoles) return new("too_many_roles");
        if (channels.Count + d.Categories.Count - 1 > MaxChannels) return new("too_many_channels");
        if (d.Categories.FirstOrDefault()?.Key != ServerDesign.Loose || d.Categories.Count(c => c.Key == ServerDesign.Loose) != 1) return new("invalid");

        if (d.Community != baseDesign.Community) return new("invalid");

        var baseRoles = baseDesign.Roles.ToDictionary(r => r.Key);
        var baseCategories = baseDesign.Categories.ToDictionary(c => c.Key);
        var baseChannels = baseDesign.Categories.SelectMany(c => c.Channels).ToDictionary(c => c.Key);
        var keys = d.Roles.Select(r => (r.Key, r.Id, Known: baseRoles.ContainsKey(r.Key ?? "")))
            .Concat(d.Categories.Where(c => c.Key != ServerDesign.Loose).Select(c => (c.Key, c.Id, Known: baseCategories.ContainsKey(c.Key ?? ""))))
            .Concat(channels.Select(c => (c.Key, c.Id, Known: baseChannels.ContainsKey(c.Key ?? "")))).ToList();
        if (keys.Any(k => k.Known ? k.Id != k.Key : k.Id != null || !NewKey.IsMatch(k.Key ?? ""))) return new("unknown_item");
        if (keys.Select(k => k.Key).Distinct().Count() != keys.Count) return new("duplicate_item");
        // Lo que existe nunca se quita del borrador: para borrarlo se marca. Así, que falte algo por error jamás borra nada.
        if (keys.Count(k => k.Known) != baseRoles.Count + baseCategories.Count - 1 + baseChannels.Count) return new("missing_item");

        var everyone = baseDesign.Roles[^1].Key;
        if (d.Roles[^1].Key != everyone) return new("role_order", everyone);
        if (d.Roles.FirstOrDefault(r => r.Delete && (r.Id == null || r.Key == everyone || baseRoles[r.Key].Managed || locked.Contains(r.Key))) is { } role) return new("cannot_delete", role.Key);
        if (d.Categories.FirstOrDefault(c => c.Delete && c.Id == null) is { } category) return new("cannot_delete", category.Key);
        if (channels.FirstOrDefault(c => c.Delete && (c.Id == null || required?.Contains(c.Key) == true)) is { } channel) return new("cannot_delete", channel.Key);
        // Lo marcado se borra al final y no se mueve: mientras tanto ocupa sitio en la categoría donde está en Discord.
        var staying = baseDesign.Categories.ToDictionary(c => c.Key, c => c.Channels.Select(x => x.Key).ToHashSet());
        var leaving = channels.Where(c => c.Delete).Select(c => c.Key).ToHashSet();
        // Lo que esta persona no puede tocar está siempre arriba: ni cambia de orden ni se le pone nada por encima.
        var top = baseDesign.Roles.Where(r => locked.Contains(r.Key)).Select(r => r.Key).ToList();
        if (!d.Roles.Take(top.Count).Select(r => r.Key).SequenceEqual(top)) return new("role_order");
        foreach (var r in d.Roles)
        {
            if (Name(r.Name) is { } e) return new(e, r.Key);
            if ((r.Color != null && !Hex.IsMatch(r.Color)) || !Bits(r.Permissions, out _)) return new("invalid", r.Key);
            if (!baseRoles.TryGetValue(r.Key, out var was)) { if (r.Managed) return new("invalid", r.Key); continue; }
            if (r.Managed != was.Managed) return new("invalid", r.Key);
            var look = (r.Name, r.Color, r.Hoist, r.Mentionable) != (was.Name, was.Color, was.Hoist, was.Mentionable);
            if ((was.Managed || locked.Contains(r.Key)) && (look || r.Permissions != was.Permissions)) return new("role_locked", r.Key);
            if (r.Key == everyone && look) return new("role_locked", r.Key);
        }

        var targets = d.Roles.Select(r => r.Key).ToHashSet();
        var people = People(baseDesign);
        foreach (var c in d.Categories)
        {
            if (c.Key == ServerDesign.Loose) { if (c.Overwrites.Count > 0) return new("invalid", c.Key); }
            else
            {
                if (Name(c.Name) is { } e) return new(e, c.Key);
                if (Overwrites(c.Overwrites) is { } bad) return new(bad, c.Key);
                if (c.Channels.Count(x => !x.Delete) + (staying.GetValueOrDefault(c.Key)?.Count(leaving.Contains) ?? 0) > MaxPerCategory) return new("category_full", c.Key);
            }
            foreach (var ch in c.Channels)
            {
                var was = baseChannels.GetValueOrDefault(ch.Key);
                if (Name(ch.Name) is { } e) return new(e, ch.Key);
                if (was == null ? !Types.Contains(ch.Type) : ch.Type != was.Type && !(was.Type is 0 or 5 && ch.Type is 0 or 5)) return new("channel_type", ch.Key);
                if (!d.Community && ch.Type is 5 or 13 or 15 && ch.Type != was?.Type) return new("needs_community", ch.Key);
                if (ch.Topic?.Length > (ch.Type is 15 or 16 ? MaxForumTopic : MaxTopic)) return new("topic_long", ch.Key);
                if (ch.Slowmode is < 0 or > MaxSlowmode) return new("invalid", ch.Key);
                if (ch.Sync && (c.Key == ServerDesign.Loose || ch.Overwrites.Count > 0)) return new("invalid", ch.Key);
                if (Overwrites(ch.Overwrites) is { } bad) return new(bad, ch.Key);
            }
        }
        return null;

        // Permisos para una persona concreta (o para algo que Discord aún nombra pero ya no lista) solo se conservan: el diseñador no los crea.
        string? Overwrites(List<DesignOverwrite> list)
        {
            if (list.Any(o => o == null || !Bits(o.Allow, out var a) || !Bits(o.Deny, out var x) || (a & x) != 0)) return "invalid";
            if (list.Any(o => !targets.Contains(o.Target ?? "") && !people.Contains(o.Target ?? ""))) return "unknown_role";
            return list.Select(o => o.Target).Distinct().Count() == list.Count ? null : "invalid";
        }
    }

    /// <summary>Todo lo que ya se nombra en algún permiso del servidor.</summary>
    internal static HashSet<string> People(ServerDesign d) => d.Categories.SelectMany(c => c.Channels.SelectMany(x => x.Overwrites).Concat(c.Overwrites)).Select(o => o.Target).ToHashSet();

    private static string? Name(string? name) => string.IsNullOrWhiteSpace(name) ? "name_empty" : name.Length > MaxName ? "name_long" : null;
    private static bool Bits(string? value, out ulong bits) => ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out bits);
}
