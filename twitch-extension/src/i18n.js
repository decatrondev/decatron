// Textos de la extensión. Idioma: el que Twitch manda en la URL (?language=es); todo lo que no es español se ve en inglés.
window.DECATRON_TEXTS = {
  es: {
    title: 'Sonidos', search: 'Buscar un sonido', loading: 'Cargando…', error: 'No se pudieron cargar los sonidos.', retry: 'Reintentar',
    noModules: 'Este canal todavía no tiene sonidos aquí.', empty: 'Todavía no hay sonidos para pedir.', noResults: 'Ningún sonido coincide.',
    off: 'Los sonidos están apagados ahora.', paused: 'La cola está en pausa: lo que pidas sonará después.', bits: '{n} Bits', useBits: 'Usar {bits}: {name}',
    payRetry: 'Tus Bits llegaron. Conectando con el canal…', payLater: 'Tus Bits llegaron, pero no hay conexión. Se intentará de nuevo cuando vuelvas a abrir el canal.',
    payFailed: 'Tus Bits se usaron, pero el sonido no pudo salir. Avísale al canal o escribe a support@decatron.net.',
    listen: 'Escuchar {name}', stop: 'Detener {name}', unmute: 'Activar el sonido', mute: 'Silenciar', volume: 'Volumen',
    muted: 'Activa el sonido arriba para escuchar.', playError: 'No se pudo reproducir.',
    ask: 'Pedir', asking: 'Pidiendo…', wait: '{time}', by: 'de {name}',
    reward: 'Canjea «{title}»', cost_one: '{n} punto', cost: '{n} puntos', command: 'Escribe {command} en el chat',
    role_followers: 'seguidores', role_subs: 'suscriptores', role_vip: 'VIP', role_mods: 'moderadores', only: 'Desde {role}',
    login: 'Inicia sesión en Twitch para pedir sonidos.', share: 'Para pedir sonidos, el canal necesita saber quién eres.', shareButton: 'Compartir mi identidad',
    played: '¡Listo! «{name}» va a sonar.',
    r_identity_required: 'Comparte tu identidad para pedir sonidos.', r_off: 'Los sonidos están apagados ahora.', r_system_off: 'Los sonidos están apagados ahora.',
    r_not_available: 'Este sonido ya no está disponible.', r_disabled: 'Este sonido ya no está disponible.', r_no_file: 'Este sonido ya no está disponible.',
    r_no_button: 'Este sonido ya no está disponible.', r_banned: 'No puedes pedir sonidos en este canal.', r_role: 'Este sonido es para otro grupo del canal.',
    r_role_unknown: 'No pudimos comprobar tu rol en el canal.', r_cooldown: 'Este sonido acaba de sonar. Espera un momento.',
    r_user_cooldown: 'Ya lo pediste hace poco. Espera un momento.', r_limit: 'Este sonido llegó a su máximo en este directo.',
    r_paused: 'La cola está en pausa. No se usaron Bits.', r_no_overlay: 'El canal no tiene los sonidos conectados ahora. No se usaron Bits.',
    r_price: 'El precio cambió. No se usaron Bits: revisa el nuevo.', r_rate: 'Vas muy rápido. Espera un minuto.', r_failed: 'No se pudo pedir. Prueba de nuevo.',
    madeWith: 'Hecho con Decatron',
    configTitle: 'La extensión se configura en Decatron',
    configBody: 'Entra a tu panel de Decatron, abre Sound Alerts y elige qué sonidos se ven aquí y cuáles se piden gratis o con Bits. No hay nada que guardar en esta pantalla.',
  },
  en: {
    title: 'Sounds', search: 'Search for a sound', loading: 'Loading…', error: 'The sounds could not be loaded.', retry: 'Try again',
    noModules: 'This channel has no sounds here yet.', empty: 'There are no sounds to request yet.', noResults: 'No sound matches.',
    off: 'Sounds are off right now.', paused: 'The queue is paused: your request will play later.', bits: '{n} Bits', useBits: 'Use {bits}: {name}',
    payRetry: 'Your Bits arrived. Connecting to the channel…', payLater: 'Your Bits arrived, but there is no connection. It will be tried again when you reopen the channel.',
    payFailed: 'Your Bits were used, but the sound could not play. Tell the channel or write to support@decatron.net.',
    listen: 'Listen to {name}', stop: 'Stop {name}', unmute: 'Turn sound on', mute: 'Mute', volume: 'Volume',
    muted: 'Turn the sound on above to listen.', playError: 'It could not be played.',
    ask: 'Request', asking: 'Requesting…', wait: '{time}', by: 'by {name}',
    reward: 'Redeem “{title}”', cost_one: '{n} point', cost: '{n} points', command: 'Type {command} in chat',
    role_followers: 'followers', role_subs: 'subscribers', role_vip: 'VIPs', role_mods: 'moderators', only: 'For {role} and up',
    login: 'Log in to Twitch to request sounds.', share: 'To request sounds, the channel needs to know who you are.', shareButton: 'Share my identity',
    played: 'Done! “{name}” will play.',
    r_identity_required: 'Share your identity to request sounds.', r_off: 'Sounds are off right now.', r_system_off: 'Sounds are off right now.',
    r_not_available: 'This sound is no longer available.', r_disabled: 'This sound is no longer available.', r_no_file: 'This sound is no longer available.',
    r_no_button: 'This sound is no longer available.', r_banned: 'You cannot request sounds in this channel.', r_role: 'This sound is for another group in the channel.',
    r_role_unknown: 'We could not check your role in the channel.', r_cooldown: 'This sound just played. Wait a moment.',
    r_user_cooldown: 'You requested it a moment ago. Wait a bit.', r_limit: 'This sound reached its limit for this stream.',
    r_paused: 'The queue is paused. No Bits were used.', r_no_overlay: 'The channel does not have its sounds connected right now. No Bits were used.',
    r_price: 'The price changed. No Bits were used: check the new one.', r_rate: 'You are going too fast. Wait a minute.', r_failed: 'The request failed. Try again.',
    madeWith: 'Made with Decatron',
    configTitle: 'This extension is set up in Decatron',
    configBody: 'Open your Decatron dashboard, go to Sound Alerts and choose which sounds appear here and which ones are requested for free or with Bits. There is nothing to save on this screen.',
  },
};

window.decatronTranslator = function () {
  const asked = new URLSearchParams(window.location.search).get('language') || 'en';
  const lang = asked.toLowerCase().startsWith('es') ? 'es' : 'en';
  document.documentElement.lang = lang;
  const texts = window.DECATRON_TEXTS[lang];
  return {
    lang,
    has: key => key in texts,
    t: (key, values) => (texts[key] || key).replace(/\{(\w+)\}/g, (_, name) => String((values || {})[name] ?? '')),
  };
};
