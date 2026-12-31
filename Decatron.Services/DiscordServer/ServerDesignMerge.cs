using System.Globalization;

namespace Decatron.Services.DiscordServer;

/// <summary>Algo que cambió la persona en el borrador y también alguien en Discord, con valores distintos.</summary>
public sealed record MergeConflict(string Kind, string Key, string Name, string Field, string? Mine, string? Theirs);
/// <summary>Algo del borrador que ya no se ve en Discord.</summary>
public sealed record MergeGone(string Kind, string Name);
public sealed record MergeResult(ServerDesign Design, List<MergeConflict> Conflicts, List<MergeGone> Gone);

/// <summary>
/// Trae al borrador lo que cambió en Discord desde que se empezó (.dev/plans/DISCORD_SERVIDORES_PLAN.md, parte 3). Lo que la persona no tocó
/// queda como está hoy en Discord; lo que tocó se conserva, y si las dos partes tocaron lo mismo se informa y elige la persona.
/// </summary>
public static class ServerDesignMerge
{
    /// <summary>theirs: conflictos («clave:campo») en los que se prefiere lo de Discord.</summary>
    public static MergeResult Run(ServerDesign was, ServerDesign mine, ServerDesign live, ISet<string> locked, ISet<string>? theirs = null)
    {
        var conflicts = new List<MergeConflict>();
        var gone = new List<MergeGone>();
        var d = new ServerDesign { Community = live.Community };

        // Lo marcado para borrar no se compara: se queda como esté en Discord, y sigue marcado.
        var leaving = mine.Roles.Where(r => r.Delete).Select(r => r.Key).Concat(mine.Categories.SelectMany(c => c.Channels).Where(c => c.Delete).Select(c => c.Key)).ToHashSet();
        T Pick<T>(string kind, string key, string name, string field, T b, T m, T l, Func<T, string?> text, Func<T, string?>? show = null)
        {
            if (text(m) == text(b) || leaving.Contains(key)) return l;
            if (text(l) == text(b) || text(l) == text(m)) return m;
            conflicts.Add(new(kind, key, name, field, show?.Invoke(m), show?.Invoke(l)));
            return theirs?.Contains($"{key}:{field}") == true ? l : m;
        }
        static string? Same(string? s) => string.IsNullOrEmpty(s) ? null : s;

        // ── Roles ──
        var (wasRoles, mineRoles, liveRoles) = (was.Roles.ToDictionary(r => r.Key), mine.Roles.ToDictionary(r => r.Key), live.Roles.ToDictionary(r => r.Key));
        var everyone = live.Roles[^1].Key;
        var roles = new Dictionary<string, DesignRole>();
        foreach (var l in live.Roles)
        {
            if (!mineRoles.TryGetValue(l.Key, out var m) || l.Managed || locked.Contains(l.Key)) { roles[l.Key] = l; continue; }
            var b = wasRoles.GetValueOrDefault(l.Key) ?? l;
            roles[l.Key] = new DesignRole
            {
                Key = l.Key, Id = l.Id, Managed = l.Managed, Delete = m.Delete,
                Name = Pick("role", l.Key, l.Name, "name", b.Name, m.Name, l.Name, Same, Same)!,
                Color = Pick("role", l.Key, l.Name, "color", b.Color, m.Color, l.Color, Same, Same),
                Hoist = Pick("role", l.Key, l.Name, "hoist", b.Hoist, m.Hoist, l.Hoist, x => x.ToString()),
                Mentionable = Pick("role", l.Key, l.Name, "mentionable", b.Mentionable, m.Mentionable, l.Mentionable, x => x.ToString()),
                Permissions = Pick("role", l.Key, l.Name, "permissions", b.Permissions, m.Permissions, l.Permissions, Same)!
            };
        }
        foreach (var m in mine.Roles.Where(m => !liveRoles.ContainsKey(m.Key)))
            if (m.Id == null) roles[m.Key] = m; else if (!m.Delete) gone.Add(new("role", m.Name));
        var order = Order(Keys(was.Roles), Keys(mine.Roles), Keys(live.Roles), roles.Keys.ToHashSet());
        d.Roles = live.Roles.Where(r => locked.Contains(r.Key)).Select(r => r.Key).Concat(order.Where(k => !locked.Contains(k) && k != everyone)).Append(everyone).Select(k => roles[k]).ToList();

        // Permisos de un rol o de una persona que ya no salen en el servidor: se quitan.
        var people = ServerDesignRules.People(live);
        List<DesignOverwrite> Alive(List<DesignOverwrite> list) => list.Where(o => people.Contains(o.Target) || roles.ContainsKey(o.Target)).ToList();

        // ── Categorías ──
        var (wasCats, mineCats, liveCats) = (was.Categories.ToDictionary(c => c.Key), mine.Categories.ToDictionary(c => c.Key), live.Categories.ToDictionary(c => c.Key));
        var cats = new Dictionary<string, DesignCategory>();
        foreach (var l in live.Categories)
        {
            if (!mineCats.TryGetValue(l.Key, out var m) || l.Key == ServerDesign.Loose) { cats[l.Key] = new DesignCategory { Key = l.Key, Id = l.Id, Name = l.Name, Overwrites = l.Overwrites }; continue; }
            var b = wasCats.GetValueOrDefault(l.Key) ?? l;
            cats[l.Key] = new DesignCategory
            {
                Key = l.Key, Id = l.Id, Delete = m.Delete, Name = Pick("category", l.Key, l.Name, "name", b.Name, m.Name, l.Name, Same, Same)!,
                Overwrites = Alive(Pick("category", l.Key, l.Name, "permissions", Alive(b.Overwrites), Alive(m.Overwrites), l.Overwrites, Text))
            };
        }
        foreach (var m in mine.Categories.Where(m => !liveCats.ContainsKey(m.Key)))
            if (m.Id == null) cats[m.Key] = new DesignCategory { Key = m.Key, Name = m.Name, Overwrites = Alive(m.Overwrites) }; else if (!m.Delete) gone.Add(new("category", m.Name));
        d.Categories = Order(Keys(was.Categories), Keys(mine.Categories), Keys(live.Categories), cats.Keys.ToHashSet()).OrderBy(k => k != ServerDesign.Loose).Select(k => cats[k]).ToList();

        // ── Canales ──
        var (wasChs, mineChs, liveChs) = (Places(was), Places(mine), Places(live));
        var parents = new Dictionary<string, string>();
        var channels = new Dictionary<string, DesignChannel>();
        string? PlaceName(string key) => key == ServerDesign.Loose ? null : (cats.GetValueOrDefault(key)?.Name ?? mineCats.GetValueOrDefault(key)?.Name);
        void Put(DesignChannel c, string parent, List<DesignOverwrite> inherited)
        {
            if (c.Sync && parent == ServerDesign.Loose) { c.Sync = false; c.Overwrites = Alive(inherited); } // se queda con los permisos que tenía
            channels[c.Key] = c; parents[c.Key] = parent;
        }
        foreach (var (key, (l, lp)) in liveChs)
        {
            if (!mineChs.TryGetValue(key, out var x)) { Put(Copy(l), lp, liveCats[lp].Overwrites); continue; }
            var (m, mp) = x;
            var (b, bp) = wasChs.GetValueOrDefault(key, (l, lp));
            var chosen = mp;
            if (!cats.ContainsKey(mp)) mp = lp; // su categoría ya no existe: manda dónde está hoy
            var parent = Pick("channel", key, l.Name, "parent", bp, mp, lp, p => p, PlaceName);
            var perms = Pick("channel", key, l.Name, "permissions", (b.Sync, List: Alive(b.Overwrites)), (m.Sync, List: Alive(m.Overwrites)), (l.Sync, List: l.Overwrites), p => p.Sync ? "sync" : Text(p.List));
            Put(new DesignChannel
            {
                Key = key, Id = l.Id, Delete = m.Delete, Name = Pick("channel", key, l.Name, "name", b.Name, m.Name, l.Name, Same, Same)!,
                Type = Pick("channel", key, l.Name, "type", b.Type, m.Type, l.Type, t => t.ToString(CultureInfo.InvariantCulture)),
                Topic = Pick("channel", key, l.Name, "topic", b.Topic, m.Topic, l.Topic, Same, Same),
                Slowmode = Pick("channel", key, l.Name, "slowmode", b.Slowmode, m.Slowmode, l.Slowmode, t => t.ToString(CultureInfo.InvariantCulture), t => $"{t} s"),
                Sync = perms.Sync, Overwrites = perms.Sync ? new() : perms.List
            }, parent, mineCats.GetValueOrDefault(chosen)?.Overwrites ?? new());
        }
        foreach (var (key, (m, mp)) in mineChs.Where(x => !liveChs.ContainsKey(x.Key)))
        {
            if (m.Id != null) { if (!m.Delete) gone.Add(new("channel", m.Name)); continue; }
            var copy = Copy(m);
            copy.Overwrites = Alive(copy.Overwrites);
            Put(copy, cats.ContainsKey(mp) ? mp : ServerDesign.Loose, mineCats[mp].Overwrites);
        }
        foreach (var c in d.Categories)
        {
            static List<string> In(Dictionary<string, DesignCategory> from, string key) => from.TryGetValue(key, out var x) ? Keys(x.Channels) : new();
            var inside = parents.Where(p => p.Value == c.Key).Select(p => p.Key).ToHashSet();
            c.Channels = Order(In(wasCats, c.Key), In(mineCats, c.Key), In(liveCats, c.Key), inside).Select(k => channels[k]).OrderBy(x => x.Type is 2 or 13).ToList();
        }
        return new(d, conflicts, gone);
    }

    /// <summary>
    /// Une dos órdenes: manda el de la persona si reordenó algo respecto al inicio; si no, el de Discord. Lo que solo está en el otro
    /// se coloca detrás de su anterior, y lo que no está en ninguno (llegó de otra categoría), al final.
    /// </summary>
    public static List<string> Order(List<string> was, List<string> mine, List<string> live, ISet<string> final)
    {
        var moved = Reordered(was, mine);
        var (first, second) = moved ? (mine, live) : (live, mine);
        var result = first.Where(final.Contains).ToList();
        for (var i = 0; i < second.Count; i++)
        {
            if (!final.Contains(second[i]) || result.Contains(second[i])) continue;
            var before = second.Take(i).LastOrDefault(result.Contains);
            result.Insert(before == null ? 0 : result.IndexOf(before) + 1, second[i]);
        }
        result.AddRange(final.Where(k => !result.Contains(k)));
        return result;
    }

    /// <summary>¿Cambió el orden de lo que está en las dos listas?</summary>
    public static bool Reordered(List<string> a, List<string> b) => !a.Where(b.Contains).SequenceEqual(b.Where(a.Contains));

    public static string Text(List<DesignOverwrite> list) => string.Join("|", list.Select(o => $"{o.Target}:{o.Allow}:{o.Deny}").OrderBy(x => x, StringComparer.Ordinal));
    internal static List<string> Keys(List<DesignRole> l) => l.Select(x => x.Key).ToList();
    internal static List<string> Keys(List<DesignCategory> l) => l.Select(x => x.Key).ToList();
    internal static List<string> Keys(List<DesignChannel> l) => l.Select(x => x.Key).ToList();
    internal static Dictionary<string, (DesignChannel Channel, string Parent)> Places(ServerDesign d) => d.Categories.SelectMany(c => c.Channels.Select(x => (x, c.Key))).ToDictionary(p => p.x.Key, p => (p.x, p.Key));
    private static DesignChannel Copy(DesignChannel c) => new() { Key = c.Key, Id = c.Id, Name = c.Name, Type = c.Type, Topic = c.Topic, Slowmode = c.Slowmode, Sync = c.Sync, Overwrites = c.Overwrites, Delete = c.Delete };
}
