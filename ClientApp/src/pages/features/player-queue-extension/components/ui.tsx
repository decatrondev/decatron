import type { ReactNode } from 'react';
import { AlertTriangle, CheckCircle2, Info, XCircle } from 'lucide-react';

/** Aviso en línea (verde, ámbar, rojo o neutro), igual que en los otros paneles. */
export function Notice({ tone, children }: { tone: 'warn' | 'ok' | 'danger' | 'info'; children: ReactNode }) {
    const cls = tone === 'ok' ? 'border-ds-ok/40 bg-ds-ok/10 text-ds-ok'
        : tone === 'danger' ? 'border-ds-danger/40 bg-ds-danger/10 text-ds-danger'
            : tone === 'warn' ? 'border-ds-warn/40 bg-ds-warn/10 text-ds-warn'
                : 'border-ds-border bg-ds-bg text-ds-soft';
    const Icon = tone === 'ok' ? CheckCircle2 : tone === 'danger' ? XCircle : tone === 'warn' ? AlertTriangle : Info;
    return (
        <div className={`flex items-start gap-3 p-4 rounded-lg border text-sm 3xl:text-base ${cls}`}>
            <Icon className="w-5 h-5 shrink-0 mt-0.5" />
            <div className="min-w-0 space-y-1">{children}</div>
        </div>
    );
}

/** Ícono chico de plataforma (texto, sin logos de colores). */
export function PlatformTag({ platform }: { platform: 'twitch' | 'kick' }) {
    return (
        <span className="inline-flex items-center px-1.5 py-0.5 rounded text-[10px] 3xl:text-xs font-bold uppercase border border-ds-border text-ds-soft">
            {platform === 'kick' ? 'Kick' : 'Twitch'}
        </span>
    );
}

/** Fila de dos columnas que se apila en pantallas chicas. */
export function Grid2({ children }: { children: ReactNode }) {
    return <div className="grid grid-cols-1 md:grid-cols-2 gap-4 3xl:gap-6">{children}</div>;
}
