using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.ViewerRoles
{
    /// <summary>
    /// Escrituras de la tabla viewer_roles. Todo por SQL con ON CONFLICT (una fila por canal y persona) y tenant_id por defecto
    /// (app_tenant_id()), como LeadModeratorTracker. Cada rol tiene su fecha: un dato no pisa a otro más nuevo del mismo rol.
    /// </summary>
    public static class ViewerRoleStore
    {
        private static string? Cut(string? v, int max) => v == null || v.Length <= max ? v : v[..max];

        /// <summary>Suscripción (nivel 0 = no es suscriptor). No pisa un dato del mismo rol más nuevo que <paramref name="at"/>.</summary>
        public static Task SetSubAsync(DecatronDbContext db, string platform, string broadcasterId, string userId, string? login,
            short tier, bool? gift, string source, DateTime at) =>
            db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO viewer_roles (platform, broadcaster_id, user_id, user_login, sub_tier, sub_is_gift, sub_source, sub_at, updated_at)
                VALUES ({platform}, {broadcasterId}, {userId}, {Cut(login, 100)}, {tier}, {gift}, {source}, {at}, {at})
                ON CONFLICT (tenant_id, platform, broadcaster_id, user_id) DO UPDATE SET
                    sub_tier = EXCLUDED.sub_tier,
                    sub_is_gift = CASE WHEN EXCLUDED.sub_tier > 0 THEN COALESCE(EXCLUDED.sub_is_gift, viewer_roles.sub_is_gift) END, sub_source = EXCLUDED.sub_source, sub_at = EXCLUDED.sub_at,
                    user_login = COALESCE(EXCLUDED.user_login, viewer_roles.user_login), updated_at = EXCLUDED.updated_at
                WHERE viewer_roles.sub_at IS NULL OR viewer_roles.sub_at <= EXCLUDED.sub_at");

        public static Task SetVipAsync(DecatronDbContext db, string platform, string broadcasterId, string userId, string? login,
            bool value, string source, DateTime at) =>
            db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO viewer_roles (platform, broadcaster_id, user_id, user_login, is_vip, vip_source, vip_at, updated_at)
                VALUES ({platform}, {broadcasterId}, {userId}, {Cut(login, 100)}, {value}, {source}, {at}, {at})
                ON CONFLICT (tenant_id, platform, broadcaster_id, user_id) DO UPDATE SET
                    is_vip = EXCLUDED.is_vip, vip_source = EXCLUDED.vip_source, vip_at = EXCLUDED.vip_at,
                    user_login = COALESCE(EXCLUDED.user_login, viewer_roles.user_login), updated_at = EXCLUDED.updated_at
                WHERE viewer_roles.vip_at IS NULL OR viewer_roles.vip_at <= EXCLUDED.vip_at");

        /// <summary>Moderador. Quitarle la moderación también le quita Lead Moderator (un Lead Moderator es moderador).</summary>
        public static Task SetModAsync(DecatronDbContext db, string platform, string broadcasterId, string userId, string? login,
            bool value, string source, DateTime at) =>
            db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO viewer_roles (platform, broadcaster_id, user_id, user_login, is_mod, mod_source, mod_at, is_lead_mod, lead_at, updated_at)
                VALUES ({platform}, {broadcasterId}, {userId}, {Cut(login, 100)}, {value}, {source}, {at}, {(value ? null : (bool?)false)}, {(value ? null : (DateTime?)at)}, {at})
                ON CONFLICT (tenant_id, platform, broadcaster_id, user_id) DO UPDATE SET
                    is_mod = EXCLUDED.is_mod, mod_source = EXCLUDED.mod_source, mod_at = EXCLUDED.mod_at,
                    is_lead_mod = CASE WHEN EXCLUDED.is_mod THEN viewer_roles.is_lead_mod ELSE false END,
                    lead_at = CASE WHEN EXCLUDED.is_mod THEN viewer_roles.lead_at ELSE EXCLUDED.mod_at END,
                    user_login = COALESCE(EXCLUDED.user_login, viewer_roles.user_login), updated_at = EXCLUDED.updated_at
                WHERE viewer_roles.mod_at IS NULL OR viewer_roles.mod_at <= EXCLUDED.mod_at");

        /// <summary>
        /// Lo que dicen las insignias de un mensaje del chat: los tres roles a la vez. <paramref name="subTier"/> null = el mensaje no
        /// permite saberlo (no se toca la suscripción).
        /// </summary>
        public static async Task SetFromChatAsync(DecatronDbContext db, string platform, string broadcasterId, string userId, string? login,
            short? subTier, bool vip, bool mod, bool? leadMod, DateTime at)
        {
            if (subTier == ViewerRoleRules.SubTierUnknownLevel)
            {
                var stored = await db.ViewerRoles.AsNoTracking()
                    .Where(r => r.Platform == platform && r.BroadcasterId == broadcasterId && r.UserId == userId)
                    .Select(r => r.SubTier).FirstOrDefaultAsync();
                subTier = stored is > 0 ? stored : (short)1;
            }
            if (subTier != null) await SetSubAsync(db, platform, broadcasterId, userId, login, subTier.Value, null, ViewerRoleRules.SourceChat, at);
            await SetVipAsync(db, platform, broadcasterId, userId, login, vip, ViewerRoleRules.SourceChat, at);
            await SetModAsync(db, platform, broadcasterId, userId, login, mod, ViewerRoleRules.SourceChat, at);
            if (leadMod != null && mod)
                await db.Database.ExecuteSqlInterpolatedAsync($@"
                    UPDATE viewer_roles SET is_lead_mod = {leadMod}, lead_at = {at}
                    WHERE platform = {platform} AND broadcaster_id = {broadcasterId} AND user_id = {userId}
                      AND (lead_at IS NULL OR lead_at <= {at})");
        }

        /// <summary>Lo guardado de un rol en el canal, para comparar con una lista completa.</summary>
        public static async Task<Dictionary<string, (bool Has, short Tier, bool Gift)>> CurrentAsync(DecatronDbContext db, string platform,
            string broadcasterId, string role)
        {
            var q = db.ViewerRoles.AsNoTracking().Where(r => r.Platform == platform && r.BroadcasterId == broadcasterId);
            return role switch
            {
                "subs" => (await q.Where(r => r.SubTier != null).Select(r => new { r.UserId, r.SubTier, r.SubIsGift }).ToListAsync())
                    .ToDictionary(r => r.UserId, r => (r.SubTier > 0, r.SubTier ?? (short)0, r.SubIsGift == true)),
                "vips" => (await q.Where(r => r.IsVip != null).Select(r => new { r.UserId, r.IsVip }).ToListAsync())
                    .ToDictionary(r => r.UserId, r => (r.IsVip == true, (short)0, false)),
                _ => (await q.Where(r => r.IsMod != null).Select(r => new { r.UserId, r.IsMod }).ToListAsync())
                    .ToDictionary(r => r.UserId, r => (r.IsMod == true, (short)0, false)),
            };
        }

        /// <summary>
        /// Deja la tabla igual a una lista COMPLETA de Twitch. <paramref name="listedAt"/> es cuándo se empezó a bajar: lo que llegó
        /// después (un aviso o el chat) es más nuevo y no se pisa.
        /// </summary>
        public static async Task<int> ApplyListAsync(DecatronDbContext db, string platform, string broadcasterId, string role,
            IReadOnlyList<RoleListMember> list, DateTime listedAt)
        {
            var plan = ViewerRoleRules.PlanList(list, await CurrentAsync(db, platform, broadcasterId, role));
            foreach (var m in plan.Upserts)
            {
                if (role == "subs") await SetSubAsync(db, platform, broadcasterId, m.UserId, m.Login, m.Tier, m.IsGift, ViewerRoleRules.SourceSync, listedAt);
                else if (role == "vips") await SetVipAsync(db, platform, broadcasterId, m.UserId, m.Login, true, ViewerRoleRules.SourceSync, listedAt);
                else await SetModAsync(db, platform, broadcasterId, m.UserId, m.Login, true, ViewerRoleRules.SourceSync, listedAt);
            }
            foreach (var id in plan.Clear)
            {
                if (role == "subs") await SetSubAsync(db, platform, broadcasterId, id, null, 0, null, ViewerRoleRules.SourceSync, listedAt);
                else if (role == "vips") await SetVipAsync(db, platform, broadcasterId, id, null, false, ViewerRoleRules.SourceSync, listedAt);
                else await SetModAsync(db, platform, broadcasterId, id, null, false, ViewerRoleRules.SourceSync, listedAt);
            }
            return plan.Upserts.Count + plan.Clear.Count;
        }
    }
}
