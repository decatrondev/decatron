using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Decatron.Services.DiscordServer;

/// <summary>Plantillas guardadas por cuenta. El plan solo cambia cuántas se guardan: usar y compartir es para todos. Va también en /supporters y en la documentación.</summary>
public static class DesignTemplateTierLimits
{
    public static int ForTier(string? tier) => tier switch { "supporter" => 15, "premium" => 30, "patrocinador" => 60, "fundador" or "admin" => 100, _ => 5 };
}

/// <summary>
/// Plantillas propias del diseñador (.dev/plans/DISCORD_SERVIDORES_PLAN.md, parte 8). Lo guardado usa el formato de ServerDesign con claves propias
/// (everyone, r1, c1, h1): nunca ids de Discord, personas concretas ni roles de integraciones. El contenido lo saca siempre este código del
/// borrador o del servidor; la página solo dice qué elementos entran.
/// </summary>
public static class DesignTemplates
{
    public const string Everyone = "everyone";
    public const int MaxName = 60, MaxDescription = 300;
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789";
    private static readonly HashSet<int> Types = new() { 0, 2, 5, 13, 15, 16 };
    /// <summary>Permisos de los que se avisa antes de añadir la plantilla.</summary>
    private static readonly HashSet<string> Delicate = new()
    {
        "ADMINISTRATOR", "KICK_MEMBERS", "BAN_MEMBERS", "MODERATE_MEMBERS", "MANAGE_GUILD", "MANAGE_ROLES", "MANAGE_CHANNELS", "MANAGE_WEBHOOKS", "MANAGE_GUILD_EXPRESSIONS",
        "MANAGE_EVENTS", "MANAGE_MESSAGES", "MANAGE_THREADS", "MANAGE_NICKNAMES", "MENTION_EVERYONE", "VIEW_AUDIT_LOG"
    };
    private static readonly Regex Emoji = new(@"<a?(:\w+:)\d+>", RegexOptions.Compiled),
        Reference = new(@"<(?:@[!&]?|#|id:)\w+>|<\/[^:>]+:\d+>|https?://(?:\w+\.)?discord(?:app)?\.com/channels/\S*", RegexOptions.Compiled | RegexOptions.IgnoreCase),
        Spaces = new(@"[ \t]{2,}", RegexOptions.Compiled);

    public static string NewCode() => RandomNumberGenerator.GetString(Alphabet, 16);

    /// <summary>Lo elegido del diseño, listo para guardar. null si algo de lo pedido no puede ir en una plantilla; error dice por qué.</summary>
    public static ServerDesign? Extract(ServerDesign d, ISet<string> keys, out string? error)
    {
        error = null;
        var left = new HashSet<string>(keys);
        var result = new ServerDesign { Community = d.Community };
        var map = new Dictionary<string, string> { [d.Roles[^1].Key] = Everyone };
        foreach (var r in d.Roles.SkipLast(1).Where(r => !r.Managed && !r.Delete && left.Remove(r.Key)))
        {
            map[r.Key] = $"r{result.Roles.Count + 1}";
            result.Roles.Add(new DesignRole { Key = map[r.Key], Name = r.Name, Color = r.Color, Hoist = r.Hoist, Mentionable = r.Mentionable, Permissions = r.Permissions });
        }
        result.Roles.Add(new DesignRole { Key = Everyone, Name = "@everyone" }); // sus permisos generales no se guardan: usar la plantilla no los cambia

        int categories = 0, channels = 0;
        foreach (var c in d.Categories)
        {
            var loose = c.Key == ServerDesign.Loose;
            if (!loose && (c.Delete || !left.Remove(c.Key))) continue; // sus canales, si se pidieron, quedan sin atender y se rechaza
            var category = new DesignCategory { Key = loose ? ServerDesign.Loose : $"c{++categories}", Name = c.Name, Overwrites = Overwrites(c.Overwrites) };
            foreach (var x in c.Channels.Where(x => !x.Delete && Types.Contains(x.Type) && left.Remove(x.Key)))
                category.Channels.Add(new DesignChannel { Key = $"h{++channels}", Name = x.Name, Type = x.Type == 16 ? 15 : x.Type, Topic = Topic(x.Topic), Slowmode = x.Slowmode, Sync = x.Sync, Overwrites = Overwrites(x.Overwrites) });
            result.Categories.Add(category);
        }
        if (left.Count > 0) { error = "template_items"; return null; }
        if (categories + channels + result.Roles.Count == 1) { error = "template_empty"; return null; }
        return result;

        List<DesignOverwrite> Overwrites(List<DesignOverwrite> list) => list.Where(o => map.ContainsKey(o.Target))
            .Select(o => new DesignOverwrite { Target = map[o.Target], Allow = Text(Bits(o.Allow) & ~DiscordPermissionBits.Administrator), Deny = Text(Bits(o.Deny) & ~DiscordPermissionBits.Administrator) })
            .Where(o => o.Allow != "0" || o.Deny != "0").ToList();
    }

    /// <summary>Quita del tema lo que apunta al servidor de origen: menciones, enlaces a mensajes e ids de emojis.</summary>
    public static string? Topic(string? topic)
    {
        if (topic == null) return null;
        var text = Spaces.Replace(Reference.Replace(Emoji.Replace(topic, "$1"), ""), " ").Trim();
        return text.Length == 0 ? null : text;
    }

    /// <summary>Lo que añadiría la plantilla a este diseño. own: la guardó la misma persona; si no, ningún rol sale con administrador.</summary>
    public static TemplateProposal For(ServerDesign template, ServerDesign d, bool own)
    {
        var result = new TemplateProposal();
        var everyone = d.Roles[^1].Key;
        var map = new Dictionary<string, string> { [Everyone] = everyone };
        var names = new Dictionary<string, string> { [everyone] = "@everyone" };
        var granted = new Dictionary<string, ulong>();
        foreach (var r in template.Roles.Where(r => r.Key != Everyone))
        {
            var found = d.Roles.SkipLast(1).FirstOrDefault(x => !x.Delete && x.Name.Trim().Equals(r.Name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (found != null) { if (!result.Reused.Contains(found)) result.Reused.Add(found); }
            else
            {
                var bits = Bits(r.Permissions);
                if (!own && (bits & DiscordPermissionBits.Administrator) != 0) { bits &= ~DiscordPermissionBits.Administrator; result.AdminRemoved.Add(r.Name); }
                found = new DesignRole { Key = DesignProposal.NewKey(), Name = r.Name, Color = r.Color, Hoist = r.Hoist, Mentionable = r.Mentionable, Permissions = Text(bits) };
                result.Roles.Add(found);
                granted[found.Key] = bits;
            }
            map[r.Key] = found.Key; names[found.Key] = found.Name;
        }
        foreach (var c in template.Categories)
        {
            var channels = c.Channels.Select(x =>
            {
                var type = d.Community ? x.Type : x.Type switch { 5 or 15 => 0, 13 => 2, _ => x.Type };
                var topic = type != 15 && x.Topic?.Length > ServerDesignRules.MaxTopic ? DesignProposal.Text(x.Topic, ServerDesignRules.MaxTopic) : x.Topic;
                return new DesignChannel { Key = DesignProposal.NewKey(), Name = x.Name, Type = type, Topic = topic, Slowmode = x.Slowmode, Sync = x.Sync, Overwrites = Overwrites(x.Overwrites) };
            }).ToList();
            if (c.Key == ServerDesign.Loose) result.Loose.AddRange(channels);
            else result.Categories.Add(new DesignCategory { Key = DesignProposal.NewKey(), Name = c.Name, Overwrites = Overwrites(c.Overwrites), Channels = channels });
        }
        result.Delicate = granted.Select(g => new DelicateGrant(names[g.Key], DiscordPermissionBits.Names(g.Value).Where(Delicate.Contains).ToList())).Where(g => g.Permissions.Count > 0).ToList();
        return result;

        // Dos roles de la plantilla pueden acabar en el mismo rol del servidor: sus permisos se juntan y lo permitido gana, como en Discord.
        List<DesignOverwrite> Overwrites(List<DesignOverwrite> list) => list.Where(o => map.ContainsKey(o.Target)).GroupBy(o => map[o.Target]).Select(g =>
        {
            var allow = g.Aggregate(0ul, (v, o) => v | Bits(o.Allow)) & ~DiscordPermissionBits.Administrator;
            var deny = g.Aggregate(0ul, (v, o) => v | Bits(o.Deny)) & ~allow;
            granted[g.Key] = granted.GetValueOrDefault(g.Key) | allow;
            return new DesignOverwrite { Target = g.Key, Allow = Text(allow), Deny = Text(deny) };
        }).ToList();
    }

    private static ulong Bits(string value) => ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : 0;
    private static string Text(ulong value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Permisos delicados que la plantilla da a un rol, en general o en sus canales.</summary>
public sealed record DelicateGrant(string Name, List<string> Permissions);

public sealed class TemplateProposal : DesignProposal
{
    public List<DelicateGrant> Delicate { get; set; } = new();
    /// <summary>Roles que en la plantilla eran administradores y aquí se crean sin ese permiso.</summary>
    public List<string> AdminRemoved { get; } = new();
}
