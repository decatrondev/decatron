using System;
using System.Collections.Generic;
using System.Linq;
using Decatron.Core.Models;

namespace Decatron.Services.ViewerRoles
{
    /// <summary>
    /// Lo que se sabe del rol de una persona en un canal. Cada valor en null = no se sabe (nunca se adivina).
    /// SubTier: 0 no es suscriptor, 1 a 3 el nivel.
    /// </summary>
    public sealed record ViewerRoleFacts(bool Owner, bool? LeadMod, bool? Mod, bool? Vip, short? SubTier, bool? Follower)
    {
        public static readonly ViewerRoleFacts Unknown = new(false, null, null, null, null, null);
    }

    /// <summary>El rol más alto de la persona. Exact = false cuando arriba de ese rol hay alguno que no se sabe.</summary>
    public sealed record ViewerHighestRole(string Role, bool Exact);

    /// <summary>Una persona de una lista completa de Twitch (suscriptores con nivel y si fue regalo; VIP y moderadores sin nivel).</summary>
    public sealed record RoleListMember(string UserId, string? Login, short Tier = 0, bool IsGift = false);

    /// <summary>Qué hay que escribir en la tabla para dejarla igual a una lista completa de Twitch.</summary>
    public sealed record RoleListPlan(IReadOnlyList<RoleListMember> Upserts, IReadOnlyList<string> Clear);

    /// <summary>
    /// Reglas puras de los roles de los espectadores (Biblioteca de sonidos F4.5a). Sin base ni red: se prueban solas.
    /// </summary>
    public static class ViewerRoleRules
    {
        public const string Twitch = "twitch";
        public const string Kick = "kick";

        public const string SourceSync = "sync";
        public const string SourceEvent = "event";
        public const string SourceChat = "chat";

        /// <summary>Del chat: está suscripto pero la insignia no dice el nivel («founder»). Se conserva el nivel guardado o 1.</summary>
        public const short SubTierUnknownLevel = -1;

        public const string StatusOk = "ok";
        public const string StatusMissingScope = "missing_scope";
        public const string StatusFailed = "failed";

        /// <summary>Roles de mayor a menor. «none» = se sabe que no tiene ninguno.</summary>
        public static readonly string[] Order = { "owner", "lead_mod", "mod", "vip", "sub", "follower", "none" };

        /// <summary>
        /// Junta lo guardado. Una lista de Twitch revisada completa («ok») hace que no figurar en ella sea un «no» seguro;
        /// sin lista (Kick, falta el permiso o Twitch falló) no figurar = no se sabe. Lo que dice la fila manda siempre:
        /// viene de la lista, de un aviso de Twitch o de las insignias del chat, lo más nuevo.
        /// </summary>
        /// <param name="followersKnown">Si la lista de seguidores del canal es confiable (no figurar = no sigue).</param>
        /// <param name="leadSeenAt">Última vez que se lo vio en el chat con la insignia de Lead Moderator.</param>
        public static ViewerRoleFacts Resolve(string platform, bool isOwner, ViewerRoleEntry? entry, ViewerRoleChannel? channel,
            bool isFollower, bool followersKnown, DateTime? leadSeenAt)
        {
            if (isOwner) return new ViewerRoleFacts(true, false, false, false, 0, true);

            var twitchList = platform == Twitch && channel != null && channel.Enabled;
            short? sub = entry?.SubTier ?? (twitchList && channel!.SubsStatus == StatusOk ? (short)0 : null);
            bool? vip = entry?.IsVip ?? (twitchList && channel!.VipsStatus == StatusOk ? false : null);
            bool? mod = entry?.IsMod ?? (twitchList && channel!.ModsStatus == StatusOk ? false : null);

            // Lead Moderator: solo la insignia del chat lo distingue (la API de Twitch lo da como moderador común). Visto = sí;
            // si se sabe que no es moderador, tampoco es Lead; un moderador nunca visto con la insignia queda «no se sabe».
            // Lead Moderator (solo Twitch; Kick no lo tiene): lo dice la insignia del chat. Vale el dato más nuevo entre la tabla
            // (chat, que también lo apaga) y twitch_lead_moderators_seen (de antes de la tabla). Si después se supo que ya no es
            // moderador (aviso, chat o lista completa más nuevos), tampoco es Lead.
            bool? lead;
            if (platform == Kick) lead = false;
            else
            {
                DateTime? leadAt = entry?.IsLeadMod != null ? entry.LeadAt : null;
                bool? leadValue = entry?.IsLeadMod;
                if (leadSeenAt != null && (leadAt == null || leadSeenAt > leadAt)) { leadValue = true; leadAt = leadSeenAt; }
                var modKnownAt = entry?.IsMod != null ? entry.ModAt : channel?.ModsSyncedAt;
                if (leadValue == true && mod == false && modKnownAt > leadAt) leadValue = false;
                lead = leadValue ?? (mod == false ? false : null);
            }
            if (lead == true) mod = true;

            bool? follower = isFollower ? true : followersKnown ? false : null;
            return new ViewerRoleFacts(false, lead, mod, vip, sub, follower);
        }

        /// <summary>
        /// El rol más alto. Se recorre de arriba abajo: el primero que es «sí» gana; es exacto solo si todos los de arriba son «no».
        /// Si no hay ningún «sí» y alguno no se sabe, el resultado es «unknown». Lead Moderator no se puede saber por la API (solo por la
        /// insignia del chat), así que no saberlo no le quita exactitud a un moderador.
        /// </summary>
        public static ViewerHighestRole Highest(ViewerRoleFacts f)
        {
            if (f.Owner) return new ViewerHighestRole("owner", true);
            var steps = new (string Role, bool? Has)[]
            {
                ("lead_mod", f.LeadMod),
                ("mod", f.Mod),
                ("vip", f.Vip),
                ("sub", f.SubTier is null ? null : f.SubTier > 0),
                ("follower", f.Follower),
            };
            var exact = true;
            foreach (var (role, has) in steps)
            {
                if (has == true) return new ViewerHighestRole(role, exact);
                if (has is null && role != "lead_mod") exact = false;
            }
            return exact ? new ViewerHighestRole("none", true) : new ViewerHighestRole("unknown", false);
        }

        /// <summary>
        /// ¿Tiene al menos este rol? (owner, lead_mod, mod, vip, sub, follower). null = no se sabe.
        /// «Al menos» sigue el orden: un moderador cumple «sub o más».
        /// </summary>
        public static bool? AtLeast(ViewerRoleFacts f, string role)
        {
            var idx = Array.IndexOf(Order, role);
            if (idx < 0) return null;
            if (f.Owner) return true;
            var values = new bool?[] { false, f.LeadMod, f.Mod, f.Vip, f.SubTier is null ? null : f.SubTier > 0, f.Follower };
            // Un Lead Moderator es moderador: si se sabe que es moderador, cumple todo lo de abajo
            var anyUnknown = false;
            for (var i = 1; i <= Math.Min(idx, values.Length - 1); i++)
            {
                if (values[i] == true) return true;
                if (values[i] is null) anyUnknown = true;
            }
            return anyUnknown ? null : false;
        }

        /// <summary>Roles que cuentan para «Populares entre suscriptores» con «ese rol y los de arriba» (el canal no cuenta).</summary>
        public static readonly string[] SubOrAbove = { "lead_mod", "mod", "vip", "sub" };
        /// <summary>Roles que cuentan para «Populares entre seguidores» con «ese rol y los de arriba» (el canal no cuenta).</summary>
        public static readonly string[] FollowerOrAbove = { "lead_mod", "mod", "vip", "sub", "follower" };

        /// <summary>Lo que se guarda en sound_board_plays: el rol más alto y si es exacto; (null, null) si no se sabe nada.</summary>
        public static (string? Role, bool? Exact) ForPlay(ViewerRoleFacts f)
        {
            var h = Highest(f);
            return h.Role == "unknown" ? (null, null) : (h.Role, h.Exact);
        }

        /// <summary>
        /// Lo que dicen las insignias del mensaje que pidió el sonido, encima de la tabla. Twitch: las insignias son seguras (sí y no).
        /// Kick: «suscriptor» del chat incluye «og» (ya no suscripto), así que un «sí» no alcanza y se usa la tabla; un «no» sí es seguro.
        /// Kick no tiene Lead Moderator.
        /// </summary>
        public static ViewerRoleFacts MergeChat(string platform, ViewerRoleFacts table, bool isOwner, bool leadMod, bool mod, bool vip, bool sub)
        {
            if (isOwner) return new ViewerRoleFacts(true, false, false, false, 0, true);
            if (platform == Kick)
                return new ViewerRoleFacts(false, false, mod, vip, sub ? table.SubTier : (short)0, table.Follower);
            short tier = sub ? (table.SubTier is > 0 ? table.SubTier.Value : (short)1) : (short)0;
            return new ViewerRoleFacts(false, leadMod, mod || leadMod, vip, tier, table.Follower);
        }

        /// <summary>
        /// Compara una lista completa de Twitch con lo guardado: los de la lista se escriben (alta o cambio de nivel) y los que la tabla
        /// tenía en «sí» y ya no figuran pasan a «no». Solo se llama con una lista COMPLETA; con una lista a medias no se toca nada.
        /// </summary>
        /// <param name="current">Lo guardado hoy en ese rol: usuario → (valor, nivel).</param>
        public static RoleListPlan PlanList(IReadOnlyList<RoleListMember> list, IReadOnlyDictionary<string, (bool Has, short Tier, bool Gift)> current)
        {
            var byId = new Dictionary<string, RoleListMember>(StringComparer.Ordinal);
            foreach (var m in list) if (!string.IsNullOrEmpty(m.UserId)) byId[m.UserId] = m;
            var upserts = byId.Values.Where(m => !current.TryGetValue(m.UserId, out var c) || !c.Has || c.Tier != m.Tier || c.Gift != m.IsGift).ToList();
            var clear = current.Where(kv => kv.Value.Has && !byId.ContainsKey(kv.Key)).Select(kv => kv.Key).ToList();
            return new RoleListPlan(upserts, clear);
        }

        /// <summary>Nivel de Twitch («1000», «2000», «3000») a 1-3.</summary>
        public static short TierOf(string? tier) => tier switch { "3000" => 3, "2000" => 2, _ => 1 };

        /// <summary>
        /// Nivel de suscripción según la versión de la insignia del chat de Twitch: 3000+ = nivel 3, 2000+ = nivel 2, el resto nivel 1
        /// (la insignia «founder» no trae nivel: se conserva el guardado o 1).
        /// </summary>
        public static short TierFromBadge(string? badgeVersion, short? stored)
        {
            if (int.TryParse(badgeVersion, out var v)) return (short)(v >= 3000 ? 3 : v >= 2000 ? 2 : 1);
            return stored is > 0 ? stored.Value : (short)1;
        }
    }
}
