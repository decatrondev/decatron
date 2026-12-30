using Decatron.Core.Helpers;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Accounts;
using Decatron.Services.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;

namespace Decatron.Tests;

/// <summary>«Mis cuentas»: solo une quien lo empezó, nada se borra, las monedas se conservan al céntimo y separar devuelve cada canal a su sitio.</summary>
public class AccountLinkerTests
{
    private static ExternalIdentity Id(string platform, string id, string name = "x") => new(platform, id, name, null, null, "tok", "ref", 3600);

    [Fact(DisplayName = "Conectar: el código solo le sirve a quien lo empezó, una vez")]
    public void OnlyTheStarterCanConfirm()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var nonce = ConnectFlow.Start(cache, 5);
        Assert.Null(ConnectFlow.TakeStart(cache, "otro"));
        Assert.Equal(5, ConnectFlow.TakeStart(cache, nonce));
        Assert.Null(ConnectFlow.TakeStart(cache, nonce));

        var code = ConnectFlow.Save(cache, 5, Id("kick", "1"));
        Assert.Null(ConnectFlow.Get(cache, code, 6, consume: true)); // otra persona no puede, ni lo gasta
        Assert.NotNull(ConnectFlow.Get(cache, code, 5));
        Assert.NotNull(ConnectFlow.Get(cache, code, 5, consume: true));
        Assert.Null(ConnectFlow.Get(cache, code, 5));
    }

    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");

    private sealed class Bed : IAsyncDisposable
    {
        public required NpgsqlConnection C; public required NpgsqlTransaction Tx; public required DecatronDbContext Db; public required AccountLinker Linker;
        public static async Task<Bed> OpenAsync()
        {
            var c = TenantNpgsql.Create(Conn!, 1);
            await c.OpenAsync();
            if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
            var tx = await c.BeginTransactionAsync();
            var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
            await db.Database.UseTransactionAsync(tx);
            var resolver = new AccountChannelResolver(new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), NullLogger<AccountChannelResolver>.Instance);
            return new Bed { C = c, Tx = tx, Db = db, Linker = new AccountLinker(db, resolver, NullLogger<AccountLinker>.Instance) };
        }
        public async Task<User> User(string platform, string id, long coins = 0, string tier = "free")
        {
            var account = new Account { CreatedAt = DateTime.UtcNow };
            Db.Accounts.Add(account);
            await Db.SaveChangesAsync();
            var u = new User
            {
                AccountId = account.Id, Login = platform == "twitch" ? $"tw{id}" : $"{platform}_{id}", DisplayName = id, Email = "", ProfileImageUrl = "", OfflineImageUrl = "", BroadcasterType = "",
                Description = "", AccessToken = "", RefreshToken = "", UniqueId = platform + id, AuthProvider = platform, IsActive = true,
                TwitchId = platform == "twitch" ? id : null, KickId = platform == "kick" ? id : null, KickUsername = platform == "kick" ? $"k{id}" : null,
                DiscordId = platform == "discord" ? id : null, DiscordUsername = platform == "discord" ? $"d{id}" : null
            };
            Db.Users.Add(u);
            await Db.SaveChangesAsync();
            await Sql($"insert into user_subscription_tiers (user_id, tier, tier_started_at, source) values ({u.Id}, '{tier}', now(), 'test')");
            if (coins != 0) await Sql($"insert into user_coins (user_id, balance, total_earned) values ({u.Id}, {coins}, {coins})");
            return u;
        }
        public async Task Sql(string sql) { await using var cmd = new NpgsqlCommand(sql, C, Tx); await cmd.ExecuteNonQueryAsync(); }
        public async Task<string> Read(string sql) { await using var cmd = new NpgsqlCommand(sql, C, Tx); return (await cmd.ExecuteScalarAsync())?.ToString() ?? ""; }
        /// <summary>Lo que ve la persona entrando por esa fila.</summary>
        public async Task<long> Coins(User u) => long.Parse(await Read($"select coalesce((select balance from user_coins where user_id = {await AccountResolver.GetAccountOwnerIdAsync(Db, u.Id)}), 0)"));
        public Task<string> Code(Func<Task> act) => Record.ExceptionAsync(act).ContinueWith(t => (t.Result as AccountLinkException)?.Code ?? t.Result?.ToString() ?? "ok");
        public async ValueTask DisposeAsync() { await Tx.RollbackAsync(); await Db.DisposeAsync(); await C.DisposeAsync(); }
    }

    [Fact(DisplayName = "Conectar Kick a Twitch: suma monedas, gana el plan más alto, lleva cartas y juegos, y separar conserva el total")]
    public async Task KickAndTwitch()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var b = await Bed.OpenAsync();
        var kick = await b.User("kick", "990001", 30, "premium"); // la más antigua: pasa a ser la dueña de lo que es de la persona
        var twitch = await b.User("twitch", "990002", 100);
        var (kickAccount, twitchAccount) = (kick.AccountId, twitch.AccountId);
        await b.Sql($"insert into linked_game_accounts (account_id, game, provider, external_name, external_id) values ({kickAccount}, 'lol', 'riot', 'a', 'px1'), ({twitchAccount}, 'lol', 'riot', 'a', 'px1'), ({kickAccount}, 'fortnite', 'epic', 'b', 'px2')");
        await b.Sql($"insert into player_pity_counter (owner_account_id, cards_since_last_sr_plus) values ({twitch.Id}, 7)");

        var preview = await b.Linker.PreviewAsync(twitch.Id, Id("kick", "990001"));
        Assert.Equal((100, 30, "free", "premium", true, 2), (preview.Coins, preview.CoinsAdded, preview.Tier, preview.TierAfter, preview.HasOwnAccount, preview.GameAccounts));
        Assert.NotEqual(kick.AccountId, twitch.AccountId); // mirar no cambia nada

        Assert.Equal(twitch.Id, (await b.Linker.ConnectAsync(twitch.Id, Id("kick", "990001"))).Id);
        Assert.Equal(twitchAccount, kick.AccountId);
        Assert.Equal((130, 130), (await b.Coins(twitch), await b.Coins(kick)));
        Assert.Equal("130", await b.Read($"select sum(balance) from user_coins where user_id in ({kick.Id},{twitch.Id})"));
        Assert.Equal("0", await b.Read($"select sum(amount) from coin_transactions where type='account_merge' and user_id in ({kick.Id},{twitch.Id})"));
        Assert.Equal("premium", await TierResolver.GetEffectiveTierAsync(b.Db, twitch.Id));
        Assert.Equal("fortnite,lol", await b.Read($"select string_agg(game, ',' order by game) from linked_game_accounts where account_id = {twitchAccount}"));
        Assert.Equal("7", await b.Read($"select cards_since_last_sr_plus from player_pity_counter where owner_account_id = {kick.Id}"));
        Assert.Equal("kick", kick.AuthProvider);

        // Repetirlo no vuelve a sumar.
        await b.Linker.ConnectAsync(twitch.Id, Id("kick", "990001"));
        Assert.Equal(130, await b.Coins(twitch));

        // Separar: lo de la persona se queda donde está la sesión; el canal se va con su plan.
        var list = await b.Linker.ListAsync(twitch.Id);
        Assert.Equal("premium", list.Single(x => x.Platform == "kick").PaidTier);
        Assert.Equal(twitch.Id, (await b.Linker.DisconnectAsync(twitch.Id, "kick")).Id);
        Assert.NotEqual(twitch.AccountId, kick.AccountId);
        Assert.Equal((130, 0), (await b.Coins(twitch), await b.Coins(kick)));
        Assert.Equal(("free", "premium"), (await TierResolver.GetEffectiveTierAsync(b.Db, twitch.Id), await TierResolver.GetEffectiveTierAsync(b.Db, kick.Id)));
        Assert.Equal("last_one", await b.Code(() => b.Linker.DisconnectAsync(twitch.Id, "twitch")));
        Assert.Equal("connect,disconnect", await b.Read($"select string_agg(action, ',' order by id) from account_link_events where account_id = {twitchAccount}"));
    }

    [Fact(DisplayName = "Discord suelto: su identidad pasa al canal, su fila se guarda y la recupera al desconectar")]
    public async Task DiscordRowIsKept()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var b = await Bed.OpenAsync();
        var discord = await b.User("discord", "880001", 50);
        var twitch = await b.User("twitch", "880002", 5);
        await b.Sql($"insert into discord_guild_configs (guild_id, channel_name, twitch_user_id, is_default) values ('g1', '{discord.Login}', '', true), ('g2', '{discord.Login}', '', true), ('g2', '{twitch.Login}', '880002', false)");

        // Entró con Discord y conecta Twitch: la sesión pasa al canal.
        Assert.Equal(twitch.Id, (await b.Linker.ConnectAsync(discord.Id, Id("twitch", "880002"))).Id);
        Assert.Equal(("880001", "both", true), (twitch.DiscordId, twitch.AuthProvider, twitch.IsActive));
        Assert.Equal(((string?)null, false), (discord.DiscordId, discord.IsActive));
        Assert.Equal(55, await b.Coins(twitch));
        Assert.Equal("g1:t g2:t", await b.Read($"select string_agg(guild_id||':'||left(is_default::text,1), ' ' order by guild_id) from discord_guild_configs where channel_name = '{twitch.Login}' and is_active"));
        Assert.Equal("0", await b.Read($"select count(*) from discord_guild_configs where channel_name = '{discord.Login}' and is_active"));

        await b.Linker.DisconnectAsync(twitch.Id, "discord");
        Assert.Equal(("880001", true, "twitch"), (discord.DiscordId, discord.IsActive, twitch.AuthProvider));
        Assert.Null(twitch.DiscordId);
        Assert.Equal((55, 0), (await b.Coins(twitch), await b.Coins(discord)));

        // Y otra vez, ahora empezando desde Twitch; luego se va el canal y queda la persona con su Discord.
        await b.Linker.ConnectAsync(twitch.Id, Id("discord", "880001", "d"));
        Assert.Equal(discord.Id, (await b.Linker.DisconnectAsync(twitch.Id, "twitch")).Id);
        Assert.Equal(("880001", true), (discord.DiscordId, discord.IsActive));
        Assert.Equal((0, 55), (await b.Coins(twitch), await b.Coins(discord)));
    }

    [Fact(DisplayName = "Tres plataformas en cualquier orden, Discord nuevo sin cuenta propia y Twitch que se va dejando Kick con Discord")]
    public async Task ThreePlatforms()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var b = await Bed.OpenAsync();
        var kick = await b.User("kick", "770001", 10);
        var twitch = await b.User("twitch", "770002", 20);
        await b.Linker.ConnectAsync(kick.Id, Id("discord", "770003", "deca")); // quien entró solo con Kick antes no podía
        Assert.Equal(("770003", "kick"), (kick.DiscordId, kick.AuthProvider));
        Assert.Equal(kick.Id, (await b.Linker.ConnectAsync(kick.Id, Id("twitch", "770002"))).Id); // la sesión de Kick sigue en Kick
        Assert.Equal(((string?)null, "770003", "both"), (kick.DiscordId, twitch.DiscordId, twitch.AuthProvider));
        Assert.True(kick.IsActive);
        Assert.Equal("discord,kick,twitch", string.Join(",", (await b.Linker.ListAsync(kick.Id)).Where(x => x.Connected && x.CanDisconnect).Select(x => x.Platform).OrderBy(x => x)));

        Assert.Equal(kick.Id, (await b.Linker.DisconnectAsync(twitch.Id, "twitch")).Id);
        Assert.Equal(((string?)null, "770003"), (twitch.DiscordId, kick.DiscordId));
        Assert.Equal((0, 30), (await b.Coins(twitch), await b.Coins(kick)));

        // Se va Kick y no queda ninguna fila: Discord recibe la suya.
        var left = await b.Linker.DisconnectAsync(kick.Id, "kick");
        Assert.Equal(("discord_770003", "discord", "770003"), (left.Login, left.AuthProvider, left.DiscordId));
        Assert.Equal(30, await b.Coins(left));
    }

    [Fact(DisplayName = "No se une: otra cuenta de la misma plataforma, la de otra persona con canal propio; y no se escapa de una suspensión")]
    public async Task Refusals()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var b = await Bed.OpenAsync();
        var a = await b.User("twitch", "660001", 10);
        var other = await b.User("twitch", "660002");
        await b.Linker.ConnectAsync(other.Id, Id("discord", "660003", "d"));
        Assert.Equal("platform_taken", await b.Code(() => b.Linker.ConnectAsync(a.Id, Id("twitch", "660002"))));
        Assert.Equal("other_has_same", await b.Code(() => b.Linker.ConnectAsync(a.Id, Id("discord", "660003"))));
        Assert.Equal("660003", other.DiscordId);
        Assert.Equal("not_connected", await b.Code(() => b.Linker.DisconnectAsync(a.Id, "kick")));
        Assert.Equal("last_one", await b.Code(() => b.Linker.DisconnectAsync(a.Id, "twitch")));

        var banned = await b.User("kick", "660004", 1);
        await b.Sql($"update user_coins set economy_status = 'banned_economy' where user_id = {banned.Id}");
        await b.Linker.ConnectAsync(a.Id, Id("kick", "660004"));
        await b.Linker.DisconnectAsync(a.Id, "kick");
        Assert.Equal("2", await b.Read($"select count(*) from user_coins where economy_status = 'banned_economy' and user_id in ({a.Id},{banned.Id})"));

        // El sobre gratis reclamado no vuelve por separar la cuenta.
        var tier = await b.Read("select id from card_sobre_tiers limit 1");
        if (tier == "") return;
        await b.Sql($"insert into tcg_free_pack_claims (owner_account_id, sobre_tier_id) values ({a.Id}, {tier})");
        await b.Linker.ConnectAsync(a.Id, Id("kick", "660004"));
        await b.Linker.DisconnectAsync(a.Id, "kick");
        Assert.Equal("2", await b.Read($"select count(*) from tcg_free_pack_claims where owner_account_id in ({a.Id},{banned.Id})"));
    }
}
