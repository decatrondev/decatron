using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Hubs;
using Decatron.Services;
using Decatron.Services.Accounts;
using Decatron.Services.SoundLibrary;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Decatron.Tests;

/// <summary>Abrir la biblioteca a todos: cada recompensa suena igual antes y después de pasar, y se puede volver atrás. Revierte todo.</summary>
public class SoundOpeningTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private static readonly DateTime T0 = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

    private sealed class Hub : IHubContext<OverlayHub>, IHubClients, IClientProxy, IGroupManager
    {
        public readonly List<(string Method, object?[] Args)> Calls = new();
        public Task SendCoreAsync(string m, object?[] a, CancellationToken ct = default) { Calls.Add((m, a)); return Task.CompletedTask; }
        public Task AddToGroupAsync(string c, string g, CancellationToken ct = default) => Task.CompletedTask;
        public Task RemoveFromGroupAsync(string c, string g, CancellationToken ct = default) => Task.CompletedTask;
        IHubClients IHubContext<OverlayHub>.Clients => this;
        IGroupManager IHubContext<OverlayHub>.Groups => this;
        IClientProxy IHubClients<IClientProxy>.All => this;
        IClientProxy IHubClients<IClientProxy>.AllExcept(IReadOnlyList<string> c) => this;
        IClientProxy IHubClients<IClientProxy>.Client(string c) => this;
        IClientProxy IHubClients<IClientProxy>.Clients(IReadOnlyList<string> c) => this;
        IClientProxy IHubClients<IClientProxy>.Group(string g) => this;
        IClientProxy IHubClients<IClientProxy>.GroupExcept(string g, IReadOnlyList<string> c) => this;
        IClientProxy IHubClients<IClientProxy>.Groups(IReadOnlyList<string> g) => this;
        IClientProxy IHubClients<IClientProxy>.User(string u) => this;
        IClientProxy IHubClients<IClientProxy>.Users(IReadOnlyList<string> u) => this;
    }

    [Fact(DisplayName = "Biblioteca, apertura: cada recompensa suena igual antes y después de pasar, y cerrar devuelve lo de siempre")]
    public async Task Flow()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);
        var name = "sbop" + Guid.NewGuid().ToString("N")[..12];
        var me = new User { Login = name, DisplayName = name, TwitchId = name, Email = "private@example.org", ProfileImageUrl = "", OfflineImageUrl = "", BroadcasterType = "", ViewCount = 0, Description = "",
            AccessToken = "", RefreshToken = "", TokenExpiration = T0, CreatedAt = T0, UpdatedAt = T0, UniqueId = Guid.NewGuid().ToString("N") };
        db.Users.Add(me); await db.SaveChangesAsync();
        var members = new[] { me.Id };

        TimerMediaFile Media(string type, string file) => new() { ChannelName = name, UserId = me.Id, FileType = type, FilePath = "/var/www/html/decatron/uploads/" + file, FileName = file, OriginalFileName = file, Category = "sound-alerts", FileSize = 1000, UploadedAt = T0, CreatedAt = T0 };
        var video = Media("video", "v.mp4"); var sonido = Media("sound", "s.mp3"); db.TimerMediaFiles.AddRange(video, sonido); await db.SaveChangesAsync();
        // Las combinaciones que hay en producción (2026-12-24): tipo, sistema, imagen, mostrar, encendida y volumen propio
        void Rf(string reward, int? media, string? sys = null, string? img = null, bool show = true, bool on = true, int? vol = null) => db.SoundAlertRewardFiles.Add(new SoundAlertRewardFile
            { UserId = me.Id, RewardId = reward, RewardTitle = "Recompensa " + reward, MediaFileId = media, SystemFilePath = sys, ImagePath = img, ShowImage = show, Enabled = on, Volume = vol, CreatedAt = T0, UpdatedAt = T0 });
        Rf("video", video.Id); Rf("videoVol", video.Id, vol: 35); Rf("videoOff", video.Id, on: false);
        Rf("sonidoImg", sonido.Id, img: "/var/www/html/decatron/uploads/i.png"); Rf("sonidoImgVol", sonido.Id, img: "/var/www/html/decatron/uploads/i.png", vol: 90);
        Rf("sonidoSolo", sonido.Id, show: false); Rf("sonidoSoloVol", sonido.Id, show: false, vol: 10);
        Rf("sysVideo", null, "ClientApp/public/system-files/videos/a.mp4"); Rf("sysSonido", null, "ClientApp/public/system-files/sounds/b.mp3", show: false);
        db.SoundAlertConfigs.Add(new SoundAlertConfig { UserId = me.Id, GlobalEnabled = true, GlobalVolume = 55, Duration = 7, TextLines = "[{\"text\":\"@redeemer\"}]", AnimationType = "zoom", CreatedAt = T0, UpdatedAt = T0 });
        await db.SaveChangesAsync();
        var rewards = await db.SoundAlertRewardFiles.AsNoTracking().Where(r => r.UserId == me.Id).OrderBy(r => r.Id).Select(r => new { r.RewardId, r.RewardTitle }).ToListAsync();
        string Rows() => JsonSerializer.Serialize(db.SoundAlertRewardFiles.AsNoTracking().Where(r => r.UserId == me.Id).OrderBy(r => r.Id).Select(r => new { r.RewardId, r.MediaFileId, r.SystemFilePath, r.Volume, r.Enabled, r.ShowImage, r.ImagePath, r.UpdatedAt }).ToList());

        var hub = new Hub(); var none = new ServiceCollection().BuildServiceProvider();
        var accounts = new AccountChannelResolver(none.GetRequiredService<IServiceScopeFactory>(), NullLogger<AccountChannelResolver>.Instance);
        var svc = new SoundAlertTriggerService(db, hub, accounts, NullLogger<SoundAlertTriggerService>.Instance, none);
        async Task<Dictionary<string, string>> Fire()
        {
            var res = new Dictionary<string, string>();
            foreach (var r in rewards)
            {
                hub.Calls.Clear();
                await svc.TriggerAsync(new SoundAlertRedemption(me.Id, name, r.RewardId, r.RewardTitle, "ana", "v1", DateTimeOffset.UtcNow));
                // showImage solo lo mira el overlay en los sonidos: un video se ve siempre (SoundAlertRenderer.audioVisual)
                var sound = r.RewardId.Contains("onido");
                res[r.RewardId] = string.Join("|", hub.Calls.Select(x => x.Method + JsonSerializer.Serialize(JsonSerializer.SerializeToElement(x.Args[0]).EnumerateObject()
                    .Where(p => p.Name is not ("id" or "soundVisual") && !(p.Name == "effect" && p.Value.ValueKind == JsonValueKind.Null) && (p.Name != "showImage" || sound)).OrderBy(p => p.Name).ToDictionary(p => p.Name, p => p.Value))));
            }
            return res;
        }
        var before = await Fire(); var rows = Rows();
        Assert.Equal("", before["videoOff"]); Assert.Contains("\"volume\":35", before["videoVol"]); Assert.Contains("\"volume\":55", before["video"]);

        // Cerrada: nadie pasa
        await SoundOpening.SetOpenAsync(db, false, 1, T0);
        Assert.False(await SoundOpening.CanOpenAsync(db, me.Id));
        Assert.Equal(new SoundOpening.OpenResult(false, false, 0), await SoundOpening.OpenAsync(db, me.Id, members, name, T0));
        // Abierta: hasta que entra al panel no cambia nada en su canal; al entrar pasa una sola vez
        await SoundOpening.SetOpenAsync(db, true, 1, T0);
        Assert.True(await SoundOpening.CanOpenAsync(db, me.Id)); Assert.Equal(before, await Fire());
        Assert.Equal(new SoundOpening.OpenResult(true, true, rewards.Count), await SoundOpening.OpenAsync(db, me.Id, members, name, T0));
        Assert.Equal(new SoundOpening.OpenResult(true, false, 0), await SoundOpening.OpenAsync(db, me.Id, members, name, T0));
        Assert.False(await SoundOpening.CanOpenAsync(db, me.Id));
        var after = await Fire();
        // Lo único que cambia: el sonido sin imagen propia ahora sale con la animación de Decatron
        var expected = before.ToDictionary(x => x.Key, x => x.Key is "sonidoSolo" or "sonidoSoloVol" or "sysSonido" ? x.Value.Replace("\"showImage\":false", "\"showImage\":true") : x.Value);
        Assert.NotEqual(before["sonidoSolo"], expected["sonidoSolo"]);
        Assert.Equal("", string.Join("\n", rewards.Where(r => expected[r.RewardId] != after[r.RewardId]).Select(r => $"{r.RewardId}\n  {expected[r.RewardId]}\n  {after[r.RewardId]}")));
        Assert.Equal(rewards.Count - 1, await db.SoundBoardPlays.CountAsync(p => p.ChannelOwnerId == me.Id && p.Status == "played")); // sonaron desde el tablero
        Assert.Equal(rows, Rows()); // lo de siempre no se tocó

        // Cerrar devuelve al instante lo de siempre y no gasta el tablero; reabrir lo recupera
        var plays = await db.SoundBoardPlays.CountAsync(p => p.ChannelOwnerId == me.Id);
        await SoundOpening.SetOpenAsync(db, false, 1, T0);
        Assert.False(await SoundLibraryStore.IsEnabledAsync(db, me.Id)); Assert.Equal(before, await Fire());
        Assert.Equal(plays, await db.SoundBoardPlays.CountAsync(p => p.ChannelOwnerId == me.Id));
        await SoundOpening.SetOpenAsync(db, true, 1, T0); Assert.True(await SoundLibraryStore.IsEnabledAsync(db, me.Id));

        // A mano: off no pasa aunque esté abierta; on no depende del general
        await SoundOpening.SetAccessAsync(db, me.Id, "off", T0);
        Assert.False(await SoundOpening.CanOpenAsync(db, me.Id)); Assert.False((await SoundOpening.OpenAsync(db, me.Id, members, name, T0)).Enabled); Assert.Equal(before, await Fire());
        Assert.True((await SoundOpening.OpenAsync(db, me.Id, members, name, T0, "on")).Enabled);
        await SoundOpening.SetOpenAsync(db, false, 1, T0); Assert.True(await SoundLibraryStore.IsEnabledAsync(db, me.Id));
        var row = (await SoundOpening.AccountsAsync(db)).Single(a => a.OwnerId == me.Id);
        Assert.Equal((true, "on", rewards.Count, rewards.Count), (row.Enabled, row.Access, row.Buttons, row.Assigned));
        await SoundOpening.SetAccessAsync(db, me.Id, null, T0); Assert.False(await SoundLibraryStore.IsEnabledAsync(db, me.Id));
    }

    [Fact(DisplayName = "Biblioteca, apertura: dos entradas a la vez arman un solo tablero")]
    public async Task Concurrent()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        // Dos conexiones de verdad: esto sí se guarda, con una cuenta inventada, y se borra al final.
        var owner = -Random.Shared.NextInt64(1_000_000_000, 9_000_000_000);
        async Task<(Npgsql.NpgsqlConnection, DecatronDbContext)> New()
        {
            var c = TenantNpgsql.Create(Conn!, 1); await c.OpenAsync();
            if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
            return (c, new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options));
        }
        var (c1, d1) = await New(); var (c2, d2) = await New();
        try
        {
            var r = await Task.WhenAll(SoundOpening.OpenAsync(d1, owner, new[] { owner }, null, T0, "on"), SoundOpening.OpenAsync(d2, owner, new[] { owner }, null, T0, "on"));
            Assert.All(r, x => Assert.True(x.Enabled)); Assert.Single(r, x => x.JustOpened);
            Assert.Equal(1, await d1.SoundBoards.CountAsync(b => b.ChannelOwnerId == owner));
            Assert.Equal(1, await d1.SoundBoardChannels.CountAsync(b => b.ChannelOwnerId == owner));
        }
        finally
        {
            await d1.SoundBoardChannels.Where(x => x.ChannelOwnerId == owner).ExecuteDeleteAsync();
            await d1.SoundBoards.Where(x => x.ChannelOwnerId == owner).ExecuteDeleteAsync();
            await d1.DisposeAsync(); await d2.DisposeAsync(); await c1.DisposeAsync(); await c2.DisposeAsync();
        }
    }
}
