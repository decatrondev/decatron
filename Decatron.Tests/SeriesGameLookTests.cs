using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Services.Series;
using Microsoft.EntityFrameworkCore;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace Decatron.Tests;

/// <summary>Series E2: diseño de las pantallas de Minecraft, conversión de imágenes y plantillas propias. La de base corre sobre decatron_schema (DECATRON_APP_CONN) y revierte.</summary>
public class SeriesGameLookTests
{
    private const long Owner = -783;
    private const string Up = "game-0123456789abcdef0123456789abcdef.png";

    private static string Repo([CallerFilePath] string me = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(me)!, ".."));

    /// <summary>Una plantilla de fábrica como la manda el panel: con un id por parte.</summary>
    private static JsonObject Template(string name)
    {
        var d = JsonNode.Parse(File.ReadAllText(Path.Combine(Repo(), "ClientApp/src/pages/features/series-extension/game", name + ".json")))!.AsObject();
        var n = 0;
        foreach (var s in d["screens"]!.AsObject()) foreach (var p in s.Value!["parts"]!.AsArray()) p!["id"] = "p" + n++;
        return d;
    }

    private static JsonArray Parts(JsonObject d, string screen) => d["screens"]![screen]!["parts"]!.AsArray();
    private static GameLookDesign Read(JsonObject d) => SeriesGameLook.Read(d.ToJsonString())!;

    [Theory(DisplayName = "Dentro de Minecraft: las plantillas pasan enteras y guardar dos veces no cambia nada")]
    [InlineData("cine"), InlineData("aventura"), InlineData("terror")]
    public void Templates(string name)
    {
        var raw = Template(name);
        var once = SeriesGameLook.Write(Read(raw));
        Assert.Equal(once, SeriesGameLook.Write(SeriesGameLook.Read(once)!));
        var clean = JsonNode.Parse(once)!;
        foreach (var s in SeriesGameLook.Screens)
        {
            var parts = clean["screens"]![s]!["parts"]!.AsArray();
            Assert.Equal(Parts(raw, s).Count, parts.Count);
            // Todo lo que trae la plantilla sigue igual; la limpieza solo agrega lo que estaba implícito
            for (var i = 0; i < parts.Count; i++) foreach (var (k, v) in Parts(raw, s)[i]!.AsObject())
                if (k != "items") Assert.True(JsonNode.DeepEquals(JsonNode.Parse(v!.ToJsonString()), JsonNode.Parse(parts[i]![k]!.ToJsonString())), $"{s} {i} {k}");
        }
        foreach (var l in raw["background"]!["layers"]!.AsArray())
        {
            var file = l!["src"]!.GetValue<string>();
            var info = Image.Identify(Path.Combine(Repo(), "ClientApp/public/series-templates", file));
            Assert.Equal((info.Width, info.Height), SeriesGameLook.KnownSize(file));
        }
        Assert.InRange(SeriesGameLook.Weight(Read(raw), "menu", SeriesGameLook.KnownSize), 15_000_000, 30_000_000);
        // La pausa no dibuja el fondo: solo cuenta el logo
        Assert.Equal(4L * 512 * 512, SeriesGameLook.Weight(Read(raw), "pause", SeriesGameLook.KnownSize));
    }

    [Fact(DisplayName = "Dentro de Minecraft: lo que no sirve se quita y lo fijo no se puede ocultar")]
    public void Limits()
    {
        var d = Template("cine");
        var menu = Parts(d, "menu");
        JsonObject P(string id, string json) { var p = JsonNode.Parse(json)!.AsObject(); p["id"] = id; return p; }
        foreach (var p in menu) p!["on"] = false;
        menu.Add(P("dup", """{"type":"button","act":"play"}"""));                        // ya hay un «Jugar»
        menu.Add(P("ajeno", """{"type":"button","act":"resume"}"""));                    // es de la pausa
        menu.Add(P("ruta", """{"type":"image","src":"../../etc/passwd.png"}"""));
        menu.Add(P("otra", """{"type":"image","src":"https://x.net/a.png"}"""));
        menu.Add(P("barra", """{"type":"bar"}"""));
        menu.Add(P("MAL", """{"type":"text"}"""));
        menu.Add(P("lejos", """{"type":"text","x":99999,"y":-50,"w":400,"h":99999,"size":9999,"font":"<b>","color":"rojo","text":{"es":"§cHola\u0007\nmundo","fr":"Salut"}}"""));
        menu.Add(P("gif", $$"""{"type":"image","src":"{{Up}}","w":200,"h":100,"frames":12,"columns":99,"frameMs":1}"""));
        menu.Add(P("redes", """{"type":"social","items":[{"text":{"es":"Uno"},"url":"https://uno.net/a"},{"text":{"es":"Malo"},"url":"javascript:alert(1)"},{"url":"http://192.168.1.2"}]}"""));
        var clean = Read(d).Screens!["menu"]!.Parts!.ToDictionary(p => p!.Id, p => p!);
        Assert.Equal(new[] { "lejos", "gif", "redes" }, clean.Keys.Where(k => !k.StartsWith('p')));
        // Siguen a la vista Opciones, Salir y la versión
        Assert.Equal(new[] { "options", "quit", "version" }, clean.Values.Where(p => p.Id.StartsWith('p') && p.On != false).Select(p => p.Act ?? p.Bind));
        var far = clean["lejos"];
        Assert.Equal((1720d, 0d, 1080d, 400d, "Inter", "#ffffff"), (far.X, far.Y, far.H, far.Size, far.Font, far.Color));
        Assert.Equal("cHola\nmundo", Assert.Single(far.Text!).Value);
        Assert.Equal((12, 12, 20), (clean["gif"].Frames, clean["gif"].Columns, clean["gif"].FrameMs));
        Assert.Equal("https://uno.net/a", Assert.Single(clean["redes"].Items!)!.Url);
        Assert.Equal(new[] { Up }, SeriesGameLook.Files(Read(d)));

        foreach (var bad in new[] { null, "", "{roto", "[]", """{"v":2,"screens":{}}""", """{"v":1}""", """{"v":1,"screens":{"menu":{}}}""", new string(' ', SeriesGameLook.MaxJson + 1) }) Assert.Null(SeriesGameLook.Read(bad));
        d = Template("cine");
        for (var i = 0; i < 80; i++) menu = Parts(d, "pause").Also(a => a.Add(P("t" + i, """{"type":"text"}""")));
        Assert.Equal(SeriesGameLook.MaxParts, Read(d).Screens!["pause"]!.Parts!.Count);
    }

    [Fact(DisplayName = "Dentro de Minecraft: los datos en vivo salen de la serie y a un launcher anterior le llegan ya puestos")]
    public void Live()
    {
        var now = new DateTime(2027, 1, 1, 20, 0, 0, DateTimeKind.Utc);
        var s = new Decatron.Core.Models.GameSeries { Rules = "No romper\n\n  Sin trampas  ", Links = """[{"kind":"discord","url":"https://discord.gg/abc"},{"kind":"twitch","url":"https://www.twitch.tv/ana"}]""" };
        var gate = new Decatron.Core.Models.GameSeriesGate { LastSeenAt = now.AddSeconds(-20), Online = 24 };
        var news = new Decatron.Core.Models.GameSeriesNews { Title = "Episodio 3", Body = new string('a', 158) + "😀😀😀" };
        string[] Es(Dictionary<string, List<GameLookItem>> l, string k) => l[k].Select(i => i.Text!["es"]!).ToArray();
        string Server() => SeriesGameLive.Read(s, gate, null, now)["server"][0].Text!["es"]!;
        var live = SeriesGameLive.Read(s, gate, news, now);
        Assert.Equal(new[] { "No romper", "Sin trampas" }, Es(live, "rules"));
        Assert.Equal(new[] { "Episodio 3", new string('a', 158) + "…" }, Es(live, "news"));
        Assert.Equal(new[] { ("Twitch", "https://www.twitch.tv/ana"), ("Discord", "https://discord.gg/abc") }, live["links"].Select(i => (i.Text!["en"], i.Url)));
        Assert.Equal("Server online. 24 playing", live["server"][0].Text!["en"]);
        Assert.Equal("Servidor encendido. 24 jugando", Server());
        gate.Online = 0;
        Assert.Equal("Servidor encendido", Server());
        gate.LastSeenAt = now.AddMinutes(-5);
        Assert.Equal("El servidor no responde", Server());
        // Lo que no hay, no va
        gate.LastSeenAt = null;
        Assert.Empty(SeriesGameLive.Read(new() { Rules = " \n " }, gate, null, now));
        s.Rules = string.Join('\n', Enumerable.Range(1, 40).Select(i => $"Regla {i}"));
        Assert.Equal(11, SeriesGameLive.Read(s, null, null, now)["rules"].Count);

        var d = Template("cine");
        void Bind(string screen, int n, string bind) => Parts(d, screen).Where(p => p!["bind"] == null && p["type"]!.GetValue<string>() == (bind switch { "server" => "text", "links" => "social", _ => "panel" })).ElementAt(n)!["bind"] = bind;
        Bind("menu", 1, "server"); Bind("menu", 0, "news"); Bind("menu", 0, "links"); Bind("pause", 0, "rules");
        Parts(d, "pause").Add(JsonNode.Parse("""{"id":"mal","type":"panel","bind":"server","items":[{"text":{"es":"fijo"}}]}"""));
        var clean = Read(d);
        // En vivo no es fijo: se puede ocultar; un dato que no es de ese tipo de parte se quita
        Assert.Equal(new[] { "server", "news", "links", "version" }, clean.Screens!["menu"]!.Parts!.Select(p => p!.Bind).Where(b => b != null));
        Assert.Equal("Te damos la bienvenida", clean.Screens["menu"]!.Parts!.Single(p => p!.Bind == "server")!.Text!["es"]);
        Assert.Null(clean.Screens["pause"]!.Parts!.Single(p => p!.Id == "mal")!.Bind);

        var old = SeriesGameLive.Fill(Read(d), live);
        var parts = old.Screens!["menu"]!.Parts!;
        Assert.Equal(new[] { "version" }, parts.Select(p => p!.Bind).Where(b => b != null));
        var panel = parts.Single(p => p!.Type == "panel")!.Items!;
        Assert.Equal(new[] { "Hoy", "Episodio 3" }, panel.Take(2).Select(i => i!.Text!["es"]));
        Assert.Equal((34d, true, 26d, "#d5dbea"), (panel[1]!.Size, panel[1]!.Bold, panel[2]!.Size, panel[2]!.Color));
        Assert.Equal(2, parts.Single(p => p!.Type == "social")!.Items!.Count);
        var empty = SeriesGameLive.Fill(Read(d), new Dictionary<string, List<GameLookItem>>());
        Assert.DoesNotContain(empty.Screens!["menu"]!.Parts!, p => p!.Type is "panel" or "social");
        Assert.Equal(new[] { "mal" }, empty.Screens["pause"]!.Parts!.Where(p => p!.Type == "panel").Select(p => p!.Id));
    }

    [Fact(DisplayName = "Dentro de Minecraft: el próximo evento va con su hora en UTC, sin los cancelados, y un launcher anterior no recibe el recuadro")]
    public void NextEvent()
    {
        var at = new DateTime(2027, 1, 10, 1, 0, 0, DateTimeKind.Utc);
        EventDate E(long id, int days, bool off = false, DateTime? ends = null) => new(id, "2027-01-09", $"Episodio {id}", "", at.AddDays(days), ends, false, off, false);
        var live = SeriesGameLive.Read(new(), null, null, at, new[] { E(1, 0, true), E(2, 1), E(3, 2, false, at.AddDays(2).AddMinutes(30)), E(4, 3), E(5, 4) });
        Assert.Equal(new[] { ("Episodio 2", "2027-01-11T01:00:00Z", "2027-01-11T03:00:00Z"), ("Episodio 3", "2027-01-12T01:00:00Z", "2027-01-12T01:30:00Z"), ("Episodio 4", "2027-01-13T01:00:00Z", "2027-01-13T03:00:00Z") },
            live["event"].Select(i => (i.Text!["en"]!, i.At!, i.End!)));
        Assert.Empty(SeriesGameLive.Read(new(), null, null, at, new[] { E(1, 0, true) }));

        var d = Template("cine");
        Parts(d, "menu").First(p => p!["type"]!.GetValue<string>() == "panel")!["bind"] = "event";
        Assert.Equal("event", Read(d).Screens!["menu"]!.Parts!.Single(p => p!.Type == "panel")!.Bind);
        Assert.DoesNotContain(SeriesGameLive.Fill(Read(d), live).Screens!["menu"]!.Parts!, p => p!.Type == "panel");
        var before = SeriesGameLive.WithoutEvents(Read(d)).Screens!["menu"]!.Parts!;
        Assert.DoesNotContain(before, p => p!.Type == "panel");
        Assert.Contains(before, p => p!.Type == "button");
    }

    [Fact(DisplayName = "Dentro de Minecraft: la canción lleva su botón, sin ella no queda, y un launcher anterior no la nota")]
    public void Music()
    {
        var d = Template("cine");
        var song = "game-" + new string('a', 32) + ".ogg";
        Assert.DoesNotContain(Read(d).Screens!["menu"]!.Parts!, p => p!.Act == "music");
        d["music"] = JsonNode.Parse("{\"src\":\"" + song + "\",\"name\":\"  Mi §canción \",\"volume\":900,\"seconds\":61}");
        var clean = Read(d);
        Assert.Equal((song, 100d, 61), (clean.Music!.Src, clean.Music.Volume, clean.Music.Seconds));
        Assert.Equal(new[] { "connecting", "menu", "disconnected" }, clean.Music.Screens);
        Assert.Contains(song, SeriesGameLook.Files(clean));
        var button = clean.Screens!["menu"]!.Parts!.Single(p => p!.Act == "music")!;
        Assert.Equal("Música", button.Text!["es"]);
        // Guardado y vuelto a leer no cambia ni se repite el botón; ocultarlo no se puede
        var again = JsonNode.Parse(SeriesGameLook.Write(clean))!.AsObject();
        Parts(again, "menu").Single(p => p!["act"]?.GetValue<string>() == "music")!["on"] = false;
        Assert.Equal(SeriesGameLook.Write(clean), SeriesGameLook.Write(Read(again)));
        again["music"]!["screens"] = JsonNode.Parse("""["pause","loading","otra"]""");
        Assert.Equal(new[] { "pause" }, Read(again).Music!.Screens);
        again["music"]!["src"] = "../" + song;
        Assert.Null(Read(again).Music);
        Assert.DoesNotContain(Read(again).Screens!["menu"]!.Parts!, p => p!.Act == "music");
        Assert.True(SeriesLook.IsAsset(song) && !SeriesLook.IsAsset("../" + song) && !SeriesGameLook.IsUpload(song));
    }

    [Fact(DisplayName = "Dentro de Minecraft: una canción se vuelve OGG sin datos, y lo que no es música se rechaza")]
    public async Task Song()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var sounds = new Decatron.Services.SoundLibrary.SoundMediaProcessor(Microsoft.Extensions.Logging.Abstractions.NullLogger<Decatron.Services.SoundLibrary.SoundMediaProcessor>.Instance);
            string At(string f) => Path.Combine(dir, f);
            void Tone(string f, int seconds) => System.Diagnostics.Process.Start("ffmpeg", $"-v error -f lavfi -i sine=440:duration={seconds}:sample_rate=22050 -metadata title=Secreto {At(f)}").WaitForExit();
            double Loud(string f)
            {
                var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ffmpeg", $"-nostdin -i {f} -af ebur128 -f null -") { RedirectStandardError = true })!;
                var text = p.StandardError.ReadToEnd();
                return double.Parse(System.Text.RegularExpressions.Regex.Matches(text, @"I:\s+(-?[\d.]+) LUFS")[^1].Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            }
            Tone("a.mp3", 3); Tone("b.m4a", 3); Tone("largo.mp3", 330); Tone("c.wav", 3);
            foreach (var f in new[] { "a.mp3", "b.m4a", "c.wav" })
            {
                Assert.Equal(("ok", 3), await sounds.ConvertSongAsync(At(f), At("s.ogg")));
                var bytes = File.ReadAllBytes(At("s.ogg"));
                Assert.Equal("OggS"u8.ToArray(), bytes[..4]);
                Assert.InRange(Loud(At("s.ogg")), -17.5, -14.5);
                Assert.DoesNotContain("Secreto", System.Text.Encoding.Latin1.GetString(bytes));
            }
            Assert.Equal("song_too_long", (await sounds.ConvertSongAsync(At("largo.mp3"), At("s.ogg"))).Code);
            File.WriteAllText(At("lista.mp3"), "#EXTM3U\n#EXT-X-TARGETDURATION:3\n#EXTINF:3,\n" + At("a.mp3") + "\n#EXT-X-ENDLIST\n");
            Assert.Equal("file_not_song", (await sounds.ConvertSongAsync(At("lista.mp3"), At("s.ogg"))).Code);
            Assert.False(Decatron.Services.SoundLibrary.SoundMediaProcessor.IsSong("x.m3u8"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact(DisplayName = "Dentro de Minecraft: un fondo propio pesa solo en su pantalla y una imagen repetida cuenta una vez")]
    public void Weight()
    {
        var d = Template("cine");
        d["screens"]!["menu"]!["background"]!["layers"] = JsonNode.Parse($$"""[{"src":"{{Up}}"}]""");
        for (var i = 0; i < 2; i++) Parts(d, "menu").Add(JsonNode.Parse($$"""{"id":"x{{i}}","type":"image","src":"{{Up}}","w":100,"h":100}"""));
        var clean = Read(d);
        Assert.Equal(4L * 1000 * 1000 + 4L * 512 * 512, SeriesGameLook.Weight(clean, "menu", f => f == Up ? (1000, 1000) : SeriesGameLook.KnownSize(f)));
        Assert.True(SeriesGameLook.Weight(clean, "loading", SeriesGameLook.KnownSize) > 15_000_000);
    }

    [Fact(DisplayName = "Dentro de Minecraft: un GIF se vuelve una hoja de cuadros con su ritmo y sin pasar del tope")]
    public async Task Gif()
    {
        static MemoryStream Movie(int w, int h, int n, int delay)
        {
            using var m = new Image<Rgba32>(w, h);
            for (var i = 0; i < n; i++)
            {
                using var f = new Image<Rgba32>(w, h, new Rgba32((byte)(i * 40), 0, 200));
                m.Frames.AddFrame(f.Frames.RootFrame).Metadata.GetGifMetadata().FrameDelay = delay;
            }
            m.Frames.RemoveFrame(0);
            var o = new MemoryStream();
            m.SaveAsGif(o);
            o.Position = 0;
            return o;
        }
        var (code, a) = await SeriesGameImages.ConvertAsync(Movie(60, 40, 5, 8), false);
        Assert.Equal(("ok", 60, 40, 5, 80), (code, a!.Width, a.Height, a.Frames, a.FrameMs));
        using (var sheet = Image.Load<Rgba32>(a.Png))
        {
            Assert.Equal((60 * a.Columns, 40 * ((5 + a.Columns - 1) / a.Columns)), (sheet.Width, sheet.Height));
            for (var i = 0; i < 5; i++) Assert.InRange(sheet[i % a.Columns * 60 + 30, i / a.Columns * 40 + 20].R, i * 40 - 8, i * 40 + 8);
        }
        // Muchos cuadros grandes: se saltan cuadros, dura lo mismo y no pasa de 24 MB ni del lado máximo
        (_, a) = await SeriesGameImages.ConvertAsync(Movie(700, 500, 90, 4), false);
        Assert.Equal((60, 60), (a!.Frames, a.FrameMs));
        var info = Image.Identify(a.Png);
        Assert.True((long)info.Width * info.Height <= SeriesGameImages.MaxSheetPixels * 1.1 && info.Width <= SeriesGameImages.MaxSheetSide && info.Height <= SeriesGameImages.MaxSheetSide, $"{info.Width}x{info.Height}");
        // De fondo, solo el primer cuadro; basura, no
        Assert.Equal(1, (await SeriesGameImages.ConvertAsync(Movie(60, 40, 5, 8), true)).Image!.Frames);
        Assert.Equal("file_not_image", (await SeriesGameImages.ConvertAsync(new MemoryStream(new byte[500]), false)).Error);
        using var big = new Image<Rgb24>(3000, 3000);
        var jpg = new MemoryStream();
        big.SaveAsJpeg(jpg);
        jpg.Position = 0;
        var back = (await SeriesGameImages.ConvertAsync(jpg, true)).Image!;
        Assert.Equal((2048, 1152), (back.Width, back.Height));
    }

    [Fact(DisplayName = "Plantillas propias: guardar, tope, aislamiento por canal y tenant, y el diseño de la serie, sobre la base")]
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
        var now = new DateTime(2026, 12, 31, 20, 0, 0, DateTimeKind.Utc);
        var design = Read(Template("terror"));

        var s = (await SeriesStore.CreateAsync(db, Owner, new SeriesInput { Name = "Dentro", McVersion = "26.4.1" }, SeriesTierLimits.ForTier("free"), now)).Series!;
        s.GameLook = SeriesGameLook.Write(design);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        // jsonb cambia el orden de las claves, no el contenido
        Assert.Equal(SeriesGameLook.Write(design), SeriesGameLook.Write(SeriesGameLook.Read((await SeriesStore.FindAsync(db, Owner, s.Id))!.GameLook)!));

        Assert.Equal("invalid_template_name", (await SeriesTemplates.AddAsync(db, Owner, " \n ", design, now)).Code);
        var t = (await SeriesTemplates.AddAsync(db, Owner, " Mi  estilo ", design, now)).Template!;
        Assert.Null(await SeriesTemplates.FindAsync(db, Owner - 1, t.Id));
        Assert.False(await SeriesTemplates.DeleteAsync(db, Owner - 1, t.Id));
        for (var i = 1; i < SeriesGameLook.MaxTemplates; i++) Assert.Equal("ok", (await SeriesTemplates.AddAsync(db, Owner, $"P{i}", design, now.AddMinutes(i))).Code);
        Assert.Equal("templates_limit", (await SeriesTemplates.AddAsync(db, Owner, "Una más", design, now)).Code);
        Assert.Equal(t.Id, (await SeriesTemplates.ListAsync(db, Owner))[^1].Id);

        db.ChangeTracker.Clear();
        await db.Database.ExecuteSqlRawAsync("SELECT set_config('app.tenant_id', '2', false)");
        Assert.Empty(await SeriesTemplates.ListAsync(db, Owner));
        await db.Database.ExecuteSqlRawAsync("SELECT set_config('app.tenant_id', '1', false)");
        // Borrar la serie no se lleva las plantillas
        Assert.Equal("ok", await SeriesStore.DeleteAsync(db, (await SeriesStore.FindAsync(db, Owner, s.Id))!));
        Assert.True(await SeriesTemplates.DeleteAsync(db, Owner, t.Id));
        Assert.Equal(SeriesGameLook.MaxTemplates - 1, (await SeriesTemplates.ListAsync(db, Owner)).Count);
        await tx.RollbackAsync();
    }
}

file static class Ext { public static T Also<T>(this T x, Action<T> f) { f(x); return x; } }
