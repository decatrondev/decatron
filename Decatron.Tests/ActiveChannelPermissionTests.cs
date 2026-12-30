using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using Decatron.Attributes;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services;
using Decatron.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Decatron.Tests;

/// <summary>El permiso se comprueba en el canal activo de la sesión, que es el que los controladores modifican.</summary>
public class ActiveChannelPermissionTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");

    [Fact(DisplayName = "Permisos: el nivel se mide en el canal activo, no en el propio")]
    public async Task LevelIsCheckedOnTheActiveChannel()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        User New(string login) => new()
        {
            Login = login, TwitchId = "t" + login, DisplayName = login, Email = "", ProfileImageUrl = "", OfflineImageUrl = "", BroadcasterType = "", Description = "",
            AccessToken = "", RefreshToken = "", UniqueId = Guid.NewGuid().ToString("N"), IsActive = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        var helper = New("acp_helper"); var streamer = New("acp_streamer");
        db.Users.AddRange(helper, streamer);
        await db.SaveChangesAsync();
        var grant = new UserChannelPermissions { ChannelOwnerId = streamer.Id, GrantedUserId = helper.Id, GrantedBy = streamer.Id, AccessLevel = "commands", IsActive = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
        db.UserChannelPermissions.Add(grant);
        await db.SaveChangesAsync();

        var permissions = new PermissionService(db, NullLogger<PermissionService>.Instance);
        Task<IActionResult?> Try(long? active, string section, string? level = null) => Run(permissions, helper.Id, active, new RequirePermissionAttribute(section, level));

        // En su propio canal puede todo.
        Assert.Null(await Try(null, "settings", "control_total"));
        // Con acceso solo a comandos en el canal ajeno, antes pasaba todo porque se miraba el propio.
        Assert.Null(await Try(streamer.Id, "commands"));
        Assert.IsType<ForbidResult>(await Try(streamer.Id, "overlays"));
        Assert.IsType<ForbidResult>(await Try(streamer.Id, "settings", "control_total"));

        grant.AccessLevel = "control_total"; await db.SaveChangesAsync();
        Assert.Null(await Try(streamer.Id, "settings", "control_total"));

        // Acceso retirado con la sesión todavía abierta en ese canal.
        grant.IsActive = false; await db.SaveChangesAsync();
        Assert.IsType<ForbidResult>(await Try(streamer.Id, "commands"));
    }

    [Fact(DisplayName = "Permisos: en la clase no bloquea las acciones públicas y sin sesión responde 401")]
    public async Task AnonymousActionsStayPublic()
    {
        var filter = new RequirePermissionAttribute("overlays");
        Assert.Null(await Run(null, null, null, filter, new AllowAnonymousAttribute()));
        Assert.IsType<UnauthorizedResult>(await Run(null, null, null, filter));
    }

    [Fact(DisplayName = "Permisos: ningún controlador usa el canal activo sin comprobar el acceso")]
    public void EveryControllerUsingTheActiveChannelChecksAccess()
    {
        // Revisados a mano: no modifican el canal ajeno o tienen su propia regla.
        var reviewed = new HashSet<string>
        {
            "ControllerExtensions.cs",     // solo define la función
            "GlobalEmotesController.cs",   // lo usa para NEGAR el permiso personal al actuar en otro canal
            "AuthController.cs",           // datos de la sesión propia
            "TwitchLoginController.cs",    // estado de lectura del inicio de sesión
            "ChatController.cs",           // permisos propios (DecatronChatPermissions)
            "WheelController.Helpers.cs",  // clase parcial; las acciones llevan RequirePermission
        };
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, ".."));
        var files = Directory.GetDirectories(root, "Decatron.*").Where(d => !d.EndsWith("Tests"))
            .SelectMany(d => Directory.GetFiles(d, "*Controller*.cs", SearchOption.AllDirectories)).Where(f => !f.Contains("/obj/") && !f.Contains("/bin/")).ToList();
        Assert.True(files.Count > 50);
        var open = files.Where(f => !reviewed.Contains(Path.GetFileName(f))).Where(f =>
        {
            var s = File.ReadAllText(f);
            return Regex.IsMatch(s, @"ActiveChannelId|this\.GetChannelOwnerId|ActiveChannel\.OwnerId|DiscordGuildAccess\.ChannelOwnerId")
                && !Regex.IsMatch(s, @"RequirePermission\(|RequireLinkedGuild|HasPermissionLevelAsync|CanAccessAsync|GetUserAccessLevelAsync|IsChannelOwnerAsync");
        }).Select(Path.GetFileName).ToList();
        Assert.Empty(open);
    }

    private static string Here([CallerFilePath] string path = "") => path;

    private static async Task<IActionResult?> Run(IPermissionService? permissions, long? user, long? active, RequirePermissionAttribute filter, params object[] metadata)
    {
        var services = new ServiceCollection();
        if (permissions != null) services.AddSingleton(permissions);
        var http = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        if (user != null) http.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Value.ToString()) }, "test"));
        var session = new MemorySession();
        if (active != null) session.SetString("ActiveChannelId", active.Value.ToString());
        http.Features.Set<ISessionFeature>(new SessionFeature { Session = session });
        var context = new AuthorizationFilterContext(new ActionContext(http, new RouteData(), new ActionDescriptor { EndpointMetadata = metadata.ToList() }), new List<IFilterMetadata>());
        await filter.OnAuthorizationAsync(context);
        return context.Result;
    }

    private sealed class SessionFeature : ISessionFeature { public ISession Session { get; set; } = null!; }

    private sealed class MemorySession : ISession
    {
        private readonly Dictionary<string, byte[]> _data = new();
        public bool IsAvailable => true;
        public string Id => "test";
        public IEnumerable<string> Keys => _data.Keys;
        public void Clear() => _data.Clear();
        public Task CommitAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task LoadAsync(CancellationToken ct = default) => Task.CompletedTask;
        public void Remove(string key) => _data.Remove(key);
        public void Set(string key, byte[] value) => _data[key] = value;
        public bool TryGetValue(string key, out byte[] value) => _data.TryGetValue(key, out value!);
    }
}
