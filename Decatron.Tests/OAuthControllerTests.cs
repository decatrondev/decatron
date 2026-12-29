using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Decatron.Controllers;
using Decatron.Core.Interfaces;
using Decatron.Core.Models.OAuth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Decatron.Tests;

/// <summary>OAuth de la API pública: a dónde se puede volver con un error y qué dice el perfil.</summary>
public class OAuthControllerTests
{
    const string Client = "deca_test", Registered = "https://app.example/back";

    /// <summary>Solo conoce una app con una dirección registrada; toda solicitud falla con <c>invalid_scope</c>.</summary>
    public class FakeOAuth : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method!.Name switch
        {
            nameof(IOAuthService.ValidateAuthorizeRequestAsync) =>
                Task.FromResult<(bool, string?, OAuthApplication?)>((false, "invalid_scope", null)),
            nameof(IOAuthService.GetApplicationByClientIdAsync) =>
                Task.FromResult((string)args![0]! == Client ? new OAuthApplication { ClientId = Client, RedirectUris = new[] { Registered } } : null),
            _ => throw new NotSupportedException(method.Name)
        };
    }

    static OAuthController Controller(params Claim[] claims) => new(DispatchProxy.Create<IOAuthService, FakeOAuth>(), NullLogger<OAuthController>.Instance)
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) } }
    };

    [Fact]
    public async Task AnErrorGoesBackOnlyToARegisteredAddress()
    {
        var back = await Controller().Authorize(Client, Registered, "code", "x", "s t");
        Assert.Equal(Registered + "?error=invalid_scope&state=s%20t", Assert.IsType<RedirectResult>(back).Url);
        Assert.IsType<BadRequestObjectResult>(await Controller().Authorize(Client, "https://evil.example/", "code", "x"));
        Assert.IsType<BadRequestObjectResult>(await Controller().Authorize("other", Registered, "code", "x"));
        Assert.IsType<BadRequestObjectResult>(await Controller().Authorize(Client, "", "code", "x"));
    }

    [Fact]
    public async Task TheDecisionDoesNotReturnAnUnregisteredAddress()
    {
        AuthorizePostRequest Post(string uri) => new(Client, uri, new[] { "x" }, null, null, null, true);
        var user = new Claim(ClaimTypes.NameIdentifier, "7");
        Assert.IsType<BadRequestObjectResult>(await Controller(user).AuthorizePost(Post("https://evil.example/")));
        Assert.Contains(Registered, JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(await Controller(user).AuthorizePost(Post(Registered))).Value));
    }

    [Theory]
    [InlineData("https://static-cdn.jtvnw.net/a.png")]
    [InlineData(null)]
    public void ProfileIncludesTheAvatar(string? picture)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, "7"), new(ClaimTypes.Name, "ana") };
        if (picture != null) claims.Add(new Claim("picture", picture));
        var json = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(Controller(claims.ToArray()).UserInfo()).Value);
        Assert.Equal(picture, json.GetProperty("picture").GetString());
        Assert.Equal("ana", json.GetProperty("display_name").GetString());
    }
}
