# Series de Minecraft (`/features/series`)

> English: [../SERIES.md](../SERIES.md)

El streamer organiza una serie de Minecraft y decide quién juega. Crea la serie en el panel (modpack o versión, dirección de su servidor, reglas y requisito para entrar) y su comunidad pide entrar desde Decatron Launcher. Sirve igual para Twitch y Kick.

**Estado: en prueba.** Solo la ven los canales de prueba (ver [Configuración](#configuración)). El panel, el launcher y la puerta del servidor ya funcionan juntos.

## Cómo está hecha

| Parte | Dónde | Qué hace |
|---|---|---|
| Reglas puras | `Decatron.Services/Series/SeriesRules.cs` | Validación de los datos, dirección del servidor, estados y quién entra |
| Almacén | `SeriesStore.cs` | Cada operación sobre las tablas con la hora inyectada: crear, editar, cambiar de estado, pedir entrar, aceptar, rechazar, expulsar y bloquear |
| Color y redes | `SeriesLook.cs` + `series-extension/accent.ts` | Qué enlaces valen para cada red, y el color ajustado para que se lea |
| Patrocinadores | `SeriesSponsors.cs` | Qué se guarda de cada uno, su orden y el límite del plan |
| Noticias | `SeriesNews.cs` | Publicar, editar, fijar y borrar |
| Calendario | `SeriesEvents.cs` | Cálculo de fechas con su zona horaria, límites y cambios de una sola fecha |
| Avisos | `SeriesNotices.cs` (reglas), `SeriesNoticeService.cs` (manda cada minuto) + `SeriesController.Notices.cs` | Qué se avisa por Discord y por el chat, sus textos, la cola y los reintentos |
| Banner | `SeriesBanner.cs` + `series-extension/banner.ts` | Qué se guarda del diseño, y la función que lo dibuja en el navegador |
| Dentro de Minecraft | `SeriesGameLook.cs`, `SeriesGameLive.cs`, `SeriesGameImages.cs`, `SeriesTemplates.cs`, `SoundMediaProcessor.cs` + `series-extension/game/` | Qué se guarda del diseño, los datos en vivo, las imágenes y GIF, la canción, las plantillas propias y el dibujo en el navegador |
| Servicio | `SeriesService.cs` (singleton) | Puerta de entrada: contexto de la base, dueño, límites del plan e imágenes |
| Modpacks | `ModrinthPacks.cs` | Busca modpacks en Modrinth y comprueba la versión elegida al guardar |
| Modpack propio | `SeriesPackFile.cs`, `SeriesPacks.cs`, `SeriesPackDisk.cs` + `SeriesController.Packs.cs` + `series-extension/pack/` | Lee y revisa el archivo en el navegador; comprueba lo subido, guarda las versiones y las publica |
| Puerta del servidor | `SeriesGate.cs` + `SeriesGateController.cs` | Clave de la serie y lista de cuentas de Minecraft que pueden entrar |
| Límites por plan | `SeriesTierLimits.cs` | Series activas, guardadas, patrocinadores y jugadores |
| Controlador | `Decatron.Controllers/SeriesController.cs` | API del panel e imágenes públicas |
| Panel | `ClientApp/src/pages/features/SeriesConfig.tsx` + `series-extension/` | Guía, Mis series y Bloqueados; cada serie tiene General, Aspecto, Noticias, Calendario, Avisos, Juego y servidor, Quién entra, Solicitudes y Jugadores |
| Textos | `ClientApp/public/locales/{es,en}/series.json` | Panel y mensajes de error |

## Modelo de datos

Migración `Decatron.Data/Migrations/Add_Series.sql` (idempotente; tablas por tenant con seguridad por filas, y el módulo del plan `module.series`).

| Tabla | Para qué |
|---|---|
| `game_series` | La serie: código público, datos, estado, fechas, versión, modpack, dirección, reglas, pregunta y requisito (`entry`, jsonb) |
| `game_series_members` | Una fila por persona y serie: cuenta de Decatron, cuenta de Minecraft, respuesta y estado |
| `game_series_blocks` | Bloqueos del streamer; `series_id` vacío = en todas sus series |
| `game_series_events` | Eventos del calendario, en hora local con su zona, y las fechas canceladas o movidas (migración `Add_Series_Events.sql`) |
| `game_series_notices` | Avisos enviados, en espera o fallidos; una clave única evita que uno salga dos veces (migración `Add_Series_Notices.sql`). Los ajustes de cada serie están en `game_series.notices` (jsonb); vacío = todos apagados |
| `game_series_news` | Noticias de la serie (migración `Add_Series_News.sql`). Los patrocinadores están en `game_series.sponsors` (jsonb) |
| `game_series_packs` | Versiones del modpack propio: datos, mods, resultado de la revisión, prueba y publicación (migración `Add_Series_Packs.sql`). La publicada está en `game_series.own_pack_id`; el archivo, en disco |
| `game_series_gates` | Puerta del servidor: huella de la clave y última señal (migración `Add_Series_Gate.sql`). Los mensajes propios están en `game_series.gate_messages` (`Add_Series_Gate_Messages.sql`) |
| `game_series_templates` | Plantillas propias de «Dentro de Minecraft» (migración `Add_Series_Game_Look.sql`). El diseño de cada serie está en `game_series.game_look` (jsonb) |

## Reglas importantes

- **Estados de la serie:** `draft` (borrador), `open` (recibe solicitudes), `closed` (no recibe nuevas; los aceptados siguen) y `ended` (archivada). Abiertas y cerradas cuentan como activas. Para abrirla hace falta la versión de Minecraft, y para borrarla no puede estar activa.
- **Requisito:** cualquiera, seguidores (con días mínimos opcionales), suscriptores (con nivel mínimo), VIP, moderadores o solo una lista de nombres. Los invitados por nombre entran siempre y sin revisión.
- **Aceptación:** revisión manual o entrada directa de quien cumpla el requisito mientras haya lugar.
- **Nunca se adivina un rol.** Si la plataforma no permite saberlo, la solicitud queda por revisar con un aviso. El panel no muestra el rol de nadie.
- Quien ya fue aceptado y pierde su rol sigue en la serie hasta que el streamer lo saque.
- Un rechazado o expulsado no puede volver a pedir; el streamer sí puede aceptarlo después.
- Una cuenta de Minecraft solo puede estar una vez en cada serie.
- **La dirección del servidor** solo la ve y la cambia el dueño del canal; en el panel sale tapada. Los moderadores solo saben si está puesta y los jugadores no la ven: el launcher la recibe al pulsar «Jugar». El equipo del jugador se conecta a ella, así que esconderla del todo no es posible: lo que protege el servidor es la puerta. No se aceptan direcciones de red local.
- Borrar una serie borra sus solicitudes, jugadores, bloqueos propios e imágenes.

## Imágenes

| | Miniatura | Banner |
|---|---|---|
| Dónde sale | Lista de series | Arriba, en la ficha |
| Medida | Hasta 1280×720 | 1920×480 exactos |
| Dónde se edita | Pestaña General | Pestaña Aspecto |

El banner se arma con el editor de los overlays: fondo (color, dos colores o imagen) y hasta 12 capas de texto o imagen. El navegador lo dibuja y sube la imagen terminada junto con el diseño, que se guarda en `banner_design` para volver a editarlo (migración `Add_Series_Banner.sql`). El servidor limpia el diseño y solo acepta imágenes subidas a esa misma serie. Al guardar se borran las que ya no se usan. Sin banner, el launcher muestra la miniatura entera sobre un fondo difuminado.

### Logo, fondo del Inicio, color y redes

Se editan en la pestaña Aspecto (migración `Add_Series_Look.sql`).

| | Dónde sale en el launcher | Reglas |
|---|---|---|
| Logo (`logo_url`) | Lista, ficha e Inicio | Se reduce a 512×512 como máximo y conserva la transparencia. Se guarda al subirlo |
| Fondo (`background_url`) | Inicio, con la instancia de la serie elegida | Se reduce a 2560×1440 como máximo. Sin fondo se usa la miniatura |
| Color (`accent`) | Botones y detalles de la ficha, el Inicio y «Jugar» | `#rrggbb`. El launcher lo aclara u oscurece según el tema hasta que se lea; el panel muestra el resultado. Vacío = el color del launcher |
| Redes (`links`) | Ficha e Inicio, como botones que abren el navegador | Una por red: Twitch, Kick, YouTube, Discord, TikTok, Instagram, X y página web. Vale el usuario o el enlace, que tiene que ser de esa red; en Discord, una invitación. Se guardan como enlaces `https` |

El launcher recuerda el último aspecto que vio de cada serie. Sin conexión conserva el nombre, el color y las redes; las imágenes necesitan internet.

En ventanas bajas el launcher recorta un poco arriba y abajo: el editor marca la zona que siempre se ve (de 72 a 408 px).

## Dentro de Minecraft

Pestaña del mismo nombre: cómo se ven cinco pantallas del juego (carga, entrando, menú principal, pausa y desconectado). Gratis en todos los planes. Se ve con Decatron Launcher 0.2.13 o posterior, en series con Fabric o sin mods (26.4.1, 1.21.1 y 1.20.1), NeoForge (26.4.1 y 1.21.1) y Forge (1.20.1); en las demás versiones el juego se ve como siempre y el panel lo avisa.

El launcher pide el diseño al jugar (`GET /api/launcher/series/{code}/game-look`) y baja solo las imágenes y la canción que le faltan.

**Datos en vivo.** Un texto puede mostrar el estado del servidor; un recuadro, las noticias, las reglas o el próximo evento; y la parte de redes, las de la serie. En el editor se elige en «Qué muestra»; las plantillas de fábrica ya vienen así y los diseños guardados no cambian solos.

| Dato | Qué sale | Si no hay |
|---|---|---|
| Servidor | Encendido y cuántos juegan, o que no responde (más de 75 segundos sin noticias de la puerta) | El texto que escribió el streamer |
| Noticias | La fijada o la última: título y hasta 160 letras del texto | El recuadro no se ve |
| Reglas | Una por renglón, hasta 11 | El recuadro no se ve |
| Redes | Las de la pestaña Aspecto | La parte no se ve |
| Próximo evento | El siguiente del calendario que no esté cancelado: título, día, hora y, si faltan menos de 12 horas, cuánto falta. En la hora de cada jugador | El recuadro no se ve |

Con el juego abierto, el launcher los vuelve a pedir cada minuto (`GET …/game-look/live`) y los deja en un archivo que el mod relee; el mod no se conecta a internet. Si pasan 5 minutos sin datos nuevos, deja de mostrar el servidor. Un launcher anterior al 0.2.15 recibe el diseño con los datos del momento ya puestos y sin el servidor (`SeriesGameLive.cs`).

El próximo evento se ve con Decatron Launcher 0.2.19 o posterior, que lo pide con `events=true`; a uno anterior se le quita ese recuadro. El mod escribe la hora y lo que falta, así que sigue bien aunque se corte internet (`Soon.java` en el repositorio del launcher).

**Música.** Una canción por serie, opcional. Se sube en la tarjeta «Música» (MP3, WAV, OGG, M4A o AAC, hasta 20 MB y 5 minutos) después de confirmar que se puede usar; el bot la convierte a OGG con el volumen igualado (`SoundMediaProcessor.ConvertSongAsync`). Suena con Decatron Launcher 0.2.16 o posterior.

- El streamer elige el volumen y las pantallas: entrando, menú principal y desconectado vienen encendidas; la pausa, apagada. En la carga no suena, porque Minecraft enciende el sonido al terminarla.
- Reemplaza la música del menú de Minecraft. Al entrar al mundo baja en unos 2 segundos y sigue la del juego.
- Respeta los volúmenes «General» y «Música» de cada jugador. El menú lleva un botón para silenciarla, que se mueve pero no se quita; la elección se recuerda por serie.
- Si no se pudo bajar o está dañada, el juego abre igual, sin música.
- Cambiar de plantilla no quita la canción. Hasta 5 canciones guardadas por serie, contando las que se cambiaron ese día.

- El lienzo mide 1920×1080. Partes: texto, imagen o GIF, botón, recuadro con texto y redes; hasta 60 por pantalla. Textos en español e inglés; `{name}` y `{NAME}` ponen el nombre de la serie.
- Lo que el juego necesita (logo de Mojang, barra, estado, motivo, versión, Cancelar, Opciones, Salir, Desconectarse e Ir al menú) se mueve y cambia de estilo, pero no se quita: si falta, el servidor lo repone.
- El fondo es común a todas las pantallas o propio de cada una. En la pausa se ve el mundo.
- Las imágenes se guardan en PNG. Un GIF se convierte en una hoja de hasta 60 cuadros. Cada pantalla puede ocupar hasta 64 MB de memoria; el panel muestra el medidor.
- Plantillas de fábrica: Cine, Aventura, Terror y En blanco. Cada streamer guarda hasta 20 propias y las usa en cualquiera de sus series; las imágenes se copian.
- El diseño se guarda con el botón «Guardar». Las imágenes sin usar se borran al día siguiente.

`game/draw.ts` dibuja igual que el mod `game-look` del repositorio del launcher (`Stage.java`, `Lines.java`, `Motion.java`), y `SeriesGameLook.cs` limpia los mismos campos que lee `Design.java`. Si cambia uno, cambian los tres.

## Modpack propio

Pestaña Juego y servidor. Solo lo sube y publica el dueño del canal; los moderadores ven si hay uno. Se juega con Decatron Launcher 0.2.17 o posterior; uno anterior avisa y no entra.

1. **Archivo:** un `.mrpack` o el `.zip` que exporta Prism Launcher o MultiMC. Los de CurseForge no sirven. Fabric, Quilt, Forge o NeoForge.
2. **Lectura en el navegador** (`pack/`): cada mod, paquete de texturas y shader se busca en Modrinth por su huella. Los que están se descargan de ahí; solo se sube el resto y los ajustes. De una instancia se toman las carpetas del modpack; mundos, capturas, servidores guardados, registros y programas quedan fuera y se listan.
3. **Revisión:** lee la ficha de cada mod y avisa de lo que falta, versiones que no sirven, mods que se declaran incompatibles, otra versión de Minecraft y mods de otro loader. Lo seguro impide abrir; lo dudoso es un aviso. Un choque que nadie declaró no se puede saber.
4. **Permisos:** lo que no está en Modrinth se confirma uno por uno o se quita. Queda registrado quién lo confirmó.
5. **Borrador:** uno por serie. El dueño lo prueba en su launcher. Si la revisión dice que no abre, solo se publica después de probarlo.
6. **Publicar:** define la versión de Minecraft y el loader de la serie. Se guardan las 3 últimas publicadas y se puede volver a cualquiera. Elegir uno de Modrinth lo reemplaza.

El servidor no confía en el navegador: solo acepta `.jar` dentro de `mods/`, descargas de `cdn.modrinth.com`, rutas que no salgan de la carpeta del juego, y ningún programa ni enlace simbólico. Los archivos no son públicos. Hasta 10 000 archivos y 2 GB descomprimido. Con menos de 5 GB libres en el servidor no se reciben modpacks.

## Noticias y patrocinadores

El launcher los muestra en la ficha de la serie. Los patrocinadores, nunca dentro de Minecraft; la noticia, solo si el diseño la incluye.

**Noticias** (pestaña Noticias): título de 3 a 80 letras, texto de hasta 1500 y una imagen opcional que se reduce a 1280×720 como máximo. Se publican al momento, sin el botón «Guardar». Como mucho una fijada: fijar otra suelta la anterior. La fecha es la de publicación y no cambia al editar. Hasta 30 por serie, igual en todos los planes.

**Patrocinadores** (pestaña Aspecto): nombre, página y logo, en el orden que elija el streamer. Solo el nombre es obligatorio; la página tiene que ser una dirección pública y el logo se reduce a 512×512 como máximo. Se guardan con el botón «Guardar».

| Plan | Patrocinadores por serie |
|---|---|
| Gratis | 5 |
| Supporter | 10 |
| Premium | 20 |
| Patrocinador | 30 |
| Fundador | 40 |

Quien baja de plan conserva los que tenía, pero no puede agregar más.

## Calendario

Pestaña Calendario. Un evento lleva título (3 a 80 letras), día y hora, zona horaria, duración opcional (de 5 minutos a 24 horas), detalle opcional (hasta 300 letras) y puede repetirse cada semana, con o sin último día. Se publica al momento, sin el botón «Guardar».

- Se guarda la hora del lugar del streamer, no la universal: un evento semanal sigue a la misma hora cuando cambia el horario de verano. Cada persona lo ve en la hora de su equipo.
- Una sola fecha se puede cancelar o mover (hasta 60 días) sin tocar las demás, y devolverla a como estaba. Si se cambia el día del evento, se olvidan los cambios de las fechas que ya no le tocan.
- El launcher recibe las 8 fechas más cercanas, también las canceladas y la que está en curso. Un evento sin duración se muestra dos horas desde que empieza. En una serie terminada no se envía ninguno.
- Uno semanal cuenta como un evento. Los terminados no cuentan para el límite y se conservan los últimos 20.

## Avisos

Pestaña Avisos. Todo nace apagado y solo funciona con la serie abierta o cerrada a solicitudes.

| Aviso | Dónde | Cuándo |
|---|---|---|
| Antes de cada evento | Discord; chat de Twitch y de Kick | 10, 30 o 60 minutos antes de cada fecha. En el chat, solo si el canal está en directo en esa plataforma y el bot está encendido |
| Antes de cada evento | Decatron Launcher | 10, 30 o 60 minutos antes, a los jugadores aceptados que lo tengan abierto |
| Fecha cambiada o cancelada | Discord | Un minuto después del último cambio |
| Noticia | Discord | Un minuto después de publicarla, con su texto y su imagen |

- **Discord:** un servidor ya vinculado al canal, un canal donde el bot pueda escribir y, si se quiere, un rol para mencionar. Ninguna otra mención del texto notifica a nadie. Solo el dueño del canal o alguien con control total cambia esta parte; los moderadores la ven y pueden cambiar la del chat.
- **Textos:** hasta 300 letras en Discord y en el chat. Uno vacío usa el de fábrica, en el idioma del canal. Datos, en cualquiera de los dos idiomas: `{evento}`, `{minutos}`, `{hora}`, `{fecha}`, `{noticia}`, `{serie}`, `{canal}`. Discord muestra a cada persona su hora; el chat usa la zona horaria del evento.
- **Decatron Launcher:** desde la versión 0.2.19, con un texto en español y otro en inglés; cada persona lee el de su launcher, con su hora. Cada una puede apagar los avisos de una serie o todos. El launcher pregunta cada cinco minutos qué eventos hay en las próximas 24 horas y vuelve a preguntar antes de avisar, para no anunciar uno recién cancelado. Lo puede cambiar un moderador. Estos avisos no salen en «Último aviso», porque cada launcher muestra el suyo.
- **Cambios:** deshacer uno dentro de ese minuto no manda nada. Una fecha movida vuelve a avisar antes de su hora nueva. Agregar o borrar un evento, cambiar solo su título o su detalle, o editar una noticia no avisa.
- **Fallos:** si Discord no responde se reintenta cada minuto, hasta una hora o hasta que empiece el evento. Si falta el canal, el rol o el permiso, no se reintenta. La pestaña muestra el último aviso de cada sitio y, si falló, por qué.
- **Prueba:** el botón manda el mensaje marcado como prueba, sin mencionar a nadie. En el chat sale aunque el canal no esté en directo.

## API

Todo exige sesión, el módulo `module.series`, el nivel `moderation` en el canal y que el canal tenga las series disponibles. La lista de rutas está en [API.md](API.md#series). Las imágenes de la serie son públicas: `GET /api/public/series/assets/{seriesId}/{file}`.

## Decatron Launcher

Rutas en `/api/launcher/series` (`LauncherSeriesController`), con la sesión OAuth de la persona y el permiso `action:series`. Hasta 60 peticiones por minuto y persona.

| Método | Ruta | Qué hace |
|---|---|---|
| `GET` | `/api/launcher/series` | `mine` (las de la persona) y `open` (públicas que reciben solicitudes) |
| `GET` | `/api/launcher/series/{code}` | Detalle y situación de la persona. Lleva `hasAddress`, nunca la dirección |
| `GET` | `/api/launcher/series/{code}/game-look` | El diseño de las pantallas del juego. Con `?live=true`, los datos en vivo van aparte en `live`; con `&events=true`, también los próximos eventos |
| `GET` | `/api/launcher/series/{code}/game-look/live` | Solo los datos en vivo |
| `GET` | `/api/launcher/series/event-notices` | Los eventos de las próximas 24 horas de las series donde la persona está aceptada y el aviso está encendido, con sus textos |
| `POST` | `/api/launcher/series/{code}/play` | Da un pase para la puerta y `serverAddress`, solo a un aceptado con la serie activa. Se repite cada `renewSeconds` mientras el juego está abierto |
| `POST` | `/api/launcher/series/{code}/stop` | Devuelve el pase al cerrar el juego |
| `POST` | `/api/launcher/series/minecraft-proof` | Da un `serverId` de un solo uso, válido cinco minutos |
| `POST` | `/api/launcher/series/{code}/join` | `mcName`, `answer`, `acceptRules`: pide entrar |
| `POST` | `/api/launcher/series/{code}/leave` | Sale de la serie o retira la solicitud |

- **La cuenta de Minecraft se comprueba con Mojang**, como hace un servidor de Minecraft: el launcher presenta el `serverId` con la sesión de la persona y el bot pregunta quién lo presentó. El bot nunca recibe la llave de Minecraft (`MinecraftProof.cs`).
- **El rol** se consulta en vivo en Twitch con la sesión del streamer; si no se puede, se usa lo guardado. En Kick solo hay lo guardado, porque su API no permite preguntarlo (`SeriesRoleChecker.cs`). Un canal con una serie activa que pide un rol entra en la revisión periódica de roles.
- Un invitado por nombre vale en cada plataforma donde el streamer tiene canal.
- El streamer entra a su propia serie sin revisión.
- Motivos de rechazo: `not_open`, `rules_required`, `invalid_mc`, `proof_expired`, `proof_failed`, `mojang_down`, `not_eligible`, `full`, `blocked`, `rejected`, `removed`, `mc_taken`. Al jugar: `cannot_play`, `no_address`.

## Puerta del servidor

Complemento para el servidor de Minecraft del streamer. Su código está en `server-gate/` del repositorio de Decatron Launcher. Existe para Paper, Purpur y Spigot (un solo archivo, desde la 1.20.1), Fabric (26.4.1, 1.21.1 y 1.20.1), NeoForge (26.4.1 y 1.21.1) y Forge (1.20.1). Los jugadores no instalan nada.

1. El streamer crea la clave en «Juego y servidor». Se ve una sola vez: la base guarda su SHA-256. Una clave por serie; crear otra anula la anterior.
2. La clave va en `decatron-gate.properties` (`key`, `language`), en `config/` del servidor o, en Paper, en `plugins/DecatronGate/`.
3. El servidor llama a `POST /api/series-gate/sync` cada 10 segundos con `Authorization: Bearer dsg_…` y recibe las cuentas de Minecraft aceptadas (`players`) y las que tienen pase (`passes`). Manda su versión de Minecraft, la del complemento y cuántos juegan. La llamada sale del servidor: no hay que abrir puertos.
4. En `server.properties` hay que poner `white-list=false`: desde las versiones nuevas la lista blanca de Minecraft viene encendida y rechaza también a los aceptados.

**El pase.** Se da al pulsar «Jugar» en el launcher, dura 10 minutos; se renueva mientras el juego está abierto y se borra al cerrarlo (`SeriesPasses.cs`, en memoria). Desde el complemento 0.2.0 un aceptado sin pase no entra; a quien ya juega no se le corta si el pase vence. El complemento 0.1.0 no conoce los pases y deja entrar a cualquier aceptado. Quien abrió el juego con el launcher podría conectarse también desde otro programa con la misma cuenta mientras dure el pase.

**Los mensajes.** El streamer escribe en el panel lo que lee quien no puede entrar (`SeriesGateMessages.cs`, columna `gate_messages`): sin «Jugar» (`noPass`), no está en la serie (`notMember`), expulsado mientras jugaba (`removed`) y serie no activa (`inactive`). Hasta 400 letras y 8 líneas cada uno, igual en todos los planes. Los colores se escriben con `&` (`&a`, `&l`, `&r`) y los datos entre llaves: `{serie}`, `{canal}`, `{codigo}`, `{launcher}` y `{jugador}`. Viajan en `messages` de la misma llamada, así que el servidor no se reinicia; los vacíos salen de fábrica, en el idioma del servidor. Hace falta el complemento 0.3.0.

| Situación | Quién entra |
|---|---|
| Serie abierta o cerrada a solicitudes | Aceptados sin bloqueo y con pase, y administradores (ops) |
| Borrador o terminada | Solo administradores |
| Expulsado o bloqueado mientras juega | Sale en la siguiente vuelta |
| Decatron no responde | Vale la última lista guardada, con sus pases; sin lista, solo administradores |
| Clave cambiada o quitada (401) | Solo administradores; a quien ya juega no se le corta |
| `online-mode=false` | Nadie: Minecraft no comprueba quién es cada uno |

La respuesta no lleva nombres de Decatron, roles ni la dirección del servidor, y el código de la serie solo si es pública o si el streamer lo puso en un mensaje.

## Vidas y lista pública

Para una serie con web propia y un complemento propio que lleve vidas (`SeriesLives.cs`, migración `Add_Series_Lives.sql`). La puerta de Decatron no lleva vidas.

**Enviar las vidas:** `POST /api/series-gate/lives`, con la misma clave de la puerta.

```json
{ "sentAt": 1798848000000, "players": [
  { "uuid": "00000000-0000-4000-8000-000000000001", "name": "EjemploUno", "lives": 3, "deaths": 1 },
  { "uuid": "00000000-0000-4000-8000-000000000002", "name": "EjemploDos", "lives": 0, "deaths": 5, "outSince": 1798848000000, "recovered": true } ] }
```

- Siempre la lista completa: quien no viene se muestra como «aún no entra». De 0 a 4 vidas, hasta 500 jugadores. `outSince` solo cuenta con 0 vidas.
- Responde `saved` e `ignored` (cuentas que no están aceptadas; no es un error). Con `late: true` ya había un envío más nuevo. `400 invalid_lives`: algo no es válido y no se guardó nada. `401`: la clave no sirve.
- El servidor de Minecraft manda. Decatron guarda una copia y nunca la devuelve.

**Leer la lista:** `GET /api/public/series/{code}/players`, sin sesión y desde cualquier dominio. Trae `maxLives`, `updatedAt`, `server` y, por jugador, `name`, `channel`, `lives`, `deaths`, `marked`, `outSince` y `recovered`; lo que falta va como `null`. Se guarda 30 segundos en caché.

- Nace apagada: se activa en la pestaña Jugadores. Apagada, o con la serie en borrador o terminada, responde 404.
- Solo salen los aceptados. Nunca el identificador de Minecraft, las solicitudes ni la dirección del servidor. El canal de cada persona se puede ocultar.

## Límites por plan

| | Gratis | Supporter | Premium | Patrocinador | Fundador |
|---|---|---|---|---|---|
| Jugadores por serie | 100 | 100 | 100 | 100 | 100 |
| Series activas a la vez | 1 | 2 | 3 | 5 | 10 |
| Series guardadas | 3 | 10 | 25 | 50 | 100 |
| Modpack propio, MB por versión | 50 | 75 | 100 | 150 | 200 |
| Eventos en el calendario, por serie | 10 | 20 | 30 | 50 | 100 |

Lo que se descarga de Modrinth no cuenta en el peso del modpack.

Bajar de plan no borra nada.

## Configuración

Sección `Series` de `appsettings.json`; se lee en cada consulta:

| Clave | Para qué |
|---|---|
| `OpenToAll` | `true` abre las series a todos los canales. Por defecto `false` |
| `PilotChannels` | Canales de prueba que las ven mientras `OpenToAll` es `false` |
| `PacksPath` | Carpeta privada de los modpacks propios. Por defecto `/var/www/html/decatron/series-packs` |
| `MinFreeGb` | Espacio libre mínimo para recibir modpacks. Por defecto 5 |
