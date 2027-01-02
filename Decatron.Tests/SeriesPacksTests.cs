using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Series;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>Series: modpack propio. El validador del archivo y el flujo de versiones. La de base corre sobre decatron_schema (DECATRON_APP_CONN) y revierte.</summary>
public class SeriesPacksTests
{
    private const long Owner = -783;
    private static readonly DateTime T0 = new(2027, 1, 1, 20, 0, 0, DateTimeKind.Utc);
    private static readonly string A1 = new('a', 40), A5 = new('a', 128);

    private static object Entry(string path, string url = "https://cdn.modrinth.com/data/x/a.jar", string? sha1 = null) => new { path, hashes = new { sha1 = sha1 ?? A1, sha512 = A5 }, downloads = new[] { url }, fileSize = 10 };
    private static string Index(object[] files, string game = "minecraft", string loader = "fabric-loader", string version = "0.16.0") =>
        JsonSerializer.Serialize(new { formatVersion = 1, game, versionId = "1", name = "Mi pack", files, dependencies = new Dictionary<string, string> { ["minecraft"] = "1.21.1", [loader] = version } });

    private static MemoryStream Zip(string index, params (string Name, string Text)[] files)
    {
        var to = new MemoryStream();
        using (var zip = new ZipArchive(to, ZipArchiveMode.Create, true))
            foreach (var (name, text) in files.Prepend(("modrinth.index.json", index)))
                using (var s = zip.CreateEntry(name).Open()) s.Write(Encoding.UTF8.GetBytes(text));
        to.Position = 0;
        return to;
    }

    [Fact(DisplayName = "Modpack propio: un paquete bueno se lee y dice qué no está en Modrinth")]
    public void Good()
    {
        var (code, p) = SeriesPackFile.Read(Zip(Index(new[] { Entry("mods/a.jar") }), ("overrides/mods/mío.jar", "hola"), ("overrides/resourcepacks/b.zip", "x"), ("client-overrides/config/c/d.toml", "y"), ("overrides/options.txt", "z")));
        Assert.Equal("ok", code);
        Assert.Equal(("Mi pack", "1.21.1", "fabric", "0.16.0"), (p!.Name, p.McVersion, p.Loader, p.LoaderVersion));
        Assert.Equal(new[] { ("mods/a.jar", false), ("mods/mío.jar", true), ("resourcepacks/b.zip", true) }, p.Files.Select(f => (f.Path, f.Own)));
        var mine = p.Files[1];
        Assert.Equal(("99800b85d3383e3a2fb45eb7d0066a4879a9dad0", 4L), (mine.Sha1, mine.Size));
        Assert.False(SeriesPacks.HasRights(p, null));
        Assert.False(SeriesPacks.HasRights(p, new[] { mine.Sha1 }));
        Assert.True(SeriesPacks.HasRights(p, new[] { mine.Sha1, p.Files[2].Sha1 }));
    }

    [Theory(DisplayName = "Modpack propio: lo que no puede ir se rechaza")]
    [InlineData("overrides/../fuera.txt")]
    [InlineData("overrides//etc/passwd")]
    [InlineData("overrides/C:/x.txt")]
    [InlineData("overrides/config\\..\\x.txt")]
    [InlineData("overrides/config/x.exe")]
    [InlineData("overrides/config/x.jar")]
    [InlineData("overrides/mods/x.txt")]
    [InlineData("overrides/mods/a.jar")]
    [InlineData("overrides/MODS/A.JAR")]
    [InlineData("overrides/saves/Casa/level.dat")]
    [InlineData("overrides/servers.dat")]
    [InlineData("overrides/config/punto./x")]
    [InlineData("suelto.txt")]
    [InlineData("server-overrides/config/x.toml")]
    public void Forbidden(string name) => Assert.Equal("pack_forbidden", SeriesPackFile.Read(Zip(Index(new[] { Entry("mods/a.jar") }), (name, "x"))).Code);

    [Fact(DisplayName = "Modpack propio: descargas de otro sitio, listas rotas y archivos que no son un paquete")]
    public void Broken()
    {
        string Code(string index) => SeriesPackFile.Read(Zip(index)).Code;
        foreach (var url in new[] { "https://evil.net/a.jar", "http://cdn.modrinth.com/data/a.jar", "https://cdn.modrinth.com.evil.net/data/a.jar", "https://cdn.modrinth.com@evil.net/data/a.jar" })
            Assert.Equal("pack_forbidden", Code(Index(new[] { Entry("mods/a.jar", url) })));
        Assert.Equal("pack_forbidden", Code(Index(new[] { Entry("../a.jar") })));
        Assert.Equal("pack_forbidden", Code(Index(new[] { Entry("mods/a.jar"), Entry("mods/A.jar") })));
        Assert.Equal("pack_unreadable", Code(Index(new[] { Entry("mods/a.jar", sha1: "zz") })));
        Assert.Equal("pack_unreadable", Code(Index(Array.Empty<object>(), game: "otro")));
        Assert.Equal("pack_unreadable", Code(Index(Array.Empty<object>(), loader: "raro")));
        Assert.Equal("pack_unreadable", Code(Index(Array.Empty<object>(), version: "1 && x")));
        Assert.Equal("pack_unreadable", Code("{roto"));
        Assert.Equal("pack_unreadable", Code("[]"));
        Assert.Equal("pack_unreadable", Code("{\"game\":\"minecraft\",\"dependencies\":{\"minecraft\":\"1.21.1\",\"forge\":\"47.1\"},\"files\":[1]}"));
        Assert.Equal("pack_unreadable", SeriesPackFile.Read(new MemoryStream(Encoding.UTF8.GetBytes("no soy un zip"))).Code);
        // Un enlace simbólico dentro del zip
        var link = Zip(Index(Array.Empty<object>()));
        using (var zip = new ZipArchive(link, ZipArchiveMode.Update, true)) zip.CreateEntry("overrides/config/x").ExternalAttributes = unchecked((int)0xA1FF0000);
        link.Position = 0;
        Assert.Equal("pack_forbidden", SeriesPackFile.Read(link).Code);
    }

    [Fact(DisplayName = "Modpack propio: la revisión del panel se limpia antes de guardarla")]
    public void Problems()
    {
        var list = SeriesPacks.CleanProblems(new PackProblem?[] { new("warn", "other_mc", " A\n", null, "1.20", ""), null, new("block", "breaks", "B", "C", null, null), new("block", "inventado", "B", null, null, null), new("otro", "mc", "B", null, null, null), new("block", "mc", " ", null, null, null), new("block", null!, "B", null, null, null) });
        Assert.Equal(new PackProblem[] { new("block", "breaks", "B", "C", null, null), new("warn", "other_mc", "A", null, "1.20", null) }, list);
        Assert.Equal(new[] { 50, 75, 100, 150, 200, 200, 50 }, new[] { "free", "supporter", "premium", "patrocinador", "fundador", "admin", null }.Select(t => SeriesTierLimits.ForTier(t).MaxPackMb));
    }

    [Fact(DisplayName = "Modpack propio: borrador, publicar, volver atrás, dejar de usar y aislamiento, sobre la base")]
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
        var s = (await SeriesStore.CreateAsync(db, Owner, new SeriesInput { Name = "Con mods", McVersion = "26.4.1" }, SeriesTierLimits.ForTier("free"), T0)).Series!;
        var content = new PackContent("Del archivo", "1.21.1", "neoforge", "21.1.77", new() { new PackFile("mods/a.jar", A1, 5, true) });
        var min = 0;
        async Task<(GameSeriesPack Pack, List<string> Gone)> Draft(string file, string? name = null, params PackProblem[] p) => await SeriesPacks.SaveDraftAsync(db, s, content, name, " nota ", p, file, 9, A1, 5, T0.AddMinutes(++min));
        async Task<(string Code, List<string> Gone)> Publish(long id) => await SeriesPacks.PublishAsync(db, s, id, T0.AddMinutes(++min));
        async Task<int[]> Numbers() => (await SeriesPacks.ListAsync(db, s.Id)).Select(p => p.Number).ToArray();

        // Un borrador reemplaza al anterior y conserva su número
        await Draft("1.mrpack");
        var (one, gone) = await Draft("1b.mrpack");
        Assert.Equal((1, "Del archivo", "nota", "1.mrpack"), (one.Number, one.Name, one.Note, gone.Single()));
        Assert.Null(s.OwnPackId);
        Assert.Equal(("ok", 0), ((await Publish(one.Id)).Code, (await Publish(one.Id)).Gone.Count));
        Assert.Equal((one.Id, "Del archivo", "v1", "1.21.1", "neoforge", null), (s.OwnPackId, s.PackTitle, s.PackVersionName, s.McVersion, s.Loader, s.PackProjectId));

        // Guardar la serie no le quita el modpack ni le cambia la versión
        Assert.Equal("ok", await SeriesStore.UpdateAsync(db, s, new SeriesInput { Name = "Con mods", McVersion = "26.4.1", Loader = "fabric", MaxPlayers = 10 }, null, T0));
        Assert.Equal((one.Id, "v1", "1.21.1", "neoforge"), (s.OwnPackId, s.PackVersionName, s.McVersion, s.Loader));

        // Lo que no abre no se publica sin haberlo probado
        var two = (await Draft("2.mrpack", "Con nombre", new PackProblem("block", "breaks", "A", "B", null, null))).Pack;
        Assert.Equal((2, "Con nombre", 1), (two.Number, two.Name, two.Blocking));
        Assert.Equal("pack_not_tested", (await Publish(two.Id)).Code);
        Assert.Equal(one.Id, s.OwnPackId);
        Assert.Equal("ok", await SeriesPacks.TestedAsync(db, s.Id, two.Id, T0));
        Assert.Equal("ok", (await Publish(two.Id)).Code);
        Assert.Equal("pack_in_use", (await SeriesPacks.DeleteAsync(db, s, two.Id)).Code);

        // Se guardan tres publicadas; volver a la primera la pone como la más nueva y no se pierde
        var three = (await Draft("3.mrpack")).Pack;
        await Publish(three.Id);
        await Publish(one.Id);
        Assert.Equal("v1", s.PackVersionName);
        var four = (await Draft("4.mrpack")).Pack;
        Assert.Equal(4, four.Number);
        Assert.Equal(new[] { "2.mrpack" }, (await Publish(four.Id)).Gone);
        Assert.Equal(new[] { 4, 3, 1 }, await Numbers());

        // Dejar de usarlo, volver, y elegir uno de Modrinth
        await SeriesPacks.StopAsync(db, s, T0);
        Assert.Equal((null, null), (s.OwnPackId, s.PackTitle));
        await Publish(four.Id);
        Assert.Equal("ok", await SeriesStore.UpdateAsync(db, s, new SeriesInput { Name = "Con mods", McVersion = "1.21.1", Loader = "fabric", MaxPlayers = 10 }, new SeriesPack("P", "V", "De Modrinth", "9", new[] { "1.21.1" }, "fabric"), T0));
        Assert.Equal((null, "P", "De Modrinth"), (s.OwnPackId, s.PackProjectId, s.PackTitle));
        Assert.Equal(new[] { 4, 3, 1 }, await Numbers());
        Assert.Equal("4.mrpack", (await SeriesPacks.DeleteAsync(db, s, four.Id)).Gone.Single());

        // De otra serie no se toca; otro tenant no las ve; al borrar la serie se van
        var other = (await SeriesStore.CreateAsync(db, Owner, new SeriesInput { Name = "Otra", McVersion = "26.4.1" }, SeriesTierLimits.ForTier("free"), T0)).Series!;
        Assert.Equal("not_found", (await SeriesPacks.PublishAsync(db, other, one.Id, T0)).Code);
        Assert.Equal("not_found", await SeriesPacks.TestedAsync(db, other.Id, one.Id, T0));
        db.ChangeTracker.Clear();
        async Task<int> Count() => await db.GameSeriesPacks.CountAsync(p => p.SeriesId == s.Id);
        await db.Database.ExecuteSqlRawAsync("SELECT set_config('app.tenant_id','2',false)");
        Assert.Equal(0, await Count());
        await db.Database.ExecuteSqlRawAsync("SELECT set_config('app.tenant_id','1',false)");
        Assert.Equal(2, await Count());
        Assert.Equal("ok", await SeriesStore.DeleteAsync(db, (await SeriesStore.FindAsync(db, Owner, s.Id))!));
        Assert.Equal(0, await Count());
    }
}
