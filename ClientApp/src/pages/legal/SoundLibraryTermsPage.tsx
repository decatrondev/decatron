import { Link } from 'react-router-dom';
import { SOUND_LIBRARY_TERMS } from './soundLibraryTerms';
import { TWITCH_EXTENSION_PRIVACY } from './twitchExtensionPrivacy';
import type { TermsDoc } from './soundLibraryTerms';

// Términos de la biblioteca de sonidos: /terminos-biblioteca (español, manda) y /sound-library-terms (inglés).
// Una ruta por idioma: el índice lateral de LegalLayout se rearma al cambiar de ruta.
export default function SoundLibraryTermsPage({ lang }: { lang: 'es' | 'en' }) {
    return <LegalDoc lang={lang} doc={SOUND_LIBRARY_TERMS[lang]} other={lang === 'es'
        ? { to: '/sound-library-terms', label: 'Read in English' }
        : { to: '/terminos-biblioteca', label: 'Leer en español (versión que manda)' }} />;
}

// Extensión oficial de Twitch: /privacidad-extension y /extension-privacy (la que se pone en la consola de Twitch)
export function TwitchExtensionPrivacyPage({ lang }: { lang: 'es' | 'en' }) {
    return <LegalDoc lang={lang} doc={TWITCH_EXTENSION_PRIVACY[lang]} other={lang === 'es'
        ? { to: '/extension-privacy', label: 'Read in English' }
        : { to: '/privacidad-extension', label: 'Leer en español' }} />;
}

function LegalDoc({ lang, doc, other }: { lang: 'es' | 'en'; doc: TermsDoc; other: { to: string; label: string } }) {
    const h2 = 'text-xl font-bold tracking-tight text-[#12151c] dark:text-white mb-3';

    return (
        <article className="max-w-3xl 3xl:max-w-4xl" lang={lang}>
            <header className="mb-10 pb-8 border-b border-[#dfe3ea] dark:border-pub-border">
                <h1 className="text-3xl md:text-5xl font-black tracking-tight text-[#12151c] dark:text-white">{doc.title}</h1>
                <p className="mt-3 text-[#5b6475] dark:text-[#8b93a3]">{doc.subtitle}</p>
                <div className="mt-3 flex flex-wrap items-center gap-x-4 gap-y-1">
                    <p className="font-mono text-xs text-[#5b6475] dark:text-[#8b93a3]">{doc.updated}</p>
                    <Link to={other.to} className="text-xs font-semibold text-[#2f5fc6] dark:text-pub-accent-hi hover:underline">{other.label}</Link>
                </div>
            </header>

            <div className="space-y-10 text-[15px] 3xl:text-base leading-relaxed text-[#475569] dark:text-[#b4bccb]">
                <section className="space-y-3">
                    {doc.intro.map((p, i) => <p key={i}>{p}</p>)}
                </section>
                {doc.sections.map(s => (
                    <section key={s.id}>
                        <h2 id={s.id} className={h2}>{s.title}</h2>
                        {s.paragraphs?.map((p, i) => <p key={i} className="mb-3">{p}</p>)}
                        {s.items && (
                            <ul className="list-disc list-outside space-y-2 ml-5 mb-3">
                                {s.items.map((it, i) => <li key={i}>{it}</li>)}
                            </ul>
                        )}
                        {s.after?.map((p, i) => <p key={i} className="mt-3">{p}</p>)}
                    </section>
                ))}
            </div>
        </article>
    );
}
