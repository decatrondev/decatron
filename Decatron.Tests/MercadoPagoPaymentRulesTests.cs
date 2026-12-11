using System.Collections.Generic;
using Decatron.Services.Payments;
using Decatron.Services.Payments.MercadoPago;
using Xunit;

namespace Decatron.Tests;

public class MercadoPagoPaymentRulesTests
{
    private static readonly Dictionary<string, decimal> PerUsd = new() { ["CLP"] = 1000m, ["PEN"] = 3.5m, ["EUR"] = 0.8m };

    [Theory]
    [InlineData("approved", "approved")]
    [InlineData("rejected", "rejected")]
    [InlineData("cancelled", "cancelled")]
    [InlineData("refunded", "refunded")]
    [InlineData("charged_back", "charged_back")]
    [InlineData("in_process", "pending")]
    [InlineData("authorized", "pending")]
    [InlineData("in_mediation", "pending")]
    [InlineData("pending", "pending")]
    [InlineData(null, "pending")]
    public void Estado_del_pago(string? mp, string expected) => Assert.Equal(expected, MercadoPagoRules.MapPaymentStatus(mp));

    [Fact]
    public void Tasas_cruzadas()
    {
        Assert.Equal(1000m, PaymentMath.Rate(PerUsd, "USD", "CLP"));
        Assert.Equal(1250m, PaymentMath.Rate(PerUsd, "EUR", "CLP"));
        Assert.Equal(1m / 3.5m, PaymentMath.Rate(PerUsd, "PEN", "USD"));
        Assert.Null(PaymentMath.Rate(PerUsd, "USD", "XXX"));
    }

    [Fact]
    public void Redondeo_por_moneda()
    {
        Assert.Equal(5124m, PaymentMath.ToLocal(5m, 1024.75m, "CLP"));   // sin decimales
        Assert.Equal(17.39m, PaymentMath.ToLocal(5m, 3.478457m, "PEN")); // 2 decimales
    }

    [Fact]
    public void Monto_del_pago_aprobado()
    {
        Assert.True(MercadoPagoRules.AmountMatches(5124m, "CLP", 5124m, "CLP"));
        Assert.True(MercadoPagoRules.AmountMatches(5124m, "CLP", 5123m, "CLP"));   // 1 peso de margen
        Assert.False(MercadoPagoRules.AmountMatches(5124m, "CLP", 5000m, "CLP"));
        Assert.False(MercadoPagoRules.AmountMatches(17.39m, "PEN", 17.39m, "USD")); // otra moneda
        Assert.True(MercadoPagoRules.AmountMatches(17.39m, "PEN", 17.39m, "pen"));
        Assert.False(MercadoPagoRules.AmountMatches(17.39m, "PEN", 17.30m, "PEN"));
    }
}
