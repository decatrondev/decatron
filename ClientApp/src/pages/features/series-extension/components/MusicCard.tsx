import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Music, Trash2 } from 'lucide-react';
import api from '../../../../services/api';
import { Card, Field, Slider, Toggle, labelClass } from '../../../../components/overlay-editor/ui';
import { MAX_SONG_MB, MAX_SONG_MINUTES, MUSIC_SCREENS, type GameDesign, type GameMusic } from '../game/model';
import { ConfirmButton, Notice, muted } from './ui';

interface Props { design: GameDesign; seriesId: number; busy: boolean; act: (work: () => Promise<void>, ok?: string) => Promise<void>; change: (m: GameMusic | undefined) => void }

/** La canción de la serie en las pantallas de Minecraft. Se guarda con el diseño. */
export function MusicCard({ design, seriesId, busy, act, change }: Props) {
    const { t } = useTranslation('series');
    const song = design.music, file = useRef<HTMLInputElement>(null), player = useRef<HTMLAudioElement>(null);
    const [rights, setRights] = useState(false);
    const [broken, setBroken] = useState('');
    const volume = song?.volume ?? 60;
    useEffect(() => { if (player.current) player.current.volume = volume / 100; }, [volume, song?.src]);

    const upload = (f: File) => {
        // Se dice antes de esperar la subida
        if (f.size > MAX_SONG_MB * 1024 * 1024) return act(() => Promise.reject({ response: { data: { error: 'song_too_big' } } }));
        return act(async () => {
            const form = new FormData();
            form.append('file', f);
            form.append('rights', 'true');
            const { data } = await api.post(`/series/${seriesId}/game-look/music`, form, { headers: { 'Content-Type': 'multipart/form-data' } });
            change({ volume: 60, screens: ['connecting', 'menu', 'disconnected'], ...song, src: data.src, name: data.name, seconds: data.seconds });
            setRights(false);
        });
    };
    const time = song?.seconds ? ` (${Math.floor(song.seconds / 60)}:${String(song.seconds % 60).padStart(2, '0')})` : '';

    return (
        <Card title={t('inside.music')} description={t('inside.musicDesc')}>
            <input ref={file} type="file" accept=".mp3,.wav,.ogg,.m4a,.aac" className="hidden" data-testid="song-file" onChange={e => { const f = e.target.files?.[0]; e.target.value = ''; if (f) upload(f); }} />
            <div className="space-y-5">
                {song && (
                    <>
                        <div>
                            <p className="text-sm 3xl:text-base font-semibold text-ds-text break-words mb-2" data-testid="song-name">{song.name ?? t('inside.musicUnnamed')}{time}</p>
                            <audio ref={player} controls loop preload="metadata" className="w-full" src={`/api/public/series/assets/${seriesId}/${song.src}`} aria-label={t('inside.music')} onError={() => setBroken(song.src)} onPlay={e => { e.currentTarget.volume = volume / 100; }} />
                        </div>
                        {broken === song.src && <Notice tone="danger"><p>{t('inside.musicMissing')}</p></Notice>}
                        <Field label={t('inside.musicVolume')} hint={t('inside.musicVolumeHint')}><Slider value={volume} min={5} max={100} step={5} suffix="%" onChange={v => change({ ...song, volume: v })} /></Field>
                        <div>
                            <p className={labelClass}>{t('inside.musicWhere')}</p>
                            <div className="space-y-3">
                                {MUSIC_SCREENS.map(s => <Toggle key={s} checked={song.screens.includes(s)} label={t(`inside.screen_${s}`)} onChange={on => change({ ...song, screens: MUSIC_SCREENS.filter(x => (x === s ? on : song.screens.includes(x))) })} />)}
                            </div>
                            <p className={`mt-3 ${muted}`}>{t('inside.musicWhereHint')}</p>
                        </div>
                        {!song.screens.length && <Notice tone="warn"><p>{t('inside.musicNowhere')}</p></Notice>}
                    </>
                )}
                <div className="space-y-3">
                    <label className="flex items-start gap-3 text-sm 3xl:text-base text-ds-text cursor-pointer">
                        <input type="checkbox" className="mt-1 w-4 h-4 shrink-0 accent-ds-accent" checked={rights} onChange={e => setRights(e.target.checked)} />
                        <span>{t(song ? 'inside.musicRightsNew' : 'inside.musicRights')}</span>
                    </label>
                    <p className={muted}>{t('inside.musicStreams')}</p>
                    <div className="flex flex-wrap gap-2">
                        <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={busy || !rights} onClick={() => file.current?.click()}><Music className="w-4 h-4" />{t(busy ? 'inside.musicUploading' : song ? 'inside.musicChange' : 'inside.musicUpload')}</button>
                        {song && <ConfirmButton disabled={busy} label={<><Trash2 className="w-4 h-4" />{t('inside.musicRemove')}</>} confirm={t('inside.musicRemoveConfirm')} onConfirm={() => change(undefined)} />}
                    </div>
                    <p className={muted}>{t('inside.musicFormats', { mb: MAX_SONG_MB, minutes: MAX_SONG_MINUTES })}</p>
                </div>
            </div>
        </Card>
    );
}
