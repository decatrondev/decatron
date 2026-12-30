import { useEffect, useRef, type ReactNode } from 'react';
import { Modal } from '../../../components/ds';

/** Ventana sobre la página: se cierra con Escape o pulsando fuera. */
export default function Dialog({ title, onClose, actions, wide, children }: { title: string; onClose: () => void; actions?: ReactNode; wide?: boolean; children: ReactNode }) {
    const close = useRef(onClose);
    close.current = onClose;
    useEffect(() => {
        const key = (e: KeyboardEvent) => { if (e.key === 'Escape') close.current(); };
        window.addEventListener('keydown', key);
        return () => window.removeEventListener('keydown', key);
    }, []);
    return (
        <div className="!m-0 fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/60" onMouseDown={e => { if (e.target === e.currentTarget) onClose(); }}>
            <div className={`max-h-full overflow-y-auto w-full ${wide ? 'max-w-3xl' : 'max-w-lg'}`}><Modal title={title} onClose={onClose} actions={actions} size={wide ? 'xl' : 'md'}>{children}</Modal></div>
        </div>
    );
}
