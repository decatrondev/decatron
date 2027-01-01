import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ScaledCanvas } from '../../../../components/overlay-editor/ui';
import { drawGame, prepare, socialBoxes, type GameEnv } from '../game/draw';
import { GAME, shown, type GameDesign, type GameScreen } from '../game/model';
import { muted } from './ui';

const style = { display: 'block', width: GAME.width, height: GAME.height };

/** La pantalla quieta, para el editor. */
export function GameCanvas({ design, screen, env }: { design: GameDesign; screen: GameScreen; env: GameEnv }) {
    const ref = useRef<HTMLCanvasElement>(null);
    useEffect(() => {
        let alive = true;
        const draw = () => { if (alive && ref.current) drawGame(ref.current, design, screen, env); };
        // Lo que ya está cargado se ve al momento: arrastrar no espera a nada
        draw();
        prepare(design, env, [screen]).then(draw);
        return () => { alive = false; };
    }, [design, screen, env]);
    return <canvas ref={ref} {...GAME} style={style} />;
}

/** Adónde lleva cada botón, para recorrer las pantallas como lo haría un jugador. */
const GOES: Record<string, GameScreen> = { play: 'connecting', reconnect: 'connecting', cancel: 'menu', back: 'menu', disconnect: 'menu' };

/** «Ver como jugador»: la pantalla en movimiento, con sus botones. */
export function GamePlay({ design, screen, env, onGo }: { design: GameDesign; screen: GameScreen; env: GameEnv; onGo: (s: GameScreen) => void }) {
    const { t } = useTranslation('series');
    const ref = useRef<HTMLCanvasElement>(null);
    const mouse = useRef({ x: 0, seen: 0 });
    const hover = useRef<string | null>(null);
    const [round, setRound] = useState(0);

    useEffect(() => {
        let frame = 0, last = 0, start = 0, alive = true;
        const calm = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
        const tick = (now: number) => {
            if (!alive) return;
            if (!calm) frame = requestAnimationFrame(tick);
            if (now - last < 30 && !calm) return;
            start ||= now;
            const m = mouse.current;
            m.seen += (m.x - m.seen) * (1 - Math.exp(-(now - last) / 160));
            last = now;
            const ms = now - start;
            drawGame(ref.current!, design, screen, env, { ms: calm ? undefined : ms, mouse: calm ? 0 : m.seen, hover: hover.current, progress: Math.min(1, ms / 5000) });
        };
        prepare(design, env).then(() => { if (alive) frame = requestAnimationFrame(tick); });
        return () => { alive = false; cancelAnimationFrame(frame); };
    }, [design, screen, env, round]);

    const at = (e: React.MouseEvent) => {
        const r = ref.current!.getBoundingClientRect(), x = (e.clientX - r.left) / r.width * GAME.width, y = (e.clientY - r.top) / r.height * GAME.height;
        const hit = (b: { x: number; y: number; w: number; h: number }) => x >= b.x && x <= b.x + b.w && y >= b.y && y <= b.y + b.h;
        for (const part of [...design.screens[screen].parts].reverse()) {
            const p = part.on === false ? null : shown(part, env.live);
            if (!p) continue;
            if (p.type === 'button' && hit(p)) return { x, id: p.id, act: p.act };
            if (p.type === 'social') { const i = socialBoxes(p).findIndex(hit); if (i >= 0) return { x, id: `${p.id}:${i}` }; }
        }
        return { x, id: null };
    };
    return (
        <div>
            <div className="rounded-lg overflow-hidden">
                <ScaledCanvas {...GAME} maxScale={1.5}>
                    <canvas ref={ref} {...GAME} style={style} data-testid="game-play" role="img" aria-label={t(`inside.screen_${screen}`)}
                        onMouseMove={e => { const h = at(e); mouse.current.x = h.x / GAME.width - 0.5; hover.current = h.id; e.currentTarget.style.cursor = h.id ? 'pointer' : 'default'; }}
                        onMouseLeave={() => { mouse.current.x = 0; hover.current = null; }}
                        onClick={e => { const to = GOES[at(e).act ?? '']; if (to) { hover.current = null; onGo(to); } }} />
                </ScaledCanvas>
            </div>
            <div className="flex flex-wrap items-center justify-between gap-3 mt-3">
                <p className={muted}>{t('inside.playHint')}</p>
                <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => setRound(n => n + 1)}>{t('inside.again')}</button>
            </div>
        </div>
    );
}
