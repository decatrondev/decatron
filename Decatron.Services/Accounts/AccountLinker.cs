using System.Text.Json;
using Decatron.Core.Helpers;
using Decatron.Core.Models;
using Decatron.Core.Models.Economy;
using Decatron.Data;
using Decatron.Services.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.Accounts
{
    /// <summary>Motivo por el que no se puede unir o separar. El panel traduce el código (settings:connections.errors).</summary>
    public sealed class AccountLinkException : Exception
    {
        public string Code { get; }
        public string? Detail { get; }
        public AccountLinkException(string code, string? detail = null) : base(code) { Code = code; Detail = detail; }
    }

    public sealed record ConnectionInfo(string Platform, bool Connected, string? Name, string? Avatar, bool IsCurrent, bool CanDisconnect, string? PaidTier);

    public sealed record ConnectionPreview(string Platform, string Name, string? Avatar, bool AlreadyConnected, bool HasOwnAccount,
        IReadOnlyList<ConnectionSide> Joining, long Coins, long CoinsAdded, string Tier, string TierAfter, int Cards, int GameAccounts);

    public sealed record ConnectionSide(string Platform, string Name);

    /// <summary>
    /// Une y separa las cuentas de Twitch, Kick y Discord de una misma persona.
    ///
    /// <para>Unir es poner las filas de <c>users</c> bajo el mismo <c>account_id</c>. No se borra ni se mezcla ninguna fila: cada canal
    /// conserva su configuración. Lo que es de la persona y no del canal (monedas, cartas, cuentas de juego) se junta en la fila dueña de la
    /// cuenta (<see cref="AccountResolver"/>); el plan más alto ya lo elige <see cref="TierResolver"/> entre todas las filas.</para>
    ///
    /// <para>Discord no es un canal: su identidad se guarda en la fila del canal principal (Twitch, si no Kick). Si tenía fila propia, esa
    /// fila queda guardada e inactiva, y recupera la identidad al desconectar.</para>
    /// </summary>
    public sealed class AccountLinker
    {
        public static readonly string[] Platforms = { "twitch", "kick", "discord" };

        private readonly DecatronDbContext _db;
        private readonly AccountChannelResolver _resolver;
        private readonly ILogger<AccountLinker> _logger;

        public AccountLinker(DecatronDbContext db, AccountChannelResolver resolver, ILogger<AccountLinker> logger)
        {
            _db = db;
            _resolver = resolver;
            _logger = logger;
        }

        // ── Consultas ────────────────────────────────────────────────────────

        public async Task<List<ConnectionInfo>> ListAsync(long userId)
        {
            var rows = await RowsOfAsync(await RequireUserAsync(userId));
            var ids = rows.Select(r => r.Id).ToList();
            var now = DateTimeOffset.UtcNow;
            var paid = (await _db.UserSubscriptionTiers.AsNoTracking()
                    .Where(t => ids.Contains(t.UserId) && t.Tier != "free" && (t.TierExpiresAt == null || t.TierExpiresAt > now))
                    .Select(t => new { t.UserId, t.Tier }).ToListAsync())
                .GroupBy(t => t.UserId).ToDictionary(g => g.Key, g => g.First().Tier);
            var count = Platforms.Count(p => Holder(rows, p) != null);
            return Platforms.Select(p =>
            {
                var row = Holder(rows, p);
                if (row == null) return new ConnectionInfo(p, false, null, null, false, false, null);
                // El plan se va con la fila que se separa: para Discord es su fila propia, no la del canal que lo guarda.
                var leaving = p == "discord" ? OwnDiscordRow(rows, row.DiscordId!) : row;
                return new ConnectionInfo(p, true, NameOf(row, p), AvatarOf(row, p), row.Id == userId && MainPlatform(row) == p, count > 1,
                    leaving != null && paid.TryGetValue(leaving.Id, out var tier) ? tier : null);
            }).ToList();
        }

        public async Task<ConnectionPreview> PreviewAsync(long userId, ExternalIdentity identity)
        {
            var (mine, rows, other, otherRows) = await CheckAsync(userId, identity);
            var already = other != null && other.AccountId == mine.AccountId;
            var joining = already || other == null ? new List<User>() : otherRows;
            var tier = await TierResolver.GetEffectiveTierAsync(_db, userId);
            var otherTier = joining.Count > 0 ? await TierResolver.GetEffectiveTierAsync(_db, other!.Id) : "free";
            var ids = joining.Select(r => r.Id).ToList();
            var accountId = other?.AccountId ?? 0;
            var myIds = rows.Select(r => r.Id).ToList();
            return new ConnectionPreview(identity.Platform, identity.Name, identity.Avatar, already, joining.Count > 0,
                Platforms.Where(p => Holder(joining, p) != null).Select(p => new ConnectionSide(p, NameOf(Holder(joining, p)!, p))).ToList(),
                await _db.UserCoins.Where(c => myIds.Contains(c.UserId)).SumAsync(c => c.Balance),
                await _db.UserCoins.Where(c => ids.Contains(c.UserId)).SumAsync(c => c.Balance),
                tier, TierResolver.Best(tier, otherTier),
                ids.Count == 0 ? 0 : await CountAsync("SELECT count(*)::int AS \"Value\" FROM player_card_instances WHERE status <> 'destroyed' AND owner_account_id = ANY({0})", ids.ToArray()),
                ids.Count == 0 ? 0 : await CountAsync("SELECT ((SELECT count(*) FROM linked_game_accounts WHERE account_id = {0} AND is_active) + (SELECT count(*) FROM user_riot_accounts WHERE account_id = {0}))::int AS \"Value\"", accountId));
        }

        private Task<int> CountAsync(string sql, object arg) => _db.Database.SqlQueryRaw<int>(sql, arg).SingleAsync();

        /// <summary>Comprueba si se puede unir, sin cambiar nada. Una persona tiene como máximo una cuenta de cada plataforma.</summary>
        public async Task<(User Mine, List<User> Rows, User? Other, List<User> OtherRows)> CheckAsync(long userId, ExternalIdentity identity)
        {
            var mine = await RequireUserAsync(userId);
            if (mine.AuthProvider == "email") throw new AccountLinkException("not_available");
            var rows = await RowsOfAsync(mine);
            var other = await FindAsync(identity.Platform, identity.Id);
            var current = Holder(rows, identity.Platform);
            if (current != null && ExternalIdOf(current, identity.Platform) != identity.Id)
                throw new AccountLinkException("platform_taken", NameOf(current, identity.Platform));

            var otherRows = other == null ? new List<User>() : await RowsOfAsync(other);
            if (other != null && (other.AccountId == null || other.AccountId != mine.AccountId))
            {
                var clash = Platforms.FirstOrDefault(p => Holder(rows, p) != null && Holder(otherRows, p) != null);
                if (clash != null) throw new AccountLinkException("other_has_same", $"{clash}:{NameOf(Holder(otherRows, clash)!, clash)}");
            }
            return (mine, rows, other, otherRows);
        }

        public Task<User?> FindAsync(string platform, string id) => platform switch
        {
            "twitch" => _db.Users.FirstOrDefaultAsync(u => u.TwitchId == id),
            "kick" => _db.Users.FirstOrDefaultAsync(u => u.KickId == id),
            "discord" => _db.Users.FirstOrDefaultAsync(u => u.DiscordId == id),
            _ => throw new AccountLinkException("not_available")
        };

        // ── Unir ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Une la cuenta de <paramref name="identity"/> a la de la persona. Las filas de canal (Twitch y Kick) tienen que existir ya: las crea
        /// su propio alta. Devuelve la fila con la que debe seguir la sesión.
        /// </summary>
        public async Task<User> ConnectAsync(long userId, ExternalIdentity identity)
        {
            await using var tx = _db.Database.CurrentTransaction == null ? await _db.Database.BeginTransactionAsync() : null;
            var mine = await RequireUserAsync(userId);
            await EnsureAccountAsync(mine);
            var found = await FindAsync(identity.Platform, identity.Id);
            if (found != null) await EnsureAccountAsync(found);
            await LockAsync(mine, found);

            var (_, rows, other, otherRows) = await CheckAsync(userId, identity); // de nuevo, ya con las dos cuentas bloqueadas
            if (other == null && identity.Platform != "discord") throw new AccountLinkException("not_found");
            var account = mine.AccountId!.Value;
            var from = other?.AccountId;
            var joins = from != null && from != account;

            if (joins)
            {
                foreach (var r in otherRows) { r.AccountId = account; r.UpdatedAt = DateTime.UtcNow; }
                await _db.SaveChangesAsync();
                await MoveAccountDataAsync(from!.Value, account);
                rows = rows.Concat(otherRows).ToList();
            }

            var channel = MainChannel(rows);
            if (identity.Platform == "discord")
            {
                var target = channel ?? Holder(rows, "discord") ?? mine;
                var holder = Holder(rows, "discord");
                if (holder != null && holder != target) await MoveDiscordAsync(holder, target);
                SetDiscord(target, identity);
                await _db.SaveChangesAsync();
            }
            else if (Holder(rows, "discord") is { } holder && holder != channel && channel != null)
            {
                await MoveDiscordAsync(holder, channel);
            }

            var moved = await ConsolidateAsync(rows, rows);
            if (joins || other == null)
                await LogAsync(account, userId, "connect", identity.Platform, new
                {
                    fromAccount = joins ? from : null,
                    users = joins ? otherRows.Select(r => r.Id) : Enumerable.Empty<long>(),
                    coins = moved.Coins,
                    owner = moved.Owner,
                    cards = moved.Cards
                });
            if (tx != null) await tx.CommitAsync();
            _resolver.Invalidate();
            _logger.LogInformation("[Cuentas] {Platform} {Id} conectado a la cuenta {Account} (venía de {From})", identity.Platform, identity.Id, account, from);
            return SessionRow(rows, userId);
        }

        // ── Separar ──────────────────────────────────────────────────────────

        /// <summary>
        /// Separa una plataforma. Lo que es de la persona (monedas, cartas, cuentas de juego) se queda en esta cuenta; el canal que se va
        /// conserva su configuración y su plan. Devuelve la fila con la que debe seguir la sesión.
        /// </summary>
        public async Task<User> DisconnectAsync(long userId, string platform)
        {
            if (!Platforms.Contains(platform)) throw new AccountLinkException("not_available");
            await using var tx = _db.Database.CurrentTransaction == null ? await _db.Database.BeginTransactionAsync() : null;
            var mine = await RequireUserAsync(userId);
            await EnsureAccountAsync(mine);
            await LockAsync(mine, null);
            var rows = await RowsOfAsync(mine);
            var holder = Holder(rows, platform) ?? throw new AccountLinkException("not_connected");
            if (Platforms.Count(p => Holder(rows, p) != null) < 2) throw new AccountLinkException("last_one");
            var account = mine.AccountId!.Value;

            User? leaving;
            if (platform == "discord")
            {
                leaving = OwnDiscordRow(rows, holder.DiscordId!);
                if (leaving != null) await MoveDiscordAsync(holder, leaving, moveData: false);
                else { ClearDiscord(holder); await _db.SaveChangesAsync(); }
            }
            else
            {
                leaving = holder;
                if (!string.IsNullOrEmpty(holder.DiscordId))
                {
                    var target = MainChannel(rows.Where(r => r != holder)) ?? OwnDiscordRow(rows, holder.DiscordId);
                    if (target == null)
                    {
                        target = NewDiscordRow(holder, account);
                        _db.Users.Add(target);
                        await _db.SaveChangesAsync();
                        rows.Add(target);
                        await AssignFreeTierAsync(_db, target.Id, "Asignado al separar cuentas");
                    }
                    await MoveDiscordAsync(holder, target, moveData: false);
                }
            }

            var staying = rows.Where(r => r != leaving).ToList();
            var moved = await ConsolidateAsync(staying, rows);
            if (leaving != null)
            {
                var fresh = new Account { CreatedAt = DateTime.UtcNow };
                _db.Accounts.Add(fresh);
                await _db.SaveChangesAsync();
                leaving.AccountId = fresh.Id;
                leaving.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync();
            }
            await LogAsync(account, userId, "disconnect", platform, new
            {
                toAccount = leaving?.AccountId,
                users = leaving == null ? Array.Empty<long>() : new[] { leaving.Id },
                coins = moved.Coins,
                owner = moved.Owner,
                cards = moved.Cards
            });
            if (tx != null) await tx.CommitAsync();
            _resolver.Invalidate();
            _logger.LogInformation("[Cuentas] {Platform} desconectado de la cuenta {Account}", platform, account);
            return SessionRow(staying, userId);
        }

        // ── Datos de la persona ──────────────────────────────────────────────

        private sealed record Moved(long Owner, Dictionary<long, long> Coins, int Cards);

        /// <summary>
        /// Deja monedas y cartas en la fila dueña de <paramref name="staying"/> (la de menor id, la misma que lee AccountResolver).
        /// <paramref name="all"/> incluye además la fila que se separa.
        /// </summary>
        private async Task<Moved> ConsolidateAsync(List<User> staying, List<User> all)
        {
            var owner = staying.Min(r => r.Id);
            var ids = all.Select(r => r.Id).Distinct().ToArray();
            var others = ids.Where(i => i != owner).ToArray();
            var coins = new Dictionary<long, long>();
            if (others.Length == 0) return new Moved(owner, coins, 0);
            var db = _db.Database;

            // Bloquea los saldos: una compra a la vez que la unión no puede perderse.
            var balances = await _db.UserCoins.FromSqlInterpolated($"SELECT * FROM user_coins WHERE user_id = ANY({ids}) ORDER BY id FOR UPDATE").AsNoTracking().ToListAsync();
            if (balances.Count > 0)
            {
                await db.ExecuteSqlInterpolatedAsync($"INSERT INTO user_coins (user_id) VALUES ({owner}) ON CONFLICT (tenant_id, user_id) DO NOTHING");
                var total = balances.Sum(b => b.Balance);
                foreach (var b in balances.Where(b => b.UserId != owner && b.Balance != 0))
                {
                    coins[b.UserId] = b.Balance;
                    await db.ExecuteSqlInterpolatedAsync($@"INSERT INTO coin_transactions (user_id, amount, balance_after, type, description, related_user_id)
                        VALUES ({b.UserId}, {-b.Balance}, 0, 'account_merge', 'Pasan a la cuenta unida', {owner}), ({owner}, {b.Balance}, {total}, 'account_merge', 'Unión de cuentas', {b.UserId})");
                }
                await db.ExecuteSqlInterpolatedAsync($@"UPDATE user_coins o SET balance = s.balance, total_earned = s.earned, total_spent = s.spent, total_transferred_in = s.tin,
                        total_transferred_out = s.tout, first_purchase_at = s.first, updated_at = now()
                    FROM (SELECT sum(balance)::bigint balance, sum(total_earned)::bigint earned, sum(total_spent)::bigint spent, sum(total_transferred_in)::bigint tin,
                        sum(total_transferred_out)::bigint tout, min(first_purchase_at) first FROM user_coins WHERE user_id = ANY({ids})) s WHERE o.user_id = {owner}");
                await db.ExecuteSqlInterpolatedAsync($@"UPDATE user_coins SET balance = 0, total_earned = 0, total_spent = 0, total_transferred_in = 0, total_transferred_out = 0,
                        updated_at = now() WHERE user_id = ANY({others})");
                // Una economía suspendida no se limpia uniendo ni separando cuentas.
                var status = balances.Any(b => b.EconomyStatus == "banned_economy") ? "banned_economy" : balances.Any(b => b.EconomyStatus == "flagged") ? "flagged" : "normal";
                if (status != "normal")
                    await db.ExecuteSqlInterpolatedAsync($"INSERT INTO user_coins (user_id, economy_status) SELECT x, {status} FROM unnest({ids}) x ON CONFLICT (tenant_id, user_id) DO UPDATE SET economy_status = excluded.economy_status");
            }

            var cards = await db.ExecuteSqlInterpolatedAsync($"UPDATE player_card_instances SET owner_account_id = {owner} WHERE owner_account_id = ANY({others})");
            await db.ExecuteSqlInterpolatedAsync($"UPDATE player_pack_inventory SET owner_account_id = {owner} WHERE owner_account_id = ANY({others})");
            await db.ExecuteSqlInterpolatedAsync($"UPDATE upgrade_attempt_log SET owner_account_id = {owner} WHERE owner_account_id = ANY({others})");
            await db.ExecuteSqlInterpolatedAsync($@"INSERT INTO player_pity_counter (owner_account_id, cards_since_last_sr_plus, last_reset_at)
                SELECT {owner}, max(cards_since_last_sr_plus), max(last_reset_at) FROM player_pity_counter WHERE owner_account_id = ANY({ids}) HAVING count(*) > 0
                ON CONFLICT (owner_account_id) DO UPDATE SET cards_since_last_sr_plus = excluded.cards_since_last_sr_plus, last_reset_at = excluded.last_reset_at");
            await db.ExecuteSqlInterpolatedAsync($"UPDATE player_pity_counter SET cards_since_last_sr_plus = 0 WHERE owner_account_id = ANY({others})");
            // El sobre gratis ya reclamado cuenta para todas las filas: separar y volver a unir no da otro.
            await db.ExecuteSqlInterpolatedAsync($@"INSERT INTO tcg_free_pack_claims (owner_account_id, sobre_tier_id, claimed_at)
                SELECT x, c.sobre_tier_id, max(c.claimed_at) FROM tcg_free_pack_claims c CROSS JOIN unnest({ids}) x WHERE c.owner_account_id = ANY({ids}) GROUP BY x, c.sobre_tier_id
                ON CONFLICT (owner_account_id, sobre_tier_id) DO UPDATE SET claimed_at = greatest(tcg_free_pack_claims.claimed_at, excluded.claimed_at)");
            return new Moved(owner, coins, cards);
        }

        /// <summary>Lo guardado por cuenta (no por fila): cuentas de juego e inscripciones a torneos. Lo que ya existe en el destino no se pisa.</summary>
        private async Task MoveAccountDataAsync(long from, long to)
        {
            var db = _db.Database;
            await db.ExecuteSqlInterpolatedAsync($@"UPDATE linked_game_accounts g SET account_id = {to}, updated_at = now() WHERE g.account_id = {from} AND NOT EXISTS (
                SELECT 1 FROM linked_game_accounts x WHERE x.account_id = {to} AND x.game = g.game AND x.provider = g.provider AND x.external_id = g.external_id AND x.external_id <> '')");
            await db.ExecuteSqlInterpolatedAsync($"UPDATE user_riot_accounts r SET account_id = {to} WHERE r.account_id = {from} AND NOT EXISTS (SELECT 1 FROM user_riot_accounts x WHERE x.account_id = {to} AND x.puuid = r.puuid)");
            await db.ExecuteSqlInterpolatedAsync($@"UPDATE tournament_participants p SET account_id = {to} WHERE p.account_id = {from} AND NOT EXISTS (
                SELECT 1 FROM tournament_participants x WHERE x.account_id = {to} AND x.tournament_edition_id = p.tournament_edition_id)");
        }

        // ── Discord ──────────────────────────────────────────────────────────

        /// <summary>Pasa la identidad de Discord de una fila a otra. En dos guardados: discord_id es único.</summary>
        private async Task MoveDiscordAsync(User from, User to, bool moveData = true)
        {
            var copy = (from.DiscordId, from.DiscordUsername, from.DiscordAvatar, from.DiscordEmail, from.DiscordAccessToken, from.DiscordRefreshToken, from.DiscordTokenExpiration);
            ClearDiscord(from);
            // Una fila que era solo de Discord deja de ser un canal activo, pero no se borra.
            if (!IsChannel(from)) from.IsActive = false;
            await _db.SaveChangesAsync();
            (to.DiscordId, to.DiscordUsername, to.DiscordAvatar, to.DiscordEmail, to.DiscordAccessToken, to.DiscordRefreshToken, to.DiscordTokenExpiration) = copy;
            MarkDiscord(to);
            await _db.SaveChangesAsync();
            if (!moveData || IsChannel(from)) return;

            var db = _db.Database;
            // Servidores vinculados: si el canal ya tenía el mismo servidor, manda su fila y hereda ser el principal.
            await db.ExecuteSqlInterpolatedAsync($@"UPDATE discord_guild_configs n SET is_active = true, is_default = n.is_default OR o.is_default, updated_at = now()
                FROM discord_guild_configs o WHERE o.guild_id = n.guild_id AND o.is_active AND o.channel_name = lower({from.Login}) AND n.channel_name = lower({to.Login})");
            await db.ExecuteSqlInterpolatedAsync($@"UPDATE discord_guild_configs o SET is_active = false, is_default = false, updated_at = now() WHERE o.channel_name = lower({from.Login})
                AND EXISTS (SELECT 1 FROM discord_guild_configs n WHERE n.guild_id = o.guild_id AND n.channel_name = lower({to.Login}))");
            await db.ExecuteSqlInterpolatedAsync($@"UPDATE discord_guild_configs SET channel_name = lower({to.Login}), twitch_user_id = {to.TwitchId ?? ""}, updated_at = now()
                WHERE channel_name = lower({from.Login}) AND is_active");
            await db.ExecuteSqlInterpolatedAsync($@"UPDATE user_spirit_notification_prefs SET user_id = {to.Id} WHERE user_id = {from.Id}
                AND NOT EXISTS (SELECT 1 FROM user_spirit_notification_prefs WHERE user_id = {to.Id})");
            // Accesos que otros canales le dieron a la cuenta de Discord.
            await db.ExecuteSqlInterpolatedAsync($@"UPDATE user_channel_permissions p SET granted_user_id = {to.Id}, updated_at = now() WHERE p.granted_user_id = {from.Id} AND p.channel_owner_id <> {to.Id}
                AND NOT EXISTS (SELECT 1 FROM user_channel_permissions x WHERE x.channel_owner_id = p.channel_owner_id AND x.granted_user_id = {to.Id})");
        }

        private static void SetDiscord(User u, ExternalIdentity i)
        {
            u.DiscordId = i.Id;
            u.DiscordUsername = i.Name;
            u.DiscordAvatar = i.Avatar;
            u.DiscordEmail = i.Email;
            u.DiscordAccessToken = i.AccessToken;
            u.DiscordRefreshToken = i.RefreshToken;
            u.DiscordTokenExpiration = DateTime.UtcNow.AddSeconds(i.ExpiresIn);
            MarkDiscord(u);
        }

        private static void MarkDiscord(User u)
        {
            // Una fila de Kick sigue siendo 'kick' aunque lleve Discord: el resto del sistema distingue la plataforma por este campo.
            if (!string.IsNullOrEmpty(u.TwitchId)) u.AuthProvider = "both";
            else if (string.IsNullOrEmpty(u.KickId)) u.AuthProvider = "discord";
            u.IsActive = true;
            u.UpdatedAt = DateTime.UtcNow;
        }

        private static void ClearDiscord(User u)
        {
            u.DiscordId = u.DiscordUsername = u.DiscordAvatar = u.DiscordEmail = u.DiscordAccessToken = u.DiscordRefreshToken = null;
            u.DiscordTokenExpiration = null;
            if (!string.IsNullOrEmpty(u.TwitchId)) u.AuthProvider = "twitch";
            u.UpdatedAt = DateTime.UtcNow;
        }

        private static User NewDiscordRow(User from, long account) => new()
        {
            AccountId = account, TwitchId = null, Login = $"discord_{from.DiscordId}", DisplayName = from.DiscordUsername ?? $"discord_{from.DiscordId}",
            Email = from.DiscordEmail ?? "", ProfileImageUrl = from.DiscordAvatar ?? "", OfflineImageUrl = "", BroadcasterType = "", Description = "",
            AccessToken = "", RefreshToken = "", TokenExpiration = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            IsActive = true, UniqueId = UniqueIdGenerator.Generate(), AuthProvider = "discord", PreferredLanguage = from.PreferredLanguage
        };

        // ── Filas ────────────────────────────────────────────────────────────

        private static bool IsChannel(User u) => !string.IsNullOrEmpty(u.TwitchId) || !string.IsNullOrEmpty(u.KickId);
        private static User? MainChannel(IEnumerable<User> rows) => Holder(rows, "twitch") ?? Holder(rows, "kick");
        private static User? OwnDiscordRow(IEnumerable<User> rows, string discordId) => rows.FirstOrDefault(r => !IsChannel(r) && r.Login == $"discord_{discordId}");
        private static User? Holder(IEnumerable<User> rows, string platform)
            => rows.OrderBy(r => r.Id).FirstOrDefault(r => !string.IsNullOrEmpty(ExternalIdOf(r, platform)));
        private static string? ExternalIdOf(User u, string platform) => platform switch { "twitch" => u.TwitchId, "kick" => u.KickId, _ => u.DiscordId };
        private static string MainPlatform(User u) => !string.IsNullOrEmpty(u.TwitchId) ? "twitch" : !string.IsNullOrEmpty(u.KickId) ? "kick" : "discord";
        private static string NameOf(User u, string platform) => platform switch { "twitch" => u.Login, "kick" => u.KickUsername ?? u.Login, _ => u.DiscordUsername ?? u.DisplayName };
        private static string? AvatarOf(User u, string platform)
        {
            var url = platform switch { "twitch" => u.ProfileImageUrl, "kick" => u.KickProfilePic, _ => u.DiscordAvatar };
            return string.IsNullOrEmpty(url) ? null : url;
        }

        /// <summary>La sesión sigue en la fila con la que se entró, salvo que ya no sea de esta cuenta o haya quedado guardada.</summary>
        private static User SessionRow(List<User> rows, long userId)
            => rows.FirstOrDefault(r => r.Id == userId && r.IsActive && (IsChannel(r) || MainChannel(rows) == null))
               ?? MainChannel(rows) ?? Holder(rows, "discord") ?? rows[0];

        private async Task<User> RequireUserAsync(long userId)
            => await _db.Users.FirstOrDefaultAsync(u => u.Id == userId) ?? throw new AccountLinkException("not_found");

        private async Task<List<User>> RowsOfAsync(User u)
            => u.AccountId == null ? new List<User> { u } : await _db.Users.Where(x => x.AccountId == u.AccountId).OrderBy(x => x.Id).ToListAsync();

        private async Task EnsureAccountAsync(User u)
        {
            if (u.AccountId != null) return;
            var account = new Account { CreatedAt = DateTime.UtcNow };
            _db.Accounts.Add(account);
            await _db.SaveChangesAsync();
            u.AccountId = account.Id;
            await _db.SaveChangesAsync();
        }

        /// <summary>Dos cambios a la vez sobre las mismas cuentas se hacen uno detrás de otro, siempre en el mismo orden.</summary>
        private async Task LockAsync(User mine, User? other)
        {
            var a = mine.AccountId!.Value;
            var b = other?.AccountId;
            var ids = new[] { a, b ?? a };
            await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM accounts WHERE id = ANY({ids}) ORDER BY id FOR UPDATE");
            // Lo leído antes del bloqueo puede haber cambiado.
            foreach (var e in _db.ChangeTracker.Entries<User>().ToList()) await e.ReloadAsync();
            if (mine.AccountId != a || other?.AccountId != b) throw new AccountLinkException("changed");
        }

        private Task LogAsync(long account, long actor, string action, string platform, object details)
        {
            var json = JsonSerializer.Serialize(details);
            return _db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO account_link_events (account_id, actor_user_id, action, platform, details) VALUES ({account}, {actor}, {action}, {platform}, {json}::jsonb)");
        }

        public static Task AssignFreeTierAsync(DecatronDbContext db, long userId, string notes)
            => db.Database.ExecuteSqlInterpolatedAsync($@"INSERT INTO user_subscription_tiers (user_id, tier, tier_started_at, source, notes)
                VALUES ({userId}, 'free', NOW(), 'auto_register', {notes}) ON CONFLICT DO NOTHING");
    }
}
