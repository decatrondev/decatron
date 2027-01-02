# Referencia de la API de Decatron v2

> English: [../API.md](../API.md)

Referencia de la API HTTP de Decatron. Todos los endpoints se sirven desde la URL base de tu instancia de Decatron (por ejemplo `https://decatron.net`).

Hay dos tipos de endpoints:

- **API pública** (`/api/v1`, más el flujo OAuth2 y el portal de desarrolladores): pensada para aplicaciones de terceros. Usa tokens de acceso y scopes de OAuth2 y se documenta en detalle abajo.
- **Endpoints del panel**: sirven a la aplicación web de Decatron con el JWT del usuario que inició sesión. Se listan en [Más endpoints](#más-endpoints) por controlador, con su nivel de acceso. Su forma puede cambiar sin aviso. Los endpoints de cada módulo de overlay se describen, con su propósito, en [OVERLAYS.md](OVERLAYS.md); los de comandos, scripting, microcomandos y moderación, en [COMMANDS.md](COMMANDS.md).

---

## Contenido

- [Autenticación](#autenticación)
- [Auth / Inicio de sesión](#auth--inicio-de-sesión)
- [API OAuth2 (API pública para desarrolladores)](#api-oauth2-api-pública-para-desarrolladores)
- [API pública v1](#api-pública-v1)
- [Portal de desarrolladores](#portal-de-desarrolladores)
- [Más endpoints](#más-endpoints)
- [WebSocket / Hubs de SignalR](#websocket--hubs-de-signalr)
- [Endpoints de archivos estáticos](#endpoints-de-archivos-estáticos)
- [URL de overlays (páginas públicas)](#url-de-overlays-páginas-públicas)
- [Formato de errores](#formato-de-errores)
- [Límite de solicitudes](#límite-de-solicitudes)

---

## Autenticación

Decatron usa dos sistemas de autenticación independientes:

### 1. JWT (sesiones de usuario)

Lo usan el panel y todos los endpoints autenticados. Se obtiene mediante el flujo de inicio de sesión de Twitch, Kick o Discord.

**Cómo obtener un token:**

1. Redirige al usuario a `GET /api/auth/login` (Twitch), `GET /api/auth/kick/login` (Kick) o `GET /api/auth/discord/login` (Discord)
2. La plataforma autentica al usuario y lo redirige al callback correspondiente (`GET /api/auth/callback`, `/api/auth/kick/callback`, `/api/auth/discord/callback`)
3. El backend genera un JWT, lo conserva 60 segundos detrás de un código de un solo uso y redirige al frontend a `/login?code=<código>`
4. El frontend cambia el código por el JWT con `POST /api/auth/exchange` (cuerpo `{ "code": "..." }`, respuesta `{ "token": "..." }`); el código sirve una sola vez

**Formato de la cabecera:**

```
Authorization: Bearer <JWT_TOKEN>
```

El JWT se emite tras iniciar sesión con Twitch, Kick o Discord. Contiene los claims `NameIdentifier` (ID interno del usuario), `Name`, `GivenName`, `AuthProvider`, `TwitchId`, `KickId`, `DiscordId`, `ProfileImage` y `Email`. El canal activo no forma parte del token: se guarda en la sesión (`POST /api/channel/switch`).

### 2. OAuth2 (API pública para aplicaciones de terceros)

Lo usan las aplicaciones externas que se integran con la API de Decatron. Implementa el flujo Authorization Code con soporte de PKCE.

**Cómo obtener un token:**

1. Registra una aplicación con `POST /api/developer/apps` para obtener `client_id` y `client_secret`
2. Redirige al usuario a `GET /api/oauth/authorize` con los parámetros requeridos
3. El usuario aprueba la solicitud en `POST /api/oauth/authorize`
4. Intercambia el código de autorización por tokens con `POST /api/oauth/token` (form-urlencoded)

**Formato de la cabecera:**

```
Authorization: Bearer <OAUTH_ACCESS_TOKEN>
```

**Scopes de OAuth disponibles (25 scopes en 3 categorías):**

| Categoría | Scopes |
|-----------|--------|
| Lectura | `read:profile`, `read:timer`, `read:commands`, `read:alerts`, `read:giveaways`, `read:analytics`, `read:sounds`, `read:games`, `read:stream` |
| Escritura | `write:timer`, `write:commands`, `write:alerts`, `write:giveaways`, `write:sounds` |
| Acción | `action:timer`, `action:alerts`, `action:chat`, `action:giveaway`, `action:sounds`, `action:category`, `action:title`, `action:marker`, `action:series` |

`action:chat` requiere la verificación de la aplicación.

---

## Auth / Inicio de sesión

### AuthController (`/api/auth`)

| Método | Ruta | Auth | Descripción |
|--------|------|------|-------------|
| GET | `/api/auth/login` | No | Redirige al inicio de sesión de Twitch. Acepta el parámetro opcional `?redirect=` |
| GET | `/api/auth/callback` | No | Callback de OAuth de Twitch. Intercambia el código por tokens, crea o actualiza el usuario, genera el JWT y redirige al frontend |
| GET | `/api/auth/validate-scopes/{twitchId}` | Sí (JWT) | Valida los scopes del token de Twitch guardado de un usuario |
| GET | `/api/auth/account-tier` | Sí (JWT) | Devuelve el tier de suscripción del usuario autenticado |

---

## API OAuth2 (API pública para desarrolladores)

### OAuthController (`/api/oauth`)

| Método | Ruta | Auth | Descripción |
|--------|------|------|-------------|
| GET | `/api/oauth/authorize` | No | Inicia el flujo Authorization Code de OAuth2. Valida los parámetros y devuelve la información de la aplicación y los scopes. Si hay un error, solo redirige a una `redirect_uri` registrada por la aplicación; si no, responde 400 |
| POST | `/api/oauth/authorize` | Sí (JWT) | Procesa la decisión del usuario (aprobar o denegar). Genera el código de autorización |
| POST | `/api/oauth/token` | No (credenciales del cliente en el cuerpo) | Intercambia un código de autorización o un refresh token por un token de acceso. Form-urlencoded |
| POST | `/api/oauth/revoke` | No | Revoca un token (RFC 7009, siempre responde 200) |
| GET | `/api/oauth/userinfo` | Sí (OAuth + `read:profile`) | Devuelve la información del usuario autenticado mediante OAuth: `sub`, `login`, `display_name`, `twitch_id` y `picture` (dirección del avatar, o `null`) |
| GET | `/api/oauth/scopes` | No | Lista todos los scopes disponibles agrupados por categoría |

---

## API pública v1

Los endpoints bajo `/api/v1` son la API pública para aplicaciones de terceros. Necesitan un token de acceso OAuth2 con el scope indicado en cada uno y siempre actúan sobre el canal del usuario que autorizó el token. Los errores tienen la forma `{ "error": "codigo" }`; las acciones exitosas devuelven `{ "success": true, "message": "..." }`.

| Método | Ruta | Scope | Cuerpo / consulta | Descripción |
|--------|------|-------|-------------------|-------------|
| GET | `/api/v1/timer` | `read:timer` | | Estado del timer: `status`, `currentTime`, `totalTime`, `isRunning`, `isPaused`, `isVisible`, `startedAt`, `pausedAt` |
| POST | `/api/v1/timer/start` | `action:timer` | `duration` (segundos, opcional; 300 por defecto) | Inicia el timer |
| POST | `/api/v1/timer/pause` | `action:timer` | | Pausa el timer (`timer_not_running` si no está corriendo) |
| POST | `/api/v1/timer/resume` | `action:timer` | | Reanuda el timer (`timer_not_paused` si no está pausado) |
| POST | `/api/v1/timer/stop` | `action:timer` | | Detiene el timer |
| POST | `/api/v1/timer/add` | `action:timer` | `seconds` | Suma segundos; devuelve `newTotalTime` |
| POST | `/api/v1/chat/send` | `action:chat` | `message` | Envía un mensaje al chat del canal. El scope requiere la verificación de la aplicación |
| GET | `/api/v1/twitch/games/search` | `read:games` | `query` | Busca categorías de Twitch; devuelve `id`, `name` y `box_art_url` |
| POST | `/api/v1/twitch/category` | `action:category` | `gameId` o `gameName` | Cambia la categoría del stream |
| POST | `/api/v1/twitch/title` | `action:title` | `title` | Cambia el título del stream |
| POST | `/api/v1/twitch/marker` | `action:marker` | `description` (opcional) | Crea un marcador en el stream (`stream_not_live` si está sin transmitir) |
| GET | `/api/v1/twitch/live-info` | `read:stream` | | `isLive`, `category`, `title`, `viewers`, `lastFollower` |
| GET | `/api/v1/sounds` | `read:sounds` | | Lista las alertas de sonido configuradas del canal (`id`, `name`) |
| POST | `/api/v1/sounds/play` | `action:sounds` | `soundId` | Dispara una de esas alertas de sonido en el overlay |
| POST | `/api/v1/alerts/trigger` | `action:alerts` | `eventType`; opcionales `username`, `message`, `amount` | Dispara una alerta de evento en el overlay |

Códigos de error comunes: `channel_not_found`, `message_required`, `title_required`, `game_id_or_game_name_required`, `category_not_found_or_update_failed`, `sound_id_required`, `sound_not_found`, `event_type_required`.

---

## Portal de desarrolladores

### DeveloperController (`/api/developer`)

| Método | Ruta | Auth | Descripción |
|--------|------|------|-------------|
| GET | `/api/developer/apps` | Sí (JWT) | Lista las aplicaciones OAuth del usuario |
| GET | `/api/developer/apps/{id}` | Sí (JWT) | Detalle de una aplicación con estadísticas (usuarios, tokens) |
| POST | `/api/developer/apps` | Sí (JWT) | Crea una aplicación OAuth. Devuelve el `client_secret` (se muestra una sola vez) |
| PUT | `/api/developer/apps/{id}` | Sí (JWT) | Actualiza el nombre, la descripción, las URI y los scopes |
| POST | `/api/developer/apps/{id}/regenerate-secret` | Sí (JWT) | Regenera el `client_secret`. Revoca todos los tokens existentes |
| DELETE | `/api/developer/apps/{id}` | Sí (JWT) | Elimina la aplicación y todos sus tokens (en cascada) |
| GET | `/api/developer/scopes` | No | Lista los scopes disponibles con sus categorías para la interfaz |

---

## Más endpoints

Los endpoints de abajo son el resto de las rutas del backend, generados a partir de los controladores (la lista se regenera cuando cambian los controladores). Sirven a la aplicación web de Decatron: usan el JWT del usuario que inició sesión y la forma de sus solicitudes y respuestas puede cambiar sin aviso. No forman parte de la API pública.

**Acceso** refleja los atributos declarados en cada ruta: `Público` significa que ningún atributo la restringe, `JWT` un usuario autenticado, `JWT + sección` un usuario autenticado con el nivel de permiso que requiere esa sección (consulta [CONFIGURATION.md](CONFIGURATION.md#sistema-de-permisos)). Algunos endpoints hacen comprobaciones adicionales en el código, por ejemplo acciones solo para el dueño. Las rutas restringidas a administradores de la plataforma (`RequireSystemOwner`) no se listan.

**Rutas de la plataforma.** La plataforma multi-tenant (`/api/platform/` para el comprador, `/api/admin/platform/` para el dueño de la plataforma) se documenta en [PLATFORM.md](PLATFORM.md) con sus reglas de acceso. Las rutas del comprador aparecen abajo simplemente como `JWT`, pero además exigen una sesión de comprador (`scope=buyer`) que pertenezca al dueño del tenant del Host, y las que cambian credenciales piden el token reciente de la verificación en dos pasos; las rutas de administración quedan fuera de esta lista.

<!-- BEGIN GENERATED ENDPOINTS -->
### Account Connections

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/me/connections` | JWT |
| `GET` | `/api/me/connections/pending/{code}` | JWT |
| `POST` | `/api/me/connections/pending/{code}` | JWT |
| `DELETE` | `/api/me/connections/{platform}` | JWT |

### Analytics

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/analytics` | JWT + `analytics` |
| `GET` | `/api/analytics/export` | JWT + `analytics_export` |

### Auth

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/auth/account-channels` | JWT |
| `POST` | `/api/auth/exchange` | Público |
| `POST` | `/api/auth/link-twitch-start` | JWT |
| `POST` | `/api/auth/switch-channel` | JWT |

### Bot List

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/botlist` | JWT + `moderation` |
| `POST` | `/api/botlist/catalog` | JWT |
| `DELETE` | `/api/botlist/catalog/{id}` | JWT |
| `PUT` | `/api/botlist/catalog/{id}` | JWT |
| `PUT` | `/api/botlist/category/{category}` | JWT + `moderation` |
| `POST` | `/api/botlist/custom` | JWT + `moderation` |
| `DELETE` | `/api/botlist/custom/{id}` | JWT + `moderation` |
| `PUT` | `/api/botlist/entry` | JWT + `moderation` |

### Bot Mod

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/bot-mod` | JWT |
| `POST` | `/api/bot-mod` | JWT |

### Brand

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/brand` | Público |

### Buyer Billing

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/platform/buyer/billing/auto/disable` | JWT |
| `POST` | `/api/platform/buyer/billing/checkout` | JWT |
| `GET` | `/api/platform/buyer/billing/culqi-key` | JWT |
| `GET` | `/api/platform/buyer/billing/payments/{paymentId}/download/{formato}` | JWT |
| `PUT` | `/api/platform/buyer/billing/profile` | JWT |
| `POST` | `/api/platform/buyer/billing/quote` | JWT |

### Buyer Billing Read

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/platform/buyer/billing/payments` | JWT |
| `GET` | `/api/platform/buyer/billing/state` | JWT |

### Buyer Mfa

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/platform/buyer/mfa` | JWT |
| `POST` | `/api/platform/buyer/mfa/confirm` | JWT |
| `POST` | `/api/platform/buyer/mfa/disable` | JWT |
| `POST` | `/api/platform/buyer/mfa/recovery-codes` | JWT |
| `POST` | `/api/platform/buyer/mfa/setup` | JWT |
| `POST` | `/api/platform/buyer/mfa/verify` | JWT |

### Buyer State

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/platform/buyer/eventsub/restart` | JWT |
| `GET` | `/api/platform/buyer/state` | JWT |

### Buyer Team

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/platform/buyer/team` | JWT |
| `DELETE` | `/api/platform/buyer/team/invitations/{id}` | JWT |
| `POST` | `/api/platform/buyer/team/invite` | JWT |
| `DELETE` | `/api/platform/buyer/team/members/{userId}` | JWT |

### Buyer Tenant

| Método | Ruta | Acceso |
|---|---|---|
| `DELETE` | `/api/platform/buyer/bot` | JWT |
| `POST` | `/api/platform/buyer/bot-link` | JWT |
| `DELETE` | `/api/platform/buyer/byo/{provider}` | JWT |
| `PUT` | `/api/platform/buyer/byo/{provider}` | JWT |
| `POST` | `/api/platform/buyer/byo/{provider}/test` | JWT |
| `DELETE` | `/api/platform/buyer/discord-bot` | JWT |
| `PUT` | `/api/platform/buyer/discord-bot` | JWT |
| `POST` | `/api/platform/buyer/discord-bot/restart` | JWT |
| `GET` | `/api/platform/buyer/tenant` | JWT |
| `DELETE` | `/api/platform/buyer/twitch-app` | JWT |
| `PUT` | `/api/platform/buyer/twitch-app` | JWT |

### Channel Emotes

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/channel-emotes` | JWT + `moderation` |
| `POST` | `/api/channel-emotes` | JWT + `moderation` |
| `POST` | `/api/channel-emotes/history/purge` | JWT + `moderation` |
| `GET` | `/api/channel-emotes/reports` | JWT + `moderation` |
| `POST` | `/api/channel-emotes/review-batch` | JWT + `moderation` |
| `PUT` | `/api/channel-emotes/settings` | JWT + `moderation` |
| `GET` | `/api/channel-emotes/uploaders` | JWT + `moderation` |
| `POST` | `/api/channel-emotes/uploaders` | JWT + `moderation` |
| `DELETE` | `/api/channel-emotes/uploaders/{id}` | JWT + `moderation` |
| `DELETE` | `/api/channel-emotes/{id}` | JWT + `moderation` |
| `PUT` | `/api/channel-emotes/{id}` | JWT + `moderation` |
| `POST` | `/api/channel-emotes/{id}/reports/dismiss` | JWT + `moderation` |
| `POST` | `/api/channel-emotes/{id}/review` | JWT + `moderation` |

### Channel Switch

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/channel/available` | JWT |
| `GET` | `/api/channel/context` | JWT |
| `POST` | `/api/channel/switch` | JWT |

### Channel Sync

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/channel-sync` | JWT + `settings` |
| `PUT` | `/api/channel-sync` | JWT + `settings` |

### Channels

| Método | Ruta | Acceso |
|---|---|---|
| `PATCH` | `/api/Channels/admin/{id}/visibility` | JWT |
| `GET` | `/api/Channels/admin/{platform}` | JWT |
| `GET` | `/api/Channels/carousel` | Público |

### Chat Admin

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/admin/chat/audit` | JWT |
| `GET` | `/api/admin/chat/audit/conversations` | JWT |
| `GET` | `/api/admin/chat/available-users` | JWT |
| `GET` | `/api/admin/chat/config` | JWT |
| `POST` | `/api/admin/chat/config` | JWT |
| `GET` | `/api/admin/chat/permissions` | JWT |
| `POST` | `/api/admin/chat/permissions` | JWT |
| `DELETE` | `/api/admin/chat/permissions/{id}` | JWT |
| `PUT` | `/api/admin/chat/permissions/{id}` | JWT |
| `GET` | `/api/admin/chat/stats` | JWT |

### Chat

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/chat/check-access` | JWT |
| `GET` | `/api/chat/conversations` | JWT |
| `POST` | `/api/chat/conversations` | JWT |
| `DELETE` | `/api/chat/conversations/{id}` | JWT |
| `GET` | `/api/chat/conversations/{id}` | JWT |
| `POST` | `/api/chat/conversations/{id}/messages` | JWT |
| `POST` | `/api/chat/conversations/{id}/messages/stream` | JWT |

### Chat Overlay

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/chat-overlay/config` | JWT + `moderation` |
| `PUT` | `/api/chat-overlay/config` | JWT + `moderation` |
| `GET` | `/api/chat-overlay/config/overlay/{channel}` | Público |
| `GET` | `/api/chat-overlay/emotes` | JWT + `moderation` |
| `POST` | `/api/chat-overlay/emotes/refresh` | JWT + `moderation` |
| `GET` | `/api/chat-overlay/resolve/{channel}` | Público |
| `GET` | `/api/chat-overlay/status` | JWT + `moderation` |
| `POST` | `/api/chat-overlay/test` | JWT + `moderation` |

### Clip Command

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/clipcommand/blocks` | JWT + `settings` |
| `POST` | `/api/clipcommand/blocks` | JWT + `settings` |
| `DELETE` | `/api/clipcommand/blocks/{id}` | JWT + `settings` |
| `GET` | `/api/clipcommand/config` | JWT + `settings` |
| `PUT` | `/api/clipcommand/config` | JWT + `settings` |
| `GET` | `/api/clipcommand/history` | JWT + `settings` |
| `DELETE` | `/api/clipcommand/history/{id}` | JWT + `settings` |
| `PUT` | `/api/clipcommand/messages` | JWT + `settings` |

### Coin

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/coins/balance` | JWT |
| `POST` | `/api/coins/billing-preview` | JWT |
| `POST` | `/api/coins/buy` | JWT |
| `GET` | `/api/coins/culqi-public-key` | Público |
| `GET` | `/api/coins/history` | JWT |
| `GET` | `/api/coins/my-invoices` | JWT |
| `GET` | `/api/coins/my-invoices/{purchaseId}/download/{formato}` | JWT |
| `GET` | `/api/coins/packages` | JWT |
| `GET` | `/api/coins/referral` | JWT |
| `POST` | `/api/coins/referral/apply` | JWT |
| `GET` | `/api/coins/search-users` | JWT |
| `POST` | `/api/coins/transfer` | JWT |
| `POST` | `/api/coins/validate-code` | JWT |

### Commands

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/commands/default` | JWT + `commands` |
| `GET` | `/api/commands/{commandName}/status` | JWT + `commands` |
| `POST` | `/api/commands/{commandName}/toggle` | JWT + `commands` |

### Credit Purchase

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/tts-credits/billing-preview` | JWT |
| `POST` | `/api/tts-credits/buy` | JWT |
| `GET` | `/api/tts-credits/packages` | JWT |
| `GET` | `/api/tts-credits/purchases` | JWT + `settings` |
| `GET` | `/api/tts-credits/purchases/{purchaseId}/download/{formato}` | JWT + `settings` |

### Custom Commands

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/CustomCommands` | JWT + `commands` |
| `POST` | `/api/CustomCommands` | JWT + `commands` |
| `DELETE` | `/api/CustomCommands/{id}` | JWT + `commands` |
| `GET` | `/api/CustomCommands/{id}` | JWT + `commands` |
| `PUT` | `/api/CustomCommands/{id}` | JWT + `commands` |

### Decatron AI

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/decatron-ai/check-access` | JWT |
| `GET` | `/api/decatron-ai/config` | JWT |
| `POST` | `/api/decatron-ai/config` | JWT |
| `GET` | `/api/decatron-ai/stats` | JWT |

### Design

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/design/tokens` | Público |

### Desktop

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/desktop/devices` | JWT + `settings` |
| `POST` | `/api/desktop/devices/claim` | Público |
| `POST` | `/api/desktop/devices/link-code` | JWT + `settings` |
| `DELETE` | `/api/desktop/devices/{id}` | JWT + `settings` |
| `GET` | `/api/desktop/releases/latest` | Público |

### Discord Auth

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/auth/discord/exchange` | Público |
| `POST` | `/api/auth/discord/link-start` | JWT |
| `GET` | `/api/auth/discord/login` | Público |
| `GET` | `/api/auth/discord/me` | JWT |

### Discord Levels

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/discord/levels/rankcard/templates` | JWT + `settings` |
| `GET` | `/api/discord/levels/{guildId}` | JWT + `settings` |
| `PUT` | `/api/discord/levels/{guildId}` | JWT + `settings` |
| `GET` | `/api/discord/levels/{guildId}/achievements` | JWT + `settings` |
| `POST` | `/api/discord/levels/{guildId}/achievements` | JWT + `settings` |
| `DELETE` | `/api/discord/levels/{guildId}/achievements/all-users` | JWT + `settings` |
| `DELETE` | `/api/discord/levels/{guildId}/achievements/user/{userId}` | JWT + `settings` |
| `DELETE` | `/api/discord/levels/{guildId}/achievements/{achievementId}` | JWT + `settings` |
| `PUT` | `/api/discord/levels/{guildId}/achievements/{achievementId}` | JWT + `settings` |
| `GET` | `/api/discord/levels/{guildId}/boosts` | JWT + `settings` |
| `POST` | `/api/discord/levels/{guildId}/boosts` | JWT + `settings` |
| `GET` | `/api/discord/levels/{guildId}/rankcard` | JWT + `settings` |
| `PUT` | `/api/discord/levels/{guildId}/rankcard` | JWT + `settings` |
| `DELETE` | `/api/discord/levels/{guildId}/rankcard/level/{levelMin}` | JWT + `settings` |
| `GET` | `/api/discord/levels/{guildId}/rankcard/level/{levelMin}` | JWT + `settings` |
| `PUT` | `/api/discord/levels/{guildId}/rankcard/level/{levelMin}` | JWT + `settings` |
| `GET` | `/api/discord/levels/{guildId}/rankcard/levels` | JWT + `settings` |
| `DELETE` | `/api/discord/levels/{guildId}/roles` | JWT + `settings` |
| `GET` | `/api/discord/levels/{guildId}/roles` | JWT + `settings` |
| `POST` | `/api/discord/levels/{guildId}/roles` | JWT + `settings` |
| `POST` | `/api/discord/levels/{guildId}/roles/cleanup-discord` | JWT + `settings` |
| `POST` | `/api/discord/levels/{guildId}/roles/create-defaults` | JWT + `settings` |
| `POST` | `/api/discord/levels/{guildId}/roles/sync-discord` | JWT + `settings` |
| `POST` | `/api/discord/levels/{guildId}/roles/sync-users` | JWT + `settings` |
| `DELETE` | `/api/discord/levels/{guildId}/roles/{roleId}` | JWT + `settings` |
| `PUT` | `/api/discord/levels/{guildId}/roles/{roleId}` | JWT + `settings` |
| `DELETE` | `/api/discord/levels/{guildId}/seasonal` | JWT + `settings` |
| `GET` | `/api/discord/levels/{guildId}/seasonal` | JWT + `settings` |
| `GET` | `/api/discord/levels/{guildId}/store` | JWT + `settings` |
| `POST` | `/api/discord/levels/{guildId}/store` | JWT + `settings` |
| `GET` | `/api/discord/levels/{guildId}/store/pending` | JWT + `settings` |
| `DELETE` | `/api/discord/levels/{guildId}/store/purchases` | JWT + `settings` |
| `GET` | `/api/discord/levels/{guildId}/store/purchases` | JWT + `settings` |
| `PUT` | `/api/discord/levels/{guildId}/store/purchases/{purchaseId}/deliver` | JWT + `settings` |
| `DELETE` | `/api/discord/levels/{guildId}/store/purchases/{userId}` | JWT + `settings` |
| `DELETE` | `/api/discord/levels/{guildId}/store/{itemId}` | JWT + `settings` |
| `PUT` | `/api/discord/levels/{guildId}/store/{itemId}` | JWT + `settings` |
| `POST` | `/api/discord/levels/{guildId}/store/{itemId}/buy` | JWT + `settings` |
| `POST` | `/api/discord/levels/{guildId}/test/levelup` | JWT + `settings` |
| `GET` | `/api/discord/levels/{guildId}/users` | JWT + `settings` |
| `PUT` | `/api/discord/levels/{guildId}/users/{userId}` | JWT + `settings` |
| `DELETE` | `/api/discord/levels/{guildId}/users/{userId}/full-reset` | JWT + `settings` |

### Discord Live Alerts

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/discord/alerts/search/{channelName}` | JWT + `settings` |
| `DELETE` | `/api/discord/alerts/{alertId}` | JWT + `settings` |
| `PUT` | `/api/discord/alerts/{alertId}` | JWT + `settings` |
| `GET` | `/api/discord/alerts/{guildId}` | JWT + `settings` |
| `POST` | `/api/discord/alerts/{guildId}` | JWT + `settings` |
| `GET` | `/api/discord/alerts/{guildId}/status` | JWT + `settings` |

### Discord Member Actions

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/discord/server/{guildId}/members/actions` | JWT |
| `POST` | `/api/discord/server/{guildId}/members/actions` | JWT |
| `GET` | `/api/discord/server/{guildId}/members/actions/log` | JWT |
| `PUT` | `/api/discord/server/{guildId}/members/actions/log` | JWT |
| `GET` | `/api/discord/server/{guildId}/members/actions/{id}` | JWT |
| `POST` | `/api/discord/server/{guildId}/members/actions/{id}/undo` | JWT |

### Discord OAuth

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/discord/auth` | JWT + `settings` |
| `GET` | `/api/discord/callback` | Público |
| `GET` | `/api/discord/channels/{guildId}` | JWT + `settings` |
| `PUT` | `/api/discord/config/{guildId}` | JWT + `settings` |
| `POST` | `/api/discord/link/complete` | JWT |
| `GET` | `/api/discord/linked` | JWT + `settings` |
| `GET` | `/api/discord/status` | JWT |
| `DELETE` | `/api/discord/unlink/{guildId}` | JWT + `settings` |

### Discord Server Ai

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/discord/server/{guildId}/draft/ai` | JWT |
| `POST` | `/api/discord/server/{guildId}/draft/ai` | JWT |

### Discord Server Apply

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/discord/server/{guildId}/apply` | JWT |
| `POST` | `/api/discord/server/{guildId}/apply` | JWT |
| `GET` | `/api/discord/server/{guildId}/apply/{id}` | JWT |
| `POST` | `/api/discord/server/{guildId}/draft/rebase` | JWT |
| `POST` | `/api/discord/server/{guildId}/draft/review` | JWT |

### Discord Server

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/discord/server` | JWT |
| `GET` | `/api/discord/server/{guildId}` | JWT |
| `GET` | `/api/discord/server/{guildId}/bans` | JWT |
| `GET` | `/api/discord/server/{guildId}/members` | JWT |
| `PUT` | `/api/discord/server/{guildId}/primary` | JWT |

### Discord Server Draft

| Método | Ruta | Acceso |
|---|---|---|
| `DELETE` | `/api/discord/server/{guildId}/draft` | JWT |
| `GET` | `/api/discord/server/{guildId}/draft` | JWT |
| `POST` | `/api/discord/server/{guildId}/draft` | JWT |
| `PUT` | `/api/discord/server/{guildId}/draft` | JWT |

### Discord Template Gallery

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/discord/templates/gallery` | JWT |
| `POST` | `/api/discord/templates/gallery/{id}/report` | JWT |
| `POST` | `/api/discord/templates/gallery/{id}/use` | JWT |
| `DELETE` | `/api/discord/templates/{id}/public` | JWT |
| `POST` | `/api/discord/templates/{id}/public` | JWT |

### Discord Templates

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/discord/server/{guildId}/templates` | JWT |
| `GET` | `/api/discord/server/{guildId}/templates/preview` | JWT |
| `GET` | `/api/discord/server/{guildId}/templates/source` | JWT |
| `GET` | `/api/discord/templates` | JWT |
| `DELETE` | `/api/discord/templates/{id}` | JWT |
| `PUT` | `/api/discord/templates/{id}` | JWT |
| `DELETE` | `/api/discord/templates/{id}/link` | JWT |
| `POST` | `/api/discord/templates/{id}/link` | JWT |

### Discord Welcome

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/discord/welcome/{guildId}` | JWT + `settings` |
| `PUT` | `/api/discord/welcome/{guildId}` | JWT + `settings` |
| `GET` | `/api/discord/welcome/{guildId}/roles` | JWT + `settings` |
| `POST` | `/api/discord/welcome/{guildId}/test` | JWT + `settings` |
| `POST` | `/api/discord/welcome/{guildId}/upload-image` | JWT + `settings` |

### Epic Auth

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/auth/epic/callback` | Público |
| `GET` | `/api/me/epic/login-url` | JWT |
| `GET` | `/api/me/epic/status` | JWT |

### Event Alerts

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/EventAlerts/config` | JWT + `overlays` |
| `POST` | `/api/EventAlerts/config` | JWT + `overlays` |
| `GET` | `/api/EventAlerts/config/overlay/{channelName}` | Público |
| `GET` | `/api/EventAlerts/resolve/{channel}` | Público |
| `GET` | `/api/EventAlerts/status` | JWT + `overlays` |
| `POST` | `/api/EventAlerts/test` | JWT + `overlays` |

### Fish Voice Requests

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/tts/fish-voice-requests` | JWT |
| `POST` | `/api/tts/fish-voice-requests` | JWT |

### Fish Voices

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/tts/fish-voices` | JWT + `overlays` |
| `POST` | `/api/tts/fish-voices/mine` | JWT + `overlays` |
| `DELETE` | `/api/tts/fish-voices/mine/{id}` | JWT + `overlays` |
| `GET` | `/api/tts/fish-voices/search` | JWT + `overlays` |

### Followers

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/Followers` | JWT |
| `GET` | `/api/Followers/lookup` | JWT |
| `GET` | `/api/Followers/stats` | JWT |
| `POST` | `/api/Followers/sync` | JWT |
| `POST` | `/api/Followers/{userId}/block` | JWT |
| `GET` | `/api/Followers/{userId}/history` | JWT |
| `POST` | `/api/Followers/{userId}/unblock` | JWT |

### Fortnite

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/fortnite/collection/{username}` | Público |
| `GET` | `/api/fortnite/current-season` | Público |
| `GET` | `/api/fortnite/leaderboard/global` | Público |
| `GET` | `/api/fortnite/my-collection` | JWT |
| `POST` | `/api/fortnite/my-collection/mark` | JWT |
| `DELETE` | `/api/fortnite/my-collection/{spriteKey}` | JWT |
| `GET` | `/api/fortnite/new-since-last-visit` | JWT |
| `GET` | `/api/fortnite/notification-prefs` | JWT |
| `PUT` | `/api/fortnite/notification-prefs` | JWT |
| `GET` | `/api/fortnite/sprites` | Público |

### Gacha Auth

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/gacha-auth/config` | Público |
| `POST` | `/api/gacha-auth/link` | JWT |
| `GET` | `/api/gacha-auth/status` | JWT |
| `POST` | `/api/gacha-auth/unlink` | JWT |
| `POST` | `/api/gacha-auth/validate` | Público |

### Gacha

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/gacha/banners` | JWT + `raffles` |
| `POST` | `/api/gacha/banners` | JWT + `raffles` |
| `DELETE` | `/api/gacha/banners/{id}` | JWT + `raffles` |
| `POST` | `/api/gacha/banners/{id}/activate` | JWT + `raffles` |
| `POST` | `/api/gacha/bonus-pulls` | JWT + `raffles` |
| `GET` | `/api/gacha/command-aliases` | JWT + `raffles` |
| `POST` | `/api/gacha/command-aliases` | JWT + `raffles` |
| `DELETE` | `/api/gacha/command-aliases/{alias}` | JWT + `raffles` |
| `GET` | `/api/gacha/command-configs` | JWT + `raffles` |
| `PUT` | `/api/gacha/command-configs/{command}` | JWT + `raffles` |
| `POST` | `/api/gacha/donations` | JWT + `raffles` |
| `GET` | `/api/gacha/integration-config` | JWT + `raffles` |
| `POST` | `/api/gacha/integration-config` | JWT + `raffles` |
| `GET` | `/api/gacha/inventory/{participantId}` | JWT + `raffles` |
| `GET` | `/api/gacha/items` | JWT + `raffles` |
| `POST` | `/api/gacha/items` | JWT + `raffles` |
| `DELETE` | `/api/gacha/items/{id}` | JWT + `raffles` |
| `PUT` | `/api/gacha/items/{id}` | JWT + `raffles` |
| `GET` | `/api/gacha/logs/{participantId}` | JWT + `raffles` |
| `GET` | `/api/gacha/most-wished` | JWT + `raffles` |
| `GET` | `/api/gacha/overlay-config` | JWT + `raffles` |
| `POST` | `/api/gacha/overlay-config` | JWT + `raffles` |
| `GET` | `/api/gacha/participants` | JWT + `raffles` |
| `DELETE` | `/api/gacha/participants/{participantId}/display-name` | JWT + `raffles` |
| `PUT` | `/api/gacha/participants/{participantId}/display-name` | JWT + `raffles` |
| `PUT` | `/api/gacha/participants/{participantId}/forced-item` | JWT + `raffles` |
| `GET` | `/api/gacha/preferences` | JWT + `raffles` |
| `POST` | `/api/gacha/preferences` | JWT + `raffles` |
| `DELETE` | `/api/gacha/preferences/{id}` | JWT + `raffles` |
| `PUT` | `/api/gacha/preferences/{id}` | JWT + `raffles` |
| `POST` | `/api/gacha/pull` | JWT + `raffles` |
| `GET` | `/api/gacha/rarity-config` | JWT + `raffles` |
| `POST` | `/api/gacha/rarity-config` | JWT + `raffles` |
| `GET` | `/api/gacha/rarity-restrictions` | JWT + `raffles` |
| `POST` | `/api/gacha/rarity-restrictions` | JWT + `raffles` |
| `DELETE` | `/api/gacha/rarity-restrictions/{id}` | JWT + `raffles` |
| `POST` | `/api/gacha/redeem/{inventoryId}` | JWT + `raffles` |
| `GET` | `/api/gacha/restrictions` | JWT + `raffles` |
| `POST` | `/api/gacha/restrictions` | JWT + `raffles` |
| `PUT` | `/api/gacha/restrictions/reorder-milestones` | JWT + `raffles` |
| `DELETE` | `/api/gacha/restrictions/{id}` | JWT + `raffles` |
| `PUT` | `/api/gacha/restrictions/{id}` | JWT + `raffles` |
| `GET` | `/api/gacha/sound-config` | JWT + `raffles` |
| `POST` | `/api/gacha/sound-config` | JWT + `raffles` |
| `GET` | `/api/gacha/stats/{participantId}` | JWT + `raffles` |

### Gacha Public

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/gacha/public/collection` | Público |
| `GET` | `/api/gacha/public/ranking` | Público |
| `GET` | `/api/gacha/public/sound-config/{channel}` | Público |

### Gacha Viewer

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/gacha/viewer/accept-terms` | JWT |
| `GET` | `/api/gacha/viewer/achievements/{participantId}` | JWT |
| `GET` | `/api/gacha/viewer/advanced-stats/{participantId}` | JWT |
| `POST` | `/api/gacha/viewer/buy-pulls` | JWT |
| `GET` | `/api/gacha/viewer/coin-price/{channelName}` | JWT |
| `GET` | `/api/gacha/viewer/collection/{channelName}` | JWT |
| `GET` | `/api/gacha/viewer/collections` | JWT |
| `GET` | `/api/gacha/viewer/inventory/{participantId}` | JWT |
| `POST` | `/api/gacha/viewer/privacy` | JWT |
| `POST` | `/api/gacha/viewer/redeem/{inventoryId}` | JWT |
| `GET` | `/api/gacha/viewer/settings` | JWT |
| `POST` | `/api/gacha/viewer/showcase` | JWT |
| `GET` | `/api/gacha/viewer/showcase/{participantId}` | JWT |
| `POST` | `/api/gacha/viewer/wishlist` | JWT |
| `GET` | `/api/gacha/viewer/wishlist/{participantId}` | JWT |
| `GET` | `/api/gacha/viewer/wishlist/{participantId}/available` | JWT |
| `DELETE` | `/api/gacha/viewer/wishlist/{participantId}/{itemId}` | JWT |

### Game Accounts

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/me/game-accounts` | JWT |
| `POST` | `/api/me/game-accounts` | JWT |
| `GET` | `/api/me/game-accounts/catalog` | JWT |
| `DELETE` | `/api/me/game-accounts/{id}` | JWT |
| `PUT` | `/api/me/game-accounts/{id}` | JWT |
| `POST` | `/api/me/game-accounts/{id}/verify` | JWT |

### Game

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/commands/game/current` | JWT + `game` |
| `GET` | `/api/commands/game/history` | JWT + `game` |
| `GET` | `/api/commands/game/status` | JWT + `game` |
| `POST` | `/api/commands/game/toggle` | JWT + `game` |
| `POST` | `/api/commands/game/update` | JWT + `game` |

### Game Overlays

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/game-overlays` | JWT + `overlays` |
| `POST` | `/api/game-overlays` | JWT + `overlays` |
| `POST` | `/api/game-overlays/force-game` | JWT + `overlays` |
| `GET` | `/api/game-overlays/overlay/{channel}` | Público |
| `GET` | `/api/game-overlays/preview-public` | Público |
| `GET` | `/api/game-overlays/promos` | Público |
| `DELETE` | `/api/game-overlays/{slug}` | JWT + `overlays` |
| `GET` | `/api/game-overlays/{slug}` | JWT + `overlays` |
| `PUT` | `/api/game-overlays/{slug}` | JWT + `overlays` |
| `GET` | `/api/game-overlays/{slug}/preview` | JWT + `overlays` |

### Gift Tree

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/gift-tree/available` | JWT |
| `GET` | `/api/gift-tree/chat-status` | JWT + `overlays` |
| `POST` | `/api/gift-tree/chat-test` | JWT + `overlays` |
| `GET` | `/api/gift-tree/config` | JWT + `overlays` |
| `PUT` | `/api/gift-tree/config` | JWT + `overlays` |
| `GET` | `/api/gift-tree/export` | JWT + `overlays` |
| `POST` | `/api/gift-tree/next-year` | JWT + `overlays` |

### Gift Tree Mod

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/gift-tree/mod/{channel}` | JWT |
| `POST` | `/api/gift-tree/mod/{channel}/blocks` | JWT |
| `DELETE` | `/api/gift-tree/mod/{channel}/blocks/{blockId}` | JWT |
| `POST` | `/api/gift-tree/mod/{channel}/gifts/{id}/drawing` | JWT |
| `POST` | `/api/gift-tree/mod/{channel}/gifts/{id}/hide` | JWT |
| `POST` | `/api/gift-tree/mod/{channel}/gifts/{id}/open` | JWT |
| `POST` | `/api/gift-tree/mod/{channel}/reports/{reportId}/dismiss` | JWT |

### Gift Tree Overlay

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/gift-tree/overlay-simulate` | JWT + `overlays` |
| `GET` | `/api/gift-tree/overlay-status` | JWT + `overlays` |
| `GET` | `/api/gift-tree/overlay/{alias}` | Público |

### Gift Tree Public

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/gift-tree/public/{channel}` | Público |
| `POST` | `/api/gift-tree/public/{channel}/gifts` | JWT |
| `DELETE` | `/api/gift-tree/public/{channel}/gifts/{id}` | JWT |
| `GET` | `/api/gift-tree/public/{channel}/gifts/{id}` | JWT |
| `PUT` | `/api/gift-tree/public/{channel}/gifts/{id}` | JWT |
| `DELETE` | `/api/gift-tree/public/{channel}/gifts/{id}/drawing` | JWT |
| `GET` | `/api/gift-tree/public/{channel}/gifts/{id}/drawing` | Público |
| `PUT` | `/api/gift-tree/public/{channel}/gifts/{id}/drawing` | JWT |
| `POST` | `/api/gift-tree/public/{channel}/gifts/{id}/payment-failed` | JWT |
| `POST` | `/api/gift-tree/public/{channel}/gifts/{id}/paypal-capture` | JWT |
| `POST` | `/api/gift-tree/public/{channel}/gifts/{id}/report` | JWT |

### Gift Tree Share Page

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/gift-tree/og/{tree}/{scene}.jpg` | Público |
| `GET` | `/tree/{channel}` | Público |

### Giveaway

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/Giveaway/active` | JWT + `giveaways` |
| `POST` | `/api/Giveaway/cancel` | JWT + `giveaways` |
| `GET` | `/api/Giveaway/config` | JWT + `giveaways` |
| `POST` | `/api/Giveaway/config` | JWT + `giveaways` |
| `DELETE` | `/api/Giveaway/debug/clear-participants` | JWT + `giveaways` |
| `POST` | `/api/Giveaway/debug/generate-participants` | JWT + `giveaways` |
| `POST` | `/api/Giveaway/disqualify` | JWT + `giveaways` |
| `POST` | `/api/Giveaway/end` | JWT + `giveaways` |
| `GET` | `/api/Giveaway/export` | JWT + `giveaways` |
| `GET` | `/api/Giveaway/history` | JWT + `giveaways` |
| `DELETE` | `/api/Giveaway/history/{id}` | JWT + `giveaways` |
| `POST` | `/api/Giveaway/overlay/simulate` | JWT + `giveaways` |
| `GET` | `/api/Giveaway/overlay/status` | JWT + `giveaways` |
| `GET` | `/api/Giveaway/participants` | JWT + `giveaways` |
| `GET` | `/api/Giveaway/participants/detail` | JWT + `giveaways` |
| `POST` | `/api/Giveaway/participants/{verb}` | JWT + `giveaways` |
| `GET` | `/api/Giveaway/platforms` | JWT + `giveaways` |
| `GET` | `/api/Giveaway/rejections` | JWT + `giveaways` |
| `POST` | `/api/Giveaway/reroll` | JWT + `giveaways` |
| `POST` | `/api/Giveaway/start` | JWT + `giveaways` |
| `GET` | `/api/Giveaway/statistics` | JWT + `giveaways` |

### Giveaway Overlay

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/giveaway-overlay/{alias}` | Público |

### Global Emotes

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/admin/global-emotes` | JWT |
| `POST` | `/api/admin/global-emotes` | JWT |
| `GET` | `/api/admin/global-emotes/check` | JWT |
| `GET` | `/api/admin/global-emotes/log` | JWT |
| `POST` | `/api/admin/global-emotes/managers` | JWT |
| `DELETE` | `/api/admin/global-emotes/managers/{id}` | JWT |
| `POST` | `/api/admin/global-emotes/requests/{id}/resolve` | JWT |
| `DELETE` | `/api/admin/global-emotes/{id}` | JWT |
| `PATCH` | `/api/admin/global-emotes/{id}` | JWT |
| `DELETE` | `/api/admin/global-emotes/{id}/purge` | JWT |
| `POST` | `/api/admin/global-emotes/{id}/restore` | JWT |
| `GET` | `/api/global-emotes/me` | JWT |
| `POST` | `/api/global-emotes/request` | JWT |
| `GET` | `/api/public/global-emotes` | Público |

### Integration Requests

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/integrations/requests` | Público |
| `POST` | `/api/integrations/requests` | JWT |
| `DELETE` | `/api/integrations/requests/{id}` | JWT |
| `DELETE` | `/api/integrations/requests/{id}/vote` | JWT |
| `POST` | `/api/integrations/requests/{id}/vote` | JWT |

### Kick Auth

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/auth/kick/events-retry` | JWT |
| `GET` | `/api/auth/kick/events-status` | JWT |
| `POST` | `/api/auth/kick/link-start` | JWT |
| `GET` | `/api/auth/kick/login` | Público |
| `POST` | `/api/auth/kick/subscribe-rewards` | JWT |

### Kick Webhook

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/webhooks/kick/events` | Público |

### Language

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/Language` | JWT |
| `PUT` | `/api/Language` | JWT |
| `GET` | `/api/Language/supported` | Público |

### Launcher Series

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/launcher/series` | JWT |
| `GET` | `/api/launcher/series/event-notices` | JWT |
| `POST` | `/api/launcher/series/minecraft-proof` | JWT |
| `GET` | `/api/launcher/series/{code}` | JWT |
| `GET` | `/api/launcher/series/{code}/game-look` | JWT |
| `GET` | `/api/launcher/series/{code}/game-look/live` | JWT |
| `POST` | `/api/launcher/series/{code}/join` | JWT |
| `POST` | `/api/launcher/series/{code}/leave` | JWT |
| `GET` | `/api/launcher/series/{code}/pack/{packId}/file` | JWT |
| `POST` | `/api/launcher/series/{code}/pack/{packId}/tested` | JWT |
| `POST` | `/api/launcher/series/{code}/play` | JWT |
| `POST` | `/api/launcher/series/{code}/stop` | JWT |

### Live Overlays

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/live-overlays` | JWT + `overlays` |
| `POST` | `/api/live-overlays` | JWT + `overlays` |
| `GET` | `/api/live-overlays/overlay/{channel}` | Público |
| `DELETE` | `/api/live-overlays/{slug}` | JWT + `overlays` |
| `PUT` | `/api/live-overlays/{slug}` | JWT + `overlays` |

### Live Translation

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/live-translation/access` | JWT + `settings` |
| `PUT` | `/api/live-translation/access` | JWT + `settings` |
| `POST` | `/api/live-translation/access/abuse/clear` | JWT + `settings` |
| `POST` | `/api/live-translation/access/kick` | JWT + `settings` |
| `GET` | `/api/live-translation/access/listeners` | JWT + `settings` |
| `GET` | `/api/live-translation/admin/active` | JWT |
| `GET` | `/api/live-translation/admin/overview` | JWT |
| `GET` | `/api/live-translation/admin/sessions` | JWT |
| `POST` | `/api/live-translation/admin/stop/{userId}` | JWT |
| `GET` | `/api/live-translation/public/{login}` | Público |
| `GET` | `/api/live-translation/sessions` | JWT + `settings` |
| `GET` | `/api/live-translation/settings` | JWT + `settings` |
| `PUT` | `/api/live-translation/settings` | JWT + `settings` |
| `GET` | `/api/live-translation/status` | JWT + `settings` |
| `POST` | `/api/live-translation/stop` | JWT + `settings` |
| `GET` | `/api/live-translation/voices` | JWT |

### Lol Coach

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/lol-coach/settings` | JWT + `settings` |
| `PUT` | `/api/lol-coach/settings` | JWT + `settings` |
| `GET` | `/api/lol-coach/state` | JWT + `settings` |

### Mercado Pago

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/tips/mercadopago/callback` | Público |
| `GET` | `/api/tips/mercadopago/connect` | JWT + `settings` |
| `POST` | `/api/tips/mercadopago/connect-own` | JWT + `settings` |
| `POST` | `/api/tips/mercadopago/create` | Público |
| `POST` | `/api/tips/mercadopago/disconnect` | JWT + `settings` |
| `GET` | `/api/tips/mercadopago/payment/{reference}` | Público |
| `GET` | `/api/tips/mercadopago/status` | JWT + `settings` |
| `POST` | `/api/tips/mercadopago/webhook` | Público |

### Micro Commands

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/commands/microcommands` | JWT + `commands` |
| `POST` | `/api/commands/microcommands` | JWT + `commands` |
| `GET` | `/api/commands/microcommands/check-availability/{command}` | JWT + `commands` |
| `GET` | `/api/commands/microcommands/search-games` | JWT + `commands` |
| `GET` | `/api/commands/microcommands/search/{command}` | JWT + `commands` |
| `GET` | `/api/commands/microcommands/status` | JWT + `commands` |
| `DELETE` | `/api/commands/microcommands/{id}` | JWT + `commands` |
| `PUT` | `/api/commands/microcommands/{id}` | JWT + `commands` |

### Moderation

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/Moderation/banned-words` | JWT + `moderation` |
| `POST` | `/api/Moderation/banned-words` | JWT + `moderation` |
| `POST` | `/api/Moderation/banned-words/import` | JWT + `moderation` |
| `DELETE` | `/api/Moderation/banned-words/{id}` | JWT + `moderation` |
| `GET` | `/api/Moderation/commands` | JWT + `moderation` |
| `PUT` | `/api/Moderation/commands` | JWT + `moderation` |
| `GET` | `/api/Moderation/config` | JWT + `moderation` |
| `POST` | `/api/Moderation/config` | JWT + `moderation` |
| `GET` | `/api/Moderation/filters` | JWT + `moderation` |
| `PUT` | `/api/Moderation/filters/{key}` | JWT + `moderation` |
| `GET` | `/api/Moderation/history` | JWT + `moderation` |
| `POST` | `/api/Moderation/history/{id}/undo` | JWT + `moderation` |
| `GET` | `/api/Moderation/panic` | JWT + `moderation` |
| `PUT` | `/api/Moderation/panic` | JWT + `moderation` |
| `POST` | `/api/Moderation/panic/{mode}` | JWT + `moderation` |
| `GET` | `/api/Moderation/stats` | JWT + `moderation` |
| `POST` | `/api/Moderation/test-message` | JWT + `moderation` |

### Multiview

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/public/multiview/emotes` | Público |
| `GET` | `/api/public/multiview/kick-status` | Público |
| `GET` | `/api/public/multiview/limits` | Público |

### Multiview Layouts

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/multiview/layouts` | JWT |
| `POST` | `/api/multiview/layouts` | JWT |
| `DELETE` | `/api/multiview/layouts/{id}` | JWT |
| `PUT` | `/api/multiview/layouts/{id}` | JWT |

### Multiview Session

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/multiview/session/renew` | JWT |

### Now Playing

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/nowplaying/admin/assign-cupo/{userId}` | JWT |
| `POST` | `/api/nowplaying/admin/revoke-cupo/{userId}` | JWT |
| `GET` | `/api/nowplaying/admin/spotify-cupos` | JWT |
| `GET` | `/api/nowplaying/config` | JWT + `overlays` |
| `POST` | `/api/nowplaying/config` | JWT + `overlays` |
| `GET` | `/api/nowplaying/config/overlay/{channelName}` | Público |
| `POST` | `/api/nowplaying/connect/lastfm` | JWT + `overlays` |
| `POST` | `/api/nowplaying/disconnect` | JWT + `overlays` |
| `GET` | `/api/nowplaying/now/{channelName}` | Público |
| `POST` | `/api/nowplaying/request-spotify-cupo` | JWT + `overlays` |
| `GET` | `/api/nowplaying/spotify-cupos` | Público |
| `POST` | `/api/nowplaying/test` | JWT + `overlays` |
| `POST` | `/api/nowplaying/validate/lastfm` | JWT + `overlays` |

### Personal Page Share Page

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/@{handle}` | Público |

### Pets

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/pets/catalog` | JWT |
| `GET` | `/api/pets/config` | JWT + `overlays` |
| `POST` | `/api/pets/config` | JWT + `overlays` |
| `GET` | `/api/pets/models/{id}/file` | Público |
| `GET` | `/api/pets/models/{id}/sign` | JWT |
| `GET` | `/api/pets/overlay/{channel}` | Público |
| `POST` | `/api/pets/test` | JWT + `overlays` |

### Platform Modules

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/platform/my-modules` | JWT |

### Platform Public Plans

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/platform/plans` | Público |

### Platform Signup

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/platform/buyer/login-confirm` | Público |
| `POST` | `/api/platform/buyer/login-link` | Público |
| `GET` | `/api/platform/buyer/me` | JWT |
| `POST` | `/api/platform/buyer/team/accept` | Público |
| `POST` | `/api/platform/signup` | Público |
| `POST` | `/api/platform/signup/confirm` | Público |
| `GET` | `/api/platform/signup/mode` | Público |
| `GET` | `/api/platform/signup/slug` | Público |

### Platform Tenant Info

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/platform/buyer/transparency` | JWT |
| `GET` | `/api/platform/tenant-info` | Público |

### Platform Waitlist

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/platform/config` | Público |
| `POST` | `/api/platform/waitlist` | Público |
| `POST` | `/api/platform/waitlist/confirm` | Público |

### Platform Webhook

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/platform/webhooks/culqi/{secret}` | Público |

### Player Queue

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/player-queue` | JWT + `moderation` |
| `POST` | `/api/player-queue/clear` | JWT + `moderation` |
| `POST` | `/api/player-queue/close` | JWT + `moderation` |
| `POST` | `/api/player-queue/entries/{id}/move` | JWT + `moderation` |
| `POST` | `/api/player-queue/entries/{id}/ready` | JWT + `moderation` |
| `POST` | `/api/player-queue/entries/{id}/remove` | JWT + `moderation` |
| `POST` | `/api/player-queue/entries/{id}/skip` | JWT + `moderation` |
| `GET` | `/api/player-queue/history` | JWT + `moderation` |
| `GET` | `/api/player-queue/live` | JWT + `moderation` |
| `POST` | `/api/player-queue/missing-roles` | JWT + `moderation` |
| `POST` | `/api/player-queue/mode/{id}` | JWT + `moderation` |
| `POST` | `/api/player-queue/modes` | JWT + `moderation` |
| `DELETE` | `/api/player-queue/modes/{id}` | JWT + `moderation` |
| `PUT` | `/api/player-queue/modes/{id}` | JWT + `moderation` |
| `POST` | `/api/player-queue/next` | JWT + `moderation` |
| `POST` | `/api/player-queue/open` | JWT + `moderation` |
| `POST` | `/api/player-queue/reward/sync` | JWT + `moderation` |
| `PUT` | `/api/player-queue/settings` | JWT + `moderation` |

### Player Queue Overlay

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/player-queue/designs` | JWT + `overlays` |
| `POST` | `/api/player-queue/designs` | JWT + `overlays` |
| `DELETE` | `/api/player-queue/designs/{id}` | JWT + `overlays` |
| `PUT` | `/api/player-queue/designs/{id}` | JWT + `overlays` |
| `POST` | `/api/player-queue/designs/{id}/activate` | JWT + `overlays` |
| `PUT` | `/api/player-queue/overlay-promo` | JWT + `overlays` |
| `GET` | `/api/player-queue/overlay-status` | JWT + `overlays` |
| `GET` | `/api/player-queue/overlay/{alias}` | Público |

### Promo Overlay

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/promo/emergency/{alias}` | Público |
| `GET` | `/api/promo/next/{alias}` | Público |
| `GET` | `/api/promo/resolve/{alias}` | Público |

### Promo Own Templates

| Método | Ruta | Acceso |
|---|---|---|
| `DELETE` | `/api/promo-panel/own-template/{id}` | JWT + `overlays` |
| `PUT` | `/api/promo-panel/own-template/{id}` | JWT + `overlays` |

### Promo Panel

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/promo-panel/audience` | JWT + `overlays` |
| `DELETE` | `/api/promo-panel/card/{id}` | JWT + `overlays` |
| `PUT` | `/api/promo-panel/card/{id}` | JWT + `overlays` |
| `DELETE` | `/api/promo-panel/card/{id}/image` | JWT + `overlays` |
| `POST` | `/api/promo-panel/card/{id}/image` | JWT + `overlays` |
| `GET` | `/api/promo-panel/catalog` | JWT + `overlays` |
| `PUT` | `/api/promo-panel/commands` | JWT + `overlays` |
| `PUT` | `/api/promo-panel/piece/{pieceId}` | JWT + `overlays` |
| `PUT` | `/api/promo-panel/settings` | JWT + `overlays` |
| `POST` | `/api/promo-panel/show/{pieceId}` | JWT + `overlays` |
| `GET` | `/api/promo-panel/stats` | JWT + `overlays` |
| `GET` | `/api/promo-panel/status` | JWT + `overlays` |
| `PUT` | `/api/promo-panel/template/{templateId}` | JWT + `overlays` |
| `PUT` | `/api/promo-panel/variables` | JWT + `overlays` |
| `DELETE` | `/api/promo-panel/zone/{key}` | JWT + `overlays` |
| `PUT` | `/api/promo-panel/zone/{key}` | JWT + `overlays` |

### Promo Redirect

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/r/{code}` | Público |

### Public Commands

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/public/commands/{channel}` | Público |
| `GET` | `/api/publiccommands/config` | JWT + `commands` |
| `POST` | `/api/publiccommands/config` | JWT + `commands` |

### Public Emotes

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/public/emotes/{channel}` | Público |
| `GET` | `/api/public/emotes/{channel}/me` | JWT |
| `DELETE` | `/api/public/emotes/{channel}/mine/{id}` | JWT |
| `POST` | `/api/public/emotes/{channel}/upload` | JWT |
| `POST` | `/api/public/emotes/{channel}/{id}/report` | JWT |

### Public Sounds

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/public/sound-overlays/{alias}/board` | Público |
| `GET` | `/api/public/sound-overlays/{alias}/last` | Público |
| `GET` | `/api/public/sound-overlays/{alias}/rank` | Público |
| `GET` | `/api/public/sounds/{channel}` | Público |
| `GET` | `/api/public/sounds/{channel}/ranking` | Público |
| `GET` | `/sonidos/{channel}` | Público |
| `GET` | `/sounds/{channel}` | Público |

### Public Watchtime

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/public/watchtime/{channel}` | Público |

### Raffle

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/raffles` | JWT + `raffles` |
| `POST` | `/api/raffles` | JWT + `raffles` |
| `GET` | `/api/raffles/statistics` | JWT + `raffles` |
| `POST` | `/api/raffles/winners/{winnerId}/reroll` | JWT + `raffles` |
| `DELETE` | `/api/raffles/{id}` | JWT + `raffles` |
| `GET` | `/api/raffles/{id}` | JWT + `raffles` |
| `PUT` | `/api/raffles/{id}` | JWT + `raffles` |
| `POST` | `/api/raffles/{id}/close` | JWT + `raffles` |
| `POST` | `/api/raffles/{id}/draw` | JWT + `raffles` |
| `POST` | `/api/raffles/{id}/import-session` | JWT + `raffles` |
| `POST` | `/api/raffles/{id}/open` | JWT + `raffles` |
| `GET` | `/api/raffles/{id}/participants` | JWT + `raffles` |
| `POST` | `/api/raffles/{id}/participants` | JWT + `raffles` |
| `DELETE` | `/api/raffles/{id}/participants/{participantId}` | JWT + `raffles` |
| `GET` | `/api/raffles/{id}/winners` | JWT + `raffles` |

### Riot Account

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/me/riot-accounts` | JWT |
| `POST` | `/api/me/riot-accounts` | JWT |
| `DELETE` | `/api/me/riot-accounts/{id}` | JWT |
| `POST` | `/api/me/riot-accounts/{id}/verify` | JWT |

### Ruleta

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/ruleta/config` | JWT + `moderation` |
| `POST` | `/api/ruleta/config` | JWT + `moderation` |

### Scripts

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/Scripts` | JWT + `commands` |
| `POST` | `/api/Scripts` | JWT + `commands` |
| `POST` | `/api/Scripts/preview` | JWT + `commands` |
| `POST` | `/api/Scripts/validate` | JWT + `commands` |
| `DELETE` | `/api/Scripts/{id}` | JWT + `commands` |
| `GET` | `/api/Scripts/{id}` | JWT + `commands` |
| `PUT` | `/api/Scripts/{id}` | JWT + `commands` |

### Series

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/public/series/{code}/players` | Público |
| `GET` | `/api/public/series/assets/{seriesId}/{file}` | Público |
| `GET` | `/api/series` | JWT + `moderation` |
| `POST` | `/api/series` | JWT + `moderation` |
| `GET` | `/api/series/available` | JWT + `moderation` |
| `POST` | `/api/series/blocks` | JWT + `moderation` |
| `DELETE` | `/api/series/blocks/{blockId}` | JWT + `moderation` |
| `GET` | `/api/series/game-templates` | JWT + `moderation` |
| `DELETE` | `/api/series/game-templates/{templateId}` | JWT + `moderation` |
| `GET` | `/api/series/packs` | JWT + `moderation` |
| `GET` | `/api/series/packs/{projectId}/versions` | JWT + `moderation` |
| `DELETE` | `/api/series/{id}` | JWT + `moderation` |
| `GET` | `/api/series/{id}` | JWT + `moderation` |
| `PUT` | `/api/series/{id}` | JWT + `moderation` |
| `DELETE` | `/api/series/{id}/banner` | JWT + `moderation` |
| `POST` | `/api/series/{id}/banner` | JWT + `moderation` |
| `POST` | `/api/series/{id}/banner/images` | JWT + `moderation` |
| `POST` | `/api/series/{id}/events` | JWT + `moderation` |
| `DELETE` | `/api/series/{id}/events/{eventId}` | JWT + `moderation` |
| `PUT` | `/api/series/{id}/events/{eventId}` | JWT + `moderation` |
| `PUT` | `/api/series/{id}/events/{eventId}/dates/{date}` | JWT + `moderation` |
| `DELETE` | `/api/series/{id}/gate` | JWT + `moderation` |
| `POST` | `/api/series/{id}/gate` | JWT + `moderation` |
| `DELETE` | `/api/series/{id}/game-look` | JWT + `moderation` |
| `PUT` | `/api/series/{id}/game-look` | JWT + `moderation` |
| `POST` | `/api/series/{id}/game-look/images` | JWT + `moderation` |
| `POST` | `/api/series/{id}/game-look/music` | JWT + `moderation` |
| `POST` | `/api/series/{id}/game-templates` | JWT + `moderation` |
| `POST` | `/api/series/{id}/game-templates/{templateId}/use` | JWT + `moderation` |
| `DELETE` | `/api/series/{id}/image` | JWT + `moderation` |
| `POST` | `/api/series/{id}/image` | JWT + `moderation` |
| `PUT` | `/api/series/{id}/public-players` | JWT + `moderation` |
| `PUT` | `/api/series/{id}/members/{memberId}/hide-channel` | JWT + `moderation` |
| `POST` | `/api/series/{id}/members/{memberId}/{decision:regex(^(accept|reject|remove)$)}` | JWT + `moderation` |
| `POST` | `/api/series/{id}/news` | JWT + `moderation` |
| `DELETE` | `/api/series/{id}/news/{newsId}` | JWT + `moderation` |
| `PUT` | `/api/series/{id}/news/{newsId}` | JWT + `moderation` |
| `GET` | `/api/series/{id}/notices` | JWT + `moderation` |
| `PUT` | `/api/series/{id}/notices` | JWT + `moderation` |
| `GET` | `/api/series/{id}/notices/guilds/{guildId}` | JWT + `moderation` |
| `POST` | `/api/series/{id}/notices/test` | JWT + `moderation` |
| `POST` | `/api/series/{id}/pack` | JWT + `moderation` |
| `DELETE` | `/api/series/{id}/pack/{packId}` | JWT + `moderation` |
| `GET` | `/api/series/{id}/pack/{packId}/file` | JWT + `moderation` |
| `POST` | `/api/series/{id}/pack/{packId}/publish` | JWT + `moderation` |
| `POST` | `/api/series/{id}/pack/lookup` | JWT + `moderation` |
| `POST` | `/api/series/{id}/pack/stop` | JWT + `moderation` |
| `POST` | `/api/series/{id}/pack/upload` | JWT + `moderation` |
| `POST` | `/api/series/{id}/sponsors/images` | JWT + `moderation` |
| `POST` | `/api/series/{id}/status` | JWT + `moderation` |
| `DELETE` | `/api/series/{id}/{kind:regex(^(logo|background)$)}` | JWT + `moderation` |
| `POST` | `/api/series/{id}/{kind:regex(^(logo|background)$)}` | JWT + `moderation` |

### Series Gate

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/series-gate/lives` | Público |
| `POST` | `/api/series-gate/sync` | Público |

### Settings

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/settings/add-access` | JWT + `user_management` |
| `GET` | `/api/settings/bot/status` | JWT |
| `GET` | `/api/settings/channel-identity` | JWT |
| `GET` | `/api/settings/channel-users` | JWT + `user_management` |
| `GET` | `/api/settings/frontend-info` | JWT |
| `DELETE` | `/api/settings/remove-access/{accessId}` | JWT + `user_management` |
| `POST` | `/api/settings/update` | JWT + `settings` |
| `PUT` | `/api/settings/update-access/{accessId}` | JWT + `user_management` |

### Shoutout

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/Shoutout/config` | JWT + `overlays` |
| `POST` | `/api/Shoutout/config` | JWT + `overlays` |
| `GET` | `/api/Shoutout/config/overlay/{channel}` | Público |
| `GET` | `/api/Shoutout/history` | JWT + `overlays` |
| `GET` | `/api/Shoutout/native-status` | JWT + `overlays` |
| `POST` | `/api/Shoutout/test` | JWT + `overlays` |

### Song Request

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/public/song-request/{channel}` | Público |
| `GET` | `/api/public/song-request/{channel}/guide` | Público |
| `GET` | `/api/public/song-request/{channel}/history` | Público |
| `GET` | `/api/public/song-request/{channel}/overlay` | Público |
| `GET` | `/api/public/song-request/{channel}/playlists` | Público |
| `GET` | `/api/public/song-request/{channel}/playlists/{code}` | Público |
| `POST` | `/api/public/song-request/{channel}/playlists/{code}/listen` | Público |
| `PUT` | `/api/song-request/active-playlist` | JWT + `overlays` |
| `GET` | `/api/song-request/bans` | JWT + `overlays` |
| `POST` | `/api/song-request/bans` | JWT + `overlays` |
| `DELETE` | `/api/song-request/bans/{id}` | JWT + `overlays` |
| `GET` | `/api/song-request/config` | JWT + `overlays` |
| `PUT` | `/api/song-request/config` | JWT + `overlays` |
| `POST` | `/api/song-request/control` | JWT + `overlays` |
| `GET` | `/api/song-request/downloads` | JWT + `overlays` |
| `POST` | `/api/song-request/downloads` | JWT + `overlays` |
| `POST` | `/api/song-request/downloads/clear` | JWT + `overlays` |
| `POST` | `/api/song-request/downloads/open-folder` | JWT + `overlays` |
| `POST` | `/api/song-request/downloads/probe` | JWT + `overlays` |
| `POST` | `/api/song-request/downloads/{jobId}/cancel` | JWT + `overlays` |
| `DELETE` | `/api/song-request/history` | JWT + `overlays` |
| `GET` | `/api/song-request/history` | JWT + `overlays` |
| `POST` | `/api/song-request/history/{id}/favorite` | JWT + `overlays` |
| `POST` | `/api/song-request/history/{id}/playlist/{playlistId}` | JWT + `overlays` |
| `POST` | `/api/song-request/history/{id}/requeue` | JWT + `overlays` |
| `GET` | `/api/song-request/imports/current` | JWT + `overlays` |
| `POST` | `/api/song-request/imports/current/{action}` | JWT + `overlays` |
| `GET` | `/api/song-request/pending` | JWT + `overlays` |
| `POST` | `/api/song-request/pending/{id}` | JWT + `overlays` |
| `POST` | `/api/song-request/player-key/regenerate` | JWT + `overlays` |
| `GET` | `/api/song-request/playlists` | JWT + `overlays` |
| `POST` | `/api/song-request/playlists` | JWT + `overlays` |
| `DELETE` | `/api/song-request/playlists/{playlistId}` | JWT + `overlays` |
| `PUT` | `/api/song-request/playlists/{playlistId}` | JWT + `overlays` |
| `POST` | `/api/song-request/playlists/{playlistId}/import-external` | JWT + `overlays` |
| `DELETE` | `/api/song-request/playlists/{playlistId}/items` | JWT + `overlays` |
| `GET` | `/api/song-request/playlists/{playlistId}/items` | JWT + `overlays` |
| `POST` | `/api/song-request/playlists/{playlistId}/items` | JWT + `overlays` |
| `DELETE` | `/api/song-request/playlists/{playlistId}/items/{itemId}` | JWT + `overlays` |
| `PUT` | `/api/song-request/playlists/{playlistId}/order` | JWT + `overlays` |
| `POST` | `/api/song-request/playlists/{playlistId}/share-code` | JWT + `overlays` |
| `GET` | `/api/song-request/public/{channel}/me` | JWT |
| `POST` | `/api/song-request/public/{channel}/playlists/{code}/items` | JWT |
| `POST` | `/api/song-request/public/{channel}/playlists/{code}/items/{itemId}/request` | JWT |
| `POST` | `/api/song-request/public/{channel}/playlists/{code}/items/{itemId}/vote` | JWT |
| `GET` | `/api/song-request/public/{channel}/playlists/{code}/my-votes` | JWT |
| `POST` | `/api/song-request/queue` | JWT + `overlays` |
| `PUT` | `/api/song-request/queue/order` | JWT + `overlays` |
| `DELETE` | `/api/song-request/queue/{id}` | JWT + `overlays` |
| `POST` | `/api/song-request/queue/{id}/ban` | JWT + `overlays` |
| `POST` | `/api/song-request/queue/{id}/promote` | JWT + `overlays` |
| `PUT` | `/api/song-request/request-mode` | JWT + `overlays` |
| `GET` | `/api/song-request/resolve` | JWT + `overlays` |
| `GET` | `/api/song-request/stats` | JWT + `overlays` |
| `POST` | `/api/song-request/trusted` | JWT + `overlays` |
| `DELETE` | `/api/song-request/trusted/{id}` | JWT + `overlays` |

### Song Request Share Page

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/sr/{channel}` | Público |
| `GET` | `/sr/{channel}/p/{code}` | Público |

### Sound Alerts

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/SoundAlerts/assign-media-file` | JWT + `overlays` |
| `POST` | `/api/SoundAlerts/assign-system-file` | JWT + `overlays` |
| `GET` | `/api/SoundAlerts/channel-points-rewards` | JWT + `overlays` |
| `GET` | `/api/SoundAlerts/config` | JWT + `overlays` |
| `POST` | `/api/SoundAlerts/config` | JWT + `overlays` |
| `GET` | `/api/SoundAlerts/config/overlay/{channel}` | Público |
| `DELETE` | `/api/SoundAlerts/file/{rewardId}` | JWT + `overlays` |
| `PATCH` | `/api/SoundAlerts/file/{rewardId}/edit` | JWT + `overlays` |
| `PATCH` | `/api/SoundAlerts/file/{rewardId}/toggle` | JWT + `overlays` |
| `PATCH` | `/api/SoundAlerts/file/{rewardId}/volume` | JWT + `overlays` |
| `GET` | `/api/SoundAlerts/files` | JWT + `overlays` |
| `GET` | `/api/SoundAlerts/resolve/{channel}` | Público |
| `GET` | `/api/SoundAlerts/status` | JWT + `overlays` |
| `GET` | `/api/SoundAlerts/system-files` | JWT + `overlays` |
| `POST` | `/api/SoundAlerts/test` | JWT + `overlays` |
| `POST` | `/api/SoundAlerts/upload` | JWT + `overlays` |

### Sound Board

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/sound-library/board` | JWT + `moderation` |
| `GET` | `/api/sound-library/board/activity` | JWT + `moderation` |
| `POST` | `/api/sound-library/board/add-sound` | JWT + `moderation` |
| `DELETE` | `/api/sound-library/board/buttons/{id}` | JWT + `moderation` |
| `POST` | `/api/sound-library/board/buttons/{id}/duplicate` | JWT + `moderation` |
| `POST` | `/api/sound-library/board/buttons/{id}/test` | JWT + `moderation` |
| `POST` | `/api/sound-library/board/images` | JWT + `moderation` |
| `POST` | `/api/sound-library/board/profiles` | JWT + `moderation` |
| `POST` | `/api/sound-library/board/profiles/{boardId}/buttons` | JWT + `moderation` |
| `PUT` | `/api/sound-library/board/profiles/{boardId}/buttons/{id}` | JWT + `moderation` |
| `DELETE` | `/api/sound-library/board/profiles/{id}` | JWT + `moderation` |
| `PUT` | `/api/sound-library/board/profiles/{id}` | JWT + `moderation` |
| `POST` | `/api/sound-library/board/profiles/{id}/activate` | JWT + `moderation` |
| `POST` | `/api/sound-library/board/profiles/{id}/reorder` | JWT + `moderation` |
| `GET` | `/api/sound-library/board/queue` | JWT + `moderation` |
| `POST` | `/api/sound-library/board/queue/{action}` | JWT + `moderation` |
| `POST` | `/api/sound-library/board/rewards` | JWT + `moderation` |
| `GET` | `/api/sound-library/board/rewards/manageable` | JWT + `moderation` |
| `GET` | `/api/sound-library/board/roles` | JWT + `moderation` |
| `POST` | `/api/sound-library/board/roles/sync` | JWT + `moderation` |
| `PUT` | `/api/sound-library/board/settings` | JWT + `moderation` |
| `GET` | `/api/sound-library/catalog` | JWT + `moderation` |
| `GET` | `/api/sound-library/explore` | JWT + `moderation` |
| `GET` | `/api/sound-library/favorites` | JWT + `moderation` |
| `GET` | `/api/sound-library/overlays/board` | JWT + `moderation` |
| `PUT` | `/api/sound-library/overlays/board` | JWT + `moderation` |
| `GET` | `/api/sound-library/overlays/board/status` | JWT + `moderation` |
| `GET` | `/api/sound-library/overlays/last` | JWT + `moderation` |
| `PUT` | `/api/sound-library/overlays/last` | JWT + `moderation` |
| `GET` | `/api/sound-library/overlays/last/status` | JWT + `moderation` |
| `GET` | `/api/sound-library/overlays/rank` | JWT + `moderation` |
| `PUT` | `/api/sound-library/overlays/rank` | JWT + `moderation` |
| `GET` | `/api/sound-library/overlays/rank/skipped` | JWT + `moderation` |
| `GET` | `/api/sound-library/overlays/rank/status` | JWT + `moderation` |
| `POST` | `/api/sound-library/sounds/{id}/favorite` | JWT + `moderation` |
| `GET` | `/api/sound-library/stats` | JWT + `moderation` |
| `GET` | `/api/sound-library/stats/authored` | JWT + `moderation` |
| `GET` | `/api/sound-library/stats/income` | JWT + `moderation` |
| `GET` | `/api/sound-library/stats/people` | JWT + `moderation` |

### Sound Library

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/sound-library/board/bootstrap` | JWT + `moderation` |
| `GET` | `/api/sound-library/clips` | JWT + `moderation` |
| `POST` | `/api/sound-library/clips/import` | JWT + `moderation` |
| `GET` | `/api/sound-library/mine` | JWT + `moderation` |
| `GET` | `/api/sound-library/notices` | JWT + `moderation` |
| `POST` | `/api/sound-library/notices/seen` | JWT + `moderation` |
| `POST` | `/api/sound-library/open` | JWT + `moderation` |
| `POST` | `/api/sound-library/sounds` | JWT + `moderation` |
| `PUT` | `/api/sound-library/sounds/{id}` | JWT + `moderation` |
| `POST` | `/api/sound-library/sounds/{id}/appeal` | JWT + `moderation` |
| `POST` | `/api/sound-library/sounds/{id}/publish` | JWT + `moderation` |
| `POST` | `/api/sound-library/sounds/{id}/report` | JWT + `moderation` |
| `POST` | `/api/sound-library/sounds/{id}/unpublish` | JWT + `moderation` |
| `GET` | `/api/sound-library/status` | JWT + `moderation` |
| `GET` | `/api/sound-library/takedowns` | JWT + `moderation` |
| `POST` | `/api/sound-library/terms/accept` | JWT + `moderation` |

### Sound Takedown

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/public/sound-library/takedown` | Público |
| `GET` | `/api/public/sound-library/takedown/config` | Público |
| `POST` | `/api/public/sound-library/takedown/confirm` | Público |
| `GET` | `/api/public/sound-library/takedown/sounds` | Público |

### Speak Chat

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/speakchat/config` | JWT + `overlays` |
| `POST` | `/api/speakchat/config` | JWT + `overlays` |
| `GET` | `/api/speakchat/config/overlay/{channelName}` | Público |
| `POST` | `/api/speakchat/estimate` | JWT + `overlays` |
| `GET` | `/api/speakchat/fallbacks` | JWT + `overlays` |
| `GET` | `/api/speakchat/history` | JWT + `overlays` |
| `POST` | `/api/speakchat/overlay/reload` | JWT + `overlays` |
| `GET` | `/api/speakchat/resolve/{alias}` | Público |
| `GET` | `/api/speakchat/status` | JWT + `overlays` |
| `POST` | `/api/speakchat/test` | JWT + `overlays` |
| `GET` | `/api/speakchat/usage` | JWT + `overlays` |
| `GET` | `/api/speakchat/usage-log` | JWT + `overlays` |

### Spotify

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/spotify/authorize-url` | JWT + `overlays` |
| `GET` | `/api/spotify/callback` | Público |
| `POST` | `/api/spotify/disconnect` | JWT + `overlays` |
| `GET` | `/api/spotify/status` | JWT + `overlays` |

### Supporters

| Método | Ruta | Acceso |
|---|---|---|
| `PUT` | `/api/Supporters/admin/culqi-mode` | JWT |
| `GET` | `/api/Supporters/admin/invoices` | JWT |
| `GET` | `/api/Supporters/admin/invoices/{paymentId}/download/{formato}` | JWT |
| `POST` | `/api/Supporters/admin/invoices/{paymentId}/retry` | JWT |
| `PUT` | `/api/Supporters/admin/invoicing-company` | JWT |
| `GET` | `/api/Supporters/admin/invoicing-status` | JWT |
| `POST` | `/api/Supporters/assign-tier` | JWT |
| `POST` | `/api/Supporters/billing-preview` | JWT |
| `GET` | `/api/Supporters/billing-profile` | JWT |
| `PUT` | `/api/Supporters/billing-profile` | JWT |
| `GET` | `/api/Supporters/billing-profile/ruc/{ruc}` | JWT |
| `POST` | `/api/Supporters/capture-donation-order` | Público |
| `POST` | `/api/Supporters/capture-paypal-order` | JWT |
| `GET` | `/api/Supporters/config` | JWT |
| `POST` | `/api/Supporters/config` | JWT |
| `POST` | `/api/Supporters/create-culqi-charge` | JWT |
| `POST` | `/api/Supporters/create-culqi-donation` | Público |
| `POST` | `/api/Supporters/create-donation-order` | Público |
| `POST` | `/api/Supporters/create-paypal-order` | JWT |
| `GET` | `/api/Supporters/culqi-public-key` | Público |
| `GET` | `/api/Supporters/discount-codes` | JWT |
| `POST` | `/api/Supporters/discount-codes` | JWT |
| `DELETE` | `/api/Supporters/discount-codes/{id}` | JWT |
| `PATCH` | `/api/Supporters/discount-codes/{id}` | JWT |
| `GET` | `/api/Supporters/list` | JWT |
| `GET` | `/api/Supporters/list-public` | Público |
| `GET` | `/api/Supporters/my-invoices` | JWT |
| `GET` | `/api/Supporters/my-invoices/{paymentId}/download/{formato}` | JWT |
| `POST` | `/api/Supporters/paypal/webhook` | Público |
| `GET` | `/api/Supporters/public-config` | Público |
| `GET` | `/api/Supporters/tier-limits` | Público |
| `GET` | `/api/Supporters/validate-code` | Público |

### Tcg

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/tcg/balance` | JWT |
| `POST` | `/api/tcg/cards/{instanceId}/upgrade/attempt` | JWT |
| `POST` | `/api/tcg/cards/{instanceId}/upgrade/pay` | JWT |
| `GET` | `/api/tcg/claim` | JWT |
| `POST` | `/api/tcg/claim` | JWT |
| `GET` | `/api/tcg/collection` | JWT |
| `GET` | `/api/tcg/collection/{instanceId}` | JWT |
| `GET` | `/api/tcg/context` | JWT |
| `GET` | `/api/tcg/dex` | JWT |
| `GET` | `/api/tcg/filters` | JWT |
| `GET` | `/api/tcg/free-packs` | JWT |
| `GET` | `/api/tcg/images/{cardId}/{level}` | Público |
| `GET` | `/api/tcg/packs` | JWT |
| `GET` | `/api/tcg/sobres` | JWT |
| `POST` | `/api/tcg/sobres/{id}/buy` | JWT |
| `POST` | `/api/tcg/sobres/{id}/claim-free` | JWT |
| `POST` | `/api/tcg/sobres/{id}/open` | JWT |
| `GET` | `/api/tcg/stats` | JWT |

### Timer Backup

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/timer/backup` | JWT + `timers` |
| `GET` | `/api/timer/backup/by-session/{sessionId}` | JWT + `timers` |
| `GET` | `/api/timer/backup/list` | JWT + `timers` |
| `POST` | `/api/timer/backup/restore-session` | JWT + `timers` |
| `POST` | `/api/timer/backup/restore/{id}` | JWT + `timers` |

### Timer Extension

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/timer/config` | JWT + `timers` |
| `POST` | `/api/timer/config` | JWT + `timers` |
| `GET` | `/api/timer/config/overlay/{channel}` | Público |
| `POST` | `/api/timer/config/reset` | JWT + `timers` |
| `POST` | `/api/timer/control` | JWT + `timers` |
| `POST` | `/api/timer/happy-hour/manual-activate` | JWT + `timers` |
| `POST` | `/api/timer/happy-hour/manual-deactivate` | JWT + `timers` |
| `GET` | `/api/timer/happy-hour/manual-status` | JWT + `timers` |
| `GET` | `/api/timer/happyhour` | JWT + `timers` |
| `POST` | `/api/timer/happyhour` | JWT + `timers` |
| `DELETE` | `/api/timer/happyhour/{id}` | JWT + `timers` |
| `PUT` | `/api/timer/happyhour/{id}` | JWT + `timers` |
| `POST` | `/api/timer/overlay/{channel}/complete` | JWT + `timers` |
| `GET` | `/api/timer/overlay/{channel}/stats` | Público |
| `GET` | `/api/timer/promo-card` | JWT + `timers` |
| `GET` | `/api/timer/schedules` | JWT + `timers` |
| `POST` | `/api/timer/schedules` | JWT + `timers` |
| `DELETE` | `/api/timer/schedules/{id}` | JWT + `timers` |
| `PUT` | `/api/timer/schedules/{id}` | JWT + `timers` |
| `GET` | `/api/timer/sessions` | JWT + `timers` |
| `GET` | `/api/timer/sessions/{id}/logs` | JWT + `timers` |
| `GET` | `/api/timer/state/current` | JWT + `timers` |
| `GET` | `/api/timer/state/{channel}` | Público |
| `GET` | `/api/timer/templates` | JWT + `timers` |
| `POST` | `/api/timer/templates` | JWT + `timers` |
| `DELETE` | `/api/timer/templates/{id}` | JWT + `timers` |
| `PUT` | `/api/timer/templates/{id}` | JWT + `timers` |
| `POST` | `/api/timer/templates/{id}/apply` | JWT + `timers` |
| `POST` | `/api/timer/test/event` | JWT + `timers` |

### Timer Media

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/timer/media` | JWT + `timers` |
| `GET` | `/api/timer/media/categories` | JWT + `timers` |
| `GET` | `/api/timer/media/download-zip` | JWT + `timers` |
| `POST` | `/api/timer/media/upload` | JWT + `timers` |
| `DELETE` | `/api/timer/media/{id}` | JWT + `timers` |
| `PUT` | `/api/timer/media/{id}/move` | JWT + `timers` |
| `PUT` | `/api/timer/media/{id}/rename` | JWT + `timers` |

### Timers

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/Timers` | JWT + `timers` |
| `POST` | `/api/Timers` | JWT + `timers` |
| `DELETE` | `/api/Timers/{id}` | JWT + `timers` |
| `GET` | `/api/Timers/{id}` | JWT + `timers` |
| `PUT` | `/api/Timers/{id}` | JWT + `timers` |
| `POST` | `/api/Timers/{id}/test` | JWT + `timers` |

### Tips

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/Tips/config` | JWT + `settings` |
| `POST` | `/api/Tips/config` | JWT + `settings` |
| `GET` | `/api/Tips/history` | JWT + `settings` |
| `GET` | `/api/Tips/page/{channelName}` | Público |
| `GET` | `/api/Tips/paypal/callback` | Público |
| `POST` | `/api/Tips/paypal/capture-order` | Público |
| `GET` | `/api/Tips/paypal/connect` | JWT |
| `POST` | `/api/Tips/paypal/create-order` | Público |
| `POST` | `/api/Tips/paypal/disconnect` | JWT + `settings` |
| `GET` | `/api/Tips/paypal/resolve-token` | JWT |
| `POST` | `/api/Tips/paypal/webhook` | Público |
| `GET` | `/api/Tips/statistics` | JWT + `settings` |
| `POST` | `/api/Tips/test` | JWT + `settings` |
| `GET` | `/api/Tips/top-donors` | JWT + `settings` |

### Title Command

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/commands/title/current` | JWT + `commands` |
| `GET` | `/api/commands/title/history` | JWT + `commands` |
| `GET` | `/api/commands/title/status` | JWT + `commands` |
| `POST` | `/api/commands/title/toggle` | JWT + `commands` |
| `POST` | `/api/commands/title/update` | JWT + `commands` |

### Tournament Admin

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/admin/tournament/editions` | JWT |
| `POST` | `/api/admin/tournament/editions` | JWT |
| `GET` | `/api/admin/tournament/editions/{editionId}/participants` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/participants` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/participants/seed-test` | JWT |
| `GET` | `/api/admin/tournament/editions/{editionId}/ranking` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/riot-resync` | JWT |
| `DELETE` | `/api/admin/tournament/editions/{id}` | JWT |
| `GET` | `/api/admin/tournament/editions/{id}` | JWT |
| `PUT` | `/api/admin/tournament/editions/{id}/mechanic-names` | JWT |
| `PUT` | `/api/admin/tournament/editions/{id}/status` | JWT |
| `GET` | `/api/admin/tournament/riot-config` | JWT |
| `POST` | `/api/admin/tournament/riot-config` | JWT |

### Tournament Appearance

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/admin/tournament/editions/{editionId}/appearance` | JWT |
| `PUT` | `/api/admin/tournament/editions/{editionId}/appearance` | JWT |
| `DELETE` | `/api/admin/tournament/editions/{editionId}/appearance/{kind}` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/appearance/{kind}` | JWT |
| `GET` | `/api/admin/tournament/editions/{editionId}/details` | JWT |
| `PUT` | `/api/admin/tournament/editions/{editionId}/details` | JWT |
| `GET` | `/api/public/tournament/assets/{editionId}/{file}` | Público |

### Tournament Blue Shell Admin

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/admin/tournament/blueshell/events/{eventId}/fulfill` | JWT |
| `GET` | `/api/admin/tournament/editions/{editionId}/blueshell/catalogs` | JWT |
| `GET` | `/api/admin/tournament/editions/{editionId}/blueshell/events` | JWT |
| `GET` | `/api/admin/tournament/editions/{editionId}/blueshell/inventory` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/blueshell/punishments` | JWT |
| `DELETE` | `/api/admin/tournament/editions/{editionId}/blueshell/punishments/{id}` | JWT |
| `PUT` | `/api/admin/tournament/editions/{editionId}/blueshell/punishments/{id}` | JWT |
| `GET` | `/api/admin/tournament/editions/{editionId}/blueshell/rules` | JWT |
| `PUT` | `/api/admin/tournament/editions/{editionId}/blueshell/rules` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/blueshell/seed-defaults` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/blueshell/throw` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/blueshell/triggers` | JWT |
| `DELETE` | `/api/admin/tournament/editions/{editionId}/blueshell/triggers/{id}` | JWT |
| `PUT` | `/api/admin/tournament/editions/{editionId}/blueshell/triggers/{id}` | JWT |

### Tournament Call Applications

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/me/convocatorias/fortnite-streamers` | JWT |
| `PUT` | `/api/me/convocatorias/fortnite-streamers` | JWT |
| `POST` | `/api/me/convocatorias/fortnite-streamers/{kind}/withdraw` | JWT |

### Tournament Dashboard Admin

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/admin/tournament/editions/{editionId}/dashboard` | JWT |

### Tournament Embed

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/embed/torneo/{channelName}/{editionSlug}/ranking` | Público |
| `GET` | `/api/overlay/torneo/{token}` | Público |

### Tournament Fortnite Admin

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/admin/tournament/editions/{editionId}/fortnite` | JWT |
| `GET` | `/api/admin/tournament/editions/{editionId}/fortnite/audit` | JWT |
| `PUT` | `/api/admin/tournament/editions/{editionId}/fortnite/config` | JWT |
| `GET` | `/api/admin/tournament/editions/{editionId}/fortnite/files/{fileId}` | JWT |
| `PUT` | `/api/admin/tournament/editions/{editionId}/fortnite/games/{gameId}/code` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/fortnite/games/{gameId}/results/approve-clean` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/fortnite/games/{gameId}/results/staff` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/fortnite/games/{gameId}/results/{teamId}/approve` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/fortnite/games/{gameId}/reveal` | JWT |
| `GET` | `/api/admin/tournament/editions/{editionId}/fortnite/games/{gameId}/review` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/fortnite/games/{gameId}/status` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/fortnite/groups/final` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/fortnite/groups/final/fill` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/fortnite/groups/generate` | JWT |
| `DELETE` | `/api/admin/tournament/editions/{editionId}/fortnite/groups/{groupId}` | JWT |
| `PUT` | `/api/admin/tournament/editions/{editionId}/fortnite/groups/{groupId}` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/fortnite/groups/{groupId}/teams` | JWT |
| `DELETE` | `/api/admin/tournament/editions/{editionId}/fortnite/groups/{groupId}/teams/{teamId}` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/fortnite/sessions` | JWT |
| `DELETE` | `/api/admin/tournament/editions/{editionId}/fortnite/sessions/{sessionId}` | JWT |
| `PUT` | `/api/admin/tournament/editions/{editionId}/fortnite/sessions/{sessionId}` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/fortnite/sessions/{sessionId}/checkins/{participantId}` | JWT |
| `GET` | `/api/admin/tournament/editions/{editionId}/fortnite/sessions/{sessionId}/matchday` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/fortnite/sessions/{sessionId}/status` | JWT |
| `GET` | `/api/admin/tournament/editions/{editionId}/fortnite/standings` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/fortnite/teams/build` | JWT |

### Tournament Me

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/me/tournament/{channelName}/{editionSlug}` | JWT |
| `GET` | `/api/me/tournament/{channelName}/{editionSlug}/audit` | JWT |
| `POST` | `/api/me/tournament/{channelName}/{editionSlug}/epic-account` | JWT |
| `GET` | `/api/me/tournament/{channelName}/{editionSlug}/files/{fileId}` | JWT |
| `POST` | `/api/me/tournament/{channelName}/{editionSlug}/games/{gameId}/report` | JWT |
| `POST` | `/api/me/tournament/{channelName}/{editionSlug}/games/{gameId}/screenshot` | JWT |
| `POST` | `/api/me/tournament/{channelName}/{editionSlug}/group` | JWT |
| `POST` | `/api/me/tournament/{channelName}/{editionSlug}/group/join` | JWT |
| `GET` | `/api/me/tournament/{channelName}/{editionSlug}/matchday` | JWT |
| `POST` | `/api/me/tournament/{channelName}/{editionSlug}/overlay` | JWT |
| `POST` | `/api/me/tournament/{channelName}/{editionSlug}/register` | JWT |
| `POST` | `/api/me/tournament/{channelName}/{editionSlug}/riot-account` | JWT |
| `POST` | `/api/me/tournament/{channelName}/{editionSlug}/sessions/{sessionId}/checkin` | JWT |

### Tournament Overlay Admin

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/admin/tournament/editions/{editionId}/participants/{participantId}/overlay` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/participants/{participantId}/overlay` | JWT |

### Tournament Prize Admin

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/admin/tournament/editions/{editionId}/prizes` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/prizes` | JWT |
| `DELETE` | `/api/admin/tournament/prizes/{prizeId}` | JWT |
| `PUT` | `/api/admin/tournament/prizes/{prizeId}` | JWT |

### Tournament Public

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/public/tournament/{channelName}/{editionSlug}` | Público |
| `GET` | `/api/public/tournament/{channelName}/{editionSlug}/bracket` | Público |
| `GET` | `/api/public/tournament/{channelName}/{editionSlug}/fortnite/files/{fileId}` | Público |
| `GET` | `/api/public/tournament/{channelName}/{editionSlug}/fortnite/standings` | Público |
| `GET` | `/api/public/tournament/{channelName}/{editionSlug}/fortnite/teams/{teamId}` | Público |
| `GET` | `/api/public/tournament/{channelName}/{editionSlug}/participants` | Público |
| `GET` | `/api/public/tournament/{channelName}/{editionSlug}/participants/{participantId}` | Público |
| `GET` | `/api/public/tournament/{channelName}/{editionSlug}/prizes` | Público |
| `GET` | `/api/public/tournament/{channelName}/{editionSlug}/rules` | Público |

### Tournament Registration Admin

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/admin/tournament/editions/{editionId}/registrations` | JWT |
| `POST` | `/api/admin/tournament/participants/{participantId}/approve` | JWT |
| `POST` | `/api/admin/tournament/participants/{participantId}/reject` | JWT |

### Tournament Rules Admin

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/admin/tournament/editions/{editionId}/rules` | JWT |
| `PUT` | `/api/admin/tournament/editions/{editionId}/rules` | JWT |

### Tournament Share Page

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/convocatorias/fortnite-streamers` | Público |
| `GET` | `/torneos/{channel}/{slug}` | Público |

### Tournament Sponsor Admin

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/admin/tournament/editions/{editionId}/sponsors` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/sponsors` | JWT |
| `DELETE` | `/api/admin/tournament/sponsors/{sponsorId}` | JWT |
| `PUT` | `/api/admin/tournament/sponsors/{sponsorId}` | JWT |
| `PUT` | `/api/admin/tournament/sponsors/{sponsorId}/status` | JWT |

### Tournament Team Admin

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/admin/tournament/bracket/matches/{matchId}/result` | JWT |
| `GET` | `/api/admin/tournament/editions/{editionId}/bracket` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/bracket/generate` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/bracket/next-round` | JWT |
| `GET` | `/api/admin/tournament/editions/{editionId}/teams` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/teams` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/teams/{teamId}/members` | JWT |

### Tournament Win Condition Admin

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/admin/tournament/editions/{editionId}/win-conditions` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/win-conditions` | JWT |
| `POST` | `/api/admin/tournament/editions/{editionId}/win-conditions/resync` | JWT |
| `DELETE` | `/api/admin/tournament/win-conditions/{conditionId}` | JWT |
| `PUT` | `/api/admin/tournament/win-conditions/{conditionId}` | JWT |

### Tts

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/Tts/generate` | JWT + `overlays` |

### Tts Credits

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/tts-credits/balance` | JWT + `overlays` |
| `GET` | `/api/tts-credits/history` | JWT + `overlays` |
| `GET` | `/api/tts-credits/summary` | JWT + `overlays` |

### Tts Voices

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/tts/premium-voices` | JWT |
| `GET` | `/api/tts/standard-voices` | JWT |
| `GET` | `/api/tts/voice-sample` | JWT |
| `GET` | `/api/tts/voices` | JWT |

### Twitch Extension

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/twitch-extension/board` | Público |
| `POST` | `/api/twitch-extension/sounds/bits/play` | Público |
| `POST` | `/api/twitch-extension/sounds/{buttonId}/bits/check` | Público |
| `POST` | `/api/twitch-extension/sounds/{buttonId}/play` | Público |

### Twitch Login

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/twitch-login/status` | JWT |

### Twitch OAuth Proxy

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/oauth/twitch/token` | Público |

### Twitch Webhook

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/twitch/webhook` | Público |

### User Permissions

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/user/available-accounts` | JWT |
| `GET` | `/api/user/channel-users` | JWT + `user_management` |
| `GET` | `/api/user/permissions` | JWT |

### Viewer Token

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/viewer-token` | JWT |
| `POST` | `/api/viewer-token/revoke` | JWT |

### Watchtime

| Método | Ruta | Acceso |
|---|---|---|
| `POST` | `/api/watchtime/adjust` | JWT + `commands` |
| `GET` | `/api/watchtime/adjustments` | JWT + `commands` |
| `GET` | `/api/watchtime/config` | JWT + `commands` |
| `POST` | `/api/watchtime/config` | JWT + `commands` |
| `GET` | `/api/watchtime/ranking` | JWT + `commands` |
| `GET` | `/api/watchtime/status` | JWT + `commands` |

### Wheel

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/wheel/deliveries` | JWT + `overlays` |
| `PUT` | `/api/wheel/deliveries/{deliveryId}` | JWT + `overlays` |
| `GET` | `/api/wheel/limits` | JWT + `overlays` |
| `GET` | `/api/wheel/overlay` | Público |
| `GET` | `/api/wheel/plans` | JWT + `overlays` |
| `GET` | `/api/wheel/sound-alerts` | JWT + `overlays` |
| `GET` | `/api/wheel/wallets` | JWT + `overlays` |
| `PUT` | `/api/wheel/wallets/{viewer}` | JWT + `overlays` |
| `GET` | `/api/wheel/wheels` | JWT + `overlays` |
| `POST` | `/api/wheel/wheels` | JWT + `overlays` |
| `DELETE` | `/api/wheel/wheels/{id}` | JWT + `overlays` |
| `GET` | `/api/wheel/wheels/{id}` | JWT + `overlays` |
| `PUT` | `/api/wheel/wheels/{id}` | JWT + `overlays` |
| `POST` | `/api/wheel/wheels/{id}/duplicate` | JWT + `overlays` |
| `GET` | `/api/wheel/wheels/{id}/messages` | JWT + `overlays` |
| `PUT` | `/api/wheel/wheels/{id}/messages` | JWT + `overlays` |
| `GET` | `/api/wheel/wheels/{id}/metrics` | JWT + `overlays` |
| `GET` | `/api/wheel/wheels/{id}/raffle` | JWT + `overlays` |
| `PUT` | `/api/wheel/wheels/{id}/raffle` | JWT + `overlays` |
| `POST` | `/api/wheel/wheels/{id}/raffle/draw` | JWT + `overlays` |
| `POST` | `/api/wheel/wheels/{id}/raffle/entries` | JWT + `overlays` |
| `DELETE` | `/api/wheel/wheels/{id}/raffle/entries/{viewer}` | JWT + `overlays` |
| `PUT` | `/api/wheel/wheels/{id}/raffle/entries/{viewer}/multiplier` | JWT + `overlays` |
| `POST` | `/api/wheel/wheels/{id}/raffle/reset` | JWT + `overlays` |
| `POST` | `/api/wheel/wheels/{id}/raffle/window` | JWT + `overlays` |
| `PUT` | `/api/wheel/wheels/{id}/segments` | JWT + `overlays` |
| `POST` | `/api/wheel/wheels/{id}/simulate` | JWT + `overlays` |
| `PUT` | `/api/wheel/wheels/{id}/slug` | JWT + `overlays` |
| `GET` | `/api/wheel/wheels/{id}/sources` | JWT + `overlays` |
| `PUT` | `/api/wheel/wheels/{id}/sources` | JWT + `overlays` |
| `POST` | `/api/wheel/wheels/{id}/spin` | JWT + `overlays` |
| `GET` | `/api/wheel/wheels/{id}/spins` | JWT + `overlays` |
| `GET` | `/api/wheel/wheels/{id}/spins/export` | JWT + `overlays` |
| `POST` | `/api/wheel/wheels/{id}/test-spin` | JWT + `overlays` |

<!-- END GENERATED ENDPOINTS -->

---

## WebSocket / Hubs de SignalR

Decatron tiene tres hubs de SignalR y un WebSocket directo. Sus métodos, grupos y eventos están documentados en [OVERLAYS.md](OVERLAYS.md#referencia-de-eventos-de-signalr) y en [ARCHITECTURE.md](ARCHITECTURE.md#4-comunicación-en-tiempo-real).

| Endpoint | Propósito |
|----------|-----------|
| `/hubs/overlay` | Overlays de OBS y vistas previas del panel (grupo `overlay_{canal}`) |
| `/hubs/songrequest` | Reproductor, overlays, panel y cola pública de Song Request |
| `/hubs/translation` | Traducción en vivo para espectadores (extensión de navegador) |
| `/api/desktop/ws` | App de escritorio Decatron Desktop (un único WebSocket multiplexado) |

Las conexiones de los overlays no necesitan autenticación.

---

## Endpoints de archivos estáticos

Estas rutas sirven archivos estáticos desde disco (las carpetas son configurables, consulta [ENV_VARIABLES.md](ENV_VARIABLES.md#rutas-físicas)):

| Ruta | Descripción |
|------|-------------|
| `/downloads/*` | Clips de Twitch descargados |
| `/uploads/soundalerts/*` | Archivos de alertas de sonido subidos |
| `/uploads/brand/*` | Logos de la marca |
| `/uploads/emotes/*` | Imágenes de emotes de canal y globales |
| `/timerextensible/*` | Archivos de medios de la extensión del timer |
| `/tts-audio/*` | Audio de TTS en caché |
| `/system-files/*` | Sonidos e imágenes precargados |
| `/tcg-packs/*` | Imágenes de los sobres de cartas |
| `/swagger` | Swagger UI (solo en Development) |

---

## URL de overlays (páginas públicas)

Las URL de los overlays y de las páginas públicas están en [OVERLAYS.md](OVERLAYS.md#referencia-rápida). Las páginas públicas que no necesitan inicio de sesión incluyen `/tip/{canal}` (también `/donate/{canal}`), `/commands/{canal}`, `/sr/{canal}`, `/torneos/{canal}/{edicion}`, `/emotes/{canal}`, `/supporters`, `/oauth/authorize` y `/docs/*`.

---

## Formato de errores

La mayoría de los endpoints del panel devuelven objetos JSON como:

```json
{
  "success": false,
  "message": "Descripción del error"
}
```

Las excepciones no controladas las captura `GlobalExceptionMiddleware` y devuelven HTTP 500 con un mensaje genérico y sin detalles internos. La API pública v1 usa `{ "error": "codigo" }` en su lugar.

| Código | Significado |
|--------|-------------|
| 200 | Éxito |
| 400 | Solicitud incorrecta (error de validación, parámetros faltantes) |
| 401 | No autorizado (token ausente o inválido) |
| 403 | Prohibido (permisos insuficientes) |
| 404 | No encontrado |
| 429 | Demasiadas solicitudes (rutas con límite) |
| 500 | Error interno del servidor |

---

## Límite de solicitudes

No hay un límite global. Unas políticas nombradas de ventana fija protegen algunas rutas públicas:

| Política | Límite | Se usa en |
|----------|--------|-----------|
| `tournament-register` | 5 solicitudes cada 10 minutos | Endpoints de inscripción a torneos |
| `tournament-embed` | 60 solicitudes por minuto | Overlay de torneos y widget de ranking |
| `tcg-images` | 600 solicitudes por minuto | Imágenes de cartas coleccionables |
| `live-translation-public` | 60 solicitudes por minuto | Endpoint público de traducción en vivo |
| `live-translation-claim` | 10 solicitudes cada 10 minutos | Vincular Decatron Desktop con un código |

Los endpoints públicos sensibles al abuso que aún no tienen límite incluyen `POST /api/tips/paypal/create-order`, `POST /api/tips/paypal/capture-order`, `POST /api/gacha-auth/validate` y `POST /api/tts/generate`.
