using Decatron.Data.Encryption;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Decatron.Tests;

/// <summary>
/// Cifrado de tokens (ENC:) con clave propia separada de la de JWT. Sin base de datos ni claves reales.
/// Caso real 2026-11-28: se rotó JwtSettings:SecretKey y los tokens guardados con la clave anterior quedaron ilegibles.
/// </summary>
[Collection("TokenEncryption")]
public class TokenEncryptionTests
{
    private const string Vieja = "clave-de-prueba-anterior";
    private const string Nueva = "clave-de-prueba-nueva";

    private static IConfiguration Config(params (string, string)[] valores) =>
        new ConfigurationBuilder().AddInMemoryCollection(valores.Select(v => new KeyValuePair<string, string?>(v.Item1, v.Item2))).Build();

    [Fact]
    public void KeyFrom_usa_TokenEncryption_Key_y_si_falta_la_de_JWT()
    {
        Assert.Equal(Vieja, TokenEncryption.KeyFrom(Config(("TokenEncryption:Key", Vieja), ("JwtSettings:SecretKey", Nueva))));
        Assert.Equal(Nueva, TokenEncryption.KeyFrom(Config(("JwtSettings:SecretKey", Nueva))));
    }

    [Fact]
    public void Abre_con_la_clave_de_respaldo_lo_cifrado_con_la_de_JWT()
    {
        TokenEncryption.ConfigureFallbackKeys(Config(("JwtSettings:SecretKey", Nueva)));
        var cifrado = TokenEncryption.Encrypt("token-de-prueba-123", Nueva);
        Assert.Equal("token-de-prueba-123", TokenEncryption.Decrypt(cifrado, Vieja));
    }

    [Fact]
    public void Abre_un_valor_cifrado_dos_veces()
    {
        TokenEncryption.ConfigureFallbackKeys(Config(("JwtSettings:SecretKey", Nueva)));
        var doble = TokenEncryption.Encrypt(TokenEncryption.Encrypt("token-de-prueba-456", Vieja), Nueva);
        Assert.Equal("token-de-prueba-456", TokenEncryption.Decrypt(doble, Vieja));
    }

    [Fact]
    public void Sin_clave_que_abra_devuelve_el_valor_tal_cual()
    {
        TokenEncryption.ConfigureFallbackKeys(Config(("JwtSettings:SecretKey", Nueva)));
        var ajeno = TokenEncryption.Encrypt("token-de-prueba-789", "otra-clave-desconocida");
        Assert.Equal(ajeno, TokenEncryption.Decrypt(ajeno, Vieja));
        Assert.Equal("texto-plano", TokenEncryption.Decrypt("texto-plano", Vieja));
    }
}
