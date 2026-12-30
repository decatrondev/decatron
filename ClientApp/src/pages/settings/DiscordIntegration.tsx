import { useState, useEffect } from 'react';
import { MessageSquare, ExternalLink, Unlink } from 'lucide-react';
import api from '../../services/api';
import LinkErrorAlert from '../../components/discord/LinkErrorAlert';
import { Linked } from './parts';

interface LinkedGuild {
    id: number;
    guildId: string;
    guildName: string;
    guildIcon: string | null;
}

export default function DiscordIntegration() {
    const [linkedGuilds, setLinkedGuilds] = useState<LinkedGuild[]>([]);
    const [loading, setLoading] = useState(true);
    const [linkError, setLinkError] = useState<string | null>(null);

    useEffect(() => {
        loadLinkedGuilds();
    }, []);

    const loadLinkedGuilds = async () => {
        try {
            const res = await api.get('/discord/linked');
            if (res.data.success) {
                setLinkedGuilds(res.data.guilds);
            }
        } catch (err) {
            console.error('Error loading linked guilds:', err);
        } finally {
            setLoading(false);
        }
    };

    const startDiscordAuth = async () => {
        setLinkError(null);
        try {
            const res = await api.get('/discord/auth');
            if (res.data.success) window.location.href = res.data.url;
            else setLinkError(res.data.code ?? 'unexpected');
        } catch (err) {
            console.error('Error starting Discord auth:', err);
            setLinkError((err as { response?: { data?: { code?: string } } }).response?.data?.code ?? 'unexpected');
        }
    };

    const unlinkGuild = async (guildId: string) => {
        try {
            await api.delete(`/discord/unlink/${guildId}`);
            loadLinkedGuilds();
        } catch (err) {
            console.error('Error unlinking guild:', err);
        }
    };

    return (
        <div className="p-4 bg-ds-bg rounded-lg border border-ds-border">
            <div className="flex items-center gap-4 mb-3">
                <div className="p-3 bg-ds-accent rounded-lg text-ds-on-accent">
                    <MessageSquare className="w-6 h-6" />
                </div>
                <div className="flex-1">
                    <div className="font-bold text-ds-text">Discord</div>
                    <div className="text-sm text-ds-soft">
                        {loading ? 'Cargando...' : linkedGuilds.length > 0 ? `${linkedGuilds.length} servidor${linkedGuilds.length > 1 ? 'es' : ''} vinculado${linkedGuilds.length > 1 ? 's' : ''}` : 'No vinculado'}
                    </div>
                </div>
                <button
                    onClick={startDiscordAuth}
                    className="ds-btn ds-btn--primary ds-btn--sm"
                >
                    <ExternalLink className="w-4 h-4" />
                    Conectar servidor
                </button>
            </div>

            {linkError && <LinkErrorAlert code={linkError} onClose={() => setLinkError(null)} />}

            {/* Linked guilds */}
            {linkedGuilds.length > 0 && (
                <div className="space-y-2 mt-3 pt-3 border-t border-ds-border">
                    {linkedGuilds.map(guild => (
                        <div key={guild.guildId} className="flex items-center gap-3 p-2 bg-ds-surface rounded-lg border border-ds-border">
                            {guild.guildIcon ? (
                                <img src={guild.guildIcon} alt="" className="w-8 h-8 rounded-full" />
                            ) : (
                                <div className="w-8 h-8 bg-ds-raised rounded-full flex items-center justify-center text-ds-accent-text text-xs font-bold">
                                    {guild.guildName.charAt(0)}
                                </div>
                            )}
                            <span className="flex-1 text-sm font-medium text-ds-text">{guild.guildName}</span>
                            <button
                                onClick={() => unlinkGuild(guild.guildId)}
                                className="p-1.5 hover:bg-ds-danger/10 rounded-lg text-ds-danger transition-colors"
                                title="Desvincular"
                            >
                                <Unlink className="w-4 h-4" />
                            </button>
                        </div>
                    ))}
                </div>
            )}

        </div>
    );
}
