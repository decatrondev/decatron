import { useTranslation } from 'react-i18next';
import type { Problem } from '../pack/check';
import { readable } from '../pack/versions';
import { Notice, muted } from './ui';

/** Lo que encontró la revisión, en palabras: qué mod, con cuál choca y qué hacer. */
export default function PackProblems({ problems, saved }: { problems: Problem[]; /** Ya subido: aquí no se pueden quitar mods. */ saved?: boolean }) {
    const { t } = useTranslation('series');
    const range = (r?: string | null) => {
        if (!r) return '';
        const x = readable(r.split(' / ')[0]);
        return x.kind === 'raw' ? r : t(`pack.range.${x.kind}`, { a: x.a, b: x.b });
    };
    const text = (p: Problem) => t(`pack.problem.${p.code}`, { mod: p.mod, other: p.code === 'loader' ? t(`loaders.${p.other}`) : p.other ?? '', need: range(p.need), has: p.has ?? '', context: p.need ? 'need' : undefined });
    const block = problems.filter(p => p.level === 'block'), warn = problems.filter(p => p.level === 'warn');
    const list = (x: Problem[]) => <ul className="list-disc pl-5 mt-2 space-y-1.5 break-words">{x.map((p, i) => <li key={i}>{text(p)}</li>)}</ul>;
    return (
        <>
            {block.length > 0 && <Notice tone="danger"><p className="font-bold">{t('pack.blockTitle', { count: block.length })}</p><p>{t(saved ? 'pack.blockSaved' : 'pack.blockBody')}</p>{list(block)}</Notice>}
            {warn.length > 0 && (
                <details className="border border-ds-border rounded-lg p-3" open={block.length === 0 && warn.length <= 5}>
                    <summary className="cursor-pointer font-bold text-sm 3xl:text-base text-ds-warn">{t('pack.warnTitle', { count: warn.length })}</summary>
                    <div className={muted}><p className="mt-2">{t('pack.warnBody')}</p>{list(warn)}</div>
                </details>
            )}
        </>
    );
}
