# Cola de jugadores (`/features/player-queue`)

> English: [../PLAYER_QUEUE.md](../PLAYER_QUEUE.md)

Los espectadores se anotan para jugar con el streamer y el bot lleva los turnos. Una sola cola por cuenta sirve para Twitch y Kick a la vez: se entra con un comando del chat y/o con una recompensa de puntos de canal que el bot crea en las dos plataformas, el bot llama a quien le toca en el chat de su plataforma y, en League of Legends, la cola puede avanzar sola cuando termina la partida del streamer. La documentación para usuarios está en `/docs/player-queue` (pública) y `/dashboard/docs/player-queue/*` (cinco páginas de guía).

## Cómo está hecha

| Parte | Dónde | Qué hace |
|---|---|---|
| Reglas puras | `Decatron.Services/PlayerQueue/PlayerQueueRules.cs`, `PlayerQueueChat.cs` | Plantillas de LoL y sinónimos de roles, orden con prioridades, a quién se llama (roles faltantes, estricto o no), rotación, espera tras jugar, qué partida le cuenta a quién; lectura del chat (nombres, alias, roles, Riot ID), textos, `!lista` y choques de nombres de comandos. Sin red ni base de datos |
| Almacén | `PlayerQueueStore.cs` | Cada operación sobre las tablas con la hora inyectada: crear la cola con sus plantillas, entrar, salir, llamar, confirmar, perder el turno, siguiente partida, vaciar, mover, limpieza del historial |
| Servicio | `PlayerQueueService.cs` (singleton) | Puerta de entrada de todo: una operación a la vez por canal, caché de 20 s de los nombres de comandos para el chat, evento `Changed` para el panel y el overlay |
| Ajustes | `PlayerQueueSettings.cs` | Guardados en `player_queue_channels.settings` (jsonb) y normalizados al guardar: entrada, roles, prioridades, solo seguidores (`KickFollowersMode`), rotación, confirmación, avance automático de LoL, fin del stream, comandos (10 acciones, hasta 5 nombres cada una), roles que pueden entrar/manejar, 46 mensajes, avisos, recompensa |
| Límites por plan | `PlayerQueueTierLimits.cs` | Tamaño de la fila, modos propios, diseños de overlay, días de historial y ocultar la tarjeta de Decatron. Admin = fundador. Bajar de plan no borra nada |
| Chat | `PlayerQueueChatHandler.cs` | Twitch y Kick; enganchado en `CommandService` después de Promociones y antes de los comandos propios, solo con `module.player_queue` y la cola encendida. A cada persona se le responde en el chat de su plataforma |
| Puntos de canal | `PlayerQueueRewards.cs`, `PlayerQueueRedemptionWorker.cs` | Crea, edita, pausa y borra la recompensa (`TwitchApiService`, `KickApiService`, token del streamer); los canjes llegan por EventSub (Twitch) y el webhook de Kick y entran por el mismo camino que `!unirse`. El worker cumple (jugó) o devuelve (no jugó), con hasta 5 intentos |
| Automatización | `PlayerQueueAutomation.cs` + `LolMatchTracker` | Cada 15 s por tenant: plazos de `!listo` vencidos, fin de la partida de LoL del streamer (Decatron Desktop al instante con `postgame`, o con `lobby`/`matchmaking`/`champselect` si se saltó la pantalla de fin; si no, la API de Riot cada 60 s con dos lecturas seguidas de «no está en partida»), limpieza del historial cada hora. Fin del stream (Twitch `stream.offline`, Kick `livestream.status.updated`): vacía y/o cierra la cola, salvo que la cuenta siga en vivo en la otra plataforma |
| Tiempo real | `PlayerQueueHub.cs` (`/hubs/playerqueue`, grupo `pq_{ownerId}`), `PlayerQueueNotifier` | Manda `PlayerQueueChanged` sin datos; el panel vuelve a pedir `live` con su sesión (el Riot ID nunca viaja por el hub) |
| Overlay | `PlayerQueueOverlay.cs` (singleton) | Arma el estado público (sin Riot ID ni ID de juego) y empuja `PlayerQueueState` a `overlay_{clave}` en `/hubs/overlay` con cada cambio |
| Controladores | `Decatron.Controllers/PlayerQueueController.cs`, `PlayerQueueOverlayController.cs` | API del panel y del overlay (ver abajo) |
| Panel | `ClientApp/src/pages/features/PlayerQueueConfig.tsx` + `player-queue-extension/` | Nueve pestañas (Guía primera) más la fila «Overlay de OBS» (Enlace, Editor, Contenido, Estilo, Animaciones) y panel lateral en vivo |
| Página del overlay | `ClientApp/src/pages/PlayerQueueOverlay.tsx` + `components/player-queue/overlay/` | `model.ts` (tres diseños base: lista, barra, tarjeta), `QueueStage.tsx` (solo se ve quien entra entero; el resto va a «… y N más») |
| Textos | `ClientApp/public/locales/{es,en}/playerqueue.json`, `docs-playerqueue.json`, `Resources/bot-messages/{es,en}.json` (`playerqueue`, `playerqueue_reward`) | Panel, overlay, documentación y mensajes del bot |

## Modelo de datos

Migraciones en `Decatron.Data/Migrations/` (idempotentes; tablas por tenant con seguridad por filas y GRANT a `decatron_app`): `Add_PlayerQueue.sql`, `Add_PlayerQueue_Module.sql` (módulo del plan `module.player_queue`, en todos los planes de pago e interno), `Add_PlayerQueue_Rewards.sql`, `Add_PlayerQueue_Overlay.sql`.

| Tabla | Para qué |
|---|---|
| `player_queue_channels` | Una cola por dueño de canal: abierta, modo activo, contador de partidas, roles faltantes, `settings` (jsonb), id de la recompensa por plataforma (`twitch_reward_id`, `kick_reward_id`) y `overlay_show_promo` |
| `player_queue_modes` | Plantillas de LoL (`template_key`) y modos propios: juego, nombre, cupos (espectadores por partida), roles, si pide cuenta de juego |
| `player_queue_entries` | Personas en la cola: plataforma, usuario, cuenta de juego (solo streamer y moderadores), rol, prioridad, origen (`command`, `points`, `manual`), id/estado/intentos del canje, estado (`waiting`, `called`, `playing`…), orden, partidas del turno, turnos perdidos y horas |
| `player_queue_profiles` | Riot ID o ID de juego guardado por espectador y juego, para no pedirlo otra vez |
| `player_queue_plays` | Historial de quién jugó (modo y número de partida); se borra tras los días del plan |
| `player_queue_designs` | Diseños del overlay guardados (jsonb), uno activo por canal |

## Reglas importantes

- La cola nunca se abre sola. Cerrarla no saca a nadie; cambiar a un modo con menos cupos no saca a nadie del grupo.
- El máximo cuenta solo a quienes esperan, no al grupo que juega.
- La prioridad (puntos, subs y VIPs) solo adelanta el lugar; la cola es una sola. Perder el turno también quita la prioridad.
- A quien entra al grupo con la partida de LoL ya empezada no le cuenta esa partida (`PlayerQueueRules.CountsForMatch`; la hora de inicio sale de `gameStartTime` de Riot o de la primera lectura «en partida»). Avanzar a mano cuenta para todos.
- «Solo seguidores»: en Twitch, lista guardada más la API en vivo (si Twitch no responde, deja entrar). Kick no tiene API para esto, así que `KickFollowersMode` es `open` (en Kick entra cualquiera) por defecto, o `known` (solo los follows que Decatron vio llegar).
- Un canje que no puede entrar recibe el motivo y queda marcado para devolver. Un canje que el streamer ya resolvió a mano no se toca. Kick no tiene pausa de recompensas (con la cola cerrada se desactiva) ni los límites de Twitch. Falta confirmar si rechazar un canje en Kick devuelve los puntos.
- Puede que Riot no informe las partidas personalizadas; en ese caso el avance es manual.
- El Riot ID y el ID de juego nunca salen en el chat, el overlay ni el hub.
- Sin rankings ni estadísticas de jugadores en esta versión.

## API

| Método | Ruta | Acceso | Para qué |
|---|---|---|---|
| `GET` | `/api/player-queue` | `moderation` + módulo | Todo para el panel; la primera vez crea la cola con sus plantillas |
| `GET` | `/api/player-queue/live` | `moderation` + módulo | Estado en vivo (con cuentas de juego) |
| `PUT` | `/api/player-queue/settings` | `moderation` + módulo | Guardar ajustes; si cambió la entrada o la recompensa, la sincroniza y devuelve un código por plataforma |
| `POST` | `/api/player-queue/reward/sync` | `moderation` + módulo | Crear, actualizar, pausar o quitar la recompensa ahora |
| `POST` / `PUT` / `DELETE` | `/api/player-queue/modes[/{id}]` | `moderation` + módulo | Modos propios (las plantillas se editan, no se borran) |
| `POST` | `/api/player-queue/open`, `/close`, `/next`, `/clear` | `moderation` + módulo | Acciones en vivo |
| `POST` | `/api/player-queue/mode/{id}` | `moderation` + módulo | Cambiar el modo activo |
| `POST` | `/api/player-queue/missing-roles` | `moderation` + módulo | Marcar roles faltantes |
| `POST` | `/api/player-queue/entries/{id}/remove`, `/skip`, `/ready`, `/move` | `moderation` + módulo | Acciones por persona |
| `GET` | `/api/player-queue/history` | `moderation` + módulo | Quién jugó, paginado, dentro de los días del plan |
| `GET` | `/api/player-queue/overlay/{alias}` | Anónimo | Estado público del overlay, diseño activo y clave |
| `GET` | `/api/player-queue/overlay-status` | `overlays` | Overlays conectados |
| `GET` / `POST` | `/api/player-queue/designs` | `overlays` | Listar y crear diseños (hasta `MaxDesigns` del plan) |
| `PUT` / `DELETE` | `/api/player-queue/designs/{id}` | `overlays` | Editar y borrar un diseño |
| `POST` | `/api/player-queue/designs/{id}/activate` | `overlays` | Elegir el diseño que sale en OBS |
| `PUT` | `/api/player-queue/overlay-promo` | `overlays` | Mostrar u ocultar la tarjeta de Decatron (ocultarla requiere Supporter o superior) |

SignalR: `/hubs/playerqueue` (`Watch(ownerId)` / `Unwatch`, evento `PlayerQueueChanged`) para el panel; `/hubs/overlay`, grupo `overlay_{clave}`, evento `PlayerQueueState`, para el overlay.

## Overlay

`/overlay/player-queue?channel={login}`, con `source=twitch|kick` opcional para mostrar una sola plataforma. Lee `GET /api/player-queue/overlay/{alias}`, se une a `overlay_{clave}` en `/hubs/overlay`, se registra como `player_queue` y escucha `PlayerQueueState`. El tamaño es el del diseño activo (por defecto lista 520 × 780, barra 1920 × 110, tarjeta 440 × 390). Sin diseños guardados muestra la lista por defecto.

## Límites por plan

| | Gratis | Supporter | Premium | Patrocinador | Fundador |
|---|---|---|---|---|---|
| Personas en la fila | 30 | 60 | 100 | 150 | 200 |
| Modos propios | 5 | 15 | 30 | 50 | 100 |
| Diseños de overlay guardados | 3 | 10 | 25 | 50 | 100 |
| Historial | 30 días | 90 días | 1 año | 2 años | sin tope |
| Ocultar la tarjeta de Decatron | no | sí | sí | sí | sí |

Los mismos números salen en vivo de `GET /api/supporters/tier-limits` (`queueSize`, `queueModes`, `queueDesigns`, `queueHistoryDays`, `queueHidePromo`). Todo lo demás es igual en todos los planes.

## Configuración

La cola no tiene sección en `appsettings.json`: se habilita por cuenta con el módulo del plan `module.player_queue` y por canal con el interruptor del panel. El avance automático de LoL usa el cliente de Riot existente y las cuentas vinculadas en Game Overlays.

## Pruebas

`Decatron.Tests/PlayerQueue*Tests.cs` (reglas, almacén, chat, recompensas, automatización, overlay). Las pruebas de base de datos corren contra `decatron_schema` con `DECATRON_APP_CONN` y `DECATRON_SCHEMA_CONN`; sin esas variables se omiten.
