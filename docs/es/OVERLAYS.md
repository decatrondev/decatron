# Referencia de overlays

> English: [../OVERLAYS.md](../OVERLAYS.md)

Referencia de los overlays de Decatron: URLs, configuración en OBS, qué hace cada overlay, sus endpoints públicos y los eventos en tiempo real que escucha. Los manuales paso a paso de cada módulo están dentro de la aplicación, en `/dashboard/docs`.

---

## Contenido

- [Descripción general](#descripción-general)
- [Agregar overlays a OBS](#agregar-overlays-a-obs)
- [Overlay del timer](#overlay-del-timer)
- [Overlay de alertas de eventos](#overlay-de-alertas-de-eventos)
- [Overlay de alertas de sonido](#overlay-de-alertas-de-sonido)
- [Overlay de Now Playing](#overlay-de-now-playing)
- [Overlay de Song Request](#overlay-de-song-request)
- [Overlay de la rueda](#overlay-de-la-rueda)
- [Overlay de propinas](#overlay-de-propinas)
- [Overlay de shoutout](#overlay-de-shoutout)
- [Overlay de Promociones](#overlay-de-promociones)
- [Sorteo](#sorteo)
- [Overlay del Árbol de regalos](#overlay-del-árbol-de-regalos)
- [Overlay de la cola de jugadores](#overlay-de-la-cola-de-jugadores)
- [Otros overlays](#otros-overlays)
- [Overlay de Speak Chat](#overlay-de-speak-chat)
- [Overlay de chat y emotes](#overlay-de-chat-y-emotes)
- [Overlay y widget de torneos](#overlay-y-widget-de-torneos)
- [Arquitectura en tiempo real](#arquitectura-en-tiempo-real)
- [Referencia de eventos de SignalR](#referencia-de-eventos-de-signalr)

---

## Descripción general

Los overlays de Decatron son páginas de la aplicación React que se conectan al backend con SignalR para recibir actualizaciones en tiempo real. Se cargan como **fuentes de navegador** en OBS Studio (o software de streaming compatible). No necesitan inicio de sesión: el nombre del canal (y, en algunos overlays, una clave) en la URL identifica el canal.

La mayoría de los overlays sigue este patrón:

1. Cargan la configuración desde un endpoint público (`/api/{funcion}/config/overlay/{canal}` o uno similar).
2. Se conectan al hub de SignalR `/hubs/overlay`.
3. Se unen al grupo del canal con `JoinChannel(nombreCanal)` y se identifican con `RegisterOverlay(canal, tipoOverlay)`.
4. Escuchan eventos específicos y los dibujan.
5. Se reconectan automáticamente si se cae la conexión.

El overlay de Song Request usa su propio hub, `/hubs/songrequest`.

---

## Agregar overlays a OBS

1. En OBS Studio, haz clic en **+** en Fuentes y elige **Navegador**.
2. Ponle un nombre (por ejemplo "Decatron Timer").
3. Pega la URL del overlay.
4. Configura el ancho y el alto que indica la página del módulo en el panel. El tamaño se define en el editor (lienzo) de cada módulo, no es fijo aquí.
5. Opcionalmente marca **Apagar la fuente cuando no está visible**.
6. Haz clic en **Aceptar**.

### Formato de la URL

```
https://tu-dominio-de-decatron.com/overlay/{tipo}?channel={nombre_del_canal}
```

Reemplaza `{nombre_del_canal}` por el login del canal (en minúsculas).

> **Consejo:** la página de cada módulo en el panel muestra la URL exacta del overlay con tu canal ya completado (y la clave privada si corresponde), con un botón para copiarla. Es preferible copiarla desde ahí.

### Referencia rápida

| Overlay | URL | Parámetros adicionales |
|---------|-----|------------------------|
| Timer | `/overlay/timer?channel={nombre}` | |
| Alertas de eventos | `/overlay/event-alerts?channel={nombre}` | |
| Alertas de sonido | `/overlay/soundalerts?channel={nombre}` | `source=all`, `twitch` o `kick` |
| Ranking de sonidos | `/overlay/sounds-ranking?channel={nombre}` | `source=all`, `twitch` o `kick` |
| Último sonido | `/overlay/sounds-last?channel={nombre}` | `source=all`, `twitch` o `kick` |
| Tablero de sonidos | `/overlay/sounds-board?channel={nombre}` | `source=all`, `twitch` o `kick` |
| Now playing | `/overlay/now-playing?channel={nombre}` | |
| Propinas | `/overlay/tips?channel={nombre}` | |
| Shoutout | `/overlay/shoutout?channel={nombre}` | |
| Promociones | `/overlay/promo?channel={nombre}` | `source=all`, `twitch` o `kick` |
| Sorteo | `/overlay/giveaway?channel={nombre}` | |
| Árbol de regalos | `/overlay/gift-tree?channel={nombre}` | |
| Cola de jugadores | `/overlay/player-queue?channel={nombre}` | `source=all`, `twitch` o `kick` |
| Song Request (reproductor) | `/overlay/songrequest?channel={nombre}&key={claveDelReproductor}` | `key` es privada del canal |
| Song Request (solo visual) | `/overlay/songrequest?channel={nombre}` | |
| Rueda | `/overlay/rueda?channel={nombre}&wheel={slug}` | |
| Chat | `/overlay/chat?channel={nombre}` | `source=all`, `twitch` o `kick` |
| Speak chat | `/overlay/speak-chat?channel={nombre}` | |
| Mascotas | `/overlay/pets?channel={nombre}` | `platform=twitch` (por defecto) o `kick` |
| Juegos | `/overlay/games?channel={nombre}` | `platform`, `slug`; parámetros de vista previa: `layout`, `preset`, `view`, `preview` |
| Partida en vivo | `/overlay/live?channel={nombre}` | `platform`, `slug`, `layout`, `preview` |
| Gacha | `/overlay/gacha?channel={nombre}` | |
| Torneo | `/overlay/torneo/{token}` | El token sale del panel del torneo |

---

## Overlay del timer

La extensión del timer muestra una cuenta regresiva visual (estilo subathon) que los espectadores extienden mediante eventos.

### Funciones

| Función | Descripción |
|---------|-------------|
| Cuenta regresiva | Cuenta regresiva en tiempo real con respaldo de ticks locales |
| Barras de progreso | Horizontales, verticales o circulares, con indicadores personalizados |
| Alertas de eventos | Alertas visuales y de audio cuando los espectadores agregan tiempo |
| Modo pánico | Efectos especiales y lista de audio cuando queda muy poco tiempo |
| Happy hours | Multiplicadores de tiempo que se activan por horario, por tiempo transcurrido del timer o por tiempo restante |
| Pausa/reanudación automática | Pausa automática por horario (por ejemplo, horas de sueño) |
| Vidas extra | Sistema de resurrección con mensajes personalizados cuando el timer llega a cero |
| TTS | Texto a voz para los anuncios de eventos |
| Medios | Sonidos, imágenes, videos y GIF personalizados para las alertas |
| Tarjeta de Decatron | Cada cierto tiempo una tarjeta corta con el logo de Decatron y un mensaje tapa el overlay del timer (mismo catálogo y ritmo que Song Request y Game Overlays). El plan gratis la muestra siempre; desde Supporter se puede ocultar (`advancedConfig.decatronCard`; `GET /api/timer/promo-card` le dice al panel si el plan lo permite) |

### Eventos que suman tiempo

| Evento | Configuración |
|--------|---------------|
| Bits/cheers | Tiempo por bit, con reglas por tier |
| Suscripciones | Tiempo por sub (Prime, Tier 1/2/3) con reglas personalizadas |
| Subs regaladas | Tiempo por sub regalada, con reglas por tier |
| Raids | Tiempo base más tiempo por espectador, con reglas |
| Hype train | Tiempo por nivel |
| Follows | Tiempo fijo con enfriamiento (anti-abuso) |
| Donaciones/propinas | Soporte multimoneda |
| Puntos de canal | Una o varias recompensas del canal elegidas por el streamer, cada una con el tiempo que suma un canje (solo Twitch) |

### Happy hours

Una happy hour programada (`/api/timer/happyhour`) tiene un multiplicador (de 1 a 10), los tipos de evento a los que aplica (`sub`, `giftsub`, `bits`, `tip`, `raid`, `hypetrain`, `follow`, `channelpoints`; todos por defecto) y un `mode`. Si varias están activas a la vez, gana el mayor multiplicador.

| Modo | Se activa | Campos |
|------|-----------|--------|
| `schedule` (por defecto) | Días de la semana y una franja de horas en la zona horaria del canal (puede cruzar la medianoche) | `startTime`, `endTime`, `daysOfWeek` |
| `progress` | Cuando el timer lleva cierto tiempo corriendo, sin contar pausas. Termina tras una duración o en un segundo tiempo; una vez o repetida | `startAfterSeconds`, `durationSeconds` o `endAfterSeconds`, opcional `repeatEverySeconds` (debe ser mayor que la ventana) |
| `remaining` | Mientras al timer le queden `startAfterSeconds` o menos. Cómo termina lo define `remainingEndMode`: `above` (por defecto, se apaga si el tiempo restante sube sobre el umbral y se enciende al bajar), `rise_to` (se mantiene, aunque donen, hasta que el tiempo restante llegue a `endAfterSeconds`, que debe ser mayor que el umbral; luego se rearma al bajar al umbral), `fall_to` (se apaga al bajar el tiempo restante a `endAfterSeconds`, que debe ser menor), `duration` (dura `durationSeconds` de tiempo del timer; se rearma cuando el tiempo restante sube sobre el umbral y vuelve a bajar) | `startAfterSeconds`, `remainingEndMode`, `endAfterSeconds` o `durationSeconds` |

Con el timer en pausa, las happy hour `progress` y `remaining` quedan congeladas; al detener o reiniciar el timer, el tiempo transcurrido vuelve a cero. El modo no se puede cambiar después de crearla. La zona horaria del canal (Avanzado → General) solo importa en `schedule`.

### Control

- **Panel:** iniciar, pausar, reanudar, reiniciar, detener, sumar o restar tiempo.
- **Comandos de chat:** `!dstart`, `!dpause`, `!dplay`, `!dreset`, `!dstop`, `!dtimer`; comandos informativos `!dtiempo`, `!dcuando`, `!dstats`, `!drecord`, `!dtop`. Consulta [COMMANDS.md](COMMANDS.md).
- **API:** `POST /api/timer/control` con un parámetro de acción.

### Pestañas de configuración

Guía, Básico, Eventos, Tema, Barra, Pantalla, Tipografía, Alertas, Comandos, Info Cmds, Meta, Sorteos, Animaciones, Avanzado, Historial, Media, Widgets y Overlay. Las happy hours, los horarios, las plantillas, el historial de sesiones y las copias de seguridad (automáticas cada 5 minutos más las manuales) se gestionan desde estas pestañas.

### API del timer

| Método | Endpoint | Auth | Descripción |
|--------|----------|------|-------------|
| `GET` | `/api/timer/config` | JWT | Obtiene la configuración del timer |
| `POST` | `/api/timer/config` | JWT | Guarda la configuración del timer |
| `POST` | `/api/timer/config/reset` | JWT | Restablece los valores por defecto |
| `GET` | `/api/timer/state/{channel}` | Anónimo | Obtiene el estado del timer de un canal |
| `POST` | `/api/timer/control` | JWT | Controla el timer (iniciar, pausar, reanudar, reiniciar, detener, sumar o restar tiempo) |
| `GET` | `/api/timer/config/overlay/{channel}` | Anónimo | Obtiene la configuración y el estado para el overlay |
| `GET` | `/api/timer/sessions` | JWT | Lista las sesiones del timer |
| `GET` | `/api/timer/sessions/{id}/logs` | JWT | Obtiene los registros de eventos de una sesión |
| `POST` | `/api/timer/test/event` | JWT | Simula un evento |
| `GET/POST/PUT/DELETE` | `/api/timer/templates` | JWT | Plantillas de configuración (las rutas por elemento usan un id) |
| `GET/POST/PUT/DELETE` | `/api/timer/schedules` | JWT | Horarios de pausa automática (las rutas por elemento usan un id) |
| `GET/POST/PUT/DELETE` | `/api/timer/happyhour` | JWT | Happy hours (las rutas por elemento usan un id) |
| `POST` | `/api/timer/backup` | JWT | Crea una copia de seguridad manual |
| `POST` | `/api/timer/backup/restore-session` | JWT | Restaura una sesión anterior |

### Medios del timer

| Método | Endpoint | Descripción |
|--------|----------|-------------|
| `GET` | `/api/timer/media` | Lista los archivos de medios |
| `GET` | `/api/timer/media/categories` | Lista las categorías |
| `POST` | `/api/timer/media/upload` | Sube un archivo |
| `PUT` | `/api/timer/media/{id}/rename` | Renombra un archivo |
| `PUT` | `/api/timer/media/{id}/move` | Mueve a otra categoría |
| `DELETE` | `/api/timer/media/{id}` | Elimina un archivo |

---

## Overlay de alertas de eventos

El sistema de alertas de los eventos del canal. Muestra alertas visuales y de audio cuando los espectadores siguen, se suscriben, envían bits, hacen raid, regalan subs, renuevan o activan hype trains.

### Tipos de evento admitidos

| Tipo de evento | Variables | Soporte de tiers |
|----------------|-----------|------------------|
| Follow | `{username}` | No |
| Bits/cheers | `{username}`, `{amount}` | Sí (por cantidad) |
| Suscripciones | `{username}`, `{tier}`, `{months}` | Sí (Prime, T1/T2/T3) |
| Subs regaladas | `{username}`, `{amount}`, `{tier}` | Sí (por cantidad de regalos) |
| Resubs | `{username}`, `{months}`, `{tier}` | Sí (por cantidad de meses) |
| Raids | `{username}`, `{viewers}` | Sí (por cantidad de espectadores) |
| Hype train | `{level}` | Sí (por nivel) |

### Sistema de tiers

Cada tipo de evento puede tener **tiers**: configuraciones de alerta distintas según la cantidad.

| Tipo de condición | Descripción | Ejemplo |
|-------------------|-------------|---------|
| `range` | La cantidad está dentro de un rango | 100-499 bits |
| `minimum` | La cantidad es igual o mayor a un umbral | 500+ bits |
| `exact` | La cantidad coincide exactamente | Exactamente 1000 bits |

Cada tier puede tener su propia configuración de medios, mensaje, animación, sonido y TTS.

### Sistema de variantes

Cada tier (o la alerta base) puede tener varias **variantes** que rotan:

| Modo | Descripción |
|------|-------------|
| `random` | Elige una variante al azar cada vez |
| `weighted` | Elige según los pesos configurados |
| `sequential` | Recorre las variantes en orden |
| `noRepeat` | Aleatorio, pero evitando las últimas variantes mostradas |

Límites de variantes por plan, según el editor: Free 5, Supporter 15, Premium prácticamente ilimitado.

### Cadena de audio

El overlay reproduce el audio en cuatro capas, una tras otra: sonido de la alerta, audio del video, plantilla de TTS y TTS del mensaje del usuario.

### Pestañas de configuración

Guía, General, Eventos, Diseño, Avanzado, Media y Pruebas. El editor de diseño coloca elementos en un lienzo; el tamaño del lienzo es compartido por todos los eventos y se copia a todos los diseños al guardar.

### Efectos visuales y animaciones

Efectos: `shake`, `glow`, `float`, `pulse`, `confetti`. Animaciones de entrada y salida: `fade`, `slide`, `bounce`, `zoom`.

### Alertas de Kick

Con un canal de Kick vinculado, el mismo overlay muestra follows, subs nuevas, renovaciones, subs regaladas y Kicks regalados de Kick (el webhook los traduce con `KickEventTranslator` y `KickAlertDispatcher` llama a `TriggerAlertAsync`). Cada plataforma tiene siempre su propia configuración completa; lo que une o separa las plataformas son los enlaces del overlay.

- La configuración de Kick vive en la fila del canal de Kick de la tabla `event_alerts_configs`. Sus niveles están en Kicks y no se convierte nada. Cooldowns, anti-spam y variantes se guardan por configuración.
- Mientras no exista, un evento de Kick usa los valores por defecto (`Decatron.Core/Resources/event-alerts-kick-defaults.json`, generado desde los del panel con `.dev/tools/gen_kick_alert_defaults.mjs`), sin voz ni mensaje al chat. No salen si el streamer apagó las alertas en su configuración principal.

En una cuenta solo de Kick, su configuración es esa misma. Kick no tiene niveles de sub, así que subs y renovaciones usan el Nivel 1 (las renovaciones, la alerta `resubs` con los meses que informa Kick); un regalo anónimo se muestra como «Anónimo» y un follow anónimo no se avisa. Kick no tiene raids ni hype train. Los créditos de voz se cobran siempre a la fila principal de la cuenta.

Cada alerta lleva un `id` único y su `platform`. Las de Twitch van al grupo al que el overlay siempre se unió y al grupo v2 de la cuenta; las de Kick van solo al grupo v2 (`overlay_v2:{claveDeCuenta}`). El overlay de OBS pregunta a `GET /api/eventalerts/resolve/{canal}` a qué grupo unirse, filtra por plataforma con `?source=all|twitch|kick` (un enlace sin `source` sigue mostrando solo su plataforma) y descarta ids repetidos. `GET /api/eventalerts/status` informa las variantes conectadas, el modo y los canales vinculados. `GET/POST /api/eventalerts/config?platform=kick` leen y guardan la configuración de Kick, y `POST /api/eventalerts/mode` (`{"mode":"unified|separate"}`) cambia el modo sin borrar nada. Las alertas de prueba van a los dos grupos y sin plataforma, así que todas las fuentes las muestran.

### API de alertas de eventos

| Método | Endpoint | Auth | Descripción |
|--------|----------|------|-------------|
| `GET` | `/api/eventalerts/config` | JWT | Obtiene la configuración de alertas |
| `POST` | `/api/eventalerts/config` | JWT | Guarda la configuración |
| `POST` | `/api/eventalerts/test` | JWT | Envía una alerta de prueba por SignalR |
| `GET` | `/api/eventalerts/config/overlay/{channel}` | Anónimo | Obtiene la configuración del overlay |

---

## Overlay de alertas de sonido

Reproduce un sonido, un video o una imagen cuando alguien pide un botón del tablero: puntos de canal (Twitch y Kick), comando del chat, propina o extensión de Twitch. La Rueda y la API pública usan el mismo overlay. La arquitectura está en [SOUND_LIBRARY.md](SOUND_LIBRARY.md) y el manual en `/dashboard/docs/features/sound-alerts`.

### Configuración

Las líneas de texto aceptan `@redeemer` y `@reward`. Cada botón puede tener su propio texto (`{usuario}`, `{sonido}`, `{monto}`, `{plataforma}`), animación, imagen y efecto de pantalla completa (un clip que ocupa toda la fuente, detrás o delante de la alerta). Twitch y Kick tienen cada uno su diseño. La cola vive en el overlay (hasta 100 en espera) y se salta, pausa, reanuda o vacía desde el panel o el chat.

### Ranking, último sonido y tablero

Tres fuentes aparte y opcionales, que se configuran en «Overlays de OBS» del panel. La página lee `GET /api/public/sound-overlays/{alias}/{rank|last|board}` (anónimo) y se recarga con el evento `SoundOverlaysChanged` cuando cambian los ajustes, los datos o el tablero.

### Medios admitidos

| Categoría | Formatos |
|-----------|----------|
| Audio | MP3, WAV, OGG |
| Video | MP4, WEBM |
| Imagen | PNG, JPG, GIF |

### API de alertas de sonido

| Método | Endpoint | Auth | Descripción |
|--------|----------|------|-------------|
| `GET` | `/api/soundalerts/channel-points-rewards` | JWT | Recompensas de puntos del canal desde Twitch |
| `GET` | `/api/soundalerts/config` | JWT | Obtiene la configuración |
| `POST` | `/api/soundalerts/config` | JWT | Guarda la configuración |
| `GET` | `/api/soundalerts/config/overlay/{channel}` | Anónimo | Obtiene la configuración del overlay |
| `GET` | `/api/soundalerts/files` | JWT | Lista los archivos asignados |
| `POST` | `/api/soundalerts/upload` | JWT | Sube un archivo de medios |
| `DELETE` | `/api/soundalerts/file/{rewardId}` | JWT | Elimina la asignación de un archivo |
| `PATCH` | `/api/soundalerts/file/{rewardId}/volume` | JWT | Define el volumen por archivo |
| `PATCH` | `/api/soundalerts/file/{rewardId}/toggle` | JWT | Activa o desactiva un archivo |
| `GET` | `/api/soundalerts/system-files` | JWT | Lista los archivos de la biblioteca del sistema |
| `POST` | `/api/soundalerts/assign-system-file` | JWT | Asigna un archivo del sistema a una recompensa |
| `POST` | `/api/soundalerts/test` | JWT | Envía una alerta de prueba |

---

## Overlay de Now Playing

Muestra la canción que se está reproduciendo, en un widget personalizable.

### Proveedores

| Proveedor | Conexión | Requisitos |
|-----------|----------|------------|
| **Last.fm** | Ingresa tu usuario de Last.fm | Cualquier reproductor que haga scrobbling a Last.fm |
| **Spotify** | Conexión OAuth2 | Un cupo asignado de Spotify (ver abajo) |

### Cupos de Spotify

La app de Spotify está en modo desarrollo, que admite 5 usuarios (`MaxSpotifyUsers`) y exige que la cuenta dueña tenga Premium. Los cupos los asigna el administrador, que además agrega el correo en el panel de desarrolladores de Spotify. Now Playing tiene las mismas funciones para todos los planes: el plan solo afecta el orden de la lista de espera de cupos de Spotify.

El cupo se pide con el correo de la cuenta, sin necesidad de conectar antes. Spotify no siempre entrega el correo, así que al pedir el cupo se escribe a mano.

### Autorización de Spotify

Spotify vence cada autorización a los 6 meses desde que se dio; renovar el token no la alarga. `spotify_authorized_at` guarda la fecha (`NULL` en conexiones anteriores a este cambio) y el panel avisa 14 días antes. **Reconectar Spotify** renueva la autorización y conserva el cupo; **Desconectar Spotify** libera el cupo.

`spotify_status` guarda el estado de la conexión:

| Valor | Significado | Qué hace la consulta |
|-------|-------------|----------------------|
| `ok` | Todo en orden | Sigue cada 3 segundos |
| `reauth` | Spotify respondió `invalid_grant` | Se detiene hasta que la persona reconecte |
| `forbidden` | Spotify respondió 403 | Reintenta con espera creciente, de 1 a 5 minutos, y vuelve a `ok` cuando Spotify responde bien |

### Consulta periódica

`NowPlayingBackgroundService` revisa cada canal activo cada 3 segundos, compara la canción con la anterior y, cuando cambia, envía una actualización por SignalR. Con Spotify, un canal cuenta como activo solo si tiene abierto el overlay de Now Playing (se identifica con `RegisterOverlay` como `now_playing`); con Last.fm, si tiene cualquier overlay abierto.

Las esperas solo aplican cuando Spotify responde con un error (`SpotifyPollGuard`):

- **429:** detiene todos los canales durante el `Retry-After` completo, sin tope, porque el límite es de la app. Sin `Retry-After`, la espera empieza en 30 segundos y crece hasta 1 hora.
- **Otros fallos temporales (5xx, red):** solo detienen a ese canal, de 15 segundos a 5 minutos.

### Comportamiento en OBS

- **Pausa:** Spotify sigue informando la canción en pausa, así que el aviso lleva `isPlaying: false`. Con `freezeWhenPaused` activado, la tarjeta se queda visible y quieta; apagado, se trata como si no sonara nada. Last.fm no informa las pausas.
- **Sin canción:** con `hideWhenIdle` apagado, el overlay muestra el mismo mensaje que la vista previa.
- **Probar en OBS:** `POST /api/nowplaying/test` manda una tarjeta marcada con `isTest`. Dura unos 12 segundos, los avisos reales esperan y después vuelve la canción actual.
- **Last.fm:** el tiempo se cuenta desde que el servidor detecta la canción, y `GET /api/nowplaying/now` devuelve ese momento para que recargar el overlay no lo reinicie. Sin duración, se ve solo el tiempo transcurrido, sin barra. Sin usuario, no se consulta Last.fm.
- **Elementos apagados:** se guardan con coordenadas por defecto, así que `placement.ts` los trae a la tarjeta al prenderlos y repara los diseños guardados que tengan uno olvidado en esas coordenadas, fuera de la tarjeta.

### Pestañas de configuración

Guía, Conexión, Tema, Elementos, Tipografía, Animaciones y Editor.

### API de Now Playing

| Método | Endpoint | Auth | Descripción |
|--------|----------|------|-------------|
| `GET` | `/api/nowplaying/config` | JWT | Obtiene la configuración |
| `POST` | `/api/nowplaying/config` | JWT | Guarda la configuración |
| `POST` | `/api/nowplaying/connect/lastfm` | JWT | Conecta Last.fm |
| `POST` | `/api/nowplaying/validate/lastfm` | JWT | Valida un usuario de Last.fm |
| `POST` | `/api/nowplaying/disconnect` | JWT | Desconecta el proveedor |
| `GET` | `/api/nowplaying/config/overlay/{channel}` | Anónimo | Obtiene la configuración del overlay |
| `GET` | `/api/nowplaying/now/{channel}` | Anónimo | Obtiene la canción actual |
| `POST` | `/api/nowplaying/test` | JWT | Envía una canción de prueba al overlay |
| `GET` | `/api/spotify/authorize-url` | JWT | Obtiene la URL de OAuth de Spotify |
| `GET` | `/api/spotify/callback` | Anónimo | Callback de OAuth de Spotify |
| `GET` | `/api/spotify/status` | JWT | Consulta la conexión con Spotify |

---

## Overlay de Song Request

El reproductor de la cola de [Song Request](COMMANDS.md#comandos-de-song-request). Tiene dos formas, cada una con su propio diseño:

| Forma | URL | Qué hace |
|-------|-----|----------|
| Reproductor | `/overlay/songrequest?channel={nombre}&key={claveDelReproductor}` | Reproduce el audio. La cola no avanza sin él. `{claveDelReproductor}` es privada del canal: no la compartas y regénérala desde el panel si se filtra |
| Solo visual | `/overlay/songrequest?channel={nombre}` | Muestra "ahora suena" sin audio, para otra escena |

### Diseño

Las pestañas de diseño (Tema, Elementos, Tipografía, Animaciones, Editor) comparten el motor de overlays de música: temas listos, tipografía por elemento, animaciones de entrada y salida, un editor visual de lienzo con diseños iniciales y plantillas guardadas. La cantidad de plantillas guardadas depende del tier de supporter. El diseño del overlay se sirve públicamente (sin la clave del reproductor) en `GET /api/public/song-request/{channel}/overlay`.

### Tiempo real

El reproductor, el overlay visual, el panel y la página pública de la cola escuchan el hub de SignalR `SongRequestHub` (`/hubs/songrequest`).

### Audio y VODs

La música pedida puede silenciar los VODs de Twitch. En OBS, activa "Controlar audio mediante OBS" en la fuente del reproductor, déjala en una sola pista en Propiedades de audio avanzadas y asigna una pista distinta a "Pista del VOD de Twitch".

---

## Overlay de la rueda

El overlay de una rueda de premios o de sorteo (consulta [Comandos de rueda y sorteo](COMMANDS.md#comandos-de-rueda-y-sorteo)). Cada rueda tiene su propio enlace:

`/overlay/rueda?channel={nombre}&wheel={slug}`

El enlace no lleva clave: cualquiera que lo tenga puede ver el overlay, pero no puede cambiar nada. El fondo es transparente. Los datos del overlay son públicos y sin caché, y los sirve `GET /api/wheel/overlay?channel={nombre}&wheel={slug}`; el bot decide cada resultado y el overlay solo lo anima.

### Aspecto

Colores y paleta, imagen central, movimiento del giro (duración, vueltas, curva), visibilidad (mientras gira, siempre o durante las inscripciones en las ruedas de sorteo), celebración (confeti, destello o ninguna), sonidos y tipografía por evento, además de un editor de lienzo para ubicar la rueda, la tarjeta del ganador, la marca de agua, el fondo y tus propios textos e imágenes. La marca de agua de Decatron se puede ocultar desde el tier Premium.

---

## Overlay de propinas

Muestra alertas de donación cuando los espectadores envían propinas con PayPal.

### Modos de alerta

| Modo | Descripción |
|------|-------------|
| **Básico** | Sistema de alertas independiente con tiers, medios, TTS y variantes |
| **Timer** | Delega la alerta a la extensión del timer (suma tiempo según el monto de la donación) |

### Flujo de una donación

```mermaid
sequenceDiagram
    participant Espectador
    participant Pagina as /tip/{canal}
    participant PayPal
    participant Backend as Backend de Decatron
    participant Overlay as Overlay de propinas

    Espectador->>Pagina: Visita la página de donación
    Espectador->>Pagina: Ingresa nombre, monto y mensaje
    Pagina->>PayPal: Crea la orden
    PayPal-->>Espectador: Muestra el pago
    Espectador->>PayPal: Aprueba el pago
    PayPal->>Backend: Captura la orden
    Backend->>Backend: Procesa la propina, genera el TTS
    Backend->>Overlay: Alerta por SignalR
    Overlay->>Overlay: Reproduce la alerta (sonido + video + TTS)
```

### Pestañas de configuración

General, Página, Alertas, Timer, Seguridad e Historial. General cubre la conexión con PayPal, los montos y la moneda; Página, la página pública de donación `/tip/{canal}`; Alertas, los medios, la animación, la voz de TTS y los tiers; Timer, el tiempo que se suma por unidad de moneda; Historial, las donaciones pasadas, los mayores donantes y los totales.

### API de propinas

| Método | Endpoint | Auth | Descripción |
|--------|----------|------|-------------|
| `GET` | `/api/tips/config` | JWT | Obtiene la configuración |
| `POST` | `/api/tips/config` | JWT | Guarda la configuración |
| `GET` | `/api/tips/page/{channel}` | Anónimo | Configuración de la página pública de donación |
| `GET` | `/api/tips/paypal/connect` | JWT | Inicia el flujo OAuth de PayPal |
| `POST` | `/api/tips/paypal/disconnect` | JWT | Desconecta PayPal |
| `POST` | `/api/tips/paypal/create-order` | Anónimo | Crea una orden de PayPal |
| `POST` | `/api/tips/paypal/capture-order` | Anónimo | Captura un pago completado |
| `GET` | `/api/tips/history` | JWT | Historial de donaciones |
| `GET` | `/api/tips/top-donors` | JWT | Mayores donantes por periodo |
| `GET` | `/api/tips/statistics` | JWT | Estadísticas de donaciones |
| `POST` | `/api/tips/test` | JWT | Envía una alerta de prueba |

---

## Overlay de shoutout

Muestra una tarjeta visual de shoutout cuando un moderador o el streamer usa `!so @usuario` en el chat, con el perfil y el último clip del destinatario (descargado con `yt-dlp`).

### Funciones

- Foto de perfil y nombre
- Reproducción del último clip
- Líneas de texto personalizables
- Editor de diseño de arrastrar y soltar
- Shoutouts automáticos y permisos
- Duración de 5 a 60 s y enfriamiento de 0 a 300 s (validados por el backend)

### Pestañas de configuración

Guía, General, Clip, Tema, Elementos, Texto, Animaciones, Editor, Automático y Permisos.

### API de shoutout

| Método | Endpoint | Auth | Descripción |
|--------|----------|------|-------------|
| `GET` | `/api/shoutout/config` | JWT | Obtiene la configuración |
| `POST` | `/api/shoutout/config` | JWT | Guarda la configuración |
| `GET` | `/api/shoutout/config/overlay/{channel}` | Anónimo | Obtiene la configuración del overlay |
| `POST` | `/api/shoutout/test` | JWT | Envía un shoutout de prueba |
| `GET` | `/api/shoutout/history` | JWT | Historial de shoutouts |

---

## Overlay de Promociones

Muestra tarjetas y banners de Decatron en el stream de forma automática (`/overlay/promo`), publicados desde un catálogo global que administra el dueño. El servidor decide qué pieza sale y cuándo; el navegador solo la dibuja. Twitch y Kick comparten una sola fuente de OBS.

### Cómo funciona

1. El overlay pregunta `GET /api/promo/resolve/{alias}` por la clave de la cuenta, las zonas de pantalla y el idioma del streamer; luego entra a `overlay_{clave}` y llama a `RegisterOverlay(clave, "promo")` y `SetOverlayVariant`.
2. Cada zona pide `GET /api/promo/next/{alias}?zone=...&source=...` y recibe una pieza (diseño, contenido, segundos) o los segundos que debe esperar. Dibuja la pieza ese tiempo, la retira y vuelve a pedir.
3. Selección (`PromoPlayback`): solo piezas publicadas de la zona, dentro de sus fechas y que coincidan con la plataforma y los canales permitidos; gana la de mayor prioridad, no se repite la anterior si hay otra y los empates se sortean por peso.
4. Cuidado del chat: una pausa mínima entre dos piezas de una zona y un tope de segundos de promoción por hora (por defecto 60 s y 600 s, los fija el dueño). El streamer solo puede ser más discreto, nunca más insistente.
5. Emergencia: una pieza publicada de tipo `emergency` reemplaza a todas las demás. El overlay consulta `GET /api/promo/emergency/{alias}` cada 15 s; mientras haya una activa, la rotación normal se detiene y la pieza se queda en pantalla hasta que el dueño la despublique o venza. Ignora la pausa entre piezas, el tope por hora y lo que el streamer apagó, y no cuenta como vista.
6. `{{commands}}` lo completa el overlay con hasta cinco comandos públicos del canal (`/api/public/commands/{canal}`), sin alias de una o dos letras.

### Pestañas de configuración

Guía, Qué se muestra (prender o apagar piezas), Tiempos (duración por pieza), Posición (arrastrar zonas sobre un lienzo de 1920×1080; el overlay vuelve a leer las zonas cada 20 s), Diseño (plantilla entre las de la zona de la pieza, tamaño y, si la plantilla lo permite, colores, textos fijos y tipografía) y Ajustes (pausar todo, más pausa entre piezas, menos segundos por hora, comando de chat). Lo que elige cada streamer vive en `promo_channel_settings` (tabla de tenant con RLS). Cada pieza entregada a un overlay suma uno a un contador diario (`promo_view_counts` por cuenta, con RLS, y `promo_piece_daily` global); no se guarda nada que identifique a quienes ven el stream. Fase 4 (estadísticas): ambos contadores suman también `seconds` (tiempo en pantalla = duración de la pieza al entregarse); las tarjetas propias se cuentan por canal en `promo_own_card_counts` (tabla de tenant con RLS, se borra con la tarjeta). `CountViewAsync` borra una vez al día el historial por canal con más de 90 días (`promo_purge_old_views`, SECURITY DEFINER); el global `promo_piece_daily` nunca se borra. El «apagada en N canales» del dueño sale de `promo_disabled_counts()` (también SECURITY DEFINER, porque `promo_channel_settings` tiene RLS). **Piezas fijas** (`promo_pieces.is_pinned`, las marca el dueño; no aplica a `emergency`): en el plan gratis (`PromoFreeMinimum.IsFree`: sin tier o `free`; en los planes de pago no hay nada obligatorio) una pieza fija no se puede apagar (`PromoPlayback.EffectiveDisabled`, aplicado en `GET /api/promo/next`, `!dpromo lista`, el catálogo y `PUT promo-panel/settings`, que la quita de la lista) y la duración y el tamaño del streamer no bajan de los del dueño (`PromoOverrides.ApplyToPiece(..., pinnedLocked)`; `PUT promo-panel/piece/{id}` responde `pinnedFloor`). **Mínimo del plan gratis** (etapa 2, migración `Add_Promo_Free_Minimum.sql`): en las cuentas free, `GET /api/promo/next` saca la pieza fija de la zona si nunca salió en ese overlay o si su última salida (por la rotación o por este mínimo, `PromoPlayback.State.PinnedLastShown`) fue hace `promo_settings.free_min_interval_minutes` (15 por defecto, 5-240) o más (`PromoFreeMinimum.Due`), con la duración `free_min_duration_seconds` (10 por defecto, 3-60; aparte del mínimo de duración de los Topes, `PromoFreeMinimum.AsMandatory`) y sin esperar la pausa entre piezas ni el tope por hora del streamer; respeta «una a la vez» y la pausa del streamer, y cuenta como entrega. El tier se lee con `TierResolver.GetEffectiveTierAsync` (caché de 1 min en el overlay). El catálogo del panel trae `freeMinimum` (`active`, `intervalMinutes`, `durationSeconds`) para explicar el bloqueo. **Clics** (fase 4b): el QR de una pieza lleva el enlace corto `https://decatron.net/r/{código}` (`PromoLinks`: `p{idPieza}-{cuenta en base 36}` o `c{idTarjeta}-…` para tarjetas propias; el texto visible conserva el enlace real). `GET /r/{código}` (`PromoRedirectController`, anónimo) lee el destino del catálogo o de la tarjeta propia (nunca del código, así que no es una redirección abierta; tarjetas ocultas y piezas de emergencia caen a `https://decatron.net`), suma uno a `clicks` en `promo_view_counts` / `promo_own_card_counts` / `promo_piece_daily` (`PromoCatalogService.CountClickAsync`, migración `Add_Promo_Clicks.sql`) y redirige con `Cache-Control: no-store`. Un clic por persona y enlace cada 10 minutos (huella de IP+código solo en memoria, nunca se guarda) y las vistas previas y rastreadores (`PromoLinks.LooksAutomated`) no cuentan. Requiere `location /r/` hacia el backend en nginx. Pestaña **Estadísticas** del panel (`GET /api/promo-panel/stats?days=7|30|90`) y del admin (`GET /api/admin/promo/stats?days=30|90|365`): barras por día con la cifra exacta al pasar el cursor, vista de tabla y ranking. **Publicidad de terceros** (fase 6): el dueño puede cargar piezas con `origin = 'tercero'` (`advertiser_name`, `advertiser_note` en `promo_pieces`; migración `Add_Promo_Third_Party.sql`). Nunca son fijas ni de emergencia (`PromoValidator`). Un canal solo las recibe si activó `promo_channel_settings.accept_third_party` (apagado por defecto; `PUT promo-panel/settings`, campo `acceptThirdParty`): `PromoPlayback.IsEligible(..., acceptThirdParty)` las filtra en `GET /api/promo/next`, «Mostrar ahora», disparadores y `!dpromo`, y el catálogo del panel las oculta si no las acepta. `GET /api/promo/next` devuelve `sponsored: true` y el overlay dibuja por su cuenta la etiqueta fija «Publicidad» / «Ad» (`SponsoredTag` en `PromoOverlay.tsx`), fuera de cualquier plantilla. El dueño descarga un CSV (`GET /api/admin/promo/report?advertiser=&from=&to=`, `PromoReport`, máximo 366 días, celdas a prueba de fórmulas, fila TOTAL) desde la pestaña Estadísticas del admin. **Audiencia medida** (preparación de la fase 7): `PromoAudienceService` (singleton + servicio de fondo, todo en memoria) muestrea cada 5 minutos, solo las cuentas cuyo overlay pidió piezas en los últimos 20 minutos, si están en directo y cuántos espectadores tienen: Twitch con `Get Streams` y `Get Channel Information` (`is_branded_content`), Kick con `GET /public/v1/users/livestreams` (token de aplicación `client_credentials` por `KickOAuthClient.GetAppTokenAsync`; sin scopes). Un dato de más de 12 minutos (o ninguno, p. ej. tras reiniciar) cuenta como «no en directo». `CountViewAsync(..., live, viewers)` suma `live_views` y `viewers_sum` (migración `Add_Promo_Audience.sql`) en `promo_view_counts` y `promo_piece_daily`, además de `views`/`seconds`, que no cambian; promedio = `viewers_sum / live_views`. El CSV gana las columnas `live_views` y `avg_viewers`. En Twitch una pieza de tercero solo sale si el canal tiene activado el contenido de marca (`PromoAudience.ThirdPartyAllowed`; sin dato reciente no sale; Kick no expone ese dato y no se pide; se puede apagar con `PromoOverlay:RequireBrandedContentOnTwitch`). El panel del streamer lo explica: `GET /api/promo-panel/catalog` trae `audience` y `GET /api/promo-panel/audience` lo refresca (`PromoAudience.Describe`: `ready`, `needsBranded`, `unknown`, `notRequired`), y en Ajustes (junto a «Aceptar publicidad de terceros») y en «Qué se muestra» se ve por qué no sale una pieza (`ThirdPartyStatus.tsx`; «falta Contenido de marca» no es un error). El dueño ve en la pestaña Estadísticas del admin los canales que aceptan terceros y su estado (`GET /api/admin/promo/third-party-channels`; función `promo_third_party_channels()` SECURITY DEFINER, migración `Add_Promo_Third_Party_Channels.sql`); solo hay dato de cuentas con el overlay abierto en los últimos 20 minutos. Todavía sin cobro ni pagos (plan §11, fase 7).

Comando de chat: apagado por defecto, por cuenta (`cmd_enabled`, `cmd_name` por defecto `dpromo`, `cmd_cooldown_seconds`, `cmd_min_role` moderator|vip|subscriber|everyone, en `promo_channel_settings`). `CommandService` llama a `PromoCommandService` (Twitch y Kick) después del comando de clips y solo si el plan tiene `module.ov_promo`. Subcomandos: `lista`, `mostrar <nombre>`, `pausar`, `reanudar` (también en inglés). `mostrar` deja la pieza en el estado en memoria de la cuenta (`PromoPlayback.State.Forced`, vence a los 90 s) y el siguiente `GET /api/promo/next` de su zona la devuelve, sin respetar pausa ni piezas apagadas; no pasa por encima de una emergencia. Al guardar se rechaza el nombre si coincide con un comando del bot (`CommandService.IsReservedCommandName`) o con un comando propio activo (`cmdReserved`, `cmdCustom`, `cmdInvalid`). El streamer y el Lead Moderator siempre pasan la validación de rol; las respuestas salen de `Resources/bot-messages`, grupo `dpromo`.

Dos capas: el dueño fija el valor por defecto y los **límites** (`promo_settings`: duración mínima y máxima, tamaño mínimo y máximo en %, margen máximo de una zona); el streamer guarda sus cambios aparte (`promo_piece_overrides`: duración, plantilla y tamaño; `promo_zone_overrides`: ancla y márgenes; ambas tablas de tenant con RLS) y vuelve al valor del dueño borrando la fila. Además el dueño declara en el diseño de cada plantilla qué puede cambiar el streamer (`slots`: colores, textos fijos y tipografías, cada uno apuntando a propiedades de una lista cerrada de elementos); el streamer guarda un valor por ajuste en `promo_template_overrides` (JSON validado: colores con la expresión estricta del diseño, tipografías de la lista, textos sin HTML y con variables conocidas), y `GET /api/promo/next` devuelve `style` con lo vigente (se descartan los valores de ajustes que el dueño quitó) para que el overlay lo aplique sobre una copia del diseño. **Mis promos** (tarjetas propias, `promo_own_cards`, tabla de tenant con RLS): texto, icono, enlace https y QR opcional, zona, plantilla, duración e intervalo; cantidad por tier 10 / 20 / 40 / 80 / 200 (`PromoOwnCards.MaxCards`). **Imagen** (fase 5, `image_media_id` + `image_url` en `promo_own_cards`, migración `Add_Promo_Card_Image.sql`): una por tarjeta, `POST/DELETE /api/promo-panel/card/{id}/image`. `PromoImage.Process` mira el contenido (no la extensión): solo PNG/JPEG/WebP reales (sin SVG ni GIF), hasta 1 MB, origen de hasta 4096 px, reducida a 1024 px y recodificada a WebP sin metadatos. Se guarda con nombre aleatorio en la biblioteca de medios (`timerextensible/{canal}/promo/{guid}.webp`, `timer_media_files` categoría `promo`, `usage_count` 1), así que cuenta contra la cuota de almacenamiento del plan (`media_storage_bytes` del tier y `quota.storage_mb`, las mismas comprobaciones que Timer); borrar la tarjeta o la imagen borra el archivo y libera la cuota. Si alguien borra el archivo desde la biblioteca, la FK pone `image_media_id` en NULL y el overlay deja de usarla. El dueño quita la imagen de cualquier canal con `DELETE /api/admin/promo/own-cards/{id}/image` (`promo_own_card_clear_image`, SECURITY DEFINER). La imagen solo se ve en plantillas con un elemento de imagen de origen `piece` (plantilla por defecto `tarjeta-imagen`). Entran a la rotación con id negativo; con `bot_per_own` = 0 (valor por defecto desde 2026-11-29) no hay proporción con las piezas del bot, con un valor mayor salen después de esa cantidad de piezas del bot, y si en la zona no queda ninguna pieza del bot activa salen igual (`PromoOwnCards.OwnTurn`); ninguna se repite antes de `own_min_interval_minutes` ni de su propio intervalo. `!dpromo mostrar` y `lista` las incluyen. **Variables (etapa 2, F10; migración `Add_Promo_Variables.sql`):** `{{commands}}` se arma en el servidor (`PromoCommandsText`, con la lista de `PublicCommandListService`, la misma de la vista pública, que se sacó de `PublicCommandsController`). En `auto` salen los primeros `promo_settings.commands_auto_count` (5; 1-10) que puede usar cualquiera (restricción vacía o `all`), sin alias de 1-2 letras, sin los ocultos de la página pública y sin los de `promo_settings.commands_excluded` (lista JSON del dueño; por defecto Timer, `so`, `raffle` y los de rango/victorias de LoL, porque los comandos por defecto del bot no traen permiso). En `pick` salen los que eligió el streamer (`promo_channel_settings.commands_mode`/`commands_pick`, hasta 8, en su orden, solo si siguen activos; puede elegir también ocultos o con restricción). `GET /api/promo/next` devuelve `commandsText` (caché de 1 min) cuando la pieza o su plantilla usan `{{commands}}`; el overlay ya no llama a la lista pública. **Variables propias** (`promo_channel_settings.custom_variables`, JSON `{nombre: valor}`; `PromoVariables`): nombre `^[a-z][a-z0-9_]{1,23}$` sin las del sistema, valor de hasta 120 caracteres sin `<`/`>` ni otras variables; cantidad por tier 10 / 20 / 40 / 80 / 200 (`PromoVariables.MaxCount`, fila `promoVariables` en `/api/supporters/tier-limits`). Solo en Mis promos: `PUT promo-panel/card` las acepta además de las del sistema y `next` las reemplaza en el servidor (una que ya no existe sale vacía); nunca en piezas del bot ni de terceros. `PromoValidator.VariableRx` y el `fillTemplate` del overlay aceptan dígitos en el nombre. `PromoOverrides` las mezcla: los límites siempre mandan, el catálogo compartido nunca se modifica (se trabaja sobre una copia) y una plantilla de otra zona o apagada se ignora. `GET /api/promo/next` devuelve `scale` y usa la duración mezclada para la espera y para el comando de chat; `GET /api/promo/resolve` devuelve las zonas con la posición del streamer.

### API de Promociones

| Método | Endpoint | Auth | Descripción |
|--------|----------|------|-------------|
| `GET` | `/api/promo/resolve/{alias}` | Anónimo | Clave de la cuenta, zonas e idioma para la fuente de OBS |
| `GET` | `/api/promo/next/{alias}` | Anónimo | Siguiente pieza de una zona, o segundos de espera |
| `GET` | `/api/promo/emergency/{alias}` | Anónimo | Pieza de emergencia activa para el canal, si hay |
| `GET` | `/api/promo-panel/status` | JWT + `overlays` | Fuentes conectadas por variante y avisos |
| `GET` | `/api/promo-panel/catalog` | JWT + `overlays` | Piezas activas, plantillas, zonas, topes, lo que eligió el streamer y el mínimo del plan gratis (`freeMinimum`) |
| `GET` | `/api/promo-panel/stats` | JWT + `overlays` | Entregas y tiempo en pantalla por día y ranking de piezas y tarjetas propias (`days` = 7, 30 o 90) |
| `PUT` | `/api/promo-panel/settings` | JWT + `overlays` | Guardar pausa, piezas apagadas, topes, el comando de chat y los disparadores (inicio de directo, raid: encendido, pieza, espera 0-120 s) |
| `PUT` | `/api/promo-panel/piece/{id}` | JWT + `overlays` | Duración, plantilla y tamaño propios del streamer para una pieza, dentro de los límites del dueño (todo vacío = vuelve al valor del dueño) |
| `PUT` | `/api/promo-panel/zone/{key}` | JWT + `overlays` | Ancla y márgenes propios del streamer para una zona, dentro del margen máximo del dueño |
| `DELETE` | `/api/promo-panel/zone/{key}` | JWT + `overlays` | Devuelve la zona a donde la puso el dueño |
| `PUT` | `/api/promo-panel/card/{id}` | JWT + `overlays` | Crea (id 0) o edita una tarjeta propia del streamer (solo texto, enlace https, icono de la lista); respeta la cantidad de su tier y los límites del dueño |
| `DELETE` | `/api/promo-panel/card/{id}` | JWT + `overlays` | Borra una tarjeta propia |
| `POST` | `/api/promo-panel/show/{pieceId}` | JWT + `overlays` | «Mostrar ahora»: el overlay saca esa pieza en su próxima consulta (id negativo = tarjeta propia); misma regla que `!dpromo mostrar` |
| `PUT` | `/api/promo-panel/commands` | JWT + `overlays` | Cómo se arma `{{commands}}` en el canal: `mode` = `auto` o `pick` y `pick` (hasta 8 nombres, en orden); devuelve el texto resultante |
| `PUT` | `/api/promo-panel/variables` | JWT + `overlays` | Reemplaza las variables propias del streamer (`variables` = {nombre: valor}); cantidad por tier |
| `PUT` | `/api/promo-panel/template/{id}` | JWT + `overlays` | Colores, textos fijos y tipografía del streamer para una plantilla, solo de los ajustes que el dueño declaró (`slots` del diseño); vacío = valores del dueño |
| `PUT` | `/api/promo-panel/own-template/{id}` | JWT + `overlays` | Crea (id 0) o edita una plantilla propia del streamer (`name`, `zone`, `design`, `sourceTemplateId` al duplicar); mismo validador del dueño con los topes del streamer; cantidad por tier |
| `DELETE` | `/api/promo-panel/own-template/{id}` | JWT + `overlays` | Borra una plantilla propia; sus promos vuelven a la plantilla del bot |

**Plantillas propias (Mis plantillas, etapa 2 F11a).** Tabla `promo_own_templates` (tenant + RLS): nombre, zona, diseño JSON, plantilla del dueño de la que se duplicó y `hidden_by_admin`. Se editan con el mismo editor del dueño, sin `slots`; las imágenes son `media:<id>` de la galería de la cuenta (`timer_media_files`, se comprueba que sean del canal y suman a su cuenta de uso) o las `asset:`/`builtin:` que ya vienen en una plantilla del dueño. Los textos fijos aceptan las variables propias del streamer, que el servidor reemplaza al servir. Topes en `promo_settings` (`own_tpl_max_width/height`, `own_tpl_max_elements`, `own_tpl_max_kb`; por defecto 1920×1080, 30 y 64 KB) y cantidad 10/20/40/80/200 por tier. Una promo propia la usa con `promo_own_cards.own_template_id`; si está borrada, oculta o es de otra zona, sale la plantilla del bot. `next` devuelve `images` ("media:<id>" → dirección) para que el overlay dibuje la galería. Nunca se usan en piezas de terceros.

**Plantillas propias en piezas del bot y moderación (F11b).** `promo_piece_overrides.own_template_id` guarda la plantilla propia elegida para una pieza del bot (`PUT /api/promo-panel/piece/{id}` acepta `ownTemplateId`; nunca en piezas de terceros). En la pieza fija de una cuenta gratis rige el candado (`PromoOwnTemplates.FreeLock`): un texto con `{{title}}` y un QR o un texto con `{{link}}`, encendidos, dentro del lienzo, con opacidad ≥ 70 %, sin parpadeo y a los tamaños mínimos del dueño, y un lienzo de al menos el % fijado de la plantilla del bot (`promo_settings.free_lock_canvas_percent`, `free_lock_title_px`, `free_lock_qr_px`, `free_lock_link_px`; por defecto 60 %, 20, 64 y 16 px). Se revisa al guardar y al servir; si no cumple, sale la plantilla del bot. El dueño ve y oculta las plantillas de todos los canales desde la pestaña «Plantillas de streamers» del admin (funciones `SECURITY DEFINER` `promo_own_templates_all`, `promo_own_template_set_hidden` y `promo_media_public` para la vista previa de imágenes).

El módulo es `module.ov_promo`. El catálogo (piezas, plantillas, zonas y topes globales) lo edita el dueño desde el área de administración. El dueño también ve y oculta las tarjetas propias de todos los canales desde la pestaña «Tarjetas propias» del admin (`/api/admin/promo/own-cards`); la tabla tiene RLS, así que la lectura y el cambio pasan por las funciones `SECURITY DEFINER` `promo_own_cards_all()` y `promo_own_card_set_hidden()`. **Disparadores** (`promo_channel_settings.trigger_*`): `PromoTriggerService` se activa al empezar el directo (desde `StreamStatusService.SetStreamOnlineAsync`, no en la rehidratación al arrancar; enfriamiento de 15 min) y al recibir una raid (desde `EventAlertsService.TriggerAlertAsync("raids")`; enfriamiento de 3 min), espera la demora configurada y luego fuerza la pieza elegida (como «Mostrar ahora») o marca `RotateNowUntil` para que la siguiente pieza de la rotación salte la espera. Respetan la pausa del streamer. **Una pieza a la vez** (`promo_settings.one_at_a_time`, encendido por defecto, interruptor del dueño en Topes): mientras una zona tiene una pieza en pantalla, las demás esperan (`PromoPlayback.OtherZoneBusySeconds`; la espera también cuenta la pausa entre piezas), incluidas las pedidas con el comando, «Mostrar ahora» o un disparador. Apagado, cada zona va por su cuenta. Dentro de una zona las piezas nunca se superponen en ningún caso: el bucle del overlay muestra una, espera a que termine y solo entonces pide la siguiente.

---

## Sorteo

El overlay del sorteo (`/overlay/giveaway`) muestra la tarjeta del sorteo con el comando de entrada y el número de participantes, las últimas entradas, una ruleta de nombres que se detiene en el ganador, los ganadores con su cuenta regresiva de respuesta y confeti. La ruleta solo recorre a quienes siguen participando y mantiene los mismos nombres durante toda la vuelta. Usa el mismo motor visual que Song Request (tema, fuente, animación de entrada y salida) y tiene sus propias pestañas de editor, tema, texto, animaciones y sonido. Los sorteos se gestionan desde el panel (pestañas Crear, Requisitos, Pesos, Activo, Participantes, Historial, Plataformas, Mensajes, Comandos, Configuración, Overlay, Editor, Tema, Texto, Animaciones, Sonido y Debug).

### Funciones

| Función | Descripción |
|---------|-------------|
| Selección ponderada | Suscriptores, VIP, tiempo de visualización, bits y racha de subs aumentan la probabilidad de ganar |
| Requisitos de entrada | Seguidor, suscriptor, tiempo mínimo de visualización, antigüedad de la cuenta, antigüedad del follow, mensajes en el chat |
| Anti-trampa | Detección de IP duplicada (con hash) y detección de múltiples cuentas |
| Varios ganadores | Varios ganadores más ganadores de respaldo |
| Tiempo de respuesta | Se vuelve a sortear o se promueve a un respaldo si el ganador no responde a tiempo |
| Enfriamiento de ganadores | Los ganadores recientes no pueden participar durante N días |
| Anuncios en el chat | Avisos de inicio, recordatorios, ganadores y falta de respuesta |
| Sistema de rifas | Una rifa aparte, más simple, con importación de participantes de una sesión del timer |

### API de sorteos

| Método | Endpoint | Descripción |
|--------|----------|-------------|
| `POST` | `/api/giveaway/start` | Inicia un sorteo |
| `POST` | `/api/giveaway/end` | Lo termina y selecciona ganadores |
| `POST` | `/api/giveaway/cancel` | Cancela el sorteo activo |
| `POST` | `/api/giveaway/reroll` | Vuelve a seleccionar un ganador |
| `GET` | `/api/giveaway/active` | Estado del sorteo activo |
| `GET` | `/api/giveaway/history` | Sorteos anteriores |
| `GET` | `/api/giveaway/participants/detail` | Participantes con estado, peso, probabilidad y roles |
| `POST` | `/api/giveaway/participants/{verb}` | `choose`, `reroll`, `remove`, `open`, `close` o `finish` |
| `GET` | `/api/giveaway-overlay/{alias}` | Estado público para el overlay de OBS |
| `GET` | `/api/giveaway/statistics` | Estadísticas |

---

## Overlay del Árbol de regalos

El Árbol de regalos (`/overlay/gift-tree?channel={login}`, 1920 × 1080, transparente) muestra el árbol del canal en el directo: regalos que caen, el robo de la estrella, las metas y la apertura de cada regalo con su mensaje, el dibujo aprobado y voz. La arquitectura está en [GIFT_TREE.md](GIFT_TREE.md) y el manual en `/dashboard/docs/gift-tree/overlay`.

- **Conexión.** La página lee `GET /api/gift-tree/overlay/{alias}` (anónimo; foto y clave del overlay), se une a `overlay_{clave}` en `/hubs/overlay`, se registra como `gift_tree` y declara la variante `all`: un solo enlace sirve para Twitch y Kick. También funciona con el árbol en borrador.
- **Eventos.** `GiftTreeState` trae la foto completa (árbol, escena, regalos, estrella, metas y los ajustes del overlay) y se vuelve a mandar al guardar el panel o tras cambios de moderación. `GiftTreeAlert` trae un aviso con `kind`: `gift` (regalo pagado, nunca el mensaje), `star` (estrella tomada o robada), `goal` (meta cumplida) u `open` (regalo abierto con mensaje y dibujo aprobado; un anónimo nunca revela la cuenta).
- **Voz.** Al abrir un regalo, la voz de la pestaña Voz del panel solo se genera si hay un overlay `gift_tree` conectado, y toma el turno de audio del canal (`ChannelAudioGate`). Con la apertura automática, solo los primeros N regalos seguidos llevan voz (`overlay.maxVoicesInRow`, 10 por defecto).
- **Ajustes.** `settings.overlay` en `gift_tree_events.settings`: posición y visibilidad de los bloques (árbol, avisos, apertura, meta siguiente, QR, marca de Decatron), tema y texto, animaciones y tiempos, sonidos, modo de escena (`full`, `tree`, `snow`) con lo que se ve, avisos por tipo (interruptor, título con variables, disposición, datos, tamaños, mínimo en USD para `gift`, que filtra el servidor) y las fases y la disposición de la apertura (`side`, `top`, `message`, `drawing`).
- **Panel.** `/features/gift-tree`, fila «Overlay de OBS»: Enlace (con «Probar», `POST /api/gift-tree/overlay-simulate`, que no escribe nada), Editor, Tema, Texto, Animaciones, Sonido, Escena, Avisos, Apertura. `GET /api/gift-tree/overlay-status` informa los overlays conectados y avisa si el mismo overlay está abierto más de una vez.

---

## Overlay de la cola de jugadores

El overlay de la Cola de jugadores (`/overlay/player-queue?channel={login}`, transparente) muestra quién juega, quién sigue y cómo entrar. La arquitectura está en [PLAYER_QUEUE.md](PLAYER_QUEUE.md) y el manual en `/dashboard/docs/player-queue/overlay`.

- **Conexión.** La página lee `GET /api/player-queue/overlay/{alias}` (anónimo; estado público, diseño activo y clave del overlay), se une a `overlay_{clave}` en `/hubs/overlay`, se registra como `player_queue` y declara su variante: `all` por defecto, o `twitch` / `kick` con `source=` para mostrar solo a quienes entraron desde esa plataforma.
- **Eventos.** `PlayerQueueState` trae el estado público (abierta o cerrada, modo, cupos, grupo, fila con plataforma, rol, prioridad y el plazo de `!listo`) y se manda con cada cambio de la cola. Nunca incluye el Riot ID ni el ID de juego.
- **Diseños.** Tres diseños base (lista completa 520 × 780, barra horizontal 1920 × 110, tarjeta mínima 440 × 390) con cuatro bloques (encabezado, jugando ahora, siguen, cómo entrar) que se mueven, cambian de tamaño u ocultan; interruptores de contenido, cuántas personas se ven, títulos propios, qué hacer con la cola cerrada (ocultar o mostrar «Cola cerrada»), tema, fuente y animaciones (entra, le toca, pasa al final, cambio de modo, aparecer y desaparecer). Solo se dibuja a quien entra entero; el resto va a «… y N más». Los diseños se guardan en `player_queue_designs` (hasta el tope del plan) y uno es el activo; sin diseños guardados el overlay muestra la lista por defecto.
- **Tarjeta de Decatron.** Sale en el plan gratis; desde Supporter se puede ocultar (`PUT /api/player-queue/overlay-promo`).
- **Panel.** `/features/player-queue`, fila «Overlay de OBS»: Enlace (tres enlaces, diseños guardados, tarjeta de Decatron, overlays conectados con `GET /api/player-queue/overlay-status`), Editor, Contenido, Estilo, Animaciones, con su propio «Guardar diseño».

---

## Otros overlays

Estos overlays se configuran desde sus propias páginas del panel; sus manuales están en `/dashboard/docs`.

| Overlay | Qué muestra | Pestañas de configuración |
|---------|-------------|---------------------------|
| Chat (`/overlay/chat`) | Mensajes y burbujas del chat con insignias y emotes, de Twitch, Kick o ambos (`source`) | Guía, General, Burbujas, Mensajes, Fuentes, Emotes, Filtros, Tema, Texto, Animaciones, Editor |
| Speak chat (`/overlay/speak-chat`) | Reproduce mensajes del chat y canjes como texto a voz | Guía, General, Activación, Comandos de voz, Voz del canal, Biblioteca de voces, Solicitar voz, Mis voces, Filtros, Overlay, Créditos, Historial, Pruebas |
| Mascotas (`/overlay/pets`) | Una mascota que reacciona a alertas, chat y comandos | Mascota, Comportamiento, Reacciones, Comandos, Overlay, Probar |
| Juegos (`/overlay/games`) | Tarjetas con datos de juego de las cuentas vinculadas | Cuentas, Juegos, Detección, Diseño, Overlay |
| Partida en vivo (`/overlay/live`) | Estado de la partida en curso | Diseño, Overlay |
| Gacha (`/overlay/gacha`) | Tiradas de gacha de los espectadores | |
| Torneo (`/overlay/torneo/{token}`) | Datos de un participante para su stream | Consulta [Overlay y widget de torneos](#overlay-y-widget-de-torneos) |

---

## Overlay de Speak Chat

Speak Chat (`/overlay/speak-chat?channel={login}`) lee en voz alta los mensajes del chat. El manual está en `/dashboard/docs/speak-chat`.

- **Panel.** `/features/speak-chat` (`SpeakChatConfig.tsx`, una pestaña por archivo en `speakchat/v2/`): 13 pestañas con una columna fija a la derecha (vista previa, estado de OBS, saldo y prueba rápida). El botón de guardar solo se enciende con cambios. Los textos están en `speakchat.json` (clave `v2`).
- **Configuración.** Un documento JSON por canal en `speak_chat_configs` (`GET`/`POST /api/speakchat/config`), con las secciones `global`, `activation`, `voice`, `filters` y `overlay`. Al guardarlo se envía `SpeakChatConfigChanged` a los overlays del canal; `POST /api/speakchat/overlay/reload` hace lo mismo a pedido, y `GET /api/speakchat/config/overlay/{channel}` es la lectura anónima que usa la fuente de OBS.
- **Activación.** `SpeakChatService.ProcessChatMessageAsync` corre con cada mensaje del chat y `ProcessChannelPointRedemptionAsync` con los canjes que traen texto. Las reglas son `command` (el comando debe coincidir completo, seguido de un espacio o del fin del mensaje), `bits` (mínimo de bits), `channelPoints` (id de la recompensa), `roles` y `all`; gana la primera regla activa que coincide. Una regla `command` puede traer su propia `voice` (`engine` más `standardVoice`, `pollyVoice` o `fishVoice`, combinada sobre la voz del canal), sus propios `cooldownSeconds` y `perUserCooldownSeconds` (ausentes = heredan los del canal; usan contadores propios) y `noBalance` (`silence` por defecto o `standard`). Con voz de pago propia, el comando comprueba el saldo antes de pedir turno de audio y, si no alcanza, no suena y el bot avisa en el chat como mucho una vez cada 5 minutos por canal y comando. La cantidad de comandos con voz propia tiene tope por rango (`SpeakChatCommandVoice.MaxVoiceCommandsFor`: 3, 10, 30, 100, 500) y se valida al guardar; una config que ya lo superaba no se recorta, solo se impide que crezca. `GET /api/speakchat/config` devuelve `limits {max, used}`. **Twitch y Kick.** El chat de Kick llega a Speak Chat desde `KickWebhookController` (`chat.message.sent`): la cuenta se resuelve con `AccountChannelResolver` por el id de Kick y el mensaje se procesa bajo la clave de overlay de la cuenta (el login de la fila principal), así que la configuración, los créditos, los enfriamientos y la cola de audio son los de la cuenta y no los de la plataforma. `ProcessChatMessageAsync` recibe `platform` (`twitch`|`kick`) y `replyChannel`; la plataforma se elige con el enlace de OBS (`?source=all|twitch|kick`, como Chat en pantalla), no en la configuración: antes de generar audio el servicio cuenta los overlays `speak_chat` conectados que aceptan la plataforma del mensaje (`OverlayHub.CountOverlayVariants`: `all` + esa plataforma; un overlay sin variante declarada cuenta como `all`) y, si no hay ninguno, el mensaje se descarta sin sintetizar ni cobrar; un enlace viejo se resuelve a su variante de antes (login de Twitch = `twitch`), así que las configuraciones antiguas siguen leyendo solo Twitch hasta que se use el enlace «Todo». Bits y puntos de canal nunca coinciden con Kick. Una regla puede traer aún un `platform` opcional (`all`|`twitch`|`kick`); sin él no restringe, y el panel no lo muestra. `SpeakChatMessage` lleva `platform`. El overlay de OBS resuelve su enlace con `GET /api/speakchat/resolve/{alias}`, se une a `overlay_{overlayKey}`, declara su variante con `SetOverlayVariant` (`?source=all|twitch|kick`) e ignora los mensajes de otras plataformas; al soltar el turno de audio solo cuentan como oyentes los overlays que aceptan la plataforma del mensaje. `GET /api/speakchat/status` informa los overlays conectados por variante y los avisos `mixed`/`repeated`. Una sesión de Kick edita la configuración de la fila principal (`OwnerAsync`). Los moderadores líderes cuentan como moderadores. Un canje puede llegar dos veces (mensaje del chat y evento), así que los repetidos del mismo canal, recompensa y usuario se descartan durante 30 segundos.
- **Filtros.** Enfriamientos global y por usuario (en memoria), un largo máximo que recorta en la última palabra completa, palabras bloqueadas (sin distinguir mayúsculas; `filters.blockedWordsMode` es `whole` para palabra completa o `partial` para cualquier fragmento, y las configuraciones sin el campo siguen en parcial) y usuarios bloqueados. Los enfriamientos solo se registran cuando el mensaje ya pasó todos los filtros.
- **Limpieza del texto.** `filters.cleanup` (`links`: `keep`|`remove`|`replace`, `emotes`, `repeats`, `emojis`) lo aplica `SpeakChatTextCleaner` al inicio de `SpeakAsync`, antes de `maxChars`, de las palabras bloqueadas y del cobro. Una config sin `cleanup` no se limpia (solo se arreglan las etiquetas `[emote:id:nombre]` de Kick); una config nueva trae enlaces y emotes quitados y letras repetidas acortadas. Los emotes salen de `text-without-emotes` de los metadatos y del `EmoteCatalogService` de la cuenta (con tope de 1,5 s); si algo falla se lee el texto original. `POST /api/speakchat/estimate` devuelve el texto limpio y el costo sin generar audio, `/test` usa la misma limpieza y `GET /api/speakchat/fallbacks` cuenta las lecturas de 7 días que cayeron a voz estándar (del libro mayor, nota «Respaldo de voz premium»).
- **Muestras de voz.** `GET /api/tts/voice-sample?engine=piper|polly&voice=…&quality=…` (`TtsVoicesController`) sintetiza una frase fija por idioma con una voz del catálogo (no admite voces fuera de él) y devuelve el enlace; queda en el caché de audio, así que solo la primera vez cuesta síntesis (Polly, una frase corta; no cobra créditos). La Biblioteca de voces la usa para escuchar las voces estándar y premium.
- **Registro de uso.** `speak_chat_usage_log` (migración `Speak_Chat_Usage_Log.sql`, por tenant, 30 días, sin el texto del mensaje): `SpeakAsync` escribe una fila por cada mensaje que activó una regla con su resultado (`spoken`, `no_audio`, `blocked_word`, `blocked_user`, `cooldown_global`, `cooldown_user`, `empty`, `no_overlay`, `no_balance`, `queue_full`, `duplicate`), motor, voz y créditos estimados; un fallo al registrar nunca corta la lectura. `GET /api/speakchat/usage-log?days=7|30` lo resume por resultado, comando y usuario. La síntesis de Fish puede llevar `FishAudio:Temperature` (0 a 1; sin valor, la de Fish), que se lee en caliente: el audio ya en caché no cambia.
- **Voz y créditos.** El motor es `piper` (estándar, a cargo de la cuota estándar) o `polly` (premium, cobrado en créditos con `GenerateWithCreditsAsync`); sin créditos premium cae a la voz estándar. `GET /api/speakchat/usage` devuelve el saldo. `POST /api/speakchat/test` genera audio real para un mensaje de prueba y exige que la función esté activa.
- **Entrega.** La URL del MP3 generado llega al overlay en un evento `SpeakChatMessage` (usuario, texto, URL del audio, volumen y aspecto). El overlay reproduce los mensajes de uno en uno y mantiene el globo el tiempo configurado. Si no hay un overlay `speak_chat` conectado, el servidor deja una advertencia en el registro, porque no se va a oír nada.

---

## Overlay de chat y emotes

El overlay de chat (`/overlay/chat?channel={login}`, con `source=twitch|kick` opcional) dibuja el chat del canal como lista o como burbujas. El manual está en `/dashboard/docs/chat`.

- **Entrega.** `ChatOverlayService` emite `ChatMessage` al grupo `overlay_{login}` de SignalR solo cuando un overlay se registró como `chat`. Los mensajes llevan fragmentos ya analizados (texto y emotes), insignias y, en el chat compartido de Twitch, el canal de origen (`source_broadcaster_user_*` de EventSub). Los bots marcados como «ocultar del overlay» en la lista de bots se descartan antes de emitir.
- **Configuración.** Un documento JSON por canal (`GET`/`PUT /api/chat-overlay/config`, sección `moderation`), mezclado sobre los valores por defecto al cargar para que los documentos antiguos sigan funcionando. `GET /api/chat-overlay/status` informa los overlays conectados, `POST /api/chat-overlay/test` envía un mensaje de prueba, y `GET /api/chat-overlay/emotes` con `POST /api/chat-overlay/emotes/refresh` exponen el catálogo de emotes que usa el editor. El overlay lee `GET /api/chat-overlay/config/overlay/{channel}`.
- **Catálogo de emotes.** `EmoteCatalogService` combina capas de menor a mayor prioridad: el set global de Decatron, los globales de FFZ, BTTV y 7TV, luego los sets del canal (FFZ, BTTV, 7TV) y por último los emotes propios del canal. Los resultados de cada proveedor se guardan en caché (globales 6 h, sets del canal 10 min, reintento a 1 min tras un error) y se sirve la última respuesta buena si un proveedor falla.
- **Emotes propios.** `ChannelEmoteService` y `EmoteImageProcessor` validan las subidas (PNG, GIF, WebP o JPEG, hasta 2 MB, de 8 a 2048 px, hasta 150 cuadros), generan variantes WebP de 32, 64 y 128 px de alto y las guardan en `Emotes:AssetsPath` (se sirven en `/uploads/emotes/{userId}/{key}/{scale}.webp`). Los modos de subida son `owner`, `staff` (por defecto), `approval` y `list`; los topes por plan son 150, 400, 1000 y 3000 emotes activos (`EmoteTierLimits`), con un máximo de 100 pendientes por canal. Los endpoints de gestión están en `/api/channel-emotes` (sección `moderation`; la configuración y las personas permitidas piden `control_total`).
- **Endpoints públicos.** `GET /api/public/emotes/{channel}` lista los emotes activos de un canal (URLs absolutas, con CORS, los usa la extensión del navegador), con endpoints de subida, reporte y emotes propios para usuarios con sesión; el set de la plataforma sale de `/api/public/global-emotes` y se gestiona en `/api/admin/global-emotes` (papelera de 30 días).

---

## Overlay y widget de torneos

Torneos (consulta `/dashboard/docs/tournaments/look` en la aplicación) tiene dos piezas públicas para OBS y sitios de terceros. Ninguna necesita inicio de sesión y las dos responden con CORS abierto (política `TournamentEmbed`), a diferencia del resto de la API.

| Pieza | URL | Qué es |
|-------|-----|--------|
| Overlay del participante | `/overlay/torneo/{token}` | Overlay transparente para el OBS de un participante. El token de 32 bytes es la única llave; lo puede generar el participante (desde "Mi inscripción") o el organizador, y regenerarlo invalida el anterior. La página consulta `GET /api/overlay/torneo/{token}` (un token desconocido responde 404) |
| Widget de ranking | `/embed/torneo/{canal}/{edicion}/ranking` | Clasificación para un `<iframe>` o una fuente de navegador de OBS. Se refresca cada 30 s. Parámetros: `bg=transparent`, `layout=bar` (barra horizontal en lugar de lista), `limit=N` (20 por defecto en la lista, 8 en la barra), `theme=light` o `dark`. Datos: `GET /api/embed/torneo/{canal}/{edicion}/ranking`, con un límite de 60 solicitudes por minuto por IP |

Tamaños sugeridos de los dos enlaces de widget que muestra el panel: lista 400 x 600, barra inferior 1920 x 80.

---

## Arquitectura en tiempo real

Los overlays se comunican con el backend mediante hubs de SignalR; la mayoría usa el hub compartido de overlays.

### Flujo de conexión

```mermaid
sequenceDiagram
    participant OBS as Fuente de navegador de OBS
    participant Overlay as Página del overlay
    participant Hub as Hub de SignalR (/hubs/overlay)
    participant Service as OverlayNotificationService
    participant Backend as Servicios del backend

    OBS->>Overlay: Carga la URL
    Overlay->>Hub: Conecta (reconexión automática)
    Overlay->>Hub: JoinChannel(canal)
    Overlay->>Hub: RegisterOverlay(canal, tipo)
    Hub->>Hub: Agrega al grupo overlay_{canal}

    Backend->>Service: Ocurre un evento (sub, bits, comando...)
    Service->>Hub: SendToChannel(canal, evento, datos)
    Hub->>Overlay: Envía el evento al grupo
    Overlay->>Overlay: Dibuja la alerta / actualiza el estado
```

### De dónde vienen los eventos

```mermaid
flowchart TB
    subgraph Twitch["Twitch"]
        ES["Conduit de EventSub<br/>(shards WebSocket)"]
        IRC["Chat IRC"]
    end

    subgraph Backend["Backend de Decatron (.NET 8)"]
        Notif["EventSubNotificationHandler"]
        Bot["TwitchBotService"]
        EAS["EventAlertsService"]
        TES["TimerEventService"]
        TS["TipsService"]
        GS["GiveawayService"]
        NPS["NowPlayingBackgroundService"]
        ONS["OverlayNotificationService"]
        Hub["OverlayHub"]
    end

    subgraph Overlays["Fuentes de navegador de OBS"]
        O["Timer, Alertas de eventos, Alertas de sonido,<br/>Now Playing, Propinas, Shoutout, Sorteo,<br/>Rueda, Chat, Mascotas, ..."]
    end

    ES --> Notif
    IRC --> Bot
    Notif --> EAS
    Notif --> TES
    Notif --> GS
    Bot --> ONS
    EAS --> ONS
    TES --> ONS
    TS --> ONS
    GS --> ONS
    NPS --> ONS
    ONS --> Hub --> O
```

### Puntos clave del diseño

1. **Un hub compartido con grupos por canal.** Los overlays se conectan a `/hubs/overlay` y se unen al grupo `overlay_{nombreCanal}`. Los eventos se envían al grupo correcto. Song Request usa `/hubs/songrequest` y la traducción en vivo `/hubs/translation`.
2. **OverlayNotificationService es el despachador central.** Los servicios del backend lo usan, mediante `IHubContext<OverlayHub>`, para enviar mensajes sin tener una conexión de SignalR propia.
3. **Acceso anónimo.** Los endpoints de overlays y las conexiones al hub no requieren autenticación, porque las fuentes de navegador de OBS no pueden enviar un JWT. El nombre del canal en la URL es la clave de enrutamiento; el reproductor de Song Request además requiere su clave privada.
4. **Variante por plataforma.** Después de registrarse, un overlay puede indicarle al hub qué variante muestra (`all`, `twitch` o `kick`) con `SetOverlayVariant`.
5. **Colas de alertas.** Los overlays que muestran alertas en secuencia (alertas de eventos, alertas de sonido, propinas) mantienen una cola interna para que las alertas se reproduzcan una a la vez y en orden.

---

## Referencia de eventos de SignalR

### Métodos del hub (cliente a servidor) en `/hubs/overlay`

| Método | Parámetros | Descripción |
|--------|------------|-------------|
| `JoinChannel` | `channel: string` | Se suscribe al grupo de overlays de un canal |
| `LeaveChannel` | `channel: string` | Cancela la suscripción al grupo de un canal |
| `RegisterOverlay` | `channel: string, overlayType: string` | Indica qué overlay es esta conexión (se llama justo después de `JoinChannel`) |
| `SetOverlayVariant` | `variant: string` | `all`, `twitch` o `kick` (se llama después de `RegisterOverlay`) |

### Eventos del servidor al cliente

| Evento | Contenido | Lo usa |
|--------|-----------|--------|
| `ShowShoutout` | Datos del shoutout (usuario, URL del clip, configuración) | Shoutout |
| `ShowEventAlert` | Datos de la alerta (tipo, usuario, cantidad, medios, URL de TTS) | Alertas de eventos |
| `EventAlertsConfigChanged` | Datos de configuración | Alertas de eventos |
| `ShowSoundAlert` | URL del medio, configuración, estilos | Alertas de sonido |
| `ShowTipAlert` | Donante, monto, mensaje, medios, TTS | Propinas |
| `ConfigurationChanged` | `{ channel }` | Overlays que recargan su configuración |
| `RefreshOverlay` | ninguno | Fuerza un refresco |
| `StartTimer`, `PauseTimer`, `ResumeTimer`, `ResetTimer`, `StopTimer` | Estado del timer | Timer |
| `AddTime` | `{ seconds, source, username }` | Timer |
| `TimerTick` | `{ remainingSeconds }` | Timer |
| `TimerEventAlert` | Tipo de evento, usuario, tiempo agregado, medios | Timer |
| `TimerStateUpdate` | Estado completo del timer | Timer |
| `TimerCommandExecuted` | `{ command, parameters }` | Timer |
| `HappyHourStarted`, `HappyHourEnded` | Ventana de la happy hour | Timer |
| `NowPlayingUpdate` | Título, artista, carátula, progreso | Now Playing |
| `NowPlayingStopped` | ninguno | Now Playing |
| `GiveawayParticipantJoined` | Datos del participante | Sorteo |
| `WheelSpin`, `WheelRaffleJoin`, `WheelConfigChanged` | Resultado del giro, participante, configuración | Rueda |
| `GachaPull` | Resultado de la tirada | Gacha |
| `PetEvent`, `PetConfigChanged` | Estímulo de la mascota, configuración | Mascotas |
| `GameOverlayState`, `GameOverlayConfigChanged`, `LiveMatchState`, `LiveOverlayConfigChanged` | Estado de la partida, configuración | Juegos, Partida en vivo |
| `ChatMessage` | Línea de chat con insignias y emotes | Chat |
| `GiftTreeState`, `GiftTreeAlert` | Foto del árbol; aviso (`gift`, `star`, `goal`, `open`) | Árbol de regalos |
| `PlayerQueueState` | Estado público de la cola (sin Riot ID ni ID de juego) | Cola de jugadores |
