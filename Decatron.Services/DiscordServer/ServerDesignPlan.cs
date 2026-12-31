namespace Decatron.Services.DiscordServer;

/// <summary>Un paso de la aplicación. Status: pending, running, ok, failed o skipped. Error: código que traduce la página.</summary>
public class ApplyStep
{
    public string Kind { get; set; } = "";   // role | category | channel
    public string Op { get; set; } = "";     // create | update | order | delete
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> Fields { get; set; } = new();
    /// <summary>Categoría de destino al crear o mover; vacío si queda sin categoría y null si no aplica.</summary>
    public string? Place { get; set; }
    public string Status { get; set; } = "pending";
    public string? Error { get; set; }
}

public sealed record ApplyWarning(string Code, string? Name = null, int? Count = null);

/// <summary>De un borrador a la lista de pasos, en el orden en que se ejecutan. Los borrados van siempre al final.</summary>
public static class ServerDesignPlan
{
    public static List<ApplyStep> Steps(ServerDesign was, ServerDesign d)
    {
        var steps = new List<ApplyStep>();
        void Add(string kind, string op, string key, string name, List<string>? fields = null, string? place = null)
            => steps.Add(new ApplyStep { Kind = kind, Op = op, Key = key, Name = name, Fields = fields ?? new(), Place = place });
        static List<string> Diff(params (string Field, object? A, object? B)[] pairs) => pairs.Where(p => !Equals(p.A is "" ? null : p.A, p.B is "" ? null : p.B)).Select(p => p.Field).ToList();

        // Roles: primero, porque canales y categorías los nombran en sus permisos.
        var roles = was.Roles.ToDictionary(r => r.Key);
        foreach (var r in d.Roles.Where(r => !roles.ContainsKey(r.Key))) Add("role", "create", r.Key, r.Name);
        foreach (var r in d.Roles.Where(r => roles.ContainsKey(r.Key) && !r.Delete))
        {
            var b = roles[r.Key];
            var f = Diff(("name", b.Name, r.Name), ("color", b.Color, r.Color), ("hoist", b.Hoist, r.Hoist), ("mentionable", b.Mentionable, r.Mentionable), ("permissions", b.Permissions, r.Permissions));
            if (f.Count > 0) Add("role", "update", r.Key, r.Name, f);
        }
        // Un rol nuevo nace justo encima de @everyone: solo hay que ordenar si debía ir en otro sitio o si se movió alguno.
        var kept = d.Roles.Where(r => !r.Delete).ToList();
        var created = d.Roles.Where(r => !roles.ContainsKey(r.Key)).Select(r => r.Key).ToHashSet();
        if (ServerDesignMerge.Reordered(ServerDesignMerge.Keys(was.Roles), ServerDesignMerge.Keys(kept)) || created.Count > 1 || (created.Count == 1 && !created.Contains(kept[^2].Key))) Add("role", "order", "", "");

        var cats = was.Categories.ToDictionary(c => c.Key);
        foreach (var c in d.Categories.Where(c => !cats.ContainsKey(c.Key))) Add("category", "create", c.Key, c.Name);
        foreach (var c in d.Categories.Where(c => c.Key != ServerDesign.Loose && !c.Delete && cats.ContainsKey(c.Key)))
        {
            var f = Diff(("name", cats[c.Key].Name, c.Name), ("permissions", ServerDesignMerge.Text(cats[c.Key].Overwrites), ServerDesignMerge.Text(c.Overwrites)));
            if (f.Count > 0) Add("category", "update", c.Key, c.Name, f);
        }

        // Los movimientos van antes que lo nuevo: así dejan sitio en una categoría casi llena.
        var channels = ServerDesignMerge.Places(was);
        foreach (var c in d.Categories) foreach (var x in c.Channels.Where(x => channels.ContainsKey(x.Key) && !x.Delete))
        {
            var (b, parent) = channels[x.Key];
            var f = Diff(("name", b.Name, x.Name), ("type", b.Type, x.Type), ("topic", b.Topic, x.Topic), ("slowmode", b.Slowmode, x.Slowmode), ("parent", parent, c.Key));
            // En Discord «sincronizado» solo significa tener los mismos permisos que la categoría: si cambia la categoría hay que cambiar también el canal.
            if (ServerDesignMerge.Text(Effective(cats[parent], b)) != ServerDesignMerge.Text(Effective(c, x))) f.Add(x.Sync ? "inherits" : "permissions");
            if (f.Count > 0) Add("channel", "update", x.Key, x.Name, f, f.Contains("parent") ? c.Name : null);
        }
        foreach (var c in d.Categories) foreach (var x in c.Channels.Where(x => !channels.ContainsKey(x.Key))) Add("channel", "create", x.Key, x.Name, null, c.Name);

        if (OrderNeeded(was, d)) Add("channel", "order", "", "");

        // Lo que no tiene vuelta atrás, al final: primero canales, luego categorías (lo que no se borró queda sin categoría) y roles.
        foreach (var c in d.Categories) foreach (var x in c.Channels.Where(x => x.Delete)) Add("channel", "delete", x.Key, channels.TryGetValue(x.Key, out var w) ? w.Channel.Name : x.Name);
        foreach (var c in d.Categories.Where(c => c.Delete)) Add("category", "delete", c.Key, cats.TryGetValue(c.Key, out var w) ? w.Name : c.Name);
        foreach (var r in d.Roles.Where(r => r.Delete)) Add("role", "delete", r.Key, roles.TryGetValue(r.Key, out var w) ? w.Name : r.Name);
        return steps;
    }

    // Discord pone lo nuevo al final; si eso ya es lo que se quiere, no hace falta ordenar.
    private static bool OrderNeeded(ServerDesign was, ServerDesign d)
    {
        static bool Moved(List<string> a, List<string> b) => !b.SequenceEqual(a.Where(b.Contains).Concat(b.Where(k => !a.Contains(k))));
        var cats = was.Categories.ToDictionary(c => c.Key);
        return Moved(ServerDesignMerge.Keys(was.Categories), ServerDesignMerge.Keys(d.Categories.Where(c => !c.Delete).ToList())) || d.Categories.Any(c =>
            new[] { false, true }.Any(voice => // texto y voz se ordenan por separado
                Moved(cats.TryGetValue(c.Key, out var b) ? Of(b, voice) : new(), Of(c, voice))));
        static List<string> Of(DesignCategory c, bool voice) => c.Channels.Where(x => !x.Delete && (x.Type is 2 or 13) == voice).Select(x => x.Key).ToList();
    }

    public static List<DesignOverwrite> Effective(DesignCategory c, DesignChannel x) => x.Sync ? c.Overwrites : x.Overwrites;

    /// <summary>Lo que conviene mirar dos veces antes de aplicar.</summary>
    public static List<ApplyWarning> Warnings(ServerDesign was, ServerDesign d)
    {
        const ulong powers = DiscordPermissionBits.Administrator | DiscordPermissionBits.ManageChannels | DiscordPermissionBits.ManageGuild | DiscordPermissionBits.ManageRoles
            | 1UL << 1 | 1UL << 2 | 1UL << 13 | 1UL << 17 | 1UL << 29 | 1UL << 40; // expulsar, banear, gestionar mensajes, mencionar a todos, webhooks, aislar
        var list = new List<ApplyWarning>();
        var roles = was.Roles.ToDictionary(r => r.Key);
        var everyone = d.Roles[^1].Key;
        foreach (var r in d.Roles.Where(r => !r.Delete))
        {
            var gained = ulong.Parse(r.Permissions) & ~ulong.Parse(roles.GetValueOrDefault(r.Key)?.Permissions ?? "0");
            if (r.Key == everyone) { if ((gained & powers) != 0) list.Add(new("everyone_power")); }
            else if ((gained & DiscordPermissionBits.Administrator) != 0) list.Add(new("role_admin", r.Name));
        }
        var before = ServerDesignMerge.Places(was);
        var cats = was.Categories.ToDictionary(c => c.Key);
        bool Hidden(List<DesignOverwrite> o) => o.Any(x => x.Target == everyone && (ulong.Parse(x.Deny) & DiscordPermissionBits.ViewChannel) != 0);
        foreach (var c in d.Categories) foreach (var x in c.Channels.Where(x => !x.Delete))
            if (before.TryGetValue(x.Key, out var b) && Hidden(Effective(cats[b.Parent], b.Channel)) && !Hidden(Effective(c, x))) list.Add(new("channel_opened", x.Name));
        return list;
    }
}
