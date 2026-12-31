# Decatron v2 -- Arquitectura técnica

> English: [../ARCHITECTURE.md](../ARCHITECTURE.md)
>
> **Stack:** ASP.NET Core 8 / React 19 / PostgreSQL / SignalR / TwitchLib
> **Última revisión contra el código:** 2026-10-10

---

## Contenido

1. [Visión general del sistema](#1-visión-general-del-sistema)
2. [Arquitectura del backend](#2-arquitectura-del-backend)
3. [Arquitectura del frontend](#3-arquitectura-del-frontend)
4. [Comunicación en tiempo real](#4-comunicación-en-tiempo-real)
5. [Flujo de autenticación](#5-flujo-de-autenticación)
6. [Esquema de la base de datos](#6-esquema-de-la-base-de-datos)
7. [Mapa de módulos](#7-mapa-de-módulos)
8. [Integraciones externas](#8-integraciones-externas)
9. [Servicios en segundo plano](#9-servicios-en-segundo-plano)

---

## 1. Visión general del sistema

Decatron es un bot y conjunto de herramientas multi-tenant para streamers de Twitch, con soporte de Kick para el chat y varios módulos. Ofrece comandos de chat, widgets de overlay para OBS, alertas guiadas por eventos, un sistema de donaciones y propinas, chat con IA, herramientas de moderación, peticiones de canciones, ruedas y sorteos, torneos, traducción de chat en vivo, un bot de Discord y una API OAuth2 completa para desarrolladores externos. La plataforma atiende a tres públicos: **streamers** (panel + bot + app de escritorio), **espectadores** (comandos de chat, páginas públicas, extensión de navegador) y **desarrolladores** (API pública OAuth2).

```mermaid
graph TD
    subgraph Clientes
        OBS["Fuentes de navegador de OBS<br/>(widgets de overlay)"]
        Dashboard["SPA de React<br/>(panel)"]
        TwitchChat["Chat de Twitch<br/>(IRC + EventSub)"]
        Viewers["Espectadores<br/>(páginas de donación)"]
        ThirdParty["Apps de terceros<br/>(API OAuth2)"]
    end

    subgraph Backend ["Backend ASP.NET Core 8"]
        API["Controladores de la API REST"]
        SignalR["Hubs de SignalR<br/>(/hubs/overlay, /hubs/translation,<br/>/hubs/songrequest)"]
        Bot["Servicio del bot de Twitch<br/>(TwitchLib IRC)"]
        KickConn["Conector de Kick<br/>(webhooks + API)"]
        DiscordBot["Bot de Discord<br/>(comandos slash, niveles)"]
        BGServices["Servicios en segundo plano<br/>(más de 25 servicios hospedados)"]
        CommandEngine["Motor de comandos<br/>(por defecto + personalizados + scripting)"]
    end

    subgraph Data ["Capa de datos"]
        PG["PostgreSQL<br/>(más de 240 tablas)"]
        FileSystem["Sistema de archivos local<br/>(subidas, clips, caché de TTS)"]
    end

    subgraph External ["Servicios externos"]
        TwitchAPI["API Helix de Twitch"]
        TwitchEventSub["EventSub de Twitch<br/>(conduit + shards WebSocket)"]
        PayPal["API de órdenes de PayPal"]
        Spotify["API web de Spotify"]
        LastFM["API de scrobbles de Last.fm"]
        AWSPolly["AWS Polly (TTS)"]
        Gemini["API de Google Gemini"]
        OpenRouter["API de OpenRouter"]
        KickAPI["API de Kick"]
        DiscordAPI["API de Discord"]
        Culqi["Culqi (pagos con tarjeta)"]
        Riot["APIs de Riot / Epic"]
        Deepgram["Deepgram / FishAudio"]
    end

    Dashboard -->|HTTPS + JWT| API
    OBS -->|WebSocket| SignalR
    TwitchChat -->|IRC| Bot
    Viewers -->|HTTPS| API
    ThirdParty -->|HTTPS + OAuth2| API

    API --> PG
    API --> FileSystem
    Bot --> CommandEngine
    CommandEngine --> API
    BGServices --> PG
    BGServices --> TwitchAPI
    SignalR --> OBS

    TwitchEventSub -->|shards WebSocket| BGServices
    API --> TwitchAPI
    API --> PayPal
    API --> Spotify
    API --> LastFM
    API --> AWSPolly
    API --> Gemini
    API --> OpenRouter
    KickConn --> KickAPI
    DiscordBot --> DiscordAPI
    API --> Culqi
    API --> Riot
    API --> Deepgram
```

---

## 2. Arquitectura del backend

### 2.1 Estructura del proyecto

El backend sigue una arquitectura por capas repartida en varios proyectos .NET dentro de una sola solución:

```
Decatron/
+-- Program.cs                          # Raíz de composición (DI, auth, límites, pipeline, hubs)
+-- Decatron.Core/                      # Capa de dominio
|   +-- Interfaces/                     # Contratos de servicios (IAuthService, IBotService, ...)
|   +-- Models/                         # Entidades de EF Core
|   +-- OAuth/                          # OAuthBearerHandler, RequireScopeAttribute, DecatronScopes
|   +-- Hubs/                           # OverlayHub, TranslationHub
|   +-- Settings/                       # POCO: Jwt, Twitch, Kick, Gacha, AwsPolly, Email, WheelOfLuck, ClipCommand
|   +-- Services/                       # ModerationService, FollowersService, Moderation/
|   +-- Scripting/                      # ScriptParser, ScriptValidator, ScriptExecutor, modelos del AST
|   +-- Functions/, Resolvers/          # Funciones de script y variables de plantilla
|   +-- Converters/, Helpers/, Exceptions/
+-- Decatron.Data/                      # Capa de persistencia
|   +-- DecatronDbContext.cs            # Configuración con Fluent API de todas las entidades
|   +-- BotTokenRepository.cs, UserRepository.cs
|   +-- Encryption/                     # Cifrado de los tokens guardados
|   +-- Schema/baseline.sql             # Esquema base (solo estructura)
|   +-- Migrations/                     # Scripts SQL manuales (Add_*.sql)
+-- Decatron.Controllers/               # Controladores principales de la API (auth, OAuth, timers,
|                                       #   alertas de eventos, propinas, moderación, ajustes, analíticas,
|                                       #   supporters, sorteos/rifas, now playing, Spotify, TTS, Kick,
|                                       #   Epic, Fortnite, overlays de juegos, traducción en vivo,
|                                       #   song request, torneos (Tournament*Controller), rueda (clases
|                                       #   parciales), emotes, overlay de chat, desktop, marca, diseño,
|                                       #   controladores de administración, API pública)
+-- Decatron.Default/                   # Módulo por defecto: controladores (chat, seguidores, shoutout,
|   |                                   #   alertas de sonido, config. de IA, microcomandos, juego) y
|   |                                   #   comandos por defecto
|   +-- Commands/                       # Title, Game, Shoutout, Followage, !ia, Timer (D*), Gacha,
|                                       #   Spirits, Raffle, comandos de la rueda, ...
+-- Decatron.Custom/                    # Controlador de comandos personalizados y !crear
+-- Decatron.Scripting/                 # ScriptsController, ScriptingService
+-- Decatron.Discord/                   # Bot de Discord: comandos slash (/live, /level, /top, /shop, /torneo, ...), niveles (XP),
|                                       #   imágenes de bienvenida, alertas de directo, vínculo OAuth,
|                                       #   vencimiento de la tienda
+-- Decatron.Services/                  # Servicios de aplicación
|   +-- Auth, OAuth, Permission, TwitchBot, TwitchApi, EventSub (conduit/WebSocket; transporte webhook apagado)
|   +-- Command, CommandMessages, CommandTranslation, MessageSender (+ Platforms/MessageSenderRouter)
|   +-- Timer*, EventAlerts, Tips, Giveaway, Raffle, NowPlaying, StreamStatus, Supporters
|   +-- SongRequest/, Tournament/, LiveTranslation/, Moderation/, AI/, Emotes/, ChatOverlay/,
|   |   Pets/, GameData/ (Riot, LoL en vivo), Platforms/Kick/, Desktop/, Finance/, Brand/, Design/,
|   |   BotList/, Accounts/
|   +-- Wheel*, Ruleta, SpeakChat, Tts*, Piper, voces de Polly, Coin*, Billing, comprobantes, correo
|   +-- *BackgroundService / servicios hospedados (ver sección 9)
+-- Decatron.Attributes/                # RequirePermission, RequireSystemOwner, TcgAccessExceptionFilter
+-- Decatron.Middleware/                # GlobalExceptionMiddleware, ChannelAccessMiddleware (no registrado)
+-- Decatron.Business/                  # Proyecto vacío (sin archivos de código)
+-- ClientApp/                          # SPA de React (ver la sección del frontend)
```

### 2.2 Flujo de inyección de dependencias

```mermaid
graph LR
    subgraph "Program.cs -- Registro de servicios"
        direction TB
        Config["Configuración<br/>JwtSettings, TwitchSettings,<br/>GachaSettings, AwsPollySettings"]
        Infra["Infraestructura<br/>PostgreSQL (Npgsql/EF Core),<br/>Serilog, CORS, sesiones,<br/>SignalR, Swagger, archivos estáticos"]
        Auth["Autenticación<br/>JWT Bearer + OAuth2 Bearer<br/>(esquema dual)"]
        Repos["Repositorios<br/>IUserRepository, IBotTokenRepository"]
        Services["Servicios de aplicación<br/>IAuthService, IBotService,<br/>ISettingsService, IOAuthService,<br/>IPermissionService, ILanguageService,<br/>IEventAlertsService, ITtsService,<br/>+ muchos más servicios concretos"]
        BG["Servicios en segundo plano (25+)<br/>Renovación de tokens, EventSub, timers,<br/>sorteos, WatchTime, NowPlaying,<br/>torneos, Spirits, Discord, ..."]
    end

    Config --> Auth
    Config --> Services
    Infra --> Repos
    Repos --> Services
    Services --> BG
```

### 2.3 Pipeline de solicitudes

```mermaid
graph LR
    Request["Solicitud HTTP"]
    CORS["Middleware de CORS"]
    Session["Middleware de sesión"]
    Auth["Autenticación<br/>JWT / OAuth2"]
    Err["Middleware<br/>GlobalException"]
    Authz["Autorización"]
    Rate["Limitador de solicitudes<br/>(políticas nombradas)"]
    WS["WebSockets +<br/>middleware WS de Desktop"]
    Routing["Enrutamiento de endpoints"]
    Perm["Filtro del atributo<br/>RequirePermission"]
    Scope["Filtro del atributo<br/>RequireScope"]
    Controller["Acción del controlador"]
    Service["Servicio de aplicación"]
    Data["DecatronDbContext /<br/>repositorio"]
    PG["PostgreSQL"]

    Request --> CORS --> Session --> Auth --> Err --> Authz --> Rate --> WS --> Routing
    Routing --> Perm --> Controller
    Routing --> Scope --> Controller
    Controller --> Service --> Data --> PG
```

**Detalles clave del pipeline:**
- **Autenticación dual**: JWT Bearer para las sesiones del panel; `OAuthBearerHandler` propio para los tokens de la API pública
- **Canal activo**: cuando un usuario administra el canal de otro streamer, `ChannelSwitchController` guarda el canal activo en la sesión (`ActiveChannelId`). Lo resuelve `ActiveChannel.OwnerId` (`Decatron.Attributes/`), y `RequirePermission` comprueba el nivel **en ese canal**, el mismo que modifica el controlador. `ChannelAccessMiddleware` existe en `Decatron.Middleware/` pero **no está registrado** ni hace falta
- **RequirePermission**: jerarquía de tres niveles -- `commands` (1) < `moderation` (2) < `control_total` (3) -- asignada a 14 secciones (ver 5.3)
- **RequireSystemOwner**: restringe los endpoints de administración a los dueños del sistema (administradores de la plataforma)
- **RequireScope / RequireAnyScope**: valida los scopes de OAuth2 (25 scopes en las categorías de lectura, escritura y acción)
- **Límite de solicitudes**: políticas nombradas de ventana fija para endpoints públicos (`tcg-images`, `tournament-register`, `tournament-embed`, `live-translation-public`, `live-translation-claim`)
- **WebSocket de Desktop**: `DesktopWsMiddleware` sirve un único WebSocket multiplexado (`/api/desktop/ws`) para la app de escritorio Decatron Desktop

---

## 3. Arquitectura del frontend

### 3.1 Stack tecnológico

| Capa | Tecnología |
|------|------------|
| Framework | React 19 con TypeScript, compilado con Vite 7 |
| Enrutamiento | react-router-dom v7 (BrowserRouter) |
| Gestión de estado | React Context (Brand, Toast, Permissions, Language) -- sin Redux/Zustand |
| Cliente HTTP | Axios con interceptores de JWT (`services/api.ts`) |
| Tiempo real | @microsoft/signalr |
| Estilos | Tailwind CSS |
| Iconos | lucide-react |
| i18n | i18next + react-i18next + http-backend (un JSON por espacio de nombres en `public/locales/{es,en}`), idioma guardado en el backend |
| Componentes de UI | @headlessui/react |

### 3.2 Jerarquía de componentes

```mermaid
graph TD
    App["App.tsx<br/>(BrowserRouter)"]
    Brand["BrandProvider"]
    Toast["ToastProvider"]
    Perm["PermissionsProvider"]
    Lang["LanguageProvider"]
    Routes["Routes"]

    App --> Brand --> Toast --> Perm --> Lang --> Routes

    Routes --> Public["Rutas públicas<br/>(sin auth)"]
    Routes --> Overlay["Rutas de overlay<br/>(sin Layout, para OBS)"]
    Routes --> Protected["Rutas protegidas<br/>(con Layout)"]

    Public --> Index["/ -- Portada"]
    Public --> Login["/login -- OAuth de Twitch"]
    Public --> Supporters["/supporters"]
    Public --> TipDonate["/tip/:channel"]
    Public --> Docs["/docs/* -- Documentación pública"]
    Public --> OAuthPage["/oauth/authorize"]
    Public --> Gacha["/gacha/*"]
    Public --> SRPub["/sr/:channel, /torneos/..., /emotes/..., /sprites"]
    Public --> Translate["/translate"]

    Overlay --> ShoutoutOV["/overlay/shoutout"]
    Overlay --> SoundOV["/overlay/soundalerts"]
    Overlay --> TimerOV["/overlay/timer"]
    Overlay --> GiveawayOV["/overlay/giveaway"]
    Overlay --> EventsOV["/overlay/event-alerts"]
    Overlay --> TipsOV["/overlay/tips"]
    Overlay --> NowPlayOV["/overlay/now-playing"]
    Overlay --> MoreOV["/overlay/chat, songrequest, rueda,<br/>games, live, pets, speak-chat, gacha, torneo/:token"]

    Protected --> Layout["Layout.tsx<br/>(barra lateral + navegación)"]
    Layout --> Dashboard["/dashboard"]
    Layout --> Commands["/commands/*"]
    Layout --> Features["/features/*"]
    Layout --> Overlays["/overlays/*"]
    Layout --> Followers["/followers"]
    Layout --> Analytics["/analytics"]
    Layout --> Settings["/settings"]
    Layout --> Admin["/admin/*"]
    Layout --> DevPortal["/developer/*"]
```

### 3.3 Estructura de rutas

Todas las rutas se declaran en `App.tsx` (unas 200 entradas `<Route>`). El control de acceso lo aplica el backend (`RequirePermission`, `RequireSystemOwner`); además, la SPA oculta las secciones que el usuario no puede usar mediante `PermissionsContext`. Las rutas se agrupan así:

| Grupo | Rutas | Auth |
|-------|-------|------|
| Portada y legales | `/`, `/login`, `/supporters`, `/terminos`, `/privacidad`, `/devoluciones`, `/libro-reclamaciones`, `/tip/privacy`, `/tip/terms` | No |
| Documentación pública | `/docs/*` (acerca de, primeros pasos, funciones, FAQ, API, variables, comandos por defecto/personalizados/microcomandos/scripting, overlays, Song Request, Rueda) | No |
| Páginas públicas para espectadores | `/tip/:channelName`, `/donate/:channelName`, `/commands/:channelName`, `/sr/:channelName`, `/sr/:channelName/p/:code`, `/torneos/:channelName/:editionSlug` (+ `/mi-panel`), `/embed/torneo/:channelName/:editionSlug/ranking`, `/emotes/global`, `/emotes/:channelName`, `/sprites`, `/sprites/:username`, `/gacha/*`, `/translate` | No |
| Overlays de OBS (sin layout) | `/overlay/{chat, shoutout, soundalerts, timer, giveaway, event-alerts, pets, tips, now-playing, songrequest, speak-chat, gacha, rueda, games, live}`, `/overlay/torneo/:token`, `/demo/game-overlay` | No (la URL del overlay lleva su propia clave o token) |
| Consentimiento OAuth | `/oauth/authorize` | Sesión |
| Panel | `/dashboard`, `/commands/*`, `/followers`, `/features/*` (timers, sorteos, alertas de sonido, IA, traducción en vivo, coach de LoL, chat de Decatron, propinas, speak chat, centro de moderación y sus páginas, emotes, lista de bots, torneos), `/overlays/*`, `/credits`, `/analytics`, `/settings`, `/discord/*` | JWT |
| Área personal | `/me`, `/me/account`, `/me/coins`, `/me/billing`, `/me/invoices`, `/me/gacha`, `/me/spirits`, `/me/tcg/*` | JWT |
| Documentación privada | `/dashboard/docs/*` (manuales de módulos: Song Request, Rueda, comandos, variables, overlays, ...) | JWT |
| Portal de desarrolladores | `/developer`, `/developer/apps/new`, `/developer/apps/:id/edit`, `/developer/docs` | JWT |
| Administración | `/admin/*` (IA, chat, donaciones, supporters, canales, mods, economía, TCG, correo, documentación interna, laboratorio y créditos de TTS, guía de diseño `/admin/estilo`, finanzas, traducción en vivo, costos de IA, análisis del proyecto, Fortnite, logos, emotes globales, marca, promos de overlays de juegos, overlay de Promociones `/admin/promo`) | JWT + dueño del sistema |

### 3.4 Enfoque de gestión de estado

```mermaid
graph TD
    subgraph "Estado global (React Context)"
        PermCtx["PermissionsContext<br/>- hasMinimumLevel(level)<br/>- secciones accesibles<br/>- isSystemOwner<br/>- en caché desde la primera carga"]
        LangCtx["LanguageContext<br/>- instancia de i18next<br/>- el backend es la fuente de verdad<br/>- respaldo en localStorage"]
        ToastCtx["ToastProvider<br/>- cola de notificaciones<br/>- cierre automático"]
    end

    subgraph "Estado persistente"
        LS["localStorage<br/>- token JWT<br/>- preferencia de tema<br/>- ajustes de sincronización automática"]
        SS["sessionStorage<br/>- datos de sesión de Gacha"]
    end

    subgraph "Estado por función (useState / useReducer locales)"
        Hooks["Hooks propios por módulo<br/>useTimerConfig, useTimerPersistence,<br/>useGiveawayConfig, useGiveawayState,<br/>useEventAlertsConfig,<br/>useAnalytics, etc."]
    end

    PermCtx --> Hooks
    LangCtx --> Hooks
    LS --> PermCtx
```

---
## 4. Comunicación en tiempo real

La comunicación en tiempo real usa varios hubs de SignalR y un WebSocket directo:

| Endpoint | Clase | Clientes | Método(s) para unirse |
|----------|-------|----------|-----------------------|
| `/hubs/overlay` | `OverlayHub` (`Decatron.Core/Hubs`) | Fuentes de navegador de OBS y vistas previas del panel | `JoinChannel(channel)` (grupo `overlay_{channel}`), `RegisterOverlay`, `SetOverlayVariant`, `LeaveChannel` |
| `/hubs/translation` | `TranslationHub` | Extensión de navegador que usan los espectadores para la traducción en vivo | `Join(login, lang)`, `Leave()` (un grupo por canal e idioma). `Join` aplica los límites de acceso del canal (`live_translation_access`, resueltos por `TranslationAccessService` con los techos del plan de `LiveTranslationTierLimits`): pausa, idioma que no se ofrece, oyentes simultáneos (total y por idioma), idiomas activos a la vez, conexiones por IP y los límites globales (intentos por minuto por IP, conexiones por IP entre canales y tope del servidor). Una entrada rechazada devuelve `{ ok:false, reason }` y el botón de pánico saca a los oyentes con el evento `Denied`. El hub además reconoce quién se conecta (`access_token` en la dirección): la sesión normal de decatron.net (Multi-view) o un token de espectador de la extensión (`ViewerTokenService`, 30 días, firmado con una clave derivada del secreto de sesión para que no pueda actuar como sesión; revocable subiendo una época en `viewer_token_epoch`), expone `Whoami()` y aplica un tope de conexiones por persona (`user_limit`). Los niveles de acceso del canal (todos, con sesión, seguidores, suscriptores, VIPs, moderadores o una lista, más las listas de permitidos y bloqueados) los evalúa `AccessEvaluator` en `Join`; si alguien es seguidor, suscriptor, VIP o moderador sale de Twitch con el token del propio streamer (`StreamerRoleService`, caché de 10 minutos, permisos validados con `oauth2/validate`) y una comprobación fallida niega la entrada; `TranslationAccessRecheckService` vuelve a revisar a quien escucha cada 5 minutos y al guardar el streamer un cambio; el token lo emite `POST /api/viewer-token` desde la página `/extension/login`. `TranslationAbuseGuard` cuenta los intentos de `Join` por canal en ventanas de 60 s: con 25 rechazos de sondeo o una avalancha de intentos (60, o la capacidad si es mayor) endurece el canal 30 min, tratando el nivel «todos» como «con sesión» sin tocar lo guardado, y guarda los vetos de IP de 60 min que pone el streamer. El streamer puede fijar un tope de créditos por transmisión (`credit_budget_per_session`; `CreditBudgetEvaluator` en `ChannelSession`: aviso al 80%, corte al 100% con motivo `budget`) y recibe un aviso cuando el saldo alcanza para 15 min o menos. El panel lista a los oyentes (`GET /api/live-translation/access/listeners`, IP enmascarada e id opaco) y los saca o bloquea (`POST /api/live-translation/access/kick`). `LiveTranslationOrphanCleaner` cierra al arrancar las sesiones sin fecha de fin (`server_restart`) |
| `/hubs/songrequest` | `SongRequestHub` | Reproductor, overlays, panel y cola pública de Song Request | `Watch(channel)`, `RegisterPlayer(channel, key)`, además de los reportes del reproductor (`PlayerIdle`, `PlayerEnded`, `PlayerError`, `PlayerProgress`) |
| `/hubs/playerqueue` | `PlayerQueueHub` (`Decatron.Services/PlayerQueue`) | Panel de la Cola de jugadores | `Watch(ownerId)` / `Unwatch(ownerId)` (grupo `pq_{ownerId}`); evento `PlayerQueueChanged` sin datos, el panel vuelve a pedir el estado con su sesión |
| `/hubs/multiview` | `MultiviewChatHub` (`Decatron.Services/Multiview`) | Página pública del Multi-view (`/multi`), anónimo y de solo lectura | `Follow(keys, present)` con hasta 12 claves como `twitch:canal` o `kick:canal`; recibe `History`, `Message` y `Deleted`. Quien inició sesión (JWT en el parámetro `access_token`) también puede llamar `Me()`, `Moderate(request)` (borrar, timeout, ban y quitar sanción con `MultiviewModerationService`, solo para moderadores y dueños; el rol sale del `USERSTATE` de Twitch o del endpoint de usuario del canal de Kick y llega como el evento `Role`) y `Send(key, text, replyTo)`, que escribe como esa persona con su propio token de Twitch (`user:write:chat`) o de Kick (`chat:write`), y con `present` mantiene una conexión de presencia por IRC de Twitch (`TwitchPresenceService`) para que aparezca en la lista de conectados del canal. `MultiviewChatService` lee el chat de Twitch de forma anónima por IRC y el de Kick por su socket público de Pusher (no la API oficial), y convierte cada mensaje al formato del chat en pantalla |
| `/api/desktop/ws` | `DesktopWsMiddleware` (WebSocket directo) | App de escritorio Decatron Desktop, una conexión multiplexada por canal (un `IDesktopChannel` por módulo) | Vinculada con un código desde el panel |

### Pipeline de traducción en vivo

La traducción en vivo convierte el micrófono del streamer en voz doblada por idioma de espectador. El recorrido de una sesión:

1. **Captura.** Decatron Desktop envía PCM mono de 16 kHz por el canal `translation` de `/api/desktop/ws` (`TranslationDesktopChannel`). `LiveTranslationSessionManager` guarda una `ChannelSession` por canal; una app nueva releva a la sesión anterior (motivo de fin `replaced`).
2. **Voz a texto.** La sesión transmite el audio a Deepgram (`SttModel`, `nova-3` por defecto) en el idioma de origen del streamer.
3. **Traducción.** Cada frase terminada la traduce `LiveTranslator` mediante OpenRouter, con Gemini de respaldo si OpenRouter falla. Una frase que esperó más de `MaxStaleSeconds` se descarta en lugar de traducirse.
4. **Texto a voz.** Se crea un pipeline por idioma destino solo mientras hay espectadores escuchándolo y se apaga tras `IdleLanguageStopSeconds` sin oyentes. Motores: Piper (estándar, local), Deepgram Aura y Fish Audio (premium).
5. **Entrega.** La extensión del espectador entra a `/hubs/translation` con `Join(login, lang)` y recibe `Status`, `SegmentStart`, `SegmentChunk` y `SegmentEnd` (además de `SegmentDropped` y `EngineFallback`). `GET /api/live-translation/public/{login}` le da los idiomas, el volumen de fondo sugerido y los valores de `ClientTuning`.

Los créditos se cobran en tres puntos: los segundos de audio (`SttCreditsPerSecond` convertido con la tarifa `live_stt`), cada llamada de traducción (por `AiCreditGate`) y los caracteres sintetizados. Piper usa la cuota estándar aparte; un motor premium sin créditos cae a Piper, y una sesión sin ningún crédito termina con el motivo `no_credits`. Las tarifas están en `credit_rates` y se editan desde Finanzas. Una sesión termina con uno de estos motivos: `stopped_by_user`, `disconnected`, `no_credits`, `timeout` (sin audio durante `IngestTimeoutSeconds`), `error`, `admin`, `replaced`, `restarted` o `server`, guardado en `live_translation_sessions`.

### Bot de Discord

`Decatron.Discord` ejecuta una conexión del bot (`DiscordBotService`, DSharpPlus) y los controladores REST del panel (`/api/discord/*`, casi todos detrás de `settings` con `control_total`).

- **Vinculación.** `GET /api/discord/auth` arma la invitación OAuth2 (`identify guilds bot applications.commands`, permiso `8`). El callback llega sin la sesión del panel, así que el flujo viaja en un `state` guardado en el servidor; comprueba en Discord que la persona es dueña o administradora del servidor y devuelve un código de un solo uso que el mismo usuario confirma con `POST /api/discord/link/complete`. Cada vinculación es una fila de `discord_guild_configs` por canal y servidor (Twitch es opcional). La primera vinculación activa es el canal principal: es el predeterminado para los comandos y el único que cambia la bienvenida y los niveles (`RequireLinkedGuild`). Si se desvincula, lo releva la vinculación activa más antigua.
- **Vista del servidor.** `/discord/server` (`DiscordServerController`, `/api/discord/server/*`) muestra los canales, roles, miembros y permisos del bot de un servidor vinculado. `DiscordServerAccess` decide quién entra: el dueño del servidor en Discord, siempre; los demás necesitan `control_total` en el canal activo y ser administradores del servidor en Discord, consultado con el bot en el momento de la petición (los cambios no usan lo guardado). `DiscordGuildReader` lee la API REST con el token del bot y guarda copias breves en memoria (30 segundos; miembros y recuento por rol, 2 minutos; hasta 10.000 miembros). La única escritura fuera del diseñador es `PUT /api/discord/server/{guildId}/primary`, donde el dueño del servidor elige el canal principal; no cambia nada en Discord.
- **Diseñador del servidor.** La pestaña «Diseñar» edita un borrador del servidor en `discord_server_drafts` (una fila por tenant y servidor: la estructura al empezar, el diseño que se quiere y una revisión). `DiscordServerDraftController` (`/api/discord/server/{guildId}/draft`) lo empieza, guarda y descarta; guardar con una revisión vieja responde 409, así nadie pisa el trabajo de otra persona. `ServerDesignRules` valida en el servidor cada guardado: no puede faltar nada de lo que existe (para borrar algo se marca con `delete`, así que una omisión nunca borra), qué se puede marcar, jerarquía de roles del bot y de la persona, roles de integraciones, límites de Discord y tipos de canal que exigen Comunidad. Las plantillas y «empezar de cero» son del front (`design/templates.ts`): solo cambian el borrador, que se valida igual al guardar. El borrador en sí nunca escribe en Discord.
- **Plantillas propias.** `DiscordTemplatesController` las guarda en `discord_design_templates`: son de la persona (de todas sus cuentas unidas), no de un servidor. `POST /api/discord/server/{guildId}/templates` recibe solo las claves de lo elegido; `DesignTemplates.Extract` lee el contenido del borrador guardado o del servidor y lo guarda sin ids de Discord, personas, roles de integraciones ni los permisos generales de @everyone. Son privadas salvo que tengan `link_code` (`/discord/server?template=…`), que se puede cambiar o quitar. `GET …/templates/preview` devuelve lo que una plantilla añadiría al borrador (`DesignTemplates.For`): reutiliza los roles con el mismo nombre, quita el administrador a las plantillas de otras personas, enumera los permisos delicados y comprueba el resultado con `ServerDesignRules`. Cuántas se pueden guardar depende del plan (`DesignTemplateTierLimits`).
- **Galería de plantillas.** La galería solo enseña copias revisadas de `discord_template_publications` (como máximo una por plantilla y estado: `pending`, `approved`, `rejected`, `removed`). `DiscordTemplateGalleryController` las lista, envía o retira una plantilla, cuenta un uso por persona (`discord_template_uses`) y recibe reportes (`discord_template_reports`). Cambiar una plantilla publicada o en revisión crea otra copia pendiente (`TemplateGalleryNotifier`), y la aprobada sigue hasta que el dueño del sistema decida en `/admin/plantillas-discord` (`DiscordTemplateReviewController`). La revisión vale para la copia exacta que se vio; si el autor la cambió, responde 409.
- **Crear con IA.** `DiscordServerAiController` (`/api/discord/server/{guildId}/draft/ai`) pide a OpenRouter una propuesta de categorías, canales y roles y la devuelve sin guardarla; el front la enseña y la añade al borrador si la persona acepta. El modelo es `discord_design_model` (se cambia en `/admin/ai-costs`) y usa los de respaldo generales. La IA recibe el texto de la persona y los nombres de canales y roles. `DesignProposal` convierte la respuesta: la IA solo elige nombres, tipos y uno de tres accesos, y los permisos los pone el código, así que no puede dar administrador. El resultado pasa por `ServerDesignRules` junto con el borrador antes de cobrar (`AiCallContext.Accept`): si no sirve, el costo queda registrado y lo asume la plataforma. Paga quien la pide, no el dueño del canal, y su plan fija el tamaño (`DesignAiTierLimits`). `DesignAiGuard` permite una petición a la vez por persona y hace una pausa tras cinco respuestas inservibles en una hora.
- **Aplicar un diseño.** `DiscordServerApplyController` revisa el borrador (pasos exactos y avisos), trae lo que cambió en Discord desde que se empezó (`ServerDesignMerge`, una comparación a tres bandas que informa de los choques) y empieza una aplicación, siempre de la revisión exacta que se revisó y solo si el servidor sigue como al empezar el borrador. Cada aplicación es una fila de `discord_server_applies` (copia del servidor antes, diseño, pasos, ids ya creados), una en marcha por servidor. `DiscordServerApplyWorker` la ejecuta en segundo plano, vuelve a comprobar el acceso de la persona, guarda tras cada paso y la retoma después de un reinicio; una creación dudosa se busca en el servidor antes de repetirla. Los borrados son los últimos pasos (canales, categorías, roles) y solo se ejecutan si todos los anteriores salieron bien; repetir uno ya hecho no tiene efecto. Una aplicación que borra algo exige el nombre del servidor en `confirm`, y la revisión avisa de lo que usan la bienvenida, las alertas, los niveles o la tienda de XP. Al final se vuelve a leer el servidor: lo que falta se queda en el borrador.
- **Acciones sobre miembros.** `DiscordMemberActionsController` (`/api/discord/server/{guildId}/members/actions`) da o quita un rol, cambia un apodo, aísla, expulsa, veta o quita el aislamiento o el veto a un máximo de 50 personas, guarda el historial y deshace los cambios de rol, los aislamientos y los vetos. Expulsar o vetar a varias personas exige mandar cuántas son; `GET /api/discord/server/{guildId}/bans` lista a las personas vetadas. `discord_member_logs` guarda el canal de registro opcional de cada servidor (`members/actions/log`): un mensaje por acción, publicado cuando ya se cerró; si no se puede publicar queda anotado en el historial y la acción no cambia. Cada petición es una fila de `discord_member_actions` con el resultado por persona, una en curso por servidor. `DiscordMemberActionWorker` la hace en segundo plano: vuelve a comprobar el acceso de quien la pidió, relee a cada miembro en Discord y aplica `DiscordMemberRules` (nunca el dueño, los bots, las cuentas de la propia persona ni quien tenga un rol igual o superior al suyo o al del bot; los roles con administrador y los de integraciones no se pueden dar), guarda tras cada persona y retoma después de un reinicio. Repetir cualquier cambio deja lo mismo, así que se puede reintentar.
- **Comandos de barra.** Son comandos de primer nivel (`/live`, `/timer`, `/stats`, `/followage`, `/song`, `/level`, `/top`, `/achievements`, `/shop`, `/spirits`, `/spirit`, `/xp`, `/torneo`), registrados por servidor con un `PUT` masivo cuando el bot entra a un servidor y en cada arranque. `/xp` pide el permiso Gestionar servidor.
- **Alertas de directo.** El manejador EventSub de `stream.online` llama a `LiveAlertHandler`, que publica el mensaje (modos `instant`, `wait`, `instant_update`) y lo registra; `DiscordAlertPollingService` (cada minuto, cada alerta con su propio intervalo de al menos 10 minutos) lo edita y aplica la acción de fin de directo (`summary`, `none`, `delete`). Hay un enfriamiento de 5 minutos por canal.
- **Bienvenida.** `WelcomeHandler` escucha la entrada y salida de miembros y envía una imagen (la exportada del editor, luego `WelcomeImageGenerator`, luego un embed simple); también puede dar un rol y enviar un mensaje privado.
- **XP.** `MessageXpHandler` y `XpService` otorgan XP por mensaje (cooldown, tope por hora, boosts, bonus en vivo), llevan un nivel por servidor (`100 x nivel^2 x dificultad` de XP por nivel) y un nivel global, y alimentan a `AchievementService`, `SeasonalService` (ranking mensual), `XpRoleService` (roles acumulativos por nivel) y la tienda (`StoreExpirationService` retira cada 2 minutos los roles y accesos con vencimiento).

La mayor parte del tráfico de overlays pasa por el hub de overlays:

```mermaid
graph TD
    subgraph Servicios del backend
        TimerBG["TimerBackgroundService<br/>(tick cada 1 s)"]
        TimerEvent["TimerEventService<br/>(bits, subs, raids, ...)"]
        EventAlerts["EventAlertsService"]
        NowPlaying["NowPlayingBGService<br/>(consulta cada 3 s)"]
        Giveaway["GiveawayService"]
        Tips["TipsService"]
        Shoutout["ShoutoutCommand"]
        SoundAlerts["SoundAlertTriggerService"]
        Others["Rueda, mascotas, overlays de juegos,<br/>gacha, overlay de chat, ..."]
    end

    ONS["OverlayNotificationService<br/>(IHubContext)"]

    subgraph "Hub de SignalR (/hubs/overlay)"
        Hub["OverlayHub"]
        Groups["Grupos por canal<br/>overlay_{channel}"]
    end

    OBS["Fuentes de navegador de OBS<br/>(una página por overlay)"]

    TimerBG --> ONS
    TimerEvent --> ONS
    EventAlerts --> ONS
    NowPlaying --> ONS
    Giveaway --> ONS
    Tips --> ONS
    Shoutout --> ONS
    SoundAlerts --> ONS
    Others --> ONS

    ONS --> Hub --> Groups --> OBS
```

**Eventos de SignalR (servidor a cliente):**

| Evento | Origen | Contenido |
|--------|--------|-----------|
| `TimerTick` | TimerBackgroundService | segundos restantes, estado |
| `StartTimer` / `PauseTimer` / `ResumeTimer` / `ResetTimer` / `StopTimer` | OverlayNotificationService | estado del timer |
| `AddTime` | TimerEventService | segundos agregados, motivo |
| `TimerEventAlert` | TimerEventService | tipo de evento, usuario, cantidad, medios |
| `ShowEventAlert` | EventAlertsService | tipo de evento, tier, medios, URL de TTS |
| `EventAlertsConfigChanged` | EventAlertsController | -- |
| `ShowShoutout` | ShoutoutCommand | datos del usuario, URL del clip, configuración |
| `ShowSoundAlert` | SoundAlertTriggerService | datos de la recompensa, archivo de medios, configuración |
| `ShowTipAlert` | TipsService | donante, monto, mensaje, medios |
| `NowPlayingUpdate` / `NowPlayingStopped` | NowPlayingBackgroundService | datos de la canción, carátula, progreso |
| `GiveawayParticipantJoined` | GiveawayService | datos del participante |
| `TimerStateUpdate`, `TimerCommandExecuted`, `HappyHourStarted` / `HappyHourEnded` | OverlayNotificationService, `HappyHourWatcherService` | estado del timer, comando, ventana de la happy hour |
| `WheelSpin`, `WheelRaffleJoin`, `WheelConfigChanged` | OverlayNotificationService | resultado del giro, participante, configuración |
| `GachaPull` | OverlayNotificationService | resultado de la tirada |
| `PetEvent`, `PetConfigChanged` | PetService | estímulo de la mascota, configuración |
| `GameOverlayState`, `GameOverlayConfigChanged`, `LiveMatchState`, `LiveOverlayConfigChanged` | GameDataPollingService, GameOverlayConfigService, LiveOverlayService, LiveOverlaysController | estado de la partida, configuración |
| `ChatMessage` | ChatOverlayService | línea de chat con insignias y emotes |
| `RefreshOverlay`, `ConfigurationChanged` | varios controladores | -- |

---

## 5. Flujo de autenticación

### 5.1 Inicio de sesión con Twitch (sesiones de usuario)

```mermaid
sequenceDiagram
    actor User as Usuario
    participant Frontend as SPA de React
    participant Backend as ASP.NET Core
    participant Twitch as OAuth de Twitch

    User->>Frontend: Clic en "Iniciar sesión con Twitch"
    Frontend->>Backend: GET /api/auth/login?redirect=/dashboard
    Backend->>Backend: Genera un state firmado (HMAC, lleva la redirección)
    Backend-->>Twitch: Redirige a la URL de autorización<br/>(client_id, scopes, state)
    Twitch-->>User: Página de inicio de sesión de Twitch
    User->>Twitch: Aprueba los scopes
    Twitch-->>Backend: GET /api/auth/callback?code=...&state=...
    Backend->>Twitch: POST /oauth2/token<br/>(intercambia el código por tokens)
    Twitch-->>Backend: access_token + refresh_token
    Backend->>Backend: Crea o actualiza el usuario en PostgreSQL
    Backend->>Backend: Genera el JWT (HS256)<br/>Claims: NameIdentifier, Name, GivenName,<br/>AuthProvider, TwitchId, KickId, DiscordId,<br/>ProfileImage, Email
    Backend->>Backend: Asegura en paralelo las suscripciones de EventSub<br/>(chat, puntos del canal, follows, bits, subs, subs regaladas,<br/>raids, hype train, cambios del canal)<br/>mediante el conduit (el transporte webhook está apagado)
    Backend->>Backend: Conecta el bot al canal (IRC)
    Backend->>Backend: Guarda el JWT en memoria 60 s detrás de un código de un solo uso
    Backend-->>Frontend: Redirige a /login?code=CODIGO_DE_UN_SOLO_USO
    Frontend->>Backend: POST /api/auth/exchange (código)
    Backend-->>Frontend: { token: JWT }
    Frontend->>Frontend: Guarda el JWT en localStorage
    Frontend->>Backend: Todas las solicitudes siguientes con<br/>Authorization: Bearer JWT
```

### 5.2 API pública OAuth2 (aplicaciones de terceros)

```mermaid
sequenceDiagram
    actor Dev as Desarrollador
    participant App as App de terceros
    participant Frontend as Frontend de Decatron
    participant Backend as Backend de Decatron
    participant DB as PostgreSQL

    Dev->>Backend: POST /api/developer/apps<br/>(nombre, redirect_uri, scopes)
    Backend-->>Dev: client_id + client_secret (se muestra una vez)

    Note over App,Backend: Flujo Authorization Code (con PKCE)

    App->>Backend: GET /api/oauth/authorize<br/>?client_id&redirect_uri&scope&state&code_challenge
    Backend-->>Frontend: Devuelve los datos de la app + los scopes pedidos
    Frontend-->>App: El usuario aprueba los scopes
    App->>Backend: POST /api/oauth/authorize<br/>(el usuario aprueba, genera el código)
    Backend-->>App: Redirige con ?code=...&state=...
    App->>Backend: POST /api/oauth/token<br/>(code, client_id, client_secret, code_verifier)
    Backend->>DB: Valida el código, crea access_token opaco + refresh_token
    Backend-->>App: access_token, refresh_token, expires_in, scope

    App->>Backend: GET /api/oauth/userinfo<br/>Authorization: Bearer ACCESS_TOKEN
    Backend->>DB: Valida el token con OAuthBearerHandler
    Backend-->>App: Datos del perfil del usuario
```

**Scopes de OAuth2 (25 en total en 3 categorías, definidos en `DecatronScopes.cs`):**

| Categoría | Scopes |
|-----------|--------|
| Lectura (10) | `read:profile`, `read:timer`, `read:commands`, `read:alerts`, `read:giveaways`, `read:goals`, `read:analytics`, `read:sounds`, `read:games`, `read:stream` |
| Escritura (6) | `write:timer`, `write:commands`, `write:alerts`, `write:giveaways`, `write:goals`, `write:sounds` |
| Acción (10) | `action:timer`, `action:alerts`, `action:chat`, `action:giveaway`, `action:goals`, `action:sounds`, `action:category`, `action:title`, `action:marker`, `action:series` |

`action:chat` (enviar mensajes al chat) es el único scope marcado como requeridor de verificación de la aplicación (`VerificationRequiredScopes`).

### 5.3 Jerarquía de permisos

El dueño del canal siempre tiene `control_total`. Los demás usuarios reciben un nivel por canal (`user_channel_permissions`). `PermissionService` asigna 14 secciones al nivel mínimo requerido:

```mermaid
graph BT
    CMD["commands (1)<br/>secciones: commands, microcommands,<br/>title, game"]
    MOD["moderation (2)<br/>secciones: overlays, timers, raffles,<br/>giveaways, loyalty, chatfilters, moderation"]
    CTL["control_total (3)<br/>secciones: user_management,<br/>settings, spirits"]

    CMD --> MOD --> CTL
```

La moderación del chat (palabras prohibidas, enlaces, spam, raids, modo pánico) tiene sus propias reglas sobre quién cuenta como streamer, moderador o Lead Moderator en `ModerationPermissions`; un usuario con `control_total` en el canal cuenta allí como el streamer. Los endpoints de administración usan `RequireSystemOwner`.

---

## 6. Esquema de la base de datos

PostgreSQL con más de 240 tablas (entidades de EF Core más las tablas creadas por los scripts SQL de `Decatron.Data/Migrations/`). A continuación hay un diagrama ER de las tablas principales, generado desde el esquema de producción (claves primarias, claves foráneas y hasta ocho columnas por tabla; las tablas reales tienen más columnas).

```mermaid
erDiagram
    users {
        bigint id PK
        bigint account_id FK
        string twitch_id
        string login
        string display_name
        string email
        string profile_image_url
        string offline_image_url
    }

    bot_tokens {
        int Id PK
        string bot_username
        string bot_twitch_id
        string access_token
        string refresh_token
        string chat_token
        datetime token_expiration
        datetime created_at
    }

    system_admins {
        bigint id PK
        bigint user_id FK
        string username
        string role
        datetime created_at
    }

    system_settings {
        bigint id PK
        bigint user_id
        bool bot_enabled
        bool commands_enabled
        int command_cooldown
        bool timers_enabled
        int timer_min_messages
        bool auto_moderation_enabled
    }

    user_channel_permissions {
        bigint Id PK
        bigint channel_owner_id FK
        bigint granted_user_id FK
        bigint granted_by FK
        string access_level
        bool is_active
        datetime created_at
        datetime updated_at
    }

    custom_commands {
        int Id PK
        bigint user_id FK
        string channel_name
        string command_name
        text response
        string restriction
        bool is_active
        string created_by
    }

    timer_configs {
        int id PK
        bigint user_id FK
        string channel_name
        int default_duration
        bool auto_start
        jsonb display_config
        jsonb progressbar_config
        jsonb style_config
    }

    timer_states {
        int id PK
        bigint user_id FK
        string channel_name
        string status
        int time_remaining
        int total_time
        datetime started_at
        datetime paused_at
    }

    timer_sessions {
        int id PK
        bigint user_id FK
        string channel_name
        datetime started_at
        datetime ended_at
        int initial_duration
        int total_added_time
        datetime created_at
    }

    timer_event_logs {
        int id PK
        int timer_session_id FK
        string channel_name
        string event_type
        string username
        string user_id
        int time_added
        string details
    }

    event_alerts_configs {
        int id PK
        bigint user_id FK
        string channel_name
        jsonb config_json
        bool is_enabled
        datetime created_at
        datetime updated_at
    }

    sound_alert_configs {
        bigint id PK
        bigint user_id FK
        string username
        int global_volume
        bool global_enabled
        int duration
        jsonb text_lines
        jsonb styles
    }

    sound_alert_files {
        bigint id PK
        bigint user_id FK
        string username
        string reward_id
        string reward_title
        string file_type
        string file_path
        string file_name
    }

    shoutout_configs {
        bigint id PK
        bigint user_id FK
        string username
        int duration
        int cooldown
        bool show_debug_timer
        string shoutout_text
        jsonb text_lines
    }

    tips_configs {
        int id PK
        bigint user_id FK
        string channel_name
        bool is_enabled
        string paypal_email
        bool paypal_connected
        string currency
        decimal min_amount
    }

    tips_history {
        int id PK
        bigint user_id FK
        string channel_name
        string donor_name
        string donor_email
        decimal amount
        string currency
        string message
    }

    now_playing_configs {
        int id PK
        bigint user_id FK
        string channel_name
        bool is_enabled
        string provider
        string lastfm_username
        text spotify_access_token
        text spotify_refresh_token
        timestamptz spotify_authorized_at
        string spotify_status
    }

    giveaway_configs {
        int id PK
        string channel_id
        string name
        string prize_name
        text prize_description
        string duration_type
        int duration_minutes
        int max_participants
    }

    giveaway_sessions {
        int id PK
        int config_id FK
        string channel_id
        string name
        string prize_name
        text prize_description
        jsonb config_snapshot
        string status
    }

    giveaway_participants {
        int id PK
        int session_id FK
        string user_id
        string username
        string display_name
        bool is_follower
        bool is_subscriber
        smallint subscription_tier
    }

    giveaway_winners {
        int id PK
        int session_id FK
        int participant_id FK
        int position
        bool is_backup
        datetime selected_at
        bool has_responded
        datetime responded_at
    }

    raffles {
        int id PK
        bigint created_by FK
        bigint user_id FK
        string channel_name
        string name
        string description
        int winners_count
        string status
    }

    moderation_configs {
        bigint id PK
        bigint user_id
        string channel_name
        string vip_immunity
        string sub_immunity
        jsonb whitelist_users
        string warning_message
        string strike_expiration
    }

    banned_words {
        bigint id PK
        bigint user_id
        string channel_name
        string word
        string severity
        int detections
        datetime created_at
        datetime updated_at
    }

    oauth_applications {
        uuid id PK
        bigint owner_id FK
        string name
        text description
        string client_id
        string client_secret_hash
        ARRAY redirect_uris
        ARRAY scopes
    }

    oauth_access_tokens {
        uuid id PK
        uuid application_id FK
        bigint user_id FK
        string token
        ARRAY scopes
        datetime expires_at
        bool revoked
        string revoked_reason
    }

    decatron_ai_global_config {
        bigint id PK
        bool enabled
        string model
        int max_tokens
        text system_prompt
        string response_prefix
        int global_cooldown_seconds
        int min_channel_cooldown_seconds
    }

    decatron_ai_channel_permissions {
        bigint id PK
        bigint user_id FK
        string channel_name
        bool enabled
        bool can_configure
        text notes
        datetime created_at
        datetime updated_at
    }

    channel_followers {
        bigint id PK
        string broadcaster_id
        string broadcaster_name
        string user_id
        string user_name
        string user_login
        datetime followed_at
        datetime account_created_at
        string platform
    }

    follower_sync_status {
        bigint id PK
        string platform
        string broadcaster_id
        datetime last_attempt_at
        datetime last_success_at
        string last_source
        string last_result
    }

    giveaway_configs ||--o{ giveaway_sessions : "config_id"
    giveaway_participants ||--o{ giveaway_winners : "participant_id"
    giveaway_sessions ||--o{ giveaway_participants : "session_id"
    giveaway_sessions ||--o{ giveaway_winners : "session_id"
    oauth_applications ||--o{ oauth_access_tokens : "application_id"
    timer_sessions ||--o{ timer_event_logs : "timer_session_id"
    users ||--o{ custom_commands : "user_id"
    users ||--o{ decatron_ai_channel_permissions : "user_id"
    users ||--o{ event_alerts_configs : "user_id"
    users ||--o{ now_playing_configs : "user_id"
    users ||--o{ oauth_access_tokens : "user_id"
    users ||--o{ oauth_applications : "owner_id"
    users ||--o{ raffles : "created_by"
    users ||--o{ raffles : "user_id"
    users ||--o{ shoutout_configs : "user_id"
    users ||--o{ sound_alert_configs : "user_id"
    users ||--o{ sound_alert_files : "user_id"
    users ||--o{ system_admins : "user_id"
    users ||--o{ timer_configs : "user_id"
    users ||--o{ timer_sessions : "user_id"
    users ||--o{ timer_states : "user_id"
    users ||--o{ tips_configs : "user_id"
    users ||--o{ tips_history : "user_id"
    users ||--o{ user_channel_permissions : "channel_owner_id"
    users ||--o{ user_channel_permissions : "granted_by"
    users ||--o{ user_channel_permissions : "granted_user_id"
```

**Características notables del esquema:**
- Las tablas de configuración guardan ajustes complejos como bloques JSONB (`config_json`, `events_config`, `display_config`)
- Algunas tablas antiguas identifican el canal por `username` (string) además de por `user_id` -- por ejemplo `shoutout_configs`, `sound_alert_configs` y `sound_alert_files`
- Unas pocas tablas se acceden con Npgsql directo en lugar de entidades de EF Core (por ejemplo `supporters_page_config` y `user_subscription_tiers`)
- Migraciones SQL manuales (no migraciones de EF Core): scripts en `Decatron.Data/Migrations/`, que se aplican a mano antes de reiniciar el backend
- Convención de nombres de columnas en snake_case mediante Fluent API

---
## 7. Mapa de módulos

Los módulos 01-21 vienen de la auditoría original del código; los módulos posteriores se agregan debajo. Se quitaron los conteos de líneas porque caducan rápido. Las columnas de archivos clave del backend y del frontend listan puntos de entrada, no todos los archivos.

| # | Módulo | Descripción | Archivos clave del backend | Archivos clave del frontend |
|---|--------|-------------|----------------------------|-----------------------------|
| 01 | **Núcleo / Configuración** | Punto de entrada de la aplicación, composición de DI, POCO de ajustes, interfaces de servicios, modelos de entidades de EF, middleware | `Program.cs`, `Decatron.Core/*`, `GlobalExceptionMiddleware.cs` | -- |
| 02 | **Autenticación y OAuth** | Inicio de sesión con Twitch, Kick y Discord, emisión de JWT, API pública OAuth2 (PKCE), autenticación de Gacha, permisos | `AuthController`, `OAuthController`, `DeveloperController`, `GachaAuthController`, `AuthService`, `OAuthService`, `PermissionService` | `Login.tsx`, `OAuthAuthorizePage.tsx`, `DeveloperPortal.tsx` |
| 03 | **Bot / Chat** | Bot IRC de Twitch, motor de comandos (por defecto + personalizados + con script), conversaciones de chat con IA, integración con la moderación | `TwitchBotService`, `CommandService`, `MessageSenderService`, `ChatController`, `ChatAdminController`, `CustomCommandsController` | -- |
| 04 | **API de Twitch / EventSub** | Envoltorio de la API Helix, EventSub (conduit con shards WebSocket; el antiguo endpoint de webhook responde 200 y no procesa nada), servicios de renovación de tokens, cambio de canal | `TwitchWebhookController`, `EventSubService`, `TwitchApiService`, `*TokenRefresh*` | -- |
| 05 | **Extensión del timer** | Timer extensible de stream (estilo subathon), timers de mensajes, eventos, horarios, happy hours, copias de seguridad, plantillas, medios, overlay | `TimerExtensionController`, `TimerEventService`, `TimerBackgroundService`, `TimerService` | `TimerOverlay.tsx`, `TimerConfig.tsx`, más de 23 archivos de pestañas y hooks |
| 06 | **Alertas de eventos** | Alertas visuales y de audio para eventos de Twitch (follow, bits, sub, raid, hype train), sistema de tiers, variantes, TTS, editor del overlay | `EventAlertsController`, `EventAlertsService`, `FollowAlertController` | `EventAlertsOverlay.tsx`, `EventAlertsConfig.tsx`, más de 20 archivos de la extensión |
| 07 | **Alertas de sonido** | Biblioteca de sonidos y tablero: pedidos con puntos de canal, comando del chat, propinas y extensión de Twitch en Twitch y Kick, moderación de la cola, página pública, ranking, estadísticas y overlays de OBS. Ver [SOUND_LIBRARY.md](SOUND_LIBRARY.md) | `SoundAlertsController`, `SoundLibraryController`, `SoundBoardController`, `PublicSoundsController`, `SoundTakedownController`, `Decatron.Services/SoundLibrary/*` | `SoundAlertsGate.tsx`, `sound-library-draft/`, `SoundAlerts.tsx`, `SoundAlertsOverlay.tsx`, `SoundOverlayPage.tsx` |
| 08 | **Propinas / Donaciones** | Integración con PayPal y Mercado Pago (`MercadoPagoController`, `MercadoPagoService`, `MercadoPagoCheckoutService`), página de donación, alertas de propinas (modo básico o timer), overlay, estadísticas | `TipsController`, `TipsService` | `TipsConfig.tsx`, `TipsDonate.tsx`, `TipsOverlay.tsx`, `TipsOverlayEditor.tsx` |
| 09 | **Supporters** | Tiers de suscripción (Supporter/Premium/Patrocinador/Founder), pago con PayPal, códigos de descuento, panel de administración | `SupportersController`, `SupportersService` | `SupportersConfig.tsx`, `SupportersPublic.tsx` |
| 10 | **Sorteos / Rifas** | Sorteos ponderados con anti-trampa, integración con el timer, sistema de rifas, monitoreo en segundo plano | `GiveawayController`, `GiveawayService`, `GiveawayBackgroundService`, `RaffleController`, `RaffleService` | 14 archivos del frontend (tipos, hooks, pestañas) |
| 12 | **Shoutout** | Overlay visual de shoutout con descarga de clips (yt-dlp), shoutouts automáticos, permisos | `ShoutoutController`, `ClipDownloadService` | `ShoutoutConfig.tsx`, `ShoutoutOverlay.tsx` |
| 13 | **Now Playing** | Integración con Spotify y Last.fm, consulta periódica cada 3 segundos, sistema de cupos de Spotify (el plan solo ordena la lista de espera), editor del overlay | `NowPlayingController`, `SpotifyController`, `NowPlayingService`, `NowPlayingBackgroundService`, `StreamStatusService` | `NowPlayingConfig.tsx`, `now-playing-extension/`, `NowPlayingOverlay.tsx` |
| 15 | **Seguidores / Analíticas** | Seguidores de Twitch y Kick (cada follow se guarda en vivo, con una columna `platform`; Kick no tiene lista de seguidores ni eventos de unfollow), sincronización horaria del servidor con la lista de Twitch mediante una regla pura (renombres por id, sin detección de unfollows con una lista incompleta, vacía o sospechosa), estado de la última sincronización por canal, detección de unfollows, panel de analíticas (6 pestañas), seguimiento del tiempo de visualización, actividad del chat | `FollowersController`, `FollowersService`, `FollowersSyncService`, `FollowersAutoSyncBackgroundService`, `FollowersSyncPlanner`, `KickFollowRecorder`, `AnalyticsController`, `WatchtimeTickService`, `WatchtimeRanking`, `PublicWatchtimeController`, `ChatActivityService` | `Followers.tsx` + `followers-extension/` (Guía, Seguidores, Sincronización, panel Resumen), `Analytics.tsx` + 6 pestañas |
| 16 | **Scripting** | DSL propio (set/when/send), analizador, validador, ejecutor, microcomandos, búsqueda y caché de juegos | `ScriptsController`, `ScriptingService`, `ScriptParser`, `ScriptExecutor`, `MicroCommandsController`, `GameSearchService`, `GameCacheUpdateService` | `ScriptingEditor.tsx`, `ScriptingList.tsx`, `MicroCommands.tsx`, `CustomCommands.tsx`, `DefaultCommands.tsx` |
| 17 | **Decatron IA** | Chat con IA mediante Google Gemini / OpenRouter con respaldo, comando `!ia`, configuración por canal, panel de administración | `DecatronAIController`, `DecatronAIAdminController`, `GeminiService`, `OpenRouterService`, `AIProviderService`, `DecatronAICommand` | `DecatronAIConfig.tsx`, `DecatronAIAdmin.tsx`, `AIDoc.tsx` |
| 18 | **Ajustes** | Ajustes del bot, gestión de usuarios, preferencias de idioma, generación de TTS (AWS Polly), permisos de usuario | `SettingsController`, `SettingsService`, `LanguageController`, `TtsController`, `TtsService` | -- |
| 19 | **SignalR / Overlays** | Hubs en tiempo real (overlay, traducción, song request), servicio de notificación de overlays | `OverlayHub.cs`, `TranslationHub.cs`, `SongRequestHub.cs`, `OverlayNotificationService.cs` | -- |
| 20 | **Base de datos** | DbContext de EF Core (más de 200 DbSets), repositorios, cifrado de tokens, migraciones SQL manuales | `DecatronDbContext.cs`, `BotTokenRepository.cs`, `UserRepository.cs`, `Encryption/`, `Migrations/*.sql` | -- |
| 21 | **Frontend compartido** | Enrutador, servicio de API, contextos, hooks, Layout, overlays, documentación, portal de desarrolladores, páginas de Gacha | `App.tsx`, `api.ts`, `PermissionsContext.tsx`, `Layout.tsx`, componentes compartidos, páginas de overlay | Todo el frontend compartido |
| 22 | **Song Request** | Cola de canciones por chat en Twitch y Kick: resolutores de enlaces y búsqueda (YouTube, SoundCloud; los enlaces de Spotify, Apple Music y Deezer se buscan en YouTube), modos de pedido, filtros, listas negras, bandeja de revisión, playlists colaborativas con votación, estadísticas de escucha, límites por tier, páginas públicas de cola y playlists, overlay reproductor para OBS | `SongRequestController`, `Decatron.Services/SongRequest/*` (`SongResolverService`, `SongRequestChatHandler`, `SongRequestService`, `SongRequestLibraryService`, `SongRequestHub`, `SongRequestTierLimits`), canales de Decatron Desktop `SongImportDesktopChannel` y `DownloadsDesktopChannel` | `SongRequestConfig.tsx`, `song-request-extension/`, `SongRequestOverlay.tsx`, `SongRequestPublicPage.tsx`, `SongRequestPlaylistPage.tsx` |
| 23 | **Rueda y sorteo** | Ruedas de premios y ruedas de sorteo: gajos ponderados con stock, entrega de premios (giros gratis, tiradas de gacha, tiempo del timer, timeout, alertas de sonido, mensajes manuales) con una cola de entregas pendientes, billeteras de créditos por canal alimentadas por bits, subs regaladas, donaciones, puntos del canal y deca coins, topes anti-farmeo y reglas de giro, sorteos con tickets, requisitos y pesos, historial y estadísticas de giros, límites por tier, overlay público. Incluye el minijuego de timeout `!ruleta`, que es aparte | `WheelController` (clases parciales: Segments, Spins, Deliveries, History, Messages, Overlay, Raffle, Credits), `WheelService` (+ Delivery, Rules, Spins), `WheelWalletService`, `WheelRaffleService`, `Decatron.Default/Commands/WheelCommands.cs`, `RuletaCommand`, `RuletaController`, `RuletaBackgroundService` | `WheelConfig.tsx`, `features/wheel/`, `WheelOverlay.tsx`, `commands/RuletaConfig.tsx` |
| 24 | **Torneos** | Ediciones de torneos con llaves, inscripción, equipos, premios, patrocinadores, reglas, condiciones de victoria, formatos basados en Riot y en Fortnite, páginas públicas, ranking incrustable, overlay | `Tournament*Controller` (admin, público, embed, me, overlay, Fortnite, BlueShell...), `Decatron.Services/Tournament/*`, `TournamentRiotPollingService`, `TournamentSlashCommands` de Discord | `features/tournament-extension/`, `tournament-public/`, `TournamentPublicPage.tsx`, `TournamentOverlayPage.tsx`, `TournamentEmbedRankingPage.tsx` |
| 25 | **Traducción en vivo** | Reconocimiento de voz, traducción y texto a voz en tiempo real de un stream para los espectadores, impulsados por la app de escritorio y consumidos por una extensión de navegador | `LiveTranslationController`, `Decatron.Services/LiveTranslation/*`, `TranslationHub`, `TranslationDesktopChannel` | `LiveTranslationConfig.tsx`, `TranslatePublic.tsx`, `admin/LiveTranslationAdmin.tsx` |
| 26 | **Decatron Desktop** | WebSocket único y multiplexado para la app de escritorio; vinculación del dispositivo por código | `DesktopController`, `DesktopWsMiddleware`, `DesktopDeviceService`, `DesktopConnectionRegistry`, implementaciones de `IDesktopChannel` (traducción, importación de canciones, descargas) | `settings/DesktopAppSettings.tsx` |
| 27 | **Plataforma Kick** | Inicio de sesión de Kick, webhooks, acceso a la API y envío de mensajes al chat, para que varios módulos funcionen en ambas plataformas. Suscripciones a eventos: `KickEventSubscriptionService` mantiene cada canal vinculado suscrito (al arrancar, cada 6 horas y al iniciar sesión con Kick) a follows, subs nuevas/renovadas/regaladas, Kicks, estado del directo, chat y canjes; el webhook traduce los eventos de alertas con `KickEventTranslator` (Core) a un `PlatformEvent` común, descarta entregas repetidas con `PlatformEventDeduper` y los lleva a Event Alerts con `KickAlertDispatcher` (el Timer y los demás consumidores todavía no están conectados). Ajustes → Cuenta muestra un aviso con botón de reintento (`GET /api/auth/kick/events-status`, `POST /api/auth/kick/events-retry`) solo cuando falta una suscripción | `KickAuthController`, `KickWebhookController`, `Decatron.Services/Platforms/Kick/*`, `MessageSenderRouter`, `KickTokenRefreshService` | -- |
| 28 | **Bot de Discord** | Comandos slash, niveles de XP y tarjetas de rango, imágenes de bienvenida, alertas de directo, vinculación de cuentas | `Decatron.Discord/*` (`DiscordBotService`, `DecatronSlashCommands`, `Discord*Controller`, `Services/Xp*`) | `pages/discord/`, `settings/DiscordIntegration.tsx` |
| 29 | **Moderación (chat)** | Filtros de palabras, enlaces, spam y raids, strikes, permisos temporales, modo pánico, historial de acciones, Twitch y Kick | `ModerationController`, `Decatron.Services/Moderation/*` (`ChatModerator`, `PanicModeService`), `Decatron.Services/Commands/*` (nuke, permit, panic, strikes) | `features/moderation/`, `ModerationHub.tsx` |
| 30 | **Fortnite / Spirits** | Vinculación de cuentas de Fortnite mediante Epic, colección de spirits y notificaciones, galería pública. La temporada actual (la que usan por defecto `!spirits`, `/me/spirits` y `/sprites`) se elige en `/admin/fortnite` y se guarda en la tabla global de una fila `fortnite_settings`; `Fortnite:CurrentSeason` de `appsettings.json` queda solo como respaldo | `FortniteController`, `AdminFortniteController`, `EpicAuthController`, `FortniteService`, `SpiritNotifySweepBackgroundService`, `SpiritsCommand` | `me/MySpiritCollection.tsx`, `SpiritCollection.tsx`, `SpritesGallery.tsx`, `settings/EpicAccountsSettings.tsx` |
| 31 | **Overlay de chat y emotes** | Overlay de chat para OBS con insignias y emotes, emotes del canal y emotes globales de la plataforma, páginas públicas de emotes | `ChatOverlayController`, `ChannelEmotesController`, `GlobalEmotesController`, `PublicEmotesController`, `Decatron.Services/ChatOverlay/*`, `Decatron.Services/Emotes/*` | `ChatOverlay.tsx`, `features/ChatOverlayConfig.tsx`, `features/ChannelEmotes.tsx`, `ChannelEmotesPublic.tsx`, `GlobalEmotesPublic.tsx` |
| 32 | **Speak Chat / TTS** | Mensajes del chat y canjes de puntos del canal leídos en voz alta (filtros, generación de voz, entrega al overlay), voces de TTS (estándar, Polly y voces de personaje de Fish Audio) y créditos, una voz a la vez por canal | `SpeakChatController`, `SpeakChatService`, `TtsVoicesController`, `TtsCredits*Controller`, `TtsCreditService`, `PiperTtsService`, `PollyVoiceCatalogService`, `FishTtsClient`, `FishVoicesController`, `FishVoicesAdminController`, `FishVoiceHealthService`, `ChannelAudioGate` | `features/SpeakChat.tsx`, `SpeakChatOverlay.tsx`, `features/fishVoices.ts`, `admin/FishVoicesAdmin.tsx` |
| 33 | **Créditos y pagos** | Saldo unificado de créditos para funciones de pago (IA, TTS), paquetes de créditos, pagos con tarjeta (Culqi), comprobantes, perfiles de facturación, deca coins | `CreditPurchaseController`, `CoinController`, `AiCreditGate`, `CoinService`, `BillingProfileService`, `SupporterInvoiceService` | `Credits.tsx`, `me/MeCoins.tsx`, `me/MeBilling.tsx`, `me/MeInvoices.tsx` |
| 34 | **Overlays de juegos y Riot** | Overlays con datos de juego (estado de la partida, partida en vivo), cuentas de juego, promos, coach de LoL | `GameOverlaysController`, `LiveOverlaysController`, `RiotAccountController`, `GameAccountsController`, `LolCoachController`, `Decatron.Services/GameData/*` | `features/game-overlays/`, `features/live-overlay/`, `GameOverlay.tsx`, `LiveOverlay.tsx`, `features/LolCoachConfig.tsx` |
| 35 | **Mascotas** | Mascota en el overlay del canal; los eventos del canal (alertas, chat, comandos) disparan sus reacciones | `PetsController`, `Decatron.Services/Pets/*` | `features/pets/`, `PetsOverlay.tsx` |
| 36 | **Gacha / TCG** | Tiradas de gacha y colecciones para los espectadores, y cartas coleccionables (TCG) | `GachaController`, `GachaPublicController`, `GachaViewerController`, `TcgController`, `GachaService`, `TcgCardsService` | `gacha/`, `me/tcg/`, `GachaOverlay.tsx` |
| 37 | **Lista de bots** | Catálogo global de bots conocidos (lo mantiene el dueño de la plataforma) con cambios por canal, usado para reconocer bots en el chat | `BotListController`, `BotListService` | `features/BotList.tsx` |
| 38 | **Marca y sistema de diseño** | Gestión de logos y los tokens de diseño editables en vivo que usan el panel y el sitio público | `BrandController`, `DesignController`, `BrandService`, `DesignService` | `src/brand/`, `src/design/`, `components/ds/` |
| 39 | **Administración de la plataforma** | Controladores y páginas solo para administradores (usuarios, mods, costos de IA, finanzas, correo, documentación interna, análisis del proyecto). Se documenta aquí solo a nivel de arquitectura | `Admin*Controller`, `FinanceAdminController`, `EmailAdminController`, `DevDocsController`, `ProjectAnalysisController`, todos protegidos con `RequireSystemOwner` | `pages/admin/*` |
| 40 | **Comando de clip** | `!clip` crea un clip del directo desde el chat (solo Twitch; Kick no tiene un endpoint público para eso). Ajustes por canal: rango mínimo, usuarios bloqueados, cooldowns del canal y por usuario, tope por stream, reglas de duración y título, alias y 22 mensajes editables en español e inglés. El clip se crea con el token del streamer y se confirma con Get Clips (hasta 60 s). Historial de cada intento con limpieza diaria según los días de retención; descarga opcional al archivo de la plataforma que se pausa cuando el espacio libre baja de un umbral. Resumen de administración y tope mensual de descargas | `ClipCommandService` (incluye la entrada del chat `TryHandleAsync`, paso 1f de `CommandService`), `ClipHistoryCleanupService`, `ClipCommandController`, `ClipCommandAdminController`, `TwitchApiService` (`CreateClipAsync`, `GetClipByIdAsync`, `IsFollowerAsync`), `ClipArgsParser`, `ClipMessages`, `ClipCommandSettings` | `commands/ClipCommandConfig.tsx`, `commands/clip/`, `admin/ClipCommandAdmin.tsx` |
| 41 | **Plantilla del servidor de Discord** | Herramienta solo para administración que muestra una vista previa y carga una plantilla JSON del servidor de la comunidad de Decatron (roles, categorías, canales, permisos por canal, etiquetas de foro, mensajes de arranque, reglas de AutoMod). Las claves estables se vinculan con los ids de Discord (`discord_template_bindings`), así que cargar de nuevo nunca duplica, ni siquiera tras un renombrado. Solo crea y completa: el cliente REST no tiene ninguna operación de borrado, lo que ya existe con el mismo nombre se enlaza sin modificarlo, y lo que no se puede hacer (faltan permisos del bot, Comunidad sin activar, Onboarding, reglas con aceptación) se lista como bloqueado o como paso manual. Los foros, escenarios y canales de anuncios necesitan Comunidad, que exige que el bot sea Administrador. La carga solo corre si la huella del plan coincide con la de la vista previa y se escribe el nombre del servidor | `ServerTemplate`, `ServerTemplatePlanner` (vista previa), `ServerTemplateApplier`, `ServerTemplateService` (trabajos), `DiscordRest`, `DiscordPermissionBits`, `DiscordServerAdminController`, `Resources/discord-templates/decatron-community.json` | `admin/DiscordServerAdmin.tsx` |
| 42 | **Plataforma multi-tenant** | Espacios aislados en `slug.decatron.top`: credenciales por tenant, planes y límites, cuenta del comprador con registro por correo, transparencia de permisos y plan, y verificación en dos pasos opcional. Ver [PLATFORM.md](PLATFORM.md) | `TenantMiddleware`, `PlatformSignupController`, `BuyerTenantController`, `BuyerMfaController`, `PlatformTenantInfoController`, `Decatron.Services/Tenancy/*` | `pages/platform/*`, `platform/` |
| 43 | **Overlay de Promociones** | Overlay opcional de OBS con piezas de promoción (del bot, tarjetas del streamer más adelante, terceros reservado). La fase 1 es solo el catálogo del dueño: piezas, plantillas, zonas y topes de cuidado del espectador en tablas globales `promo_pieces`, `promo_templates`, `promo_zones` y `promo_settings` (sin `tenant_id`). Una plantilla es un diseño visual guardado como JSON (un lienzo con una lista libre de elementos de forma, imagen, icono, texto y QR, cada uno con sus animaciones), editado en el mismo editor de lienzo de los demás overlays y dibujado por un solo renderer compartido (`components/promo-overlay`) en la vista previa del admin y, más adelante, en OBS. Las zonas (ancla y márgenes sobre un lienzo de 1920×1080) las crea el dueño. La validación devuelve códigos de error que el panel traduce; los textos no admiten `<`/`>`, los enlaces son solo https y los iconos salen de una lista cerrada. Módulo de plan `module.ov_promo` (incluido en todo plan de pago). Interruptor: `PromoOverlay:Enabled` (encendido por defecto; apagado = el controlador admin responde 404). Es aparte de los anuncios obligatorios de `!sr` y Game Overlays (`game_overlay_promos`) | `PromoAdminController`, `PromoCatalogService`, `PromoValidator`, `PromoDesignValidator` (listas cerradas para todo lo que llega a CSS), `Decatron.Core/Models/Promo/*`, `PromoOverlaySettings` | `admin/PromoAdmin.tsx`, `admin/promo/*`, `components/promo-overlay/*` |
| 44 | **Árbol de regalos** | Calendario de adviento navideño por canal: regalos pagados (PayPal o Mercado Pago) con mensaje y dibujo, lugares y saco, la estrella, metas del salón, moderación (moderadores y Lead Moderators de Twitch), recordatorios en el chat de Twitch y Kick, overlay de OBS con voz, imágenes para compartir, modo recuerdo, descarga de mensajes y árbol del año siguiente. Ver [GIFT_TREE.md](GIFT_TREE.md) | `GiftTreeController`, `GiftTreePublicController`, `GiftTreeModController`, `GiftTreeOverlayController`, `GiftTreeSharePageController`, `Decatron.Services/GiftTree/*`, `PayPalOrders` | `GiftTreeConfig.tsx`, `gift-tree-extension/`, `GiftTreePublicPage.tsx`, `gift-tree-public/`, `GiftTreeOverlay.tsx`, `components/gift-tree/` |
| 45 | **Cola de jugadores** | Los espectadores se anotan para jugar con el streamer, una sola cola para Twitch y Kick: comandos del chat (`!unirse`, `!lista`, `!listo`, `!siguiente`…, con nombres configurables) y una recompensa de puntos de canal que el bot crea en las dos plataformas (se cumple si la persona juega y se devuelve si no), plantillas de modos de LoL y modos propios para cualquier juego, prioridades, roles, confirmación de turno, avance automático en LoL (Decatron Desktop o la API de Riot), panel en vivo por SignalR y overlay de OBS con diseños guardados. Módulo del plan `module.player_queue`. Ver [PLAYER_QUEUE.md](PLAYER_QUEUE.md) | `PlayerQueueController`, `PlayerQueueOverlayController`, `Decatron.Services/PlayerQueue/*` | `PlayerQueueConfig.tsx`, `player-queue-extension/`, `PlayerQueueOverlay.tsx`, `components/player-queue/` |
| 46 | **Series de Minecraft** (en prueba, solo canales de prueba) | El streamer crea una serie (modpack de Modrinth o versión, dirección de su propio servidor, reglas), decide quién puede entrar (seguidores, suscriptores, VIP, moderadores o nombres) y revisa las solicitudes; jugadores y bloqueos por serie. Módulo del plan `module.series`. Ver [SERIES.md](SERIES.md) | `SeriesController`, `Decatron.Services/Series/*` | `SeriesConfig.tsx`, `series-extension/` |

---

### Voces de personaje y cola de audio

Las voces de personaje son voces de Fish Audio. Son un motor más de `TtsCreditService.GenerateWithCreditsAsync` (`provider = "fish"`), así que usan el mismo caché de archivos, cobro y devolución que Polly y Piper.

- **Catálogo.** Solo se ofrecen (`GET /api/tts/fish-voices`, que leen los selectores de Speak Chat, Event Alerts, Tips y Timers) y se sintetizan las voces de `tts_fish_voices` con `active = true`. Cualquier otro id (borrado, inactivo o inventado) se cambia por `FishAudio:DefaultVoiceId`; sin una predeterminada utilizable o sin llave, el texto se lee con la voz estándar. El dueño de la plataforma administra el catálogo en `/admin/fish-voices` (`GET/POST/PATCH /api/admin/tts-fish-voices`, `GET .../search`): buscar en Fish, escuchar la muestra del autor, aprobar anotando la licencia (`commercial`, `noncommercial` o `unknown`; la licencia es la del autor y Fish no garantiza el uso comercial) y activar o desactivar. Buscar y escuchar las muestras no necesita llave ni gasta saldo; nada del catálogo genera audio.
- **Solicitudes.** Cualquier streamer puede pedir una voz desde los selectores (`FishVoiceRequestBox`; `GET/POST /api/tts/fish-voice-requests`, tabla `tts_fish_voice_requests`): el streamer busca en Fish (`GET /api/tts/fish-voices/search`, abierto a todos los rangos), escucha la muestra y pide la voz elegida por `referenceId`; el servidor la revisa de nuevo con Fish (pública, no retirada, que no esté ya en el catálogo ni pedida) y guarda su `title` y `sample_url` para que el admin la escuche y apruebe sin buscarla otra vez. El texto libre queda como respaldo, hasta 300 caracteres; 3 solicitudes pendientes por usuario. Si el texto trae un id de voz de Fish (32 caracteres hexadecimales) se guarda con la solicitud. El dueño las resuelve en `/admin/fish-voices` (`GET .../requests`, `POST .../requests/{id}/reject`): aprobar una voz con `requestId` marca la solicitud como aprobada y la voz entra al catálogo con `source = request`; el rechazo guarda una nota que ve el streamer. Nada de esto llama a Fish salvo la verificación al aprobar de que la voz existe y es pública.
- **Voces propias (Patrocinador o superior).** Los rangos `patrocinador`, `fundador` y `admin` (`FishVoiceAccess`) buscan en Fish y agregan voces a su lista sin aprobación: `GET /api/tts/fish-voices/search`, `POST /api/tts/fish-voices/mine`, `DELETE /api/tts/fish-voices/mine/{id}`, tabla `tts_fish_user_voices` (hasta `FishAudio:MaxPrivateVoices`, 10 por defecto, por canal). `GET /api/tts/fish-voices` devuelve el catálogo global más las voces propias del canal (`private = true`, `canAddPrivate`). `TtsCreditService` solo sintetiza una voz activa del catálogo o una voz propia activa de un usuario que conserva el rango. El chequeo diario también cubre las voces propias. El dueño puede desactivar cualquiera en `/admin/fish-voices` (`GET/PATCH /api/admin/tts-fish-voices/user-voices`); una voz desactivada (`inactive_reason = admin`) no se puede volver a agregar.
- **Chequeo de salud.** `FishVoiceHealthService` pregunta a Fish por cada voz activa una vez al día (la primera vez, 5 minutos después de arrancar). Una voz que Fish ya no devuelve (404) pasa a inactiva con motivo `missing`; una retirada o que ya no es pública, con motivo `takedown`. Un error de red no cambia nada.
- **Costo.** Fish cobra por byte UTF-8, así que la unidad es el byte (la fila `fish` de `credit_rates`). El canal del dueño de la plataforma usa la llave de `FishAudio:ApiKey`; cualquier otro tenant usa la suya (BYO) y, sin ella, la voz queda apagada. La API de Fish tiene su propio saldo prepago, aparte de cualquier plan de Fish. `FishAudio:MaxConcurrent` limita las peticiones simultáneas (4 por defecto; el nivel de entrada de Fish permite 5). Si Fish aun así responde 429, 502, 503 o 504, el audio se reintenta hasta 3 veces con una espera corta fuera del semáforo (`RetryAttempts`, `RetryDelayMs`); 402, 404 y 422 no se reintentan.
- **Una voz a la vez.** `ChannelAudioGate` da a cada canal un solo turno de audio compartido entre Speak Chat, Event Alerts, Tips y Timers. Cada módulo pide el turno antes de sintetizar (lo que se descarta ni se genera ni se cobra), lo conserva mientras el overlay reproduce y lo suelta cuando el overlay llama a `AudioTurnEnded` en `/hubs/overlay` o, si ese aviso nunca llega, cuando vence el tiempo que el módulo armó. Los turnos se atienden por orden de llegada; pueden esperar hasta 10 por canal (al llenarse se descarta el más antiguo) y uno que espera más de 30 s se descarta, así que la alerta se muestra sin voz. Speak Chat y Event Alerts además omiten un texto que el otro leyó o puso en espera hace menos de 30 s.
- **Historial de cambios.** Cada `POST /api/speakchat/config` guarda en `speak_chat_config_history` (tabla por tenant con seguridad por fila, últimas 100 filas por canal, nunca bloquea el guardado) los campos que cambiaron (ruta, antes, después), quién guardó y cuándo. `GET /api/speakchat/history` devuelve las últimas entradas para la tarjeta «Últimos cambios» de la pestaña Global; `SpeakChatConfigDiff` calcula las diferencias (valores cortados a 80 caracteres, máximo 60 cambios por guardado).

### Créditos y pagos

Un canal tiene un saldo de créditos (`tts_credit_balances`) y un libro mayor solo de altas (`tts_credit_ledger`). `TtsCreditService` es el único lugar que cobra o acredita.

- **Bolsas.** Los créditos mensuales vienen del plan (150 000, 500 000 y 800 000 en Supporter, Premium y Patrocinador; ninguno en el plan gratis ni en Fundador, cuyos créditos otorga el dueño a mano como `grant_gift`; la antigua cuota de Fundador se convirtió una sola vez en créditos comprados mediante el marcador `tier-change` del libro mayor) y se gastan primero; los comprados no vencen. El Patrocinador permanente (`tier_expires_at` nulo) no recibe cuota mensual: `TtsCreditService` le acredita una sola vez 3 000 000 en la bolsa de comprados (clave de cuota `patrocinador_permanent`, idempotente por el índice único `gateway = tier-bonus` del libro mayor). La voz estándar (Piper) tiene su propia cuota mensual en caracteres (1, 3, 6, 8 y 10 millones según el plan) y nunca toca los créditos. Los tiers sin límite registran el uso con valor 0.
- **Tarifas.** Lo que cuesta cada motor por unidad vive en `credit_rates` (se edita desde Finanzas), leído mediante `CreditRates` con un caché de un minuto; un motor sin tarifa se cobra con un valor de resguardo deliberadamente alto. `GET /api/tts-credits/summary` devuelve el saldo, el gasto por función y las tarifas vigentes para la página `/credits`.
- **Compra.** `GET /api/tts-credits/packages` lista `credit_packages`; `POST /api/tts-credits/billing-preview` muestra el comprobante que se emitiría; `POST /api/tts-credits/buy` cobra el precio del paquete convertido a PEN al tipo de cambio de la plataforma mediante Culqi (`/v2/charges`, llaves de `PaymentModeService`, de prueba o reales), registra una fila de `credit_purchases` con los datos de facturación congelados y acredita los créditos. Solo el dueño del canal puede comprar y antes debe existir el perfil de facturación. Un cargo confirmado sin id de cargo queda en el registro para revisión manual, igual que un cargo que no se acreditó.
- **Comprobantes.** `BillingProfileService` valida el perfil (tipo de documento según el país, formatos de RUC, DNI, CE y pasaporte, consulta del RUC a SUNAT) y arma la vista previa: boleta con IGV incluido (18 %), factura con IGV para quien tiene RUC y la pide, o factura de exportación sin IGV para un domicilio extranjero. La emisión es asíncrona (`PENDING` a `ACCEPTED`); `GET /api/tts-credits/purchases` lista las compras con el estado de su comprobante y `.../download/{pdf|xml|cdr}` devuelve los archivos.

### Planes y supporters

Los planes (tiers `free`, `supporter`, `premium`, `patrocinador` y `fundador`) los asigna `SupportersService` y se resuelven en todas partes mediante `TierResolver`; cada módulo lee sus propios límites del tier efectivo, así que un plan solo cambia cantidades.

- **Página pública.** `GET /api/supporters/public-config` (título, objetivo, opciones), `GET /api/supporters/list-public` (supporters activos para el muro) y `GET /api/supporters/tier-limits`, que arma la tabla «qué cambia en cada plan» con las mismas clases de límites que aplica el bot (`-1` significa sin tope).
- **Compra.** La página consulta primero `POST /api/supporters/billing-preview`, que también ejecuta `EvaluarCompraAsync`: una compra nunca puede dejar al comprador con menos de lo que tenía (renovar suma tiempo desde el vencimiento actual, subir es inmediato, bajar o comprar sobre un plan permanente se bloquea antes de cobrar, y de mensual a permanente es una mejora). Luego `POST /api/supporters/create-culqi-charge` cobra mediante Culqi (exige sesión y perfil de facturación), registra el pago (`supporter_payments`), asigna el tier con la referencia del pago y encola el comprobante. Los códigos de descuento se validan con `GET /api/supporters/validate-code` (porcentaje o monto fijo). Los endpoints de órdenes de PayPal siguen en el controlador, pero la página solo usa Culqi. Las donaciones libres (`POST /api/supporters/create-culqi-donation`, desde US$ 1) no asignan nada.
- **Vencimiento.** Los planes mensuales son períodos prepagados, no suscripciones: cuando pasa `tier_expires_at`, el usuario vuelve a resolverse como `free` y no se cobra nada. Los permanentes no tienen fecha de fin.
- **Perfil de facturación y comprobantes.** `GET`/`PUT /api/supporters/billing-profile`, `GET /api/supporters/billing-profile/ruc/{ruc}` (consulta a SUNAT) y `GET /api/supporters/my-invoices` con `.../download/{pdf|xml|cdr}`; el mismo perfil lo usan las compras de créditos.

### Cuentas, canales e idioma

Una cuenta de Decatron puede unir varias identidades de plataforma. El JWT lleva `AuthProvider`, `TwitchId`, `KickId` y `DiscordId`; las sesiones de Twitch y de Kick reciben el panel completo y una sesión solo de Discord recibe el perfil, las tarjetas de rango y las DecaCoins (sin bot ni gestión de accesos).

- **Mis cuentas.** Conectar tiene dos mitades. `POST /api/auth/link-twitch-start`, `POST /api/auth/kick/link-start` y `POST /api/auth/discord/link-start` guardan en el servidor quién empezó y devuelven la dirección de autorización; el callback nunca une nada: deja la identidad comprobada en memoria con un código (`ConnectFlow`). `GET /api/me/connections/pending/{code}` muestra qué se va a juntar y `POST` lo confirma, solo para la persona que lo empezó. `GET /api/me/connections` lista las plataformas y `DELETE /api/me/connections/{platform}` desconecta (nunca la última). `AccountLinker` pone las filas de `users` bajo el mismo `account_id` sin borrar ninguna: cada canal conserva su configuración; monedas y cartas se juntan en la fila dueña (`AccountResolver`, movimiento `account_merge`), las cuentas de juego y las inscripciones cambian de cuenta y `TierResolver` elige el plan más alto. La identidad de Discord vive en la fila del canal principal; si tenía fila propia, queda inactiva y la recupera al desconectar. Cada cambio queda en `account_link_events`. Un editor con Control total ve las cuentas del propietario en solo lectura.
- **Cambio de canal.** Entre los canales propios de la cuenta, `POST /api/auth/switch-channel` devuelve un JWT nuevo para el elegido. Para los canales donde se le dio acceso, `ChannelSwitchController` expone `GET /api/channel/available`, `POST /api/channel/switch` y `GET /api/channel/context`.
- **Idioma.** `users.preferred_language` (`es` o `en`) es un solo ajuste: `GET`/`PUT /api/language` y `GET /api/language/supported` (`LanguageService`) gobiernan la interfaz, y las respuestas de los comandos usan el idioma del dueño del canal a través de `CommandMessagesService`. La lista de idiomas está en `ClientApp/src/i18n/languages.ts` y en `LanguageService`; el texto que escribe el streamer nunca se traduce.

### DecaCoins

Las DecaCoins son una moneda a nivel de cuenta guardada en `user_coins`, con un libro de movimientos solo de adición en `coin_transactions`. `CoinService` es el único lugar que otorga o gasta (`GiveCoinsAsync`, `SpendCoinsAsync`, `RemoveCoinsAsync`, `TransferCoinsAsync`).

- **Compra.** `CoinController` (`/api/coins`): `packages`, `validate-code` (códigos de descuento), `billing-preview`, `buy`, `balance`, `history` y `my-invoices`. Una compra es un paquete o una cantidad libre de 100 a 5 000 coins a 100 coins por US$1; el precio en dólares se cobra en soles al tipo de cambio de la plataforma a través de Culqi, y el comprobante sigue el mismo perfil de facturación y la misma facturación electrónica que los créditos y los planes.
- **Transferencias.** `search-users` y `transfer`. Los límites (monto mínimo, antigüedad mínima de la cuenta para enviar y para recibir, cantidad y monto diarios) viven en `coin_settings`; una cuenta con la economía suspendida no puede enviar ni recibir.
- **Referidos.** `referral` y `referral/apply`: cada usuario tiene un código, el referido se completa cuando la cuenta invitada cumple la actividad mínima de `coin_settings` y ambas reciben el bonus configurado.
- **Gasto.** Las compras de sobres y los pagos de mejoras del juego de coleccionables (`TcgCardsService`), el cambio por créditos de la Rueda (`WheelService`, `!dcomprar`) y los pulls del Gacha (`!gcbuy`) gastan coins; los dos primeros reembolsan solos si la entrega falla después del cobro. Los regalos y ajustes son endpoints de administración aparte, en `/api/admin/coins`, y ninguna función pensada para streamers crea coins.

### Plataforma Kick

Kick es una segunda plataforma junto a Twitch. Un canal de Kick es su propia fila en `users` (`KickId`, tokens), y un canal de Twitch y uno de Kick de la misma persona se agrupan bajo una `Account`; los overlays usan la fila principal de la cuenta (la de Twitch si existe) para que ambas plataformas compartan un enlace y una configuración (ver el patrón de overlays multiplataforma en `.dev`).

- **Inicio de sesión y vinculación.** `GET /api/auth/kick/login` inicia OAuth con PKCE (estado y verificador en cookies de `.decatron.net`); conectar un canal de Kick a una cuenta existente sigue el flujo de «Mis cuentas». El JWT se entrega mediante el genérico `/api/auth/exchange`.
- **Eventos.** En cada inicio de sesión con Kick, `KickEventSubService` se suscribe a `chat.message.sent` y a `channel.reward.redemption.updated` (método webhook, API de Kick `/public/v1/events/subscriptions`). `KickWebhookController` verifica la firma RSA (`Kick-Event-Signature`) y entrega los mensajes del chat al overlay y a `CommandService` (el canal llega como el `KickId` numérico) y los canjes de recompensas a las alertas de sonido. Esos dos son los únicos eventos que Kick envía; no se reciben follows, suscripciones ni raids.
- **Salida.** `MessageSenderRouter` decide por canal si una respuesta va a Twitch o a `KickConnector`, que publica en `/public/v1/chat` con el token del propio canal. `KickApiService` también borra mensajes, banea y desbanea para la moderación y lista las recompensas del canal.
- **Panel.** Los overlays y las funciones llevan una marca `kickReady` o `kickVerified`; una sesión de Kick muestra el resto como «Próximamente en Kick». Los comandos sin datos en Kick (`followage`, `so`) están marcados en el catálogo de comandos por defecto.
- **`!title` / `!game` / `!g` y microcomandos en Kick.** `KickTitleCategoryHandler` (enganchado en `CommandService` antes de buscar el comando, así las copias de Twitch no se tocan), `KickCategoryService` (alias → tabla `kick_category_cache` → API v2 de Kick, v1 de respaldo) y `KickApiService` (`GetOwnChannelAsync`, `UpdateChannelAsync`, `SearchCategoriesAsync`). `ChannelSyncService` (tabla `title_game_sync_settings`, interruptor por cuenta, apagado por defecto) copia los cambios de título y categoría entre Twitch y Kick: los de Twitch le llegan por `ChannelSyncHooks`, que disparan `TitleUtils` y `GameUtils` (así quedan cubiertas todas las copias de los comandos de Twitch), y los de Kick lo llaman desde el manejador; una marca `AsyncLocal` evita que la escritura copiada rebote. Los microcomandos son por cuenta (se guardan bajo el login de la fila principal) y se ejecutan desde el paso 3a de `CommandService` con `KickTitleCategoryHandler.RunMicroAsync`. La respuesta del canal incluye la clave de transmisión, por eso nunca se loga.

### Cuentas de juego

Las cuentas de juego vinculadas están en `linked_game_accounts` y pertenecen a la `Account` (así que los canales de Twitch y Kick de la misma persona las comparten), no a un canal. Las mismas filas sirven a los torneos y a los overlays de juegos.

- **Proveedores.** `GameAccountService` vincula mediante un proveedor por juego: `RiotLolProvider` (League of Legends, con datos de la API de Riot, región obligatoria y verificación de propiedad) y `ManualProvider` (todos los demás: TFT, VALORANT, Marvel Rivals, CS2, Fortnite, Rocket League y Warzone, solo por nombre y con rango manual). Al vincular se respeta el tope del plan por juego (`GameOverlayTierLimits`: 1, 3, 5 y 10), se rechaza un duplicado y se rechaza una cuenta ya verificada por otro usuario.
- **Verificación de Riot.** `POST /api/me/riot-accounts` resuelve el PUUID (`RiotApiClient`, llave de plataforma de `RiotApiKeys`) y asigna un icono de perfil al azar de un grupo fijo; `POST /api/me/riot-accounts/{id}/verify` lee el icono actual y marca la fila como verificada cuando coincide (`VerifiedAt`), limpia el desafío y verifica las filas hermanas de la misma cuenta de Riot dentro de la misma cuenta de Decatron.
- **Epic.** `GET /api/me/epic/status`, `GET /api/me/epic/login-url` y `GET /api/auth/epic/callback` ejecutan el OAuth oficial de Epic, canjean el código, leen el id de cuenta y el nombre visible y guardan una cuenta `epic` verificada; sin OAuth de Epic disponible, las cuentas de Fortnite se agregan por nombre con `POST /api/me/game-accounts` y quedan sin verificar.
- **Otros endpoints.** `GET /api/me/game-accounts` (con el catálogo de juegos), `PUT` para fijar un rango manual y `DELETE` para desvincular. Los torneos solo ofrecen cuentas verificadas de la región de la edición (`TournamentMeController`).

### Coach de LoL

El coach (canal `lol-coach` del WebSocket de Desktop, `LolCoachDesktopChannel`) lee el cliente de League mediante Decatron Desktop y convierte el desarrollo de la partida en comentarios. Vive en `Decatron.Services/GameData/LolLive`.

- **Estado.** La app envía la fase del cliente, el lobby, la selección de campeón y el resultado; `LolLiveStateStore` guarda el estado por canal y alimenta en tiempo real el overlay de Partida en vivo. Los ajustes son una fila por canal en `lol_coach_settings` (`GET`/`PUT /api/lol-coach/settings`, `control_total`; `GET /api/lol-coach/state`).
- **IA.** `LolCoachBrain` consulta al modelo mediante OpenRouter y cobra créditos por llamada con `AiCreditGate`; sin saldo no habla. Una selección de campeón admite como máximo `MaxCallsPerChampSelect` (8) llamadas. La exploración del lobby (`LolLobbyScoutService`) y el historial (`LolHistoryService`) aportan los datos del briefing, del comentario del lobby y de los comandos `!vs`, `!duo` y `!pool`.
- **Salida.** Los comentarios van al overlay (bloques `Coach dice`), opcionalmente al chat (tipos `final`, `postgame`, `briefing`, `lobby`, `my_turn`, `tilt` y `pick`, repartidos en mensajes numerados) y opcionalmente a voz en el Desktop mediante `LolCoachVoice` (voz estándar o premium, que cae a la estándar sin créditos). Nada se publica durante la partida.
- **Predicciones.** `LolPredictionService` abre una predicción por partida con puntos de predicción del canal (no DecaCoins), acepta apuestas `!pred` hasta el minuto configurado y se resuelve con el resultado real.

## 8. Integraciones externas

```mermaid
graph LR
    subgraph Decatron
        Auth["Módulo de auth"]
        Bot["Servicio del bot"]
        EventSub["Servicio de EventSub"]
        Timer["Servicio de eventos del timer"]
        EA["Servicio de alertas de eventos"]
        Tips["Servicio de propinas"]
        Supp["Servicio de supporters"]
        NP["Servicio de NowPlaying"]
        AI["Servicio de proveedores de IA"]
        TTS["Servicio de TTS"]
        Clip["Servicio de descarga de clips"]
        KickSvc["Servicios de Kick"]
        Disc["Bot de Discord"]
        Culq["Compra de créditos"]
        LT["Traducción en vivo"]
        Games["Datos de juego / torneos"]
    end

    subgraph "Plataforma de Twitch"
        TwitchOAuth["OAuth2 de Twitch<br/>id.twitch.tv/oauth2"]
        TwitchHelix["API Helix de Twitch<br/>api.twitch.tv/helix"]
        TwitchESub["EventSub de Twitch<br/>(shards WebSocket del conduit)"]
        TwitchIRC["IRC de Twitch<br/>(mediante TwitchLib)"]
    end

    subgraph "Pagos"
        PayPalOAuth["OAuth de PayPal<br/>api.paypal.com/v1/oauth2"]
        PayPalOrders["API de órdenes de PayPal<br/>api.paypal.com/v2/checkout"]
        PayPalWebhook["Webhooks de PayPal"]
    end

    subgraph "Música"
        SpotifyOAuth["OAuth de Spotify<br/>accounts.spotify.com"]
        SpotifyAPI["API web de Spotify<br/>api.spotify.com"]
        LastFMAPI["API de Last.fm<br/>ws.audioscrobbler.com"]
    end

    subgraph "Proveedores de IA"
        Gemini["Google Gemini<br/>generativelanguage.googleapis.com"]
        OpenRouter["OpenRouter<br/>openrouter.ai/api/v1"]
    end

    subgraph "AWS"
        Polly["AWS Polly<br/>(texto a voz)"]
    end

    subgraph "Otras plataformas y servicios"
        KickAPI["API de Kick"]
        DiscordAPI["API de Discord"]
        CulqiAPI["Culqi"]
        Deepgram["Deepgram<br/>(voz a texto, TTS)"]
        FishAudio["FishAudio (TTS)"]
        Riot["API de Riot"]
        Epic["OAuth de Epic Games"]
    end

    subgraph "Herramientas del sistema"
        YtDlp["yt-dlp<br/>(descarga de video)"]
    end

    Auth -->|Intercambio de código OAuth2| TwitchOAuth
    Bot -->|Unirse y enviar por IRC| TwitchIRC
    EventSub -->|Registra suscripciones| TwitchHelix
    TwitchESub -->|shards WebSocket| EventSub
    Timer -->|Obtiene el estado del stream| TwitchHelix
    EA -->|Disparadas por EventSub| TwitchESub

    Tips -->|Crea y captura órdenes| PayPalOrders
    Tips -->|Conexión OAuth| PayPalOAuth
    PayPalWebhook -->|POST /api/tips/paypal/webhook| Tips
    Supp -->|Crea y captura órdenes| PayPalOrders
    PayPalWebhook -->|POST /api/supporters/paypal/webhook| Supp

    NP -->|OAuth + canción actual| SpotifyOAuth
    NP -->|OAuth + canción actual| SpotifyAPI
    NP -->|Consulta de scrobbles| LastFMAPI

    AI -->|generateContent| Gemini
    AI -->|chat/completions| OpenRouter

    TTS -->|SynthesizeSpeech| Polly

    Clip -->|Descarga clips| YtDlp
    KickSvc -->|OAuth, webhooks, chat| KickAPI
    Disc -->|Gateway, comandos slash| DiscordAPI
    Culq -->|Pagos con tarjeta| CulqiAPI
    LT -->|STT / TTS en streaming| Deepgram
    LT -->|TTS| FishAudio
    Games -->|Datos de partidas| Riot
    Games -->|Vinculación de cuentas| Epic
```

### Detalle de las integraciones

| Integración | Método de autenticación | Flujo de datos | Intervalo de consulta |
|-------------|-------------------------|----------------|-----------------------|
| **OAuth de Twitch** | OAuth2 Authorization Code | Inicio de sesión, intercambio de tokens, renovación cada 30 min | -- |
| **API Helix de Twitch** | Bearer (token de usuario o de aplicación) | Datos de usuario, streams, clips, puntos del canal, seguidores, chatters | Bajo demanda |
| **EventSub de Twitch** | Token de acceso de la aplicación; conduit alimentado por shards WebSocket (`EventSubSettings:ShardCount`). El transporte webhook (HMAC-SHA256) está apagado desde el 2026-08-06: `POST /api/twitch/webhook` responde 200 y no hace nada | Por usuario: chat, puntos del canal, follow, bits, sub, mensaje de resub, sub regalada, raid, etapas del hype train, cambios del canal, stream online/offline; más una suscripción `conduit.shard.disabled` por cliente. Las suscripciones se crean en el conduit | Por eventos (push) |
| **IRC de Twitch** | Token OAuth mediante TwitchLib | Mensajes del chat (envío y recepción), procesamiento de comandos | Conexión persistente |
| **PayPal** | OAuth2 Client Credentials | Creación y captura de órdenes, notificaciones por webhook | Bajo demanda + webhook |
| **Spotify** | OAuth2 Authorization Code | Canción actual, estado de reproducción | Cada 3 segundos (segundo plano) |
| **Last.fm** | API key (parámetro de consulta) | Canciones recientes, datos de la canción | Cada 3 segundos (segundo plano) |
| **Google Gemini** | API key (`GeminiSettings:ApiKey`) | Generación de contenido para el comando `!ia` | Bajo demanda |
| **OpenRouter** | Token Bearer (cabecera) | Chat completions (proveedor de respaldo) | Bajo demanda |
| **AWS Polly** | Credenciales de AWS (IAM) | Generación de audio de texto a voz con caché de archivos | Bajo demanda, en caché |
| **yt-dlp** | Ninguno (binario del sistema) | Descarga de clips de Twitch para el overlay de shoutout; resolución de medios para Song Request (`SongRequest:YtDlpPath`) | Bajo demanda |
| **Kick** | OAuth2 (`KickSettings`) | Inicio de sesión, webhooks, llamadas a la API y mensajes de chat | Por eventos + bajo demanda |
| **Discord** | Token de bot + OAuth2 (`DiscordSettings`) | Comandos slash, XP, imágenes de bienvenida, alertas de directo | Gateway + `DiscordAlertPollingService` |
| **Culqi** | API keys (`CulqiSettings`, `CulqiSettingsTest`) | Pagos con tarjeta de paquetes de créditos y tiers | Bajo demanda |
| **Deepgram / FishAudio** | API keys | Reconocimiento de voz y texto a voz de la traducción en vivo; Fish también genera las voces de personaje de Speak Chat, alertas, tips y temporizadores | En streaming (traducción), bajo demanda y en caché (voces de personaje) |
| **API de Riot** | API keys (`RiotApi`) | Datos de cuentas y consulta de partidas para torneos y overlays de juegos | `TournamentRiotPollingService`, `GameDataPollingService` |
| **Epic Games** | OAuth2 (`EpicSettings`) | Vinculación de cuentas de Fortnite | Bajo demanda |

---

## 9. Servicios en segundo plano

Más de 25 servicios hospedados se registran en `Program.cs` y se ejecutan de forma continua junto al servidor web. Se agrupan abajo; los intervalos son los programados en cada clase.

```mermaid
graph TD
    subgraph "Tokens y Twitch"
        BotRefresh["BotTokenRefreshBackgroundService<br/>cada 30 min"]
        UserRefresh["UserTokenRefreshBackgroundService<br/>cada 30 min"]
        EventSubBG["EventSubBackgroundService<br/>al iniciar: asegura las suscripciones<br/>de los usuarios activos"]
        EventSubWS["EventSubWebSocketService<br/>shards del conduit"]
        Hydrate["StreamStatusHydrationService<br/>al iniciar"]
        Username["UsernameCheckBackgroundService<br/>cada 12 h"]
        GameCache["GameCacheUpdateService<br/>cada 24 h"]
    end

    subgraph "Funciones del stream"
        TimerBG["TimerBackgroundService<br/>cada 1 s"]
        TimerRestore["TimerStateRestorationService<br/>al iniciar"]
        HappyHour["HappyHourWatcherService<br/>cada 10 s"]
        GiveawayBG["GiveawayBackgroundService<br/>cada 5 s"]
        NowPlayingBG["NowPlayingBackgroundService<br/>cada 3 s"]
        WatchTimeBG["WatchtimeTickService<br/>cada 60 s"]
        Ruleta["RuletaBackgroundService<br/>cada 10 s"]
        Panic["PanicModeBackgroundService<br/>cada 15 s"]
        SRStats["SongListenStatsCleanupService"]
    end

    subgraph "Juegos, torneos y spirits"
        GameData["GameDataPollingService"]
        RiotPoll["TournamentRiotPollingService<br/>cada 3 min"]
        Spirits["SpiritNotifySweepBackgroundService<br/>cada 15 min"]
    end

    subgraph "Facturación y Discord"
        Invoices["SupporterInvoiceBackgroundService"]
        DiscordBot["DiscordBotService"]
        DiscordAlerts["DiscordAlertPollingService<br/>cada 1 min"]
        Store["StoreExpirationService<br/>cada 2 min"]
    end
```

| Servicio | Intervalo | Responsabilidad |
|----------|-----------|-----------------|
| `BotTokenRefreshBackgroundService` | 30 min | Renueva de forma anticipada los tokens del bot de Twitch antes de que venzan |
| `UserTokenRefreshBackgroundService` | 30 min | Renueva de forma anticipada los tokens de Twitch de los usuarios (y los de Kick, mediante `IKickTokenRefreshService`) antes de que venzan |
| `EventSubBackgroundService` | Al iniciar | Recorre todos los usuarios activos con el bot habilitado y asegura sus suscripciones de EventSub en el conduit |
| `EventSubWebSocketService` | Persistente | Crea o reutiliza el conduit de EventSub y ejecuta sus shards WebSocket (`EventSubSettings:ShardCount`) |
| `StreamStatusHydrationService` | Al iniciar | Reconstruye el estado en vivo/fuera de línea en memoria, ya que `IStreamStatusService` lo guarda solo en memoria |
| `UsernameCheckBackgroundService` | 12 h | Detecta cambios de nombre de usuario de Twitch |
| `GameCacheUpdateService` | 24 h | Actualiza la caché local de juegos/categorías de Twitch que usa la búsqueda de juegos |
| `TimerBackgroundService` | 1 s | Envía `TimerTick` por SignalR, evalúa la pausa automática por horario, guarda copias de seguridad automáticas y ejecuta los timers de mensajes |
| `TimerStateRestorationService` | Al iniciar | Restaura los timers que estaban activos cuando el servidor se detuvo por última vez |
| `HappyHourWatcherService` | 10 s | Avisa al overlay cuando una happy hour empieza o termina |
| `GiveawayBackgroundService` | 5 s | Termina los sorteos con tiempo, procesa los tiempos de respuesta de los ganadores y promueve a los de respaldo |
| `NowPlayingBackgroundService` | 3 s | Consulta Spotify o Last.fm de cada canal activo y avisa al overlay |
| `WatchtimeTickService` | 60 s | Suma tiempo a los espectadores de los canales en vivo: actividad del chat más la lista de chatters de Twitch |
| `RuletaBackgroundService` | 10 s | Restaura al moderador cuando vence un timeout de `!ruleta` contra un moderador |
| `ClipHistoryCleanupService` | 24 h | Borra las filas del historial de `!clip` que pasaron los días de retención de cada canal (nunca los videos descargados) |
| `PanicModeBackgroundService` | 15 s | Termina los modos pánico vencidos y recarga los activos al iniciar |
| `SongListenStatsCleanupService` | Periódico | Limpia las estadísticas de escucha de Song Request |
| `GameDataPollingService` | Según los límites del plan | Consulta los datos de juego para los overlays de juegos y de partida en vivo |
| `TournamentRiotPollingService` | 3 min | Consulta la API de Riot para los modos de torneo basados en Riot |
| `SpiritNotifySweepBackgroundService` | 15 min | Envía avisos de Fortnite Spirits (chat de Twitch y DM de Discord) |
| `SupporterInvoiceBackgroundService` | 2 min | Emite los comprobantes de las compras de tier y de deca coins |
| `DiscordBotService` | Persistente | Mantiene la conexión del bot de Discord y los comandos slash |
| `DiscordAlertPollingService` | 1 min | Revisa los directos para las alertas de directo de Discord |
| `StoreExpirationService` | 2 min | Hace vencer los artículos de la tienda de Discord |
| `FishVoiceHealthService` | 24 h | Marca como inactiva una voz de personaje de Fish cuando Fish ya no la devuelve o ya no es pública |
| `GiftTreeAutoOpenService` | 1 min | Abre los regalos de los días desbloqueados en los Árboles de regalos con «Se abren solos» y manda los correos de aviso |
| `GiftTreeChatService` | 1 min | Recordatorios y avisos del Árbol de regalos en el chat (solo en vivo en cada plataforma) |
| `PlayerQueueAutomation` | 15 s | Cola de jugadores: plazos de `!listo` vencidos, fin de la partida de LoL del streamer (avance automático) y limpieza del historial cada hora |
| `PlayerQueueRedemptionWorker` | 15 s (o con cada cambio de la cola) | Cumple o devuelve los canjes de puntos de canal de la Cola de jugadores en Twitch y Kick (hasta 5 intentos) |

**Secuencia de arranque en `Program.cs`** (después de construir la aplicación): siembra la caché de juegos y los alias, renueva todos los tokens del bot, comprueba que yt-dlp esté instalado (si no, se registra una advertencia) e inicia `TwitchBotService` mediante `Task.Run()` (no es un `BackgroundService`). El bot mantiene la conexión IRC persistente con Twitch y reintenta la conexión un número limitado de veces (3) tras una desconexión.

---

*Las cifras, como la cantidad de tablas y de servicios, se redondean a propósito; el código es la fuente de verdad. Última revisión contra el código: 2026-10-10.*
