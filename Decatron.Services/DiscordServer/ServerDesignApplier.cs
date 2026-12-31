using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Decatron.Services.DiscordServer;

/// <summary>Lo que hace falta para seguir una aplicación donde se quedó, aunque el bot se reinicie. Se guarda tras cada paso.</summary>
public class ApplyState
{
    public List<ApplyStep> Steps { get; set; } = new();
    /// <summary>Clave del borrador → id en Discord de lo que ya se creó.</summary>
    public Dictionary<string, string> Ids { get; set; } = new();
    public List<string> Locked { get; set; } = new();
    /// <summary>Al volver a leer el servidor, lo que no quedó como se pidió.</summary>
    public List<ApplyStep> Left { get; set; } = new();

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    public string ToJson() => JsonSerializer.Serialize(this, Json);
    public static ApplyState Parse(string json) => JsonSerializer.Deserialize<ApplyState>(json, Json) ?? new();
}

/// <summary>
/// Ejecuta los pasos de <see cref="ServerDesignPlan"/> en Discord. Un fallo no para lo demás, pero solo se borra si todo lo anterior salió bien.
/// Al reanudar, un paso de crear que quedó a medias se busca primero en el servidor para no crearlo dos veces.
/// </summary>
public sealed class ServerDesignApplier
{
    private readonly IDiscordGuildReader _reader;
    private readonly IDiscordGuildWriter _writer;
    private readonly string _guild, _reason;
    private readonly DateTime _startedAt;
    private readonly ServerDesign _was, _design;
    private readonly ApplyState _state;
    private readonly Func<Task> _save;
    private readonly Func<TimeSpan, Task> _wait;
    private readonly Dictionary<string, DesignRole> _roles;
    private readonly Dictionary<string, DesignCategory> _categories;
    private readonly Dictionary<string, (DesignChannel Channel, string Parent)> _channels;

    public ServerDesignApplier(IDiscordGuildReader reader, IDiscordGuildWriter writer, string guildId, string reason, DateTime startedAt, ServerDesign was, ServerDesign design,
        ApplyState state, Func<Task> save, Func<TimeSpan, Task>? wait = null)
    {
        _reader = reader; _writer = writer; _guild = guildId; _reason = reason; _startedAt = startedAt; _was = was; _design = design; _state = state; _save = save; _wait = wait ?? (t => Task.Delay(t));
        _roles = design.Roles.ToDictionary(r => r.Key);
        _categories = design.Categories.ToDictionary(c => c.Key);
        _channels = ServerDesignMerge.Places(design);
    }

    public async Task RunAsync(CancellationToken stop)
    {
        foreach (var step in _state.Steps.Where(s => s.Status is "pending" or "running").ToList())
        {
            if (step.Status == "skipped") continue; // ver abajo: tope de creación
            stop.ThrowIfCancellationRequested(); // entre paso y paso: lo empezado se termina
            if (step.Op == "delete" && _state.Steps.TakeWhile(s => s != step).Any(s => s.Status != "ok"))
            {
                (step.Status, step.Error) = ("skipped", "kept");
                await _save();
                continue;
            }
            var resumed = step.Status == "running";
            step.Status = "running";
            await _save();
            try
            {
                var skip = await DoAsync(step, resumed);
                step.Status = skip == null ? "ok" : "skipped";
                step.Error = skip;
            }
            catch (Exception ex) when (Transient(ex) || ex is DiscordApiException)
            {
                step.Status = "failed";
                step.Error = Code(ex);
                // Editar tiene un tope por canal: los demás siguen. Crear tiene un tope por servidor: no se insiste con los del mismo tipo.
                if (step.Error == "wait" && step.Op == "create") foreach (var rest in _state.Steps.Where(s => s.Status == "pending" && s.Op == "create" && s.Kind == "role" == (step.Kind == "role"))) (rest.Status, rest.Error) = ("skipped", "wait");
            }
            await _save();
        }
    }

    /// <summary>null si se hizo; si no, por qué se omitió.</summary>
    private async Task<string?> DoAsync(ApplyStep step, bool resumed)
    {
        if (step.Op == "delete") { await DeleteAsync(step); return null; }
        switch (step.Kind, step.Op)
        {
            case ("role", "create"):
                _state.Ids[step.Key] = await CreateAsync(resumed, () => _writer.CreateRoleAsync(_guild, RoleBody(_roles[step.Key], null), _reason), () => FindRoleAsync(_roles[step.Key]));
                return null;
            case ("role", "update"):
                await _writer.ModifyRoleAsync(_guild, step.Key, RoleBody(_roles[step.Key], step.Fields), _reason);
                return null;
            case ("role", _): await OrderRolesAsync(); return null;
            case ("category", "create"):
                var c = _categories[step.Key];
                var category = new Dictionary<string, object?> { ["name"] = c.Name, ["type"] = 4, ["permission_overwrites"] = Overwrites(c.Overwrites) };
                _state.Ids[step.Key] = await CreateAsync(resumed, () => _writer.CreateChannelAsync(_guild, category, _reason), () => FindChannelAsync(c.Name, 4, null));
                return null;
            case ("category", "update"):
                await _writer.ModifyChannelAsync(step.Key, ChannelBody(_categories[step.Key].Name, step.Fields, _categories[step.Key].Overwrites), _reason);
                return null;
            case ("channel", "order"): await OrderChannelsAsync(); return null;
        }

        var (ch, parentKey) = _channels[step.Key];
        var parent = parentKey == ServerDesign.Loose ? null : Id(parentKey);
        if (parentKey != ServerDesign.Loose && parent == null) return "category_missing"; // no se pudo crear su categoría
        var overwrites = ServerDesignPlan.Effective(_categories[parentKey], ch);
        if (step.Op == "update")
        {
            var body = ChannelBody(ch.Name, step.Fields, overwrites);
            if (step.Fields.Contains("type")) body["type"] = ch.Type;
            if (step.Fields.Contains("topic")) body["topic"] = string.IsNullOrEmpty(ch.Topic) ? null : ch.Topic;
            if (step.Fields.Contains("slowmode")) body["rate_limit_per_user"] = ch.Slowmode;
            if (step.Fields.Contains("parent")) { body["parent_id"] = parent; body["permission_overwrites"] = Overwrites(overwrites); } // los permisos van siempre con el traslado
            await _writer.ModifyChannelAsync(step.Key, body, _reason);
            return null;
        }
        var create = new Dictionary<string, object?> { ["name"] = ch.Name, ["type"] = ch.Type, ["parent_id"] = parent, ["permission_overwrites"] = Overwrites(overwrites) };
        if (!string.IsNullOrEmpty(ch.Topic)) create["topic"] = ch.Topic;
        if (ch.Slowmode > 0) create["rate_limit_per_user"] = ch.Slowmode;
        _state.Ids[step.Key] = await CreateAsync(resumed, () => _writer.CreateChannelAsync(_guild, create, _reason), () => FindChannelAsync(ch.Name, ch.Type, parent));
        return null;
    }

    // Si la respuesta se perdió (corte de red, reinicio) no se sabe si Discord lo creó: se mira antes de repetir.
    private async Task<string> CreateAsync(bool uncertain, Func<Task<string>> create, Func<Task<string?>> find)
    {
        for (var attempt = 0; ; attempt++)
        {
            if (uncertain && await find() is { } id) return id;
            try { return await create(); }
            catch (Exception ex) when (Transient(ex) && attempt < 2) { uncertain = true; await _wait(TimeSpan.FromSeconds(3)); }
        }
    }

    /// <summary>Repetirlo no hace daño: si ya no existe, está hecho.</summary>
    private async Task DeleteAsync(ApplyStep step)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { await (step.Kind == "role" ? _writer.DeleteRoleAsync(_guild, step.Key, _reason) : _writer.DeleteChannelAsync(step.Key, _reason)); return; }
            catch (DiscordApiException ex) when (ex.Code is 10003 or 10011) { return; } // canal o rol desconocido
            catch (Exception ex) when (Transient(ex) && attempt < 2) { await _wait(TimeSpan.FromSeconds(3)); }
        }
    }

    private async Task<string?> FindRoleAsync(DesignRole r)
        => (await _reader.GetRolesAsync(_guild, true)).FirstOrDefault(x => x.Name == r.Name && Fresh(x.Id))?.Id;
    private async Task<string?> FindChannelAsync(string name, int type, string? parent)
        => (await _reader.GetChannelsAsync(_guild, true)).FirstOrDefault(x => x.Type == type && x.ParentId == parent && Plain(x.Name) == Plain(name) && Fresh(x.Id))?.Id;
    /// <summary>Creado durante esta aplicación (los ids de Discord llevan la fecha) y sin dueño en el borrador.</summary>
    private bool Fresh(string id) => !_state.Ids.ContainsValue(id) && ulong.TryParse(id, out var n) && DateTimeOffset.FromUnixTimeMilliseconds((long)(n >> 22) + 1420070400000) >= new DateTimeOffset(_startedAt, TimeSpan.Zero).AddMinutes(-1);
    private static string Plain(string name) => name.Trim().ToLowerInvariant().Replace(' ', '-');

    /// <summary>Deja el orden pedido. Solo escribe si hoy es distinto: crear y mover también cambia posiciones.</summary>
    private async Task OrderRolesAsync()
    {
        var live = (await _reader.GetRolesAsync(_guild, true)).ToDictionary(r => r.Id);
        var fixedRoles = _state.Locked.Where(live.ContainsKey).ToHashSet();
        var wanted = _design.Roles.SkipLast(1).Select(r => Id(r.Key)).Where(id => id != null && live.ContainsKey(id) && !fixedRoles.Contains(id)).Select(id => id!).ToList();
        var now = wanted.OrderByDescending(id => live[id].Position).ThenBy(id => id, IdOrder).ToList();
        if (now.SequenceEqual(wanted) && wanted.Select(id => live[id].Position).Distinct().Count() == wanted.Count) return;
        var top = fixedRoles.Count > 0 ? fixedRoles.Min(id => live[id].Position) : live.Count;
        await _writer.OrderRolesAsync(_guild, wanted.Select((id, i) => (id, Math.Max(1, top - 1 - i))).ToList(), _reason);
    }

    private async Task OrderChannelsAsync()
    {
        var live = await _reader.GetChannelsAsync(_guild, true);
        var ids = live.Select(c => c.Id).ToHashSet();
        var tree = GuildChannelTree.Build(live);
        List<string> Ids(IEnumerable<string> keys) => keys.Select(Id).Where(id => id != null && ids.Contains(id)).Select(id => id!).ToList();
        var positions = new List<(string, int)>();
        void Want(List<string> wanted, List<string> now)
        {
            now = now.Where(wanted.Contains).ToList();
            wanted = wanted.Where(now.Contains).ToList();
            if (!now.SequenceEqual(wanted)) positions.AddRange(wanted.Select((id, i) => (id, i)));
        }
        Want(Ids(_design.Categories.Skip(1).Select(c => c.Key)), tree.Where(g => g.Id != null).Select(g => g.Id!).ToList());
        foreach (var c in _design.Categories)
        {
            var id = c.Key == ServerDesign.Loose ? null : Id(c.Key);
            if (id == null && c.Key != ServerDesign.Loose) continue;
            Want(Ids(c.Channels.Select(x => x.Key)), tree.FirstOrDefault(g => g.Id == id)?.Channels.Select(x => x.Id).ToList() ?? new());
        }
        if (positions.Count > 0) await _writer.OrderChannelsAsync(_guild, positions, _reason);
    }

    /// <summary>
    /// Vuelve a leer el servidor y devuelve el borrador puesto al día: lo aplicado ya es del servidor y solo queda pendiente lo que no se pudo.
    /// </summary>
    public async Task<(ServerDesign Live, ServerDesign Design)> FinishAsync(bool write = true)
    {
        // Crear y mover también cambia posiciones: aunque el plan no pidiera ordenar, se mira que todo haya caído en su sitio.
        if (write && _state.Steps.Any(s => s.Status == "ok"))
            foreach (var (kind, order) in new (string, Func<Task>)[] { ("role", OrderRolesAsync), ("channel", OrderChannelsAsync) })
                try { await order(); }
                catch (DiscordApiException ex) { if (!_state.Steps.Any(s => s.Kind == kind && s.Op == "order")) _state.Steps.Add(new ApplyStep { Kind = kind, Op = "order", Status = "failed", Error = Code(ex) }); }
        var live = ServerDesignRules.FromGuild(await _reader.GetGuildAsync(_guild, true), await _reader.GetRolesAsync(_guild, true), await _reader.GetChannelsAsync(_guild, true));
        var mine = WithIds(_design, _state.Ids);
        AcceptNames(mine, live);
        var next = ServerDesignMerge.Run(_was, mine, live, _state.Locked.ToHashSet()).Design;
        _state.Left = ServerDesignPlan.Steps(live, next);
        return (live, next);
    }

    /// <summary>Discord ajusta algunos textos al guardarlos (minúsculas, guiones, espacios): si el paso salió bien, vale lo que él guardó.</summary>
    private void AcceptNames(ServerDesign mine, ServerDesign live)
    {
        var ok = _state.Steps.Where(s => s.Status == "ok" && s.Key != "").Select(s => _state.Ids.GetValueOrDefault(s.Key, s.Key)).ToHashSet();
        var (roles, cats, channels) = (live.Roles.ToDictionary(r => r.Key), live.Categories.ToDictionary(c => c.Key), ServerDesignMerge.Places(live));
        foreach (var r in mine.Roles) if (ok.Contains(r.Key) && roles.TryGetValue(r.Key, out var l)) r.Name = l.Name;
        foreach (var c in mine.Categories)
        {
            if (ok.Contains(c.Key) && cats.TryGetValue(c.Key, out var l)) c.Name = l.Name;
            foreach (var x in c.Channels) if (ok.Contains(x.Key) && channels.TryGetValue(x.Key, out var y)) (x.Name, x.Topic) = (y.Channel.Name, y.Channel.Topic);
        }
    }

    /// <summary>El borrador con los ids de Discord de lo ya creado en lugar de sus claves provisionales.</summary>
    public static ServerDesign WithIds(ServerDesign d, Dictionary<string, string> ids)
    {
        d = ServerDesign.Parse(d.ToJson());
        foreach (var r in d.Roles) if (ids.TryGetValue(r.Key, out var id)) r.Key = r.Id = id;
        foreach (var c in d.Categories)
        {
            if (ids.TryGetValue(c.Key, out var id)) c.Key = c.Id = id;
            foreach (var x in c.Channels) if (ids.TryGetValue(x.Key, out var channel)) x.Key = x.Id = channel;
            foreach (var o in c.Overwrites.Concat(c.Channels.SelectMany(x => x.Overwrites))) o.Target = ids.GetValueOrDefault(o.Target, o.Target);
        }
        foreach (var o in d.Categories.SelectMany(c => c.Channels.Select(x => x.Overwrites).Append(c.Overwrites))) o.Sort((a, b) => string.CompareOrdinal(a.Target, b.Target));
        return d;
    }

    private string? Id(string key) => _state.Ids.TryGetValue(key, out var id) ? id : key.StartsWith('n') ? null : key;

    private object[] Overwrites(List<DesignOverwrite> list) => list
        .Select(o => o.Target.StartsWith("m:") ? (Id: o.Target[2..], Type: 1, o.Allow, o.Deny) : (Id: Id(o.Target)!, Type: 0, o.Allow, o.Deny))
        .Where(o => o.Id != null).Select(o => (object)new { id = o.Id, type = o.Type, allow = o.Allow, deny = o.Deny }).ToArray();

    private Dictionary<string, object?> ChannelBody(string name, List<string> fields, List<DesignOverwrite> overwrites)
    {
        var body = new Dictionary<string, object?>();
        if (fields.Contains("name")) body["name"] = name;
        if (fields.Contains("permissions") || fields.Contains("inherits")) body["permission_overwrites"] = Overwrites(overwrites);
        return body;
    }

    private static Dictionary<string, object?> RoleBody(DesignRole r, List<string>? fields)
    {
        var body = new Dictionary<string, object?>();
        void Add(string field, string name, object? value) { if (fields == null || fields.Contains(field)) body[name] = value; }
        Add("name", "name", r.Name);
        Add("color", "colors", new { primary_color = r.Color == null ? 0 : int.Parse(r.Color[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture) });
        Add("hoist", "hoist", r.Hoist);
        Add("mentionable", "mentionable", r.Mentionable);
        Add("permissions", "permissions", r.Permissions);
        return body;
    }

    /// <summary>Con la misma posición, Discord pone encima el rol más antiguo.</summary>
    private static readonly Comparer<string> IdOrder = Comparer<string>.Create((a, b) => a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b));

    private static bool Transient(Exception ex) => ex is HttpRequestException or TaskCanceledException or DiscordApiException { Status: >= 500 };
    private static string Code(Exception ex) => ex switch
    {
        DiscordApiException { Status: 429 } => "wait",
        DiscordApiException { IsMissingPermissions: true } => "no_permission",
        DiscordApiException { Status: 404 } => "gone",
        DiscordApiException { Code: 30005 or 30013 } => "limit",
        DiscordApiException { Status: < 500 } => "rejected",
        _ => "network"
    };
}
