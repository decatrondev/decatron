export interface ServerItem { guildId: string; name: string; icon?: string | null; channel: string; isPrimary: boolean; isOwner: boolean; error?: string | null }
export interface ServerChannel { id: string; name: string; type: number; topic?: string | null; private: boolean }
export interface ChannelGroup { id?: string | null; name?: string | null; private: boolean; channels: ServerChannel[] }
export interface ServerRole {
    id: string; name: string; color?: string | null; everyone: boolean; managed: boolean; hoist: boolean; mentionable: boolean; admin: boolean; aboveBot: boolean; aboveYou?: boolean;
    members?: number | null; permissions: string[];
}
export interface ServerOverview {
    guild: { id: string; name: string; icon?: string | null; members: number; community: boolean };
    you: { isOwner: boolean; canEdit: boolean };
    links: { name: string; isPrimary: boolean }[];
    categories: ChannelGroup[];
    roles: ServerRole[];
    bot: { name: string; isAdmin: boolean; topRole?: string | null; permissions: { name: string; ok: boolean }[] };
}
export interface ServerMember {
    id: string; name: string; username: string; nick?: string | null; avatar: string; roles: string[]; joinedAt?: string | null; bot: boolean; isOwner: boolean; timeoutUntil?: string | null;
    /** Por qué no se puede actuar sobre esta persona (textos en actions.why). */
    locked?: string | null;
}
export interface MemberPage { total: number; page: number; pages: number; partial: boolean; read: number; items: ServerMember[] }

export interface ServerBan { id: string; name: string; username: string; avatar: string; reason?: string | null }
export interface BanPage { total: number; page: number; pages: number; partial: boolean; items: ServerBan[] }

/** Código de error que devuelve el backend (textos en discordmanage.json → errors). */
export const errorCode = (e: unknown): string => (e as { response?: { data?: { code?: string } } }).response?.data?.code ?? 'unexpected';
