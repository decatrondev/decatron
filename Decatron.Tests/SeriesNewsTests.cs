using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Services.Series;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>Series S3c: patrocinadores (reglas) y noticias sobre la base. La de base corre sobre decatron_schema (DECATRON_APP_CONN) y revierte.</summary>
public class SeriesNewsTests
{
    private const long Owner = -781;
    private static readonly DateTime T0 = new(2026, 12, 31, 20, 0, 0, DateTimeKind.Utc);
    private const string File = "sponsor-0123456789abcdef0123456789abcdef.webp";

    [Fact(DisplayName = "Patrocinadores: orden, filas vacías, página y logo de la misma serie")]
    public void Sponsors()
    {
        var logo = SeriesBanner.AssetUrl(7, File);
        var list = SeriesSponsors.Clean(new SeriesSponsor?[] { new() { Name = " Zeta \n ", Url = "zeta.net", Logo = logo }, null, new() { Name = " " }, new() { Name = "Alfa", Logo = SeriesBanner.AssetUrl(8, File) } }, 7, out var ok);
        Assert.True(ok);
        Assert.Equal(new[] { ("Zeta", "https://zeta.net/", logo), ("Alfa", "", null) }, list.Select(s => (s.Name, s.Url, s.Logo)));
        Assert.Equal(new[] { File }, SeriesSponsors.Files(list));
        Assert.Equal(list.Select(s => s.Name), SeriesSponsors.Read(SeriesSponsors.Write(list), 7).Select(s => s.Name));
        Assert.Null(SeriesSponsors.Write(new()));
        Assert.Empty(SeriesSponsors.Read("{roto", 7));
        foreach (var bad in new SeriesSponsor[] { new() { Url = "zeta.net" }, new() { Logo = logo }, new() { Name = "Zeta", Url = "javascript:alert(1)" }, new() { Name = "Zeta", Url = "http://192.168.1.2/" } })
        {
            SeriesSponsors.Clean(new[] { bad }, 7, out ok);
            Assert.False(ok);
        }
        Assert.Null(SeriesLook.OwnAsset(SeriesBanner.AssetUrl(7, "logo-0123456789abcdef0123456789abcdef.webp"), 7, "sponsor"));
    }

    [Fact(DisplayName = "Patrocinadores: al bajar de plan se conservan, pero no se agregan")]
    public void Limit()
    {
        var free = SeriesTierLimits.ForTier("free");
        Assert.False(SeriesSponsors.Over(5, 0, free));
        Assert.True(SeriesSponsors.Over(6, 5, free));
        Assert.False(SeriesSponsors.Over(18, 20, free));
        Assert.False(SeriesSponsors.Over(20, 20, free));
        Assert.True(SeriesSponsors.Over(21, 20, free));
    }

    [Fact(DisplayName = "Noticias S3c: publicar, fijar una sola, editar, tope y aislamiento, sobre la base")]
    public async Task Flow()
    {
        var conn = Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
        if (string.IsNullOrWhiteSpace(conn)) return;
        await using var c = TenantNpgsql.Create(conn, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);
        var free = SeriesTierLimits.ForTier("free");
        async Task<long> New(string name) => (await SeriesStore.CreateAsync(db, Owner, new SeriesInput { Name = name, McVersion = "26.4.1" }, free, T0)).Series!.Id;
        long s = await New("Noticias"), other = await New("Otra");
        Task<(string Code, Decatron.Core.Models.GameSeriesNews? News, string? OldImage)> Save(long? id, string title, bool pin = false, string? image = null, bool remove = false, int min = 0) =>
            SeriesNews.SaveAsync(db, s, id, new SeriesNewsInput(title, " Texto\nde dos líneas ", pin, image, remove), T0.AddMinutes(min));
        async Task<string[]> Titles() => (await SeriesNews.ListAsync(db, s)).Select(n => (n.Pinned ? "*" : "") + n.Title).ToArray();

        Assert.Equal("invalid_news", (await Save(null, " a ")).Code);
        var one = (await Save(null, "Uno", pin: true, image: "/a.webp")).News!;
        Assert.Equal("Texto\nde dos líneas", one.Body);
        await Save(null, "Dos", min: 1);
        var three = (await Save(null, "Tres", min: 2)).News!;
        Assert.Equal(new[] { "*Uno", "Tres", "Dos" }, await Titles());

        // Fijar otra suelta la anterior; editar no cambia la fecha; la imagen vieja se devuelve para borrarla
        Assert.Equal("ok", (await Save(three.Id, "Tres", pin: true, min: 9)).Code);
        Assert.Equal(new[] { "*Tres", "Dos", "Uno" }, await Titles());
        Assert.Null((await Save(one.Id, "Uno bis", min: 9)).OldImage);
        Assert.Equal("/a.webp", (await Save(one.Id, "Uno bis", image: "/b.webp")).OldImage);
        var bare = await Save(one.Id, "Uno bis", remove: true);
        Assert.Equal(("/b.webp", null, T0), (bare.OldImage, bare.News!.ImageUrl, bare.News.CreatedAt));

        // De otra serie no se toca
        Assert.Equal("not_found", (await SeriesNews.SaveAsync(db, other, one.Id, new SeriesNewsInput("Ajena", null, false), T0)).Code);
        Assert.Null(await SeriesNews.DeleteAsync(db, other, one.Id));

        for (var i = 3; i < SeriesNews.Max; i++) Assert.Equal("ok", (await Save(null, $"Relleno {i}")).Code);
        Assert.Equal("news_limit", (await Save(null, "Una más")).Code);
        Assert.Equal("ok", (await Save(one.Id, "Se puede editar")).Code);
        Assert.NotNull(await SeriesNews.DeleteAsync(db, s, one.Id));
        Assert.Equal("ok", (await Save(null, "Ahora sí")).Code);

        // Otro tenant no las ve; al borrar la serie se van
        db.ChangeTracker.Clear();
        await db.Database.ExecuteSqlRawAsync("SELECT set_config('app.tenant_id', '2', false)");
        Assert.Empty(await SeriesNews.ListAsync(db, s));
        await db.Database.ExecuteSqlRawAsync("SELECT set_config('app.tenant_id', '1', false)");
        Assert.Equal(SeriesNews.Max, (await SeriesNews.ListAsync(db, s)).Count);
        Assert.Equal("ok", await SeriesStore.DeleteAsync(db, (await SeriesStore.FindAsync(db, Owner, s))!));
        Assert.Empty(await SeriesNews.ListAsync(db, s));
        await tx.RollbackAsync();
    }
}
