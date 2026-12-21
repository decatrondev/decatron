# Extensión oficial de Twitch / Official Twitch extension

**ES.** Tablero de sonidos del canal, sobre el video y en el celular. HTML, CSS y JavaScript sin empaquetar (Twitch pide código legible).
Los datos salen de `https://decatron.net/api/twitch-extension/` con el token de Twitch; aquí no hay claves.

**EN.** The channel's sound board, on top of the video and on mobile. Plain HTML, CSS and JavaScript (Twitch requires readable code).
Data comes from `https://decatron.net/api/twitch-extension/` using the Twitch token; there are no keys here.

| Archivo / File | Vista / View |
|---|---|
| `src/video_component.html` | Video - Component |
| `src/mobile.html` | Mobile |
| `src/config.html` | Config |

- `./pack.sh [salida.zip]`: arma el archivo para subir / builds the upload file.
- Dominios a declarar en la consola / domains to declare in the console: `https://decatron.net` (imágenes, audio y datos / images, media and fetching).
