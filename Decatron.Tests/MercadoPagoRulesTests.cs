using System;
using System.Security.Cryptography;
using System.Text;
using Decatron.Services.Payments.MercadoPago;
using Xunit;

namespace Decatron.Tests;

public class MercadoPagoRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 11, 20, 0, 0, DateTimeKind.Utc);
    private static long UnixSec(DateTime d) => new DateTimeOffset(d).ToUnixTimeSeconds();

    [Theory]
    [InlineData("MPE", "PEN")]
    [InlineData("MLC", "CLP")]
    [InlineData("mla", "ARS")]
    [InlineData("MLM", "MXN")]
    [InlineData("MLB", "BRL")]
    [InlineData("MCO", "COP")]
    [InlineData("MLU", "UYU")]
    [InlineData("XXX", "")]
    [InlineData(null, "")]
    public void Moneda_por_sitio(string? site, string expected)
        => Assert.Equal(expected, MercadoPagoRules.CurrencyForSite(site));

    [Fact]
    public void Pkce_verifier_y_challenge_S256()
    {
        var v = MercadoPagoRules.CreateCodeVerifier();
        Assert.InRange(v.Length, 43, 128);
        Assert.DoesNotContain('=', v);
        // Vector de RFC 7636, apéndice B
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", MercadoPagoRules.CodeChallenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
    }

    [Fact]
    public void Url_de_autorizacion_lleva_todo()
    {
        var url = MercadoPagoRules.BuildAuthorizationUrl("123", "https://decatron.net/api/tips/mercadopago/callback", "st", "ch");
        Assert.StartsWith("https://auth.mercadopago.com/authorization?", url);
        Assert.Contains("client_id=123", url);
        Assert.Contains("response_type=code", url);
        Assert.Contains("platform_id=mp", url);
        Assert.Contains("state=st", url);
        Assert.Contains("redirect_uri=https%3A%2F%2Fdecatron.net%2Fapi%2Ftips%2Fmercadopago%2Fcallback", url);
        Assert.Contains("code_challenge=ch&code_challenge_method=S256", url);
    }

    [Fact]
    public void Renovacion_con_menos_de_30_dias()
    {
        Assert.False(MercadoPagoRules.NeedsRefresh(Now.AddDays(31), Now));
        Assert.True(MercadoPagoRules.NeedsRefresh(Now.AddDays(29), Now));
        Assert.True(MercadoPagoRules.NeedsRefresh(Now.AddDays(-1), Now));
        Assert.Equal(Now.AddDays(180), MercadoPagoRules.ExpiresAt(Now, 15552000));
        Assert.Equal(Now.AddDays(180), MercadoPagoRules.ExpiresAt(Now, 0)); // sin dato: 180 días
    }

    [Fact]
    public void Manifiesto_como_el_SDK_oficial()
    {
        Assert.Equal("id:123;request-id:abc;ts:1700000000;", MercadoPagoRules.BuildManifest("123", "abc", "1700000000"));
        Assert.Equal("request-id:abc;ts:1;", MercadoPagoRules.BuildManifest("", "abc", "1"));
        Assert.Equal("id:9;ts:1;", MercadoPagoRules.BuildManifest(" 9 ", null, "1"));
    }

    [Fact]
    public void Firma_correcta_se_acepta()
    {
        var ts = UnixSec(Now).ToString();
        var hash = Hmac("secreto", $"id:999;request-id:req-1;ts:{ts};");
        Assert.True(MercadoPagoRules.VerifySignature("secreto", $"ts={ts},v1={hash}", "req-1", "999", Now));
    }

    [Fact]
    public void Firma_en_milisegundos_tambien()
    {
        var ts = new DateTimeOffset(Now).ToUnixTimeMilliseconds().ToString();
        var hash = Hmac("s", $"id:1;request-id:r;ts:{ts};");
        Assert.True(MercadoPagoRules.VerifySignature("s", $"ts={ts}, v1={hash}", "r", "1", Now));
    }

    [Fact]
    public void Firma_mala_vieja_o_sin_secreto_se_rechaza()
    {
        var ts = UnixSec(Now).ToString();
        var good = Hmac("secreto", $"id:999;request-id:req-1;ts:{ts};");
        Assert.False(MercadoPagoRules.VerifySignature("otro", $"ts={ts},v1={good}", "req-1", "999", Now));
        Assert.False(MercadoPagoRules.VerifySignature("secreto", $"ts={ts},v1={good}", "req-1", "998", Now)); // otro pago
        Assert.False(MercadoPagoRules.VerifySignature("", $"ts={ts},v1={good}", "req-1", "999", Now));
        Assert.False(MercadoPagoRules.VerifySignature("secreto", "basura", "req-1", "999", Now));
        Assert.False(MercadoPagoRules.VerifySignature("secreto", null, "req-1", "999", Now));
        var oldTs = UnixSec(Now.AddMinutes(-6)).ToString();
        var old = Hmac("secreto", $"id:999;request-id:req-1;ts:{oldTs};");
        Assert.False(MercadoPagoRules.VerifySignature("secreto", $"ts={oldTs},v1={old}", "req-1", "999", Now)); // fuera de 5 min
    }

    [Fact]
    public void Monedas_sin_decimales()
    {
        Assert.True(MercadoPagoRules.IsZeroDecimal("CLP"));
        Assert.True(MercadoPagoRules.IsZeroDecimal("COP"));
        Assert.False(MercadoPagoRules.IsZeroDecimal("PEN"));
    }

    [Fact]
    public void Usuario_de_prueba_por_nickname()
    {
        Assert.True(MercadoPagoRules.LooksLikeTestUser("TESTUSER3927618186"));
        Assert.True(MercadoPagoRules.LooksLikeTestUser(" testuser123 "));
        Assert.False(MercadoPagoRules.LooksLikeTestUser("ANTHONYDECA"));
        Assert.False(MercadoPagoRules.LooksLikeTestUser(null));
        Assert.False(MercadoPagoRules.LooksLikeTestUser(""));
    }

    [Fact]
    public void Pais_de_la_cuenta_contra_la_aplicacion()
    {
        Assert.True(MercadoPagoRules.SiteAllowed(new[] { "MPE" }, "MPE"));
        Assert.True(MercadoPagoRules.SiteAllowed(new[] { "MPE", "MLC" }, "mlc"));
        Assert.False(MercadoPagoRules.SiteAllowed(new[] { "MPE" }, "MLC"));
        Assert.False(MercadoPagoRules.SiteAllowed(new[] { "MPE" }, null));
        Assert.True(MercadoPagoRules.SiteAllowed(System.Array.Empty<string>(), "MLC"));
        Assert.True(MercadoPagoRules.SiteAllowed(new[] { " ", "" }, "MLC"));
    }

    [Fact]
    public void Credenciales_propias_cobran_en_cualquier_pais()
    {
        Assert.True(MercadoPagoRules.CanCharge("own", new[] { "MPE" }, "MLC"));
        Assert.True(MercadoPagoRules.CanCharge("OWN", new[] { "MPE" }, null));
        Assert.False(MercadoPagoRules.CanCharge("oauth", new[] { "MPE" }, "MLC"));
        Assert.True(MercadoPagoRules.CanCharge("oauth", new[] { "MPE" }, "MPE"));
        Assert.False(MercadoPagoRules.CanCharge(null, new[] { "MPE" }, "MLC"));
    }

    [Fact]
    public void Renovacion_segun_modo()
    {
        var now = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
        // Credenciales propias: token de 6 h, se renueva con menos de 10 minutos.
        Assert.False(MercadoPagoRules.NeedsRefresh("own", now.AddHours(5), now));
        Assert.False(MercadoPagoRules.NeedsRefresh("own", now.AddMinutes(11), now));
        Assert.True(MercadoPagoRules.NeedsRefresh("own", now.AddMinutes(9), now));
        Assert.True(MercadoPagoRules.NeedsRefresh("own", now.AddMinutes(-1), now));
        // OAuth: ventana de 30 días (token de 180).
        Assert.True(MercadoPagoRules.NeedsRefresh("oauth", now.AddDays(29), now));
        Assert.False(MercadoPagoRules.NeedsRefresh("oauth", now.AddDays(31), now));
    }

    [Fact]
    public void Formato_de_credenciales_propias()
    {
        Assert.True(MercadoPagoRules.ValidClientId("8188248369874595"));
        Assert.True(MercadoPagoRules.ValidClientId(" 2807201246161091 "));
        Assert.False(MercadoPagoRules.ValidClientId("APP_USR-1234"));
        Assert.False(MercadoPagoRules.ValidClientId("12345"));
        Assert.False(MercadoPagoRules.ValidClientId(null));
        Assert.True(MercadoPagoRules.ValidClientSecret("abcDEF0123456789abcDEF0123456789"));
        Assert.False(MercadoPagoRules.ValidClientSecret("APP_USR-8188248369874595-121118-abcdef"));
        Assert.False(MercadoPagoRules.ValidClientSecret("TEST-1234567890123456"));
        Assert.False(MercadoPagoRules.ValidClientSecret("corto"));
        Assert.False(MercadoPagoRules.ValidClientSecret(""));
    }

    private static string Hmac(string secret, string manifest)
        => Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(manifest))).ToLowerInvariant();
}
