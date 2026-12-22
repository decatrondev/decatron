// Tablero de sonidos: ver, buscar, escuchar antes (silenciado de base) y pedir.
// Todo lo que llega del servidor se escribe con textContent, nunca como HTML.
(function () {
  const API = 'https://decatron.net/api/twitch-extension';
  const MEDIA_ORIGIN = 'https://decatron.net/';
  const REFRESH_MS = 60000;
  const SEARCH_FROM = 6; // con pocos sonidos el buscador estorba

  const ext = window.Twitch && window.Twitch.ext;
  const { t, has, lang } = window.decatronTranslator();
  const app = document.getElementById('app');

  const PAY_RETRY_MS = [2000, 5000, 15000, 40000];
  const PAY_STUCK_MS = 120000; // si Twitch no avisa que se cerró su ventana, los botones vuelven solos

  const state = {
    channelId: null, products: null, // SKU → Bits que cobra Twitch; null = aquí no se pueden usar Bits
    paying: null, // { id, name, sku, pass } mientras la ventana de Twitch está abierta
    token: null, loggedIn: false, visible: true, status: 'loading', data: null, query: '',
    muted: true, volume: 0.5, playingId: null, asking: null, notice: null,
    waits: new Map(), // id del botón → hasta cuándo no se puede volver a pedir (ms)
    nextMedia: new Map(), // id del botón → qué archivo toca escuchar (un botón puede tener varios)
  };
  const audio = new Audio();
  audio.preload = 'none';
  let noticeTimer = null;
  let loading = false;

  function el(tag, props, ...children) {
    const node = document.createElement(tag);
    for (const [key, value] of Object.entries(props || {})) {
      if (value === null || value === undefined || value === false) continue;
      if (key === 'class') node.className = value;
      else if (key === 'text') node.textContent = value;
      else if (key.startsWith('on')) node.addEventListener(key.slice(2), value);
      else node.setAttribute(key, value === true ? '' : value);
    }
    node.append(...children.filter(Boolean));
    return node;
  }

  const SVG = 'http://www.w3.org/2000/svg';
  const ICONS = {
    play: 'M8 5v14l11-7z',
    stop: 'M6 6h12v12H6z',
    on: 'M3 9v6h4l5 5V4L7 9H3zm13.5 3a4.5 4.5 0 0 0-2.5-4v8a4.5 4.5 0 0 0 2.5-4zM14 3.2v2.1a7 7 0 0 1 0 13.4v2.1a9 9 0 0 0 0-17.6z',
    off: 'M3 9v6h4l5 5V4L7 9H3zm18.5.9-1.4-1.4L17.5 11l-2.6-2.5-1.4 1.4 2.6 2.6-2.6 2.6 1.4 1.4 2.6-2.6 2.6 2.6 1.4-1.4-2.6-2.6z',
  };
  function icon(name) {
    const svg = document.createElementNS(SVG, 'svg');
    svg.setAttribute('viewBox', '0 0 24 24');
    svg.setAttribute('aria-hidden', 'true');
    const path = document.createElementNS(SVG, 'path');
    path.setAttribute('d', ICONS[name]);
    svg.append(path);
    return svg;
  }

  // ---------- Partes fijas (no se rehacen al actualizar, para no perder el foco del buscador) ----------
  const muteButton = el('button', { type: 'button', class: 'icon-button', onclick: () => setMuted(!state.muted) });
  const volumeInput = el('input', {
    type: 'range', min: '0', max: '100', value: '0', 'aria-label': t('volume'), class: 'volume',
    oninput: event => {
      const value = Number(event.target.value) / 100;
      if (value > 0) state.volume = value;
      setMuted(value === 0);
    },
  });
  const searchInput = el('input', {
    type: 'search', class: 'search', placeholder: t('search'), 'aria-label': t('search'),
    oninput: event => { state.query = event.target.value; renderList(); },
  });
  const noticeBox = el('p', { class: 'notice', role: 'status', 'aria-live': 'polite', hidden: true });
  const banner = el('div', { class: 'banner', hidden: true });
  const list = el('ul', { class: 'list' });
  app.append(
    el('header', {}, el('h1', { text: t('title') }), el('div', { class: 'sound' }, muteButton, volumeInput)),
    searchInput, banner, list, noticeBox,
    el('footer', { text: t('madeWith') }),
  );

  function setMuted(muted) {
    state.muted = muted;
    audio.muted = muted;
    audio.volume = state.volume;
    if (muted) stopAudio();
    renderSound();
  }

  function renderSound() {
    muteButton.replaceChildren(icon(state.muted ? 'off' : 'on'));
    muteButton.setAttribute('aria-label', t(state.muted ? 'unmute' : 'mute'));
    muteButton.title = t(state.muted ? 'unmute' : 'mute');
    volumeInput.value = state.muted ? '0' : String(Math.round(state.volume * 100));
  }

  function notify(text, tone) {
    window.clearTimeout(noticeTimer);
    noticeBox.textContent = text;
    noticeBox.className = `notice ${tone || ''}`;
    noticeBox.hidden = false;
    noticeTimer = window.setTimeout(() => { noticeBox.hidden = true; }, 5000);
  }

  // ---------- Escuchar antes ----------
  function stopAudio() {
    audio.pause();
    if (state.playingId !== null) { state.playingId = null; renderList(); }
  }
  audio.addEventListener('ended', stopAudio);

  function listen(item) {
    if (state.playingId === item.id) { stopAudio(); return; }
    if (state.muted) { notify(t('muted')); return; }
    const files = playable(item);
    const index = (state.nextMedia.get(item.id) || 0) % files.length;
    state.nextMedia.set(item.id, index + 1);
    audio.src = files[index].url;
    audio.muted = false;
    audio.volume = state.volume;
    state.playingId = item.id;
    renderList();
    audio.play().catch(error => {
      if (error && error.name === 'AbortError') return; // se eligió otro sonido antes de que empezara
      stopAudio();
      notify(t('playError'), 'bad');
    });
  }

  const playable = item => item.media.filter(m => (m.type === 'sound' || m.type === 'video') && m.url.startsWith(MEDIA_ORIGIN));

  // ---------- Pedir ----------
  function secondsLeft(item) {
    return Math.max(0, Math.ceil(((state.waits.get(item.id) || 0) - Date.now()) / 1000));
  }
  const clock = seconds => `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}`;

  async function request(path, options) {
    const headers = { 'x-extension-jwt': state.token };
    if (options && options.body) headers['content-type'] = 'application/json';
    const response = await fetch(API + path, { ...options, headers });
    if (response.status === 429) return { status: 429 };
    if (!response.ok) throw new Error(String(response.status));
    return { status: response.status, body: await response.json() };
  }

  function startWait(item) {
    const wait = Math.max(item.cooldownS || 0, item.userCooldownS || 0);
    if (wait > 0) state.waits.set(item.id, Date.now() + wait * 1000);
  }

  async function ask(item) {
    if (state.asking !== null || !state.token) return;
    state.asking = item.id;
    renderList();
    let reason = 'failed';
    try {
      const result = await request(`/sounds/${item.id}/play`, { method: 'POST' });
      reason = result.status === 429 ? 'rate' : result.body.played ? null : result.body.reason;
    } catch { /* queda «failed» */ }
    state.asking = null;
    if (reason === null) {
      startWait(item);
      notify(t('played', { name: item.name }), 'good');
    } else {
      notify(t(has(`r_${reason}`) ? `r_${reason}` : 'r_failed'), 'bad');
      if (reason === 'off' || reason === 'not_available') load();
    }
    renderList();
  }

  // ---------- Bits: primero se comprueba que va a sonar, después cobra Twitch y al final suena ----------
  const bitsWay = item => item.ways.find(way => way.kind === 'bits');
  // Solo con un producto de Twitch que cueste exactamente lo que dice el tablero
  const canUseBits = item => Boolean(bitsWay(item) && state.products && state.products.get(bitsWay(item).title) === bitsWay(item).cost);
  let stuckTimer = null;

  function loadProducts() {
    if (!ext || !ext.bits || !ext.features || !ext.features.isBitsEnabled) {
      if (state.products) { state.products = null; render(); }
      return;
    }
    ext.bits.getProducts().then(products => {
      state.products = new Map(products.filter(p => p.cost && p.cost.type === 'bits').map(p => [p.sku, Number(p.cost.amount)]));
      render();
    }).catch(() => { state.products = null; render(); });
  }

  function closePayment() {
    window.clearTimeout(stuckTimer);
    state.asking = null;
    renderList();
  }

  async function askWithBits(item) {
    if (state.asking !== null || !state.token) return;
    state.asking = item.id;
    renderList();
    let reason = 'failed';
    try {
      const result = await request(`/sounds/${item.id}/bits/check`, { method: 'POST' });
      if (result.status === 429) reason = 'rate';
      else if (!result.body.allowed) reason = result.body.reason;
      else if (result.body.sku !== bitsWay(item).title) reason = 'price'; // el streamer cambió el precio con el tablero abierto
      else {
        state.paying = { id: item.id, name: item.name, sku: result.body.sku, pass: result.body.pass };
        stuckTimer = window.setTimeout(closePayment, PAY_STUCK_MS);
        ext.bits.useBits(result.body.sku);
        return; // sigue en onTransactionComplete u onTransactionCancelled
      }
    } catch { /* queda «failed» */ }
    state.paying = null;
    closePayment();
    notify(t(has(`r_${reason}`) ? `r_${reason}` : 'r_failed'), 'bad');
    if (reason === 'off' || reason === 'not_available' || reason === 'price') load();
  }

  // Un pago que no se pudo entregar (sin conexión, pestaña cerrada) queda en el navegador y se reintenta al volver al canal
  const pendingKey = () => `decatron-bits-${state.channelId}`;
  function pendingPayments() {
    try { return JSON.parse(window.localStorage.getItem(pendingKey())) || []; } catch { return []; }
  }
  function savePending(payments) {
    try {
      if (payments.length) window.localStorage.setItem(pendingKey(), JSON.stringify(payments));
      else window.localStorage.removeItem(pendingKey());
    } catch { /* sin almacenamiento: quedan los reintentos de esta visita */ }
  }
  const forget = payment => savePending(pendingPayments().filter(p => p.receipt !== payment.receipt));

  async function deliver(payment, attempt) {
    let reason = 'failed';
    try {
      const result = await request('/sounds/bits/play', { method: 'POST', body: JSON.stringify({ pass: payment.pass, receipt: payment.receipt }) });
      if (result.status !== 429) reason = result.body.played ? null : result.body.reason;
    } catch { /* se reintenta: el servidor nunca hace sonar dos veces el mismo pago */ }
    if (reason === null) {
      forget(payment);
      const item = ((state.data && state.data.sounds && state.data.sounds.items) || []).find(i => i.id === payment.id);
      if (item) startWait(item);
      notify(t('played', { name: payment.name }), 'good');
      renderList();
    } else if (reason === 'failed' && attempt < PAY_RETRY_MS.length) {
      notify(t('payRetry'));
      window.setTimeout(() => deliver(payment, attempt + 1), PAY_RETRY_MS[attempt]);
    } else {
      if (reason !== 'failed') forget(payment);
      notify(t(reason === 'failed' ? 'payLater' : 'payFailed'), 'bad');
    }
  }

  function onPaid(transaction) {
    if (transaction.initiator !== 'current_user' || !state.paying) return; // Twitch también avisa de lo que pagan otros
    const { id, name, pass } = state.paying;
    const payment = { id, name, pass, receipt: transaction.transactionReceipt };
    state.paying = null;
    savePending([...pendingPayments(), payment]);
    closePayment();
    deliver(payment, 0);
  }

  // ---------- Dibujar ----------
  function wayText(way) {
    if (way.kind === 'reward') {
      const text = t('reward', { title: way.title || '' });
      return way.cost == null ? text : `${text} · ${t(way.cost === 1 ? 'cost_one' : 'cost', { n: way.cost.toLocaleString(lang) })}`;
    }
    const role = way.role && way.role !== 'everyone' ? t('only', { role: t(`role_${way.role}`) }) : '';
    if (way.kind === 'command') return t('command', { command: way.command }) + (role ? ` · ${role}` : '');
    return role; // gratis o con Bits: el botón ya lo dice
  }

  function thumbnail(item) {
    const box = el('span', { class: 'thumb', 'aria-hidden': 'true' });
    // Las imágenes de otros dominios no se pueden cargar dentro de Twitch
    if (item.imageUrl && item.imageUrl.startsWith(MEDIA_ORIGIN)) {
      const image = el('img', { src: item.imageUrl, alt: '', loading: 'lazy' });
      image.addEventListener('error', () => image.remove());
      box.append(image);
    }
    return box;
  }

  function renderItem(item) {
    const isPlaying = state.playingId === item.id;
    const free = item.ways.some(way => way.kind === 'free');
    const bits = !free && canUseBits(item) ? bitsWay(item) : null;
    const wait = secondsLeft(item);
    const thumb = thumbnail(item);
    if (playable(item).length > 0) {
      const label = t(isPlaying ? 'stop' : 'listen', { name: item.name });
      thumb.removeAttribute('aria-hidden');
      thumb.append(el('button', { type: 'button', class: 'listen', 'aria-label': label, title: label, onclick: () => listen(item) }, icon(isPlaying ? 'stop' : 'play')));
    }
    const info = el('div', { class: 'info' }, el('strong', { text: item.name }));
    if (item.author) info.append(el('small', { text: t('by', { name: item.author }) }));
    for (const way of item.ways) {
      if (way.kind === 'bits' && !bits) continue;
      const text = wayText(way);
      if (text) info.append(el('small', { text }));
    }
    const row = el('li', { class: isPlaying ? 'item playing' : 'item' }, thumb, info);
    if (free) {
      const sounds = state.data.sounds;
      row.append(el('button', {
        type: 'button', class: 'ask', 'data-wait': item.id, onclick: () => ask(item),
        disabled: wait > 0 || state.asking !== null || sounds.off || !state.data.viewer.identified,
        text: state.asking === item.id ? t('asking') : wait > 0 ? t('wait', { time: clock(wait) }) : t('ask'),
      }));
    }
    if (bits) {
      const sounds = state.data.sounds;
      const amount = t('bits', { n: bits.cost.toLocaleString(lang) });
      const needsIdentity = bits.role !== 'everyone' && !state.data.viewer.identified;
      row.append(el('button', {
        type: 'button', class: 'ask', 'data-wait': item.id, onclick: () => askWithBits(item),
        onmouseenter: () => ext.bits.showBitsBalance(),
        disabled: wait > 0 || state.asking !== null || sounds.off || !state.loggedIn || needsIdentity,
        'aria-label': wait > 0 ? null : t('useBits', { bits: amount, name: item.name }),
        text: state.asking === item.id ? '…' : wait > 0 ? t('wait', { time: clock(wait) }) : amount,
      }));
    }
    return row;
  }

  function renderBanner() {
    const parts = [];
    const sounds = state.data && state.data.sounds;
    if (sounds && sounds.off) parts.push(el('p', { text: t('off') }));
    else if (sounds && sounds.paused) parts.push(el('p', { text: t('paused') }));
    const items = sounds && !sounds.off ? sounds.items : [];
    const withBits = items.filter(canUseBits);
    const needsIdentity = items.some(item => item.ways.some(way => way.kind === 'free')) || withBits.some(item => bitsWay(item).role !== 'everyone');
    if (state.loggedIn ? needsIdentity && !state.data.viewer.identified : needsIdentity || withBits.length > 0) {
      parts.push(el('p', { text: t(state.loggedIn ? 'share' : 'login') }));
      if (state.loggedIn) parts.push(el('button', { type: 'button', class: 'share', text: t('shareButton'), onclick: () => ext.actions.requestIdShare() }));
    }
    banner.replaceChildren(...parts);
    banner.hidden = parts.length === 0;
  }

  function renderList() {
    // Lo que solo se pide con Bits no se muestra donde no se pueden usar (canal sin Bits, app antigua)
    const items = ((state.data && state.data.sounds && state.data.sounds.items) || []).filter(item => canUseBits(item) || item.ways.some(way => way.kind !== 'bits'));
    searchInput.hidden = items.length < SEARCH_FROM;
    const message = (text, button) => list.replaceChildren(el('li', { class: 'message' }, el('p', { text }), button));
    if (state.status === 'loading') { message(t('loading')); return; }
    if (state.status === 'error') { message(t('error'), el('button', { type: 'button', class: 'share', text: t('retry'), onclick: () => load() })); return; }
    if (!state.data.modules.includes('sounds')) { message(t('noModules')); return; }
    if (items.length === 0) { message(t('empty')); return; }
    const plain = text => text.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase();
    const query = searchInput.hidden ? '' : plain(state.query.trim());
    const shown = items.filter(item => plain(item.name).includes(query));
    if (shown.length === 0) { message(t('noResults')); return; }
    // Al rehacer la lista se conserva dónde estaba el foco del teclado
    const active = document.activeElement;
    const rowIndex = list.contains(active) ? [...list.children].findIndex(row => row.contains(active)) : -1;
    const kind = rowIndex >= 0 ? active.className : null;
    list.replaceChildren(...shown.map(renderItem));
    if (kind && list.children[rowIndex]) {
      const target = list.children[rowIndex].querySelector(`.${kind}`);
      if (target) target.focus({ preventScroll: true });
    }
  }

  function render() {
    renderSound();
    renderBanner();
    renderList();
  }

  // ---------- Datos ----------
  async function load() {
    if (!state.token || loading) return;
    loading = true;
    try {
      const result = await request('/board');
      if (result.status !== 429) { state.data = result.body; state.status = 'ready'; }
    } catch {
      if (!state.data) state.status = 'error'; // con datos en pantalla, un fallo suelto no los borra
    }
    loading = false;
    render();
  }

  // Las esperas avanzan solas; solo se toca el botón que está esperando
  window.setInterval(() => {
    let finished = false;
    for (const [id, until] of state.waits) {
      const left = Math.ceil((until - Date.now()) / 1000);
      if (left <= 0) { state.waits.delete(id); finished = true; continue; }
      const button = list.querySelector(`[data-wait="${id}"]`);
      if (button) button.textContent = t('wait', { time: clock(left) });
    }
    if (finished) renderList();
  }, 1000);
  window.setInterval(() => { if (state.visible && !document.hidden) load(); }, REFRESH_MS);

  render();
  if (ext) {
    ext.onAuthorized(auth => {
      const first = state.token === null;
      const before = state.data && state.data.viewer.identified;
      state.token = auth.token; // Twitch lo renueva solo: siempre el último
      state.channelId = auth.channelId;
      state.loggedIn = (auth.userId || '').startsWith('U');
      const linked = Boolean(ext.viewer && ext.viewer.isLinked);
      if (first || linked !== before) load();
      if (first) {
        loadProducts();
        for (const payment of pendingPayments()) deliver(payment, 0);
      }
    });
    if (ext.bits) {
      ext.bits.onTransactionComplete(onPaid);
      ext.bits.onTransactionCancelled(() => { state.paying = null; closePayment(); });
    }
    if (ext.features && ext.features.onChanged) ext.features.onChanged(changed => { if (changed.includes('isBitsEnabled')) loadProducts(); });
    ext.onContext(context => { document.body.classList.toggle('light', context.theme === 'light'); });
    if (ext.onVisibilityChanged) {
      ext.onVisibilityChanged(visible => {
        const opened = visible && !state.visible;
        state.visible = visible;
        if (!visible) stopAudio();
        if (opened) load();
      });
    }
  }
})();
