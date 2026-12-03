// URLs por idioma de las páginas públicas indexables (SEO).
//   español → /supporters         inglés → /en/supporters
// El prefijo /en se resuelve UNA vez al cargar: es el `basename` del router, así todos los <Link to="/x">
// de la app lo respetan sin tocarlos. Cambiar de idioma en una de estas páginas recarga hacia la URL
// del otro idioma (ver LanguageContext). Solo decatron.net: los hosts de tenants/plataforma no lo usan.
import paths from './paths.json';

export const SITE_ORIGIN = 'https://decatron.net';
export const EN_PREFIX = '/en';

const onSiteHost = () => {
    const h = window.location.hostname;
    return !(h === 'decatron.top' || h.endsWith('.decatron.top'));
};

export function urlLangBase(pathname: string = window.location.pathname): '' | '/en' {
    if (!onSiteHost()) return '';
    return pathname === EN_PREFIX || pathname.startsWith(EN_PREFIX + '/') ? EN_PREFIX : '';
}

/** Prefijo de la URL con la que se cargó la página ('' o '/en'). Fijo mientras la página vive. */
export const URL_BASE: '' | '/en' = urlLangBase();
/** Idioma impuesto por la URL (/en → 'en'); null = el que elija el usuario. */
export const URL_LANG: 'en' | null = URL_BASE ? 'en' : null;

export function stripLang(pathname: string): string {
    const p = pathname === EN_PREFIX ? '/' : pathname.startsWith(EN_PREFIX + '/') ? pathname.slice(EN_PREFIX.length) : pathname;
    return p.length > 1 ? p.replace(/\/+$/, '') : p;
}

export function withLang(path: string, lang: string): string {
    if (lang !== 'en') return path || '/';
    return path === '/' ? `${EN_PREFIX}/` : `${EN_PREFIX}${path}`;
}

const SEO_PATHS = new Set<string>(paths);
/** ¿Esta ruta (sin prefijo de idioma) existe en las dos versiones? */
export const isSeoPath = (path: string) => SEO_PATHS.has(stripLang(path));

/**
 * La URL en español de una página que también existe en inglés es siempre español: no se adivina el idioma
 * por el navegador (Googlebot renderiza como en-US y vería otro idioma que el HTML que se le sirvió).
 * Solo una elección explícita del visitante (idioma guardado o de su cuenta) la cambia.
 */
export const SPANISH_URL_PINNED: boolean = !URL_BASE && isSeoPath(window.location.pathname);
