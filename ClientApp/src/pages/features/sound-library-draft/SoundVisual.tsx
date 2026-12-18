import type { CSSProperties } from 'react';

// Visual propio de Decatron para un sonido sin imagen (reemplaza al degradado con 🎵 de hoy).
// Tres estilos, color configurable. En la versión real la mascota sale del slot de marca (/admin/brand).

export type VisualStyle = 'mascot' | 'eq' | 'waves';

const CSS = `
@keyframes dsv-bounce { 0%,100% { transform: translateY(0) scale(1) } 30% { transform: translateY(-6%) scale(1.04, .97) } 60% { transform: translateY(0) scale(.97, 1.03) } }
@keyframes dsv-ring { 0% { transform: scale(.55); opacity: .9 } 100% { transform: scale(1.35); opacity: 0 } }
@keyframes dsv-bar { 0%,100% { transform: scaleY(.25) } 50% { transform: scaleY(1) } }
@keyframes dsv-glow { 0%,100% { filter: drop-shadow(0 0 4px #fff8) drop-shadow(0 0 10px var(--dsv)) } 50% { filter: drop-shadow(0 0 6px #fffa) drop-shadow(0 0 24px var(--dsv)) } }
@keyframes dsv-note { 0% { transform: translateY(0) rotate(-8deg); opacity: 0 } 20% { opacity: 1 } 100% { transform: translateY(-60%) rotate(8deg); opacity: 0 } }
`;

export default function SoundVisual({ style, color = '#3b82f6', playing = true, size = '100%' }: { style: VisualStyle; color?: string; playing?: boolean; size?: string | number }) {
    const run = playing ? 'running' : 'paused';
    const wrap: CSSProperties = { position: 'relative', width: size, height: size, display: 'flex', alignItems: 'center', justifyContent: 'center', ['--dsv' as string]: color };
    const ring = (delay: number): CSSProperties => ({
        position: 'absolute', inset: '8%', borderRadius: '50%', border: `3px solid ${color}`,
        animation: `dsv-ring 1.6s ease-out ${delay}s infinite`, animationPlayState: run,
    });
    const bars = (n: number, h: string, w: string) => (
        <div style={{ display: 'flex', alignItems: 'flex-end', gap: '6%', height: h, width: w }}>
            {Array.from({ length: n }, (_, i) => (
                <span key={i} style={{
                    flex: 1, height: '100%', borderRadius: 999, background: color, transformOrigin: 'bottom',
                    animation: `dsv-bar ${0.55 + (i % 4) * 0.12}s ease-in-out ${i * 0.07}s infinite`, animationPlayState: run,
                    boxShadow: `0 0 10px ${color}`,
                }} />
            ))}
        </div>
    );

    return (
        <div style={wrap}>
            <style>{CSS}</style>
            {style === 'mascot' && (
                <>
                    <span style={{ position: 'absolute', inset: '12%', borderRadius: '50%', background: `radial-gradient(circle, ${color}66 0%, ${color}22 45%, transparent 70%)` }} />
                    <span style={ring(0)} /><span style={ring(0.8)} />
                    <img src="/favicon-512.png" alt="" draggable={false} style={{
                        position: 'relative', width: '62%', height: '62%', objectFit: 'contain',
                        animation: 'dsv-bounce .9s ease-in-out infinite, dsv-glow 1.8s ease-in-out infinite', animationPlayState: `${run}, ${run}`,
                    }} />
                    <span style={{ position: 'absolute', right: '14%', top: '22%', fontSize: '1.6em', color, animation: 'dsv-note 1.8s ease-out infinite', animationPlayState: run }}>♪</span>
                    <span style={{ position: 'absolute', left: '14%', top: '30%', fontSize: '1.2em', color, animation: 'dsv-note 1.8s ease-out .9s infinite', animationPlayState: run }}>♫</span>
                    <div style={{ position: 'absolute', bottom: '6%', left: '25%', right: '25%', height: '12%' }}>{bars(9, '100%', '100%')}</div>
                </>
            )}
            {style === 'eq' && bars(12, '60%', '80%')}
            {style === 'waves' && (
                <>
                    <span style={ring(0)} /><span style={ring(0.55)} /><span style={ring(1.1)} />
                    <span style={{ position: 'relative', fontSize: '3.2em', color, animation: 'dsv-glow 1.8s ease-in-out infinite', animationPlayState: run }}>♪</span>
                </>
            )}
        </div>
    );
}
