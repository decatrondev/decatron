using System.Text.Json;
using Decatron.Core.Helpers;
using Xunit;

namespace Decatron.Tests;

/// <summary>Configuración de Kick en Event Alerts: reglas puras y valores por defecto.</summary>
public class EventAlertsKickConfigTests
{
    private static JsonElement Defaults => JsonDocument.Parse(EventAlertsKickConfig.DefaultsJson).RootElement;

    [Theory]
    [InlineData(null, null, true)]                                  // nunca configuró nada
    [InlineData(true, null, true)]
    [InlineData(true, "{}", true)]
    [InlineData(true, "no es json", true)]
    [InlineData(true, "[]", true)]
    [InlineData(true, "{\"global\":{\"enabled\":true}}", true)]
    [InlineData(false, "{\"global\":{\"enabled\":true}}", false)]   // apagó la configuración
    [InlineData(true, "{\"global\":{\"enabled\":false}}", false)]   // apagó las alertas en General
    public void ValoresPorDefecto_SalvoQueHayaApagadoLasAlertas(bool? activa, string? json, bool esperado)
    {
        Assert.Equal(esperado, EventAlertsKickConfig.CanUseDefaults(activa, json));
    }

    [Fact]
    public void AlGuardar_SeQuitanLosCamposDelModoEliminado()
    {
        var json = EventAlertsKickConfig.StripRemovedFields("{\"global\":{\"platformMode\":\"unified\",\"kickBitsPerKick\":2,\"defaultVolume\":10},\"follow\":{}}");
        Assert.DoesNotContain("platformMode", json);
        Assert.DoesNotContain("kickBitsPerKick", json);
        Assert.Contains("\"defaultVolume\":10", json);
    }

    [Theory]
    [InlineData("no es json")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("{\"global\":{\"defaultVolume\":10}}")]
    public void AlGuardar_SinNadaQueQuitar_QuedaIgual(string json)
    {
        Assert.Equal(json, EventAlertsKickConfig.StripRemovedFields(json));
    }

    [Fact]
    public void Creditos_SeCobranALaFilaPrincipal()
    {
        Assert.Equal(10, EventAlertsKickConfig.CreditUserId(10, 99));
        Assert.Equal(99, EventAlertsKickConfig.CreditUserId(null, 99));
    }

    [Fact]
    public void Defectos_EstanEnKicks_NoEnBits()
    {
        var bits = Defaults.GetProperty("bits");
        Assert.DoesNotContain("bits", bits.GetRawText());
        Assert.Contains("Kicks", bits.GetProperty("baseAlert").GetProperty("message").GetString());
    }

    [Fact]
    public void Defectos_TraenTodoLoQueKickDispara()
    {
        Assert.True(Defaults.GetProperty("global").GetProperty("enabled").GetBoolean());
        Assert.True(Defaults.GetProperty("follow").TryGetProperty("alert", out _));
        Assert.True(Defaults.GetProperty("subs").GetProperty("subTypes").TryGetProperty("tier1", out _));
        foreach (var ev in new[] { "bits", "giftSubs", "resubs" })
            Assert.True(Defaults.GetProperty(ev).TryGetProperty("baseAlert", out _), ev);
    }

    [Fact]
    public void Defectos_NoGastanCreditosNiEscribenEnElChat()
    {
        void Walk(JsonElement e, string path)
        {
            if (e.ValueKind == JsonValueKind.Array) { foreach (var x in e.EnumerateArray()) Walk(x, path); return; }
            if (e.ValueKind != JsonValueKind.Object) return;
            foreach (var p in e.EnumerateObject())
            {
                if (p.Name is "tts" or "chatMessage" && p.Value.ValueKind == JsonValueKind.Object)
                    Assert.False(p.Value.TryGetProperty("enabled", out var on) && on.GetBoolean(), $"{path}/{p.Name}");
                Walk(p.Value, $"{path}/{p.Name}");
            }
        }
        Walk(Defaults, "");
    }
}
