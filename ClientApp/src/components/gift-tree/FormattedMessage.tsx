// Mensaje del regalo con formato básico, sin HTML (A4): **negrita**, *cursiva*, __subrayado__, líneas «- » como lista y
// «> » como cita. Solo los enlaces de clips de Twitch y Kick se vuelven enlace; cualquier otra dirección queda como texto.
import type { ReactNode } from 'react';

const CLIP_RX = /^https:\/\/(?:clips\.twitch\.tv\/[\w-]+|(?:www\.)?twitch\.tv\/[\w]+\/clip\/[\w-]+|(?:www\.)?kick\.com\/[\w-]+(?:\/clips\/[\w-]+|\?clip=[\w-]+))\/?$/i;
const URL_RX = /(https?:\/\/[^\s<>"']+)/g;

/** El enlace es un clip de Twitch o Kick (lo único que se muestra como enlace). */
export const isClipUrl = (url: string) => CLIP_RX.test(url);

function inline(text: string, key: string): ReactNode[] {
    const out: ReactNode[] = [];
    // primero enlaces, después marcas dentro de cada trozo de texto
    text.split(URL_RX).forEach((part, i) => {
        if (i % 2 === 1) {
            out.push(isClipUrl(part)
                ? <a key={`${key}u${i}`} href={part} target="_blank" rel="noopener noreferrer nofollow" className="underline text-pub-accent-hi break-all">{part}</a>
                : <span key={`${key}u${i}`} className="break-all">{part}</span>);
            return;
        }
        const re = /(\*\*[^*\n]+\*\*|__[^_\n]+__|\*[^*\n]+\*)/g;
        part.split(re).forEach((seg, j) => {
            if (!seg) return;
            const k = `${key}s${i}_${j}`;
            if (seg.startsWith('**') && seg.endsWith('**') && seg.length > 4) out.push(<strong key={k}>{seg.slice(2, -2)}</strong>);
            else if (seg.startsWith('__') && seg.endsWith('__') && seg.length > 4) out.push(<u key={k}>{seg.slice(2, -2)}</u>);
            else if (seg.startsWith('*') && seg.endsWith('*') && seg.length > 2) out.push(<em key={k}>{seg.slice(1, -1)}</em>);
            else out.push(<span key={k}>{seg}</span>);
        });
    });
    return out;
}

export default function FormattedMessage({ text, className }: { text: string; className?: string }) {
    const lines = text.split('\n');
    const blocks: ReactNode[] = [];
    let list: string[] = [];
    const flush = (k: number) => {
        if (list.length) blocks.push(<ul key={`l${k}`} className="list-disc pl-5 space-y-0.5">{list.map((l, i) => <li key={i}>{inline(l, `l${k}_${i}`)}</li>)}</ul>);
        list = [];
    };
    lines.forEach((line, i) => {
        if (/^\s*[-•]\s+/.test(line)) { list.push(line.replace(/^\s*[-•]\s+/, '')); return; }
        flush(i);
        if (/^\s*>\s?/.test(line)) blocks.push(<blockquote key={i} className="border-l-2 border-pub-accent/60 pl-3 text-ds-soft italic">{inline(line.replace(/^\s*>\s?/, ''), `q${i}`)}</blockquote>);
        else if (line.trim() === '') blocks.push(<div key={i} className="h-2" />);
        else blocks.push(<p key={i}>{inline(line, `p${i}`)}</p>);
    });
    flush(lines.length);
    return <div className={`space-y-1 break-words ${className ?? ''}`}>{blocks}</div>;
}
