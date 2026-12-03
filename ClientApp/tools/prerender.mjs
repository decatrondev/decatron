// Prerender de las páginas públicas indexables (SEO). Corre después de `vite build`.
//
//   node tools/prerender.mjs [carpeta_dist]
//
// Abre cada ruta de src/seo/paths.json en Chromium (en español y en /en), espera a que la app dibuje
// la página y guarda el HTML resultante en dist/_seo/. nginx (solo decatron.net) entrega ese HTML a
// quien pida la URL; la app arranca encima y lo reemplaza, así que el usuario no nota diferencia.
// Un rastreador que no ejecuta JavaScript (Seobility, Bing, vistas previas) ve el contenido real.
//
// También escribe sitemap.xml con los pares es/en (hreflang).
//
// Nunca rompe el build: si falta Chromium o una página falla, avisa y sigue; esa ruta queda servida
// por el index.html de siempre. Variables: PRERENDER_ONLY=/docs/faq (una ruta), PRERENDER_SKIP=1.
import { createRequire } from 'module';
import { createServer } from 'http';
import { readFileSync, writeFileSync, mkdirSync, existsSync, readdirSync, statSync, rmSync } from 'fs';
import { dirname, join, extname, resolve } from 'path';
import { homedir } from 'os';
import { fileURLToPath } from 'url';

const here = dirname(fileURLToPath(import.meta.url));
const root = resolve(here, '..');
const dist = resolve(process.argv[2] || join(root, 'dist'));
const ORIGIN = 'https://decatron.net';
const LIVE_API = ORIGIN; // las páginas piden /api/...: se resuelven contra el sitio en producción (solo GET públicos)
const paths = JSON.parse(readFileSync(join(root, 'src/seo/paths.json'), 'utf8'));
// Públicas sin versión en inglés (todavía): solo español, sin prerender.
const SPANISH_ONLY = ['/translate', '/sprites', '/emotes/global', '/convocatorias/fortnite-streamers', '/docs/convocatorias', '/terminos', '/privacidad', '/devoluciones', '/libro-reclamaciones'];

const urlFor = (p, lang) => (lang === 'en' ? (p === '/' ? '/en/' : `/en${p}`) : p);
const outFor = (p, lang) => join(dist, '_seo', lang === 'en' ? 'en' : '', p === '/' ? '' : p, 'index.html');

function writeSitemap() {
    const alt = (p) => `    <xhtml:link rel="alternate" hreflang="es" href="${ORIGIN}${p === '/' ? '/' : p}"/>\n` +
        `    <xhtml:link rel="alternate" hreflang="en" href="${ORIGIN}${urlFor(p, 'en')}"/>\n` +
        `    <xhtml:link rel="alternate" hreflang="x-default" href="${ORIGIN}${p === '/' ? '/' : p}"/>\n`;
    let x = '<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:xhtml="http://www.w3.org/1999/xhtml">\n';
    for (const p of paths) for (const lang of ['es', 'en']) x += `  <url>\n    <loc>${ORIGIN}${urlFor(p, lang)}</loc>\n${alt(p)}  </url>\n`;
    for (const p of SPANISH_ONLY) x += `  <url><loc>${ORIGIN}${p}</loc></url>\n`;
    x += '</urlset>\n';
    writeFileSync(join(dist, 'sitemap.xml'), x);
    const pub = join(root, 'public/sitemap.xml');
    if (existsSync(dirname(pub))) writeFileSync(pub, x);
    console.log(`[prerender] sitemap.xml: ${paths.length * 2 + SPANISH_ONLY.length} URL`);
}

async function main() {
    if (process.env.PRERENDER_SKIP) { console.log('[prerender] omitido (PRERENDER_SKIP)'); return; }
    if (!existsSync(join(dist, 'index.html'))) throw new Error(`no hay ${dist}/index.html: corre vite build primero`);
    writeSitemap();

    // Playwright y Chromium: el de la extensión (ver .dev/tools/public_shots.mjs)
    const require = createRequire('/var/www/html/decatron-extension/package.json');
    const { chromium } = require('playwright-core');
    const cache = `${homedir()}/.cache/ms-playwright`;
    const d = readdirSync(cache).find(n => n.startsWith('chromium_headless_shell'));
    const sub = readdirSync(`${cache}/${d}`).find(n => n.startsWith('chrome-headless-shell'));
    const exe = `${cache}/${d}/${sub}/chrome-headless-shell`;

    // Servidor estático local con respaldo a index.html (como nginx)
    const mime = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.json': 'application/json', '.png': 'image/png', '.jpg': 'image/jpeg', '.svg': 'image/svg+xml', '.webp': 'image/webp', '.woff2': 'font/woff2', '.ico': 'image/x-icon', '.txt': 'text/plain', '.xml': 'text/xml' };
    const server = createServer((req, res) => {
        const u = decodeURIComponent((req.url || '/').split('?')[0]);
        let f = join(dist, u);
        if (!f.startsWith(dist) || !existsSync(f) || statSync(f).isDirectory() || u.startsWith('/_seo/')) f = join(dist, 'index.html');
        res.writeHead(200, { 'Content-Type': mime[extname(f)] || 'application/octet-stream' });
        res.end(readFileSync(f));
    });
    await new Promise(r => server.listen(0, '127.0.0.1', r));
    const base = `http://127.0.0.1:${server.address().port}`;

    const only = process.env.PRERENDER_ONLY;
    const jobs = [];
    for (const p of paths) if (!only || p === only) for (const lang of ['es', 'en']) jobs.push({ p, lang });
    rmSync(join(dist, '_seo'), { recursive: true, force: true });

    const browser = await chromium.launch({ executablePath: exe });
    let ok = 0; const bad = [];
    const run = async ({ p, lang }) => {
        const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: lang === 'en' ? 'en-US' : 'es-PE' });
        // El visitante de /x es español aunque Chromium use otro idioma; /en/x lo fija la URL
        await ctx.addInitScript((l) => { try { localStorage.setItem('lastLanguage', l); } catch {} }, lang);
        await ctx.route('**/*', async (route) => {
            const url = route.request().url();
            if (url.startsWith(base)) {
                const pathname = new URL(url).pathname;
                if (pathname.startsWith('/api/') || pathname.startsWith('/uploads/') || pathname.startsWith('/system-files/')) {
                    if (route.request().method() !== 'GET') return route.abort();
                    try {
                        const r = await fetch(LIVE_API + pathname + new URL(url).search, { headers: { accept: route.request().headers()['accept'] || '*/*' } });
                        return route.fulfill({ status: r.status, headers: { 'content-type': r.headers.get('content-type') || 'application/json' }, body: Buffer.from(await r.arrayBuffer()) });
                    } catch { return route.abort(); }
                }
                return route.continue();
            }
            return route.abort(); // anuncios, fuentes y analítica no hacen falta para el HTML
        });
        const page = await ctx.newPage();
        const errors = [];
        page.on('pageerror', e => errors.push(e.message));
        try {
            await page.goto(base + urlFor(p, lang), { waitUntil: 'domcontentloaded' });
            await page.waitForSelector('link[rel="canonical"][data-seo]', { state: 'attached', timeout: 20000 });
            await page.waitForLoadState('networkidle', { timeout: 8000 }).catch(() => {});
            await page.waitForTimeout(600);
            const info = await page.evaluate(() => {
                document.querySelectorAll('ins.adsbygoogle, iframe, [id^="google_ads"]').forEach(n => n.remove());
                document.documentElement.classList.remove('dark'); // lo reaplica el script inline de index.html según el visitante
                return {
                    h1: document.querySelectorAll('h1').length,
                    words: (document.getElementById('root')?.innerText || '').split(/\s+/).filter(Boolean).length,
                    keys: /\b(seo|docs|landing|common):[a-z]/i.test(document.getElementById('root')?.innerText || ''),
                };
            });
            if (info.words < 40) throw new Error(`poco contenido (${info.words} palabras)`);
            const warn = [];
            if (info.h1 !== 1) warn.push(`${info.h1} h1`);
            if (info.keys) warn.push('claves de traducción sin resolver');
            let html = '<!doctype html>\n' + await page.evaluate(() => document.documentElement.outerHTML);
            // La app inyecta un <style> de tokens al inicio del head: el charset debe quedar primero (dentro de los 1024 bytes)
            html = html.replace(/<meta charset="[^"]*">/i, '').replace(/<head>/i, '<head><meta charset="UTF-8">');
            const out = outFor(p, lang);
            mkdirSync(dirname(out), { recursive: true });
            writeFileSync(out, html);
            ok++;
            console.log(`[prerender] ${lang} ${p}  ${info.words} palabras${warn.length ? '  ⚠ ' + warn.join(', ') : ''}${errors.length ? '  js:' + errors[0].slice(0, 80) : ''}`);
        } catch (e) {
            bad.push(`${lang} ${p}: ${e.message.split('\n')[0]}`);
        } finally { await ctx.close(); }
    };
    const queue = [...jobs];
    await Promise.all(Array.from({ length: 4 }, async () => { for (let j; (j = queue.shift());) await run(j); }));
    await browser.close(); server.close();
    console.log(`[prerender] ${ok}/${jobs.length} páginas`);
    if (bad.length) console.log('[prerender] fallaron (se sirven con el index.html normal):\n  ' + bad.join('\n  '));
}

main().catch(e => { console.log(`[prerender] no se pudo prerenderizar: ${e.message}`); });
