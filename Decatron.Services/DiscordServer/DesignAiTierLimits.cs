namespace Decatron.Services.DiscordServer;

/// <summary>
/// Tamaño máximo de cada propuesta de la IA del diseñador de Discord. Cuenta el plan de quien la pide, que es quien la paga con sus
/// créditos; el plan solo amplía cantidades. Cada número va también en /supporters y en la documentación.
/// </summary>
public sealed record DesignAiTierLimits(int Categories, int Channels, int Roles)
{
    public static DesignAiTierLimits ForTier(string? tier) => tier switch
    {
        "supporter" => new(8, 35, 10),
        "premium" => new(10, 50, 15),
        "patrocinador" => new(12, 75, 20),
        "fundador" or "admin" => new(15, 100, 25),
        _ => new(5, 20, 6),
    };
}
