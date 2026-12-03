import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';
import HttpBackend from 'i18next-http-backend';
import { SUPPORTED_LANGUAGE_CODES, DEFAULT_LANGUAGE } from './languages';
import { URL_LANG, SPANISH_URL_PINNED } from '../seo/site';

// Lo inyecta vite.config.ts en cada build.
declare const __BUILD_ID__: string;

// Re-export for backward compatibility
export const SUPPORTED_LANGUAGES = SUPPORTED_LANGUAGE_CODES;
export type SupportedLanguage = string;

// Detectar idioma inicial de localStorage o navegador
const getInitialLng = (): string => {
  // /en/... fija el inglés; el resto sigue la preferencia del usuario (ver seo/site.ts)
  if (URL_LANG) return URL_LANG;
  const last = localStorage.getItem('lastLanguage');
  if (last && SUPPORTED_LANGUAGE_CODES.includes(last)) return last;
  if (SPANISH_URL_PINNED) return DEFAULT_LANGUAGE;
  const browser = navigator.language.split('-')[0];
  return SUPPORTED_LANGUAGE_CODES.includes(browser) ? browser : DEFAULT_LANGUAGE;
};

// Initialize i18next
i18n
  .use(HttpBackend)
  .use(initReactI18next)
  .init({
    fallbackLng: DEFAULT_LANGUAGE,
    supportedLngs: SUPPORTED_LANGUAGE_CODES,

    // Usar idioma guardado en localStorage para arrancar inmediato
    lng: getInitialLng(),

    // Namespaces (translation files)
    ns: ['common', 'settings', 'layout', 'dashboard', 'overlays', 'commands', 'analytics', 'login', 'landing', 'supporters', 'tips', 'features', 'spirits', 'games', 'emotes', 'docs', 'moderation', 'multiview', 'platform', 'seo'],
    defaultNS: 'common',

    // Backend options for loading translations
    backend: {
      // El ?v= cambia en cada build, asi que un navegador nunca se queda pegado a
      // una copia vieja de las traducciones (y no hace falta pedir Ctrl+Shift+R).
      loadPath: `/locales/{{lng}}/{{ns}}.json?v=${__BUILD_ID__}`,
    },

    // Interpolation options
    interpolation: {
      escapeValue: false, // React already escapes values
    },

    // React options
    react: {
      useSuspense: false, // Set to false to avoid loading states
    },

    // Debug mode
    debug: false,
  });

// <html lang> siempre igual al idioma de la interfaz (lectores de pantalla, traductor del navegador, buscadores)
const syncHtmlLang = (lng: string) => { document.documentElement.lang = lng?.split('-')[0] || DEFAULT_LANGUAGE; };
i18n.on('languageChanged', syncHtmlLang);
syncHtmlLang(getInitialLng());

export default i18n;
