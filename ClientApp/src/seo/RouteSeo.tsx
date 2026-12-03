import { useEffect } from 'react';
import { useLocation } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { DOC_PAGES } from '../pages/docs/registry';
import { SITE_ORIGIN, URL_BASE, isSeoPath, stripLang, withLang } from './site';

// Etiquetas del <head> de cada página pública indexable: título, descripción, canonical, hreflang es/en,
// Open Graph, Twitter y datos estructurados. Un solo lugar para todas las rutas de paths.json; el texto sale
// de seo.json (portada, supporters, integraciones) o de docs.json → pages.<id> (documentación).
// No toca las demás rutas: ellas siguen poniendo su propio título.

interface Meta { title: string; description: string; home?: boolean }
type T = (key: string, opts?: Record<string, unknown>) => string;

function resolveMeta(path: string, t: T): Meta | null {
    if (path === '/') return { title: t('seo:home.title'), description: t('seo:home.description'), home: true };
    if (path === '/supporters') return { title: t('seo:supporters.title'), description: t('seo:supporters.description') };
    if (path === '/integraciones') return { title: t('seo:integrations.title'), description: t('seo:integrations.description') };
    if (path === '/docs' || path.startsWith('/docs/')) {
        const rel = path === '/docs' ? '' : path.slice('/docs/'.length);
        const page = DOC_PAGES.find(p => p.scopes.includes('public') && p.path === rel);
        if (!page) return null;
        const name = t(`docs:pages.${page.id}.title`);
        let description = t(`docs:pages.${page.id}.description`);
        const suffix = t('seo:docs.descriptionSuffix');
        if (description.length < 90) description = `${description}. ${suffix}`;
        return { title: rel ? t('seo:docs.titleTemplate', { name }) : t('seo:docs.homeTitle'), description };
    }
    return null;
}

const original = new Map<string, string>();
function setMeta(attr: 'name' | 'property', key: string, value: string) {
    let el = document.head.querySelector<HTMLMetaElement>(`meta[${attr}="${key}"]`);
    if (!el) { el = document.createElement('meta'); el.setAttribute(attr, key); document.head.appendChild(el); }
    const id = `${attr}:${key}`;
    if (!original.has(id)) original.set(id, el.getAttribute('content') ?? '');
    el.setAttribute('content', value);
}
function addLink(rel: string, href: string, hreflang?: string) {
    const el = document.createElement('link');
    el.rel = rel; el.href = href; el.dataset.seo = '1';
    if (hreflang) el.hreflang = hreflang;
    document.head.appendChild(el);
}

export default function RouteSeo() {
    const { pathname } = useLocation();
    const { t, i18n, ready } = useTranslation(['seo', 'docs']);
    const path = stripLang(pathname);
    // El idioma de las etiquetas (canonical, hreflang, og:locale) es el de la URL, nunca el que adivine la interfaz
    const lang = URL_BASE ? 'en' : 'es';
    const textLang = i18n.language?.startsWith('en') ? 'en' : 'es';
    const enabled = isSeoPath(path);

    useEffect(() => {
        if (!enabled || !ready) return;
        const meta = resolveMeta(path, t as unknown as T);
        // Si el texto aún no cargó, t() devuelve la clave: no se publica una etiqueta con la clave cruda.
        if (!meta || /^(seo|docs):/.test(meta.title) || /^(seo|docs):/.test(meta.description)) return;

        // El HTML prerenderizado ya trae estas etiquetas: se reemplazan, nunca se duplican
        document.head.querySelectorAll('[data-seo]').forEach(n => n.remove());
        const prevTitle = document.title;
        document.title = meta.title;
        const canonical = `${SITE_ORIGIN}${withLang(path, lang)}`;
        setMeta('name', 'description', meta.description);
        setMeta('property', 'og:title', meta.title);
        setMeta('property', 'og:description', meta.description);
        setMeta('property', 'og:url', canonical);
        setMeta('property', 'og:locale', lang === 'en' ? 'en_US' : 'es_ES');
        setMeta('name', 'twitter:title', meta.title);
        setMeta('name', 'twitter:description', meta.description);
        addLink('canonical', canonical);
        addLink('alternate', `${SITE_ORIGIN}${withLang(path, 'es')}`, 'es');
        addLink('alternate', `${SITE_ORIGIN}${withLang(path, 'en')}`, 'en');
        addLink('alternate', `${SITE_ORIGIN}${withLang(path, 'es')}`, 'x-default');

        let ld: HTMLScriptElement | undefined;
        if (meta.home) {
            ld = document.createElement('script');
            ld.type = 'application/ld+json';
            ld.dataset.seo = '1';
            ld.textContent = JSON.stringify([
                { '@context': 'https://schema.org', '@type': 'Organization', name: 'Decatron', url: SITE_ORIGIN, logo: `${SITE_ORIGIN}/apple-touch-icon.png` },
                { '@context': 'https://schema.org', '@type': 'WebSite', name: 'Decatron', url: SITE_ORIGIN, inLanguage: textLang },
                { '@context': 'https://schema.org', '@type': 'SoftwareApplication', name: 'Decatron', applicationCategory: 'MultimediaApplication', operatingSystem: 'Web', url: SITE_ORIGIN, description: meta.description, inLanguage: textLang },
            ]);
            document.head.appendChild(ld);
        }

        return () => {
            document.head.querySelectorAll('[data-seo]').forEach(n => n.remove());
            original.forEach((v, id) => {
                const [attr, key] = [id.slice(0, id.indexOf(':')), id.slice(id.indexOf(':') + 1)];
                document.head.querySelector(`meta[${attr}="${key}"]`)?.setAttribute('content', v);
            });
            document.title = prevTitle;
        };
    }, [enabled, ready, path, lang, textLang, t]);

    return null;
}
