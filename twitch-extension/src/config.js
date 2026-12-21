// Pantalla de configuración que Twitch le muestra al streamer: todo se elige en el panel de Decatron.
(function () {
  const { t } = window.decatronTranslator();
  const app = document.getElementById('app');
  const title = document.createElement('h1');
  title.textContent = t('configTitle');
  const body = document.createElement('p');
  body.textContent = t('configBody');
  app.append(title, body);
  if (window.Twitch && window.Twitch.ext) {
    window.Twitch.ext.onContext(context => { document.body.classList.toggle('light', context.theme === 'light'); });
  }
})();
