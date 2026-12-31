# Decatron v2 -- Technical Architecture

> Español: [es/ARCHITECTURE.md](es/ARCHITECTURE.md)
>
> **Stack:** ASP.NET Core 8 / React 19 / PostgreSQL / SignalR / TwitchLib
> **Last reviewed against the code:** 2026-10-10

---

## Table of Contents

1. [System Overview](#1-system-overview)
2. [Backend Architecture](#2-backend-architecture)
3. [Frontend Architecture](#3-frontend-architecture)
4. [Real-time Communication](#4-real-time-communication)
5. [Authentication Flow](#5-authentication-flow)
6. [Database Schema](#6-database-schema)
7. [Module Map](#7-module-map)
8. [External Integrations](#8-external-integrations)
9. [Background Services](#9-background-services)

---

## 1. System Overview

Decatron is a multi-tenant bot and streaming toolkit for Twitch, with Kick support for chat and several modules. It provides chat commands, overlay widgets for OBS, event-driven alerts, a donation/tipping system, AI chat, moderation tools, song requests, wheels and raffles, tournaments, live chat translation, a Discord bot, and a full OAuth2 API for third-party developers. The platform serves three audiences: **streamers** (dashboard + bot + desktop companion), **viewers** (chat commands, public pages, browser extension), and **developers** (public OAuth2 API).

```mermaid
graph TD
    subgraph Clients
        OBS["OBS Browser Sources<br/>(Overlay Widgets)"]
        Dashboard["React SPA<br/>(Dashboard)"]
        TwitchChat["Twitch Chat<br/>(IRC + EventSub)"]
        Viewers["Viewers<br/>(Donation Pages)"]
        ThirdParty["Third-Party Apps<br/>(OAuth2 API)"]
    end

    subgraph Backend ["ASP.NET Core 8 Backend"]
        API["REST API Controllers"]
        SignalR["SignalR Hubs<br/>(/hubs/overlay, /hubs/translation,<br/>/hubs/songrequest)"]
        Bot["Twitch Bot Service<br/>(TwitchLib IRC)"]
        KickConn["Kick Connector<br/>(webhooks + API)"]
        DiscordBot["Discord Bot<br/>(slash commands, levels)"]
        BGServices["Background Services<br/>(25+ hosted services)"]
        CommandEngine["Command Engine<br/>(Built-in + Custom + Scripting)"]
    end

    subgraph Data ["Data Layer"]
        PG["PostgreSQL<br/>(240+ tables)"]
        FileSystem["Local File System<br/>(uploads, clips, TTS cache)"]
    end

    subgraph External ["External Services"]
        TwitchAPI["Twitch Helix API"]
        TwitchEventSub["Twitch EventSub<br/>(conduit + WebSocket shards)"]
        PayPal["PayPal Orders API"]
        Spotify["Spotify Web API"]
        LastFM["Last.fm Scrobble API"]
        AWSPolly["AWS Polly (TTS)"]
        Gemini["Google Gemini API"]
        OpenRouter["OpenRouter API"]
        KickAPI["Kick API"]
        DiscordAPI["Discord API"]
        Culqi["Culqi (card payments)"]
        Riot["Riot / Epic APIs"]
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

    TwitchEventSub -->|WebSocket shards| BGServices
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

## 2. Backend Architecture

### 2.1 Project Structure

The backend follows a layered architecture split across multiple .NET projects within a single solution:

```
Decatron/
+-- Program.cs                          # Composition root (DI, auth, rate limits, pipeline, hubs)
+-- Decatron.Core/                      # Domain layer
|   +-- Interfaces/                     # Service contracts (IAuthService, IBotService, ...)
|   +-- Models/                         # EF Core entities
|   +-- OAuth/                          # OAuthBearerHandler, RequireScopeAttribute, DecatronScopes
|   +-- Hubs/                           # OverlayHub, TranslationHub
|   +-- Settings/                       # POCOs: Jwt, Twitch, Kick, Gacha, AwsPolly, Email, WheelOfLuck, ClipCommand
|   +-- Services/                       # ModerationService, FollowersService, Moderation/
|   +-- Scripting/                      # ScriptParser, ScriptValidator, ScriptExecutor, AST models
|   +-- Functions/, Resolvers/          # Script functions and template variables
|   +-- Converters/, Helpers/, Exceptions/
+-- Decatron.Data/                      # Persistence layer
|   +-- DecatronDbContext.cs            # Fluent API configuration for all entities
|   +-- BotTokenRepository.cs, UserRepository.cs
|   +-- Encryption/                     # Encryption of stored tokens
|   +-- Migrations/                     # Manual SQL migration scripts (Add_*.sql)
+-- Decatron.Controllers/               # Primary API controllers (auth, OAuth, timers, event alerts,
|                                       #   tips, moderation, settings, analytics, supporters,
|                                       #   giveaway/raffle, now playing, Spotify, TTS, Kick, Epic,
|                                       #   Fortnite, game overlays, live translation, song request,
|                                       #   tournaments (Tournament*Controller), wheel (partial
|                                       #   classes), emotes, chat overlay, desktop, brand, design,
|                                       #   admin controllers, public API)
+-- Decatron.Default/                   # Default module: controllers (chat, followers, shoutout, sound
|   |                                   #   alerts, AI config, micro commands, game) and built-in commands
|   +-- Commands/                       # Title, Game, Shoutout, Followage, !ia, Timer (D*), Gacha,
|                                       #   Spirits, Raffle, Wheel commands, ...
+-- Decatron.Custom/                    # Custom commands controller and !crear
+-- Decatron.Scripting/                 # ScriptsController, ScriptingService
+-- Decatron.Discord/                   # Discord bot: slash commands (/live, /level, /top, /shop, /torneo, ...), levels (XP),
|                                       #   welcome images, live alerts, OAuth link, store expiration
+-- Decatron.Services/                  # Application services
|   +-- Auth, OAuth, Permission, TwitchBot, TwitchApi, EventSub (conduit/WebSocket; webhook transport switched off)
|   +-- Command, CommandMessages, CommandTranslation, MessageSender (+ Platforms/MessageSenderRouter)
|   +-- Timer*, EventAlerts, Tips, Giveaway, Raffle, NowPlaying, StreamStatus, Supporters
|   +-- SongRequest/, Tournament/, LiveTranslation/, Moderation/, AI/, Emotes/, ChatOverlay/,
|   |   Pets/, GameData/ (Riot, LoL live), Platforms/Kick/, Desktop/, Finance/, Brand/, Design/,
|   |   BotList/, Accounts/
|   +-- Wheel*, Ruleta, SpeakChat, Tts*, Piper, Polly voices, Coin*, Billing, Invoices, Email
|   +-- *BackgroundService / hosted services (see section 9)
+-- Decatron.Attributes/                # RequirePermission, RequireSystemOwner, TcgAccessExceptionFilter
+-- Decatron.Middleware/                # GlobalExceptionMiddleware, ChannelAccessMiddleware (not registered)
+-- Decatron.Business/                  # Placeholder project (no source files)
+-- ClientApp/                          # React SPA (see Frontend section)
```

### 2.2 Dependency Injection Flow

```mermaid
graph LR
    subgraph "Program.cs -- Service Registration"
        direction TB
        Config["Configuration<br/>JwtSettings, TwitchSettings,<br/>GachaSettings, AwsPollySettings"]
        Infra["Infrastructure<br/>PostgreSQL (Npgsql/EF Core),<br/>Serilog, CORS, Sessions,<br/>SignalR, Swagger, Static Files"]
        Auth["Authentication<br/>JWT Bearer + OAuth2 Bearer<br/>(dual scheme)"]
        Repos["Repositories<br/>IUserRepository, IBotTokenRepository"]
        Services["Application Services<br/>IAuthService, IBotService,<br/>ISettingsService, IOAuthService,<br/>IPermissionService, ILanguageService,<br/>IEventAlertsService, ITtsService,<br/>+ many more concrete services"]
        BG["Background Services (25+)<br/>Token refresh, EventSub, Timers,<br/>Giveaway, WatchTime, NowPlaying,<br/>Tournaments, Spirits, Discord, ..."]
    end

    Config --> Auth
    Config --> Services
    Infra --> Repos
    Repos --> Services
    Services --> BG
```

### 2.3 Request Pipeline

```mermaid
graph LR
    Request["HTTP Request"]
    CORS["CORS Middleware"]
    Session["Session Middleware"]
    Auth["JWT / OAuth2<br/>Authentication"]
    Err["GlobalException<br/>Middleware"]
    Authz["Authorization"]
    Rate["Rate Limiter<br/>(named policies)"]
    WS["WebSockets +<br/>Desktop WS middleware"]
    Routing["Endpoint Routing"]
    Perm["RequirePermission<br/>Attribute Filter"]
    Scope["RequireScope<br/>Attribute Filter"]
    Controller["Controller Action"]
    Service["Application Service"]
    Data["DecatronDbContext /<br/>Repository"]
    PG["PostgreSQL"]

    Request --> CORS --> Session --> Auth --> Err --> Authz --> Rate --> WS --> Routing
    Routing --> Perm --> Controller
    Routing --> Scope --> Controller
    Controller --> Service --> Data --> PG
```

**Key pipeline details:**
- **Dual authentication**: JWT Bearer for dashboard sessions; custom `OAuthBearerHandler` for public API tokens
- **Active channel**: when a user manages another streamer's channel, `ChannelSwitchController` stores the active channel in the session (`ActiveChannelId`). `ActiveChannel.OwnerId` (`Decatron.Attributes/`) resolves it, and `RequirePermission` checks the level **on that channel**, the same one the controller changes. `ChannelAccessMiddleware` exists in `Decatron.Middleware/` but is **not registered** and is not needed
- **RequirePermission**: Three-level hierarchy -- `commands` (1) < `moderation` (2) < `control_total` (3) -- mapped to 14 sections (see 5.3)
- **RequireSystemOwner**: restricts the admin endpoints to system owners (platform admins)
- **RequireScope / RequireAnyScope**: Validates OAuth2 scopes (25 scopes across read/write/action categories)
- **Rate limiting**: named fixed-window policies for public endpoints (`tcg-images`, `tournament-register`, `tournament-embed`, `live-translation-public`, `live-translation-claim`)
- **Desktop WebSocket**: `DesktopWsMiddleware` serves a single multiplexed WebSocket (`/api/desktop/ws`) for the Decatron Desktop companion app

---

## 3. Frontend Architecture

### 3.1 Technology Stack

| Layer | Technology |
|-------|-----------|
| Framework | React 19 with TypeScript, built with Vite 7 |
| Routing | react-router-dom v7 (BrowserRouter) |
| State Management | React Context (Brand, Toast, Permissions, Language) -- no Redux/Zustand |
| HTTP Client | Axios with JWT interceptors (`services/api.ts`) |
| Real-time | @microsoft/signalr |
| Styling | Tailwind CSS |
| Icons | lucide-react |
| i18n | i18next + react-i18next + http-backend (JSON per namespace in `public/locales/{es,en}`), language persisted in the backend |
| UI Components | @headlessui/react |

### 3.2 Component Hierarchy

```mermaid
graph TD
    App["App.tsx<br/>(BrowserRouter)"]
    Brand["BrandProvider"]
    Toast["ToastProvider"]
    Perm["PermissionsProvider"]
    Lang["LanguageProvider"]
    Routes["Routes"]

    App --> Brand --> Toast --> Perm --> Lang --> Routes

    Routes --> Public["Public Routes<br/>(no auth)"]
    Routes --> Overlay["Overlay Routes<br/>(no Layout, for OBS)"]
    Routes --> Protected["Protected Routes<br/>(with Layout)"]

    Public --> Index["/ -- Landing"]
    Public --> Login["/login -- Twitch OAuth"]
    Public --> Supporters["/supporters"]
    Public --> TipDonate["/tip/:channel"]
    Public --> Docs["/docs/* -- Public Docs"]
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

    Protected --> Layout["Layout.tsx<br/>(Sidebar + Nav)"]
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

### 3.3 Routing Structure

All routes are declared in `App.tsx` (about 200 `<Route>` entries). Access control is enforced by the backend (`RequirePermission`, `RequireSystemOwner`); the SPA additionally hides sections the user cannot use through `PermissionsContext`. Routes are grouped as follows:

| Group | Routes | Auth |
|-------|--------|------|
| Landing and legal | `/`, `/login`, `/supporters`, `/terminos`, `/privacidad`, `/devoluciones`, `/libro-reclamaciones`, `/tip/privacy`, `/tip/terms` | No |
| Public docs | `/docs/*` (about, getting started, features, FAQ, API, variables, default/custom/micro/scripting commands, overlays, Song Request, Wheel) | No |
| Public viewer pages | `/tip/:channelName`, `/donate/:channelName`, `/commands/:channelName`, `/sr/:channelName`, `/sr/:channelName/p/:code`, `/torneos/:channelName/:editionSlug` (+ `/mi-panel`), `/embed/torneo/:channelName/:editionSlug/ranking`, `/emotes/global`, `/emotes/:channelName`, `/sprites`, `/sprites/:username`, `/gacha/*`, `/translate` | No |
| OBS overlays (no layout) | `/overlay/{chat, shoutout, soundalerts, timer, giveaway, event-alerts, pets, tips, now-playing, songrequest, speak-chat, gacha, rueda, games, live}`, `/overlay/torneo/:token`, `/demo/game-overlay` | No (the overlay URL carries its own key/token) |
| OAuth consent | `/oauth/authorize` | Session |
| Dashboard | `/dashboard`, `/commands/*`, `/followers`, `/features/*` (timers, giveaways, sound alerts, AI, live translation, LoL coach, Decatron chat, tips, speak chat, moderation hub and its pages, emotes, bot list, torneos), `/overlays/*`, `/credits`, `/analytics`, `/settings`, `/discord/*` | JWT |
| Personal area | `/me`, `/me/account`, `/me/coins`, `/me/billing`, `/me/invoices`, `/me/gacha`, `/me/spirits`, `/me/tcg/*` | JWT |
| Private docs | `/dashboard/docs/*` (module manuals: Song Request, Wheel, commands, variables, overlays, ...) | JWT |
| Developer portal | `/developer`, `/developer/apps/new`, `/developer/apps/:id/edit`, `/developer/docs` | JWT |
| Admin | `/admin/*` (AI, chat, donations, supporters, channels, mods, economy, TCG, email, dev docs, TTS lab and credits, design guide `/admin/estilo`, finance, live translation, AI costs, project analysis, Fortnite, logos, global emotes, brand, game overlay promos, promos overlay `/admin/promo`) | JWT + system owner |

### 3.4 State Management Approach

```mermaid
graph TD
    subgraph "Global State (React Context)"
        PermCtx["PermissionsContext<br/>- hasMinimumLevel(level)<br/>- sections accessible<br/>- isSystemOwner<br/>- cached on first load"]
        LangCtx["LanguageContext<br/>- i18next instance<br/>- backend as source of truth<br/>- localStorage fallback"]
        ToastCtx["ToastProvider<br/>- notification queue<br/>- auto-dismiss"]
    end

    subgraph "Persistent State"
        LS["localStorage<br/>- JWT token<br/>- theme preference<br/>- auto-sync settings"]
        SS["sessionStorage<br/>- Gacha session data"]
    end

    subgraph "Feature State (local useState / useReducer)"
        Hooks["Custom Hooks per module<br/>useTimerConfig, useTimerPersistence,<br/>useGiveawayConfig, useGiveawayState,<br/>useEventAlertsConfig,<br/>useAnalytics, etc."]
    end

    PermCtx --> Hooks
    LangCtx --> Hooks
    LS --> PermCtx
```

---

## 4. Real-time Communication

Real-time communication uses several SignalR hubs plus one raw WebSocket:

| Endpoint | Class | Clients | Join method(s) |
|----------|-------|---------|----------------|
| `/hubs/overlay` | `OverlayHub` (`Decatron.Core/Hubs`) | OBS browser sources and dashboard previews | `JoinChannel(channel)` (group `overlay_{channel}`), `RegisterOverlay`, `SetOverlayVariant`, `LeaveChannel` |
| `/hubs/translation` | `TranslationHub` | Browser extension used by viewers for live translation | `Join(login, lang)`, `Leave()` (one group per channel and language). `Join` applies the channel's access limits (`live_translation_access`, resolved by `TranslationAccessService` with the plan ceilings from `LiveTranslationTierLimits`): paused, language not offered, simultaneous listeners (total and per language), simultaneous active languages, connections per IP, and global limits (attempts per minute per IP, connections per IP across channels, server cap). A refused join returns `{ ok:false, reason }` and the pause button evicts listeners with a `Denied` event. The hub also recognizes who connects (`access_token` in the query): the normal session of decatron.net (Multi-view) or a viewer token from the extension (`ViewerTokenService`, 30 days, signed with a key derived from the session secret so it cannot act as a session; revocable by raising an epoch in `viewer_token_epoch`), exposes `Whoami()` and applies a per-person connection cap (`user_limit`). Channel access levels (everyone, signed in, followers, subscribers, VIPs, moderators or a list, plus allow/block lists) are evaluated by `AccessEvaluator` in `Join`; follower, subscriber, VIP and moderator status comes from Twitch with the streamer's own token (`StreamerRoleService`, cached 10 minutes, permissions validated with `oauth2/validate`) and a failed check denies the join; `TranslationAccessRecheckService` rechecks listeners every 5 minutes and when the streamer saves a change; the token is issued by `POST /api/viewer-token` from the `/extension/login` page. `TranslationAbuseGuard` counts `Join` attempts per channel in 60 s windows: 25 probe rejections or a flood of attempts (60, or the capacity if larger) harden the channel for 30 min, treating the “everyone” level as “signed in” without touching what was saved, and it keeps the 60-minute IP bans the streamer sets. The streamer can set a credit cap per broadcast (`credit_budget_per_session`; `CreditBudgetEvaluator` in `ChannelSession`: warning at 80%, cut at 100% with reason `budget`) and gets a warning when the balance lasts 15 minutes or less. The panel lists listeners (`GET /api/live-translation/access/listeners`, masked IP and opaque id) and removes or blocks them (`POST /api/live-translation/access/kick`). `LiveTranslationOrphanCleaner` closes sessions without an end date on startup (`server_restart`) |
| `/hubs/songrequest` | `SongRequestHub` | Song Request player, overlays, dashboard and public queue | `Watch(channel)`, `RegisterPlayer(channel, key)`, plus player reports (`PlayerIdle`, `PlayerEnded`, `PlayerError`, `PlayerProgress`) |
| `/hubs/playerqueue` | `PlayerQueueHub` (`Decatron.Services/PlayerQueue`) | Player queue panel | `Watch(ownerId)` / `Unwatch(ownerId)` (group `pq_{ownerId}`); event `PlayerQueueChanged` without data, the panel reloads with its session |
| `/hubs/multiview` | `MultiviewChatHub` (`Decatron.Services/Multiview`) | Public Multi-view page (`/multi`), anonymous and read-only | `Follow(keys, present)` with up to 12 keys such as `twitch:channel` or `kick:channel`; receives `History`, `Message` and `Deleted`. Logged-in users (JWT in the `access_token` query) can also call `Me()`, `Moderate(request)` (delete, timeout, ban, unban through `MultiviewModerationService`, only for moderators and owners; the role comes from Twitch `USERSTATE` or Kick's channel-user endpoint and arrives as the `Role` event) and `Send(key, text, replyTo)`, which writes as the user with their own Twitch (`user:write:chat`) or Kick (`chat:write`) token, and with `present` get a Twitch IRC presence connection (`TwitchPresenceService`) so they show in the channel's connected list. `MultiviewChatService` reads Twitch chat anonymously over IRC and Kick chat through its public Pusher socket (not the official API), and maps each message to the on-screen chat format |
| `/api/desktop/ws` | `DesktopWsMiddleware` (raw WebSocket) | Decatron Desktop companion app, one connection multiplexed by channel (`IDesktopChannel` per module) | Linked with a code from the dashboard |

### Live translation pipeline

Live translation turns the streamer's microphone into dubbed speech per viewer language. The path of one session:

1. **Capture.** Decatron Desktop sends 16 kHz mono PCM over the `translation` channel of `/api/desktop/ws` (`TranslationDesktopChannel`). `LiveTranslationSessionManager` holds one `ChannelSession` per channel; a new app replaces the previous session (end reason `replaced`).
2. **Speech to text.** The session streams the audio to Deepgram (`SttModel`, `nova-3` by default) in the streamer's source language.
3. **Translation.** Each finished phrase is translated by `LiveTranslator` through OpenRouter, falling back to Gemini when OpenRouter fails. A phrase that waited longer than `MaxStaleSeconds` is dropped instead of translated.
4. **Text to speech.** One pipeline per target language is created only while viewers listen to it and shut down after `IdleLanguageStopSeconds` without listeners. Engines: Piper (standard, local), Deepgram Aura and Fish Audio (premium).
5. **Delivery.** The viewer extension joins `/hubs/translation` with `Join(login, lang)` and receives `Status`, `SegmentStart`, `SegmentChunk` and `SegmentEnd` (plus `SegmentDropped` and `EngineFallback`). `GET /api/live-translation/public/{login}` gives it the languages, the suggested background volume and the `ClientTuning` values.

Credits are charged in three places: audio seconds (`SttCreditsPerSecond` converted by the `live_stt` rate), each translation call (through `AiCreditGate`) and the synthesized characters. Piper draws from the separate standard quota; a premium engine without credits falls back to Piper, and a session without any credits ends with the reason `no_credits`. Rates live in `credit_rates` and are edited from Finance. A session ends with one of the reasons `stopped_by_user`, `disconnected`, `no_credits`, `timeout` (no audio for `IngestTimeoutSeconds`), `error`, `admin`, `replaced`, `restarted` or `server`, stored in `live_translation_sessions`.

### Discord bot

`Decatron.Discord` runs one bot connection (`DiscordBotService`, DSharpPlus) and the REST controllers of the dashboard (`/api/discord/*`, nearly all behind `settings` at `control_total`).

- **Linking.** `GET /api/discord/auth` builds the OAuth2 invite (`identify guilds bot applications.commands`, permission `8`). The callback arrives without the dashboard session, so the flow travels in a server-side `state`; it checks with Discord that the person owns or administers the guild and returns a one-time code that the same user confirms with `POST /api/discord/link/complete`. Each link is a `discord_guild_configs` row per channel and guild (Twitch is optional). The first active link is the primary channel: it is the default for the commands and the only one that can change welcome and levels (`RequireLinkedGuild`). When it unlinks, the oldest active link takes over.
- **Server view.** `/discord/server` (`DiscordServerController`, `/api/discord/server/*`) shows the channels, roles, members and bot permissions of a linked guild. `DiscordServerAccess` decides who can open it: the guild owner on Discord always; anyone else needs `control_total` on the active channel and to be an administrator of the guild on Discord, looked up with the bot at request time (read fresh for changes). `DiscordGuildReader` reads the REST API with the bot token and keeps short in-memory copies (30 seconds; members and role counts 2 minutes; up to 10,000 members). The only write outside the designer is `PUT /api/discord/server/{guildId}/primary`, where the guild owner chooses the primary channel; it changes nothing on Discord.
- **Server designer.** The “Design” tab edits a draft of the guild in `discord_server_drafts` (one row per tenant and guild: the structure when it was started, the wanted design and a revision). `DiscordServerDraftController` (`/api/discord/server/{guildId}/draft`) starts, saves and discards it; saving with an old revision answers 409 so nobody overwrites someone else's work. `ServerDesignRules` validates every save on the server: nothing that exists may be missing (deleting means marking the item with `delete`, so an omission never deletes), what may be marked, role hierarchy of the bot and of the person, integration roles, Discord limits and Community-only channel types. Templates and “start from scratch” live in the front end (`design/templates.ts`): they only change the draft, which is validated on save like any other change. The draft itself never writes to Discord.
- **Your own templates.** `DiscordTemplatesController` keeps them in `discord_design_templates`: they belong to the person (all their linked accounts), not to a guild. `POST /api/discord/server/{guildId}/templates` receives only the keys of the chosen items; `DesignTemplates.Extract` reads the content from the saved draft or from the guild and stores it without Discord ids, people, integration roles or the general permissions of @everyone. They are private unless they have a `link_code` (`/discord/server?template=…`), which can be changed or removed. `GET …/templates/preview` returns what a template would add to the draft (`DesignTemplates.For`): it reuses roles with the same name, removes administrator from other people's templates, lists the sensitive permissions and checks the result with `ServerDesignRules`. How many can be saved depends on the plan (`DesignTemplateTierLimits`).
- **Template gallery.** The gallery only shows reviewed copies in `discord_template_publications` (at most one per template and status: `pending`, `approved`, `rejected`, `removed`). `DiscordTemplateGalleryController` lists them, submits or withdraws a template, counts one use per person (`discord_template_uses`) and takes reports (`discord_template_reports`). Changing a template that is published or under review creates a new pending copy (`TemplateGalleryNotifier`), and the approved one stays until the system owner decides in `/admin/plantillas-discord` (`DiscordTemplateReviewController`). A review applies to the exact copy that was seen; if the author changed it, it answers 409.
- **Create with AI.** `DiscordServerAiController` (`/api/discord/server/{guildId}/draft/ai`) asks OpenRouter for a proposal of categories, channels and roles and returns it without saving it; the front end shows it and adds it to the draft if the person accepts. The model is `discord_design_model` (changed in `/admin/ai-costs`) and it uses the general fallback models. The AI receives the person's text and the names of channels and roles. `DesignProposal` converts the answer: the AI only picks names, types and one of three access levels, and the code sets the permissions, so it cannot grant administrator. The result goes through `ServerDesignRules` together with the draft before charging (`AiCallContext.Accept`): if it is not usable, the cost is logged and the platform absorbs it. Whoever asks pays, not the channel owner, and their plan sets the size (`DesignAiTierLimits`). `DesignAiGuard` allows one request at a time per person and pauses after five unusable answers in an hour.
- **Applying a design.** `DiscordServerApplyController` reviews a draft (exact steps and warnings), brings in what changed on Discord since it was started (`ServerDesignMerge`, a three-way merge that reports clashes) and starts an application, always for the exact revision that was reviewed and only if the server still matches the draft's starting point. Each application is a row in `discord_server_applies` (copy of the server before, design, steps, ids already created), one running per guild. `DiscordServerApplyWorker` runs it in the background, checks the person's access again, saves after every step and resumes after a restart; an uncertain creation is looked up on the server before repeating it. Deletions are the last steps (channels, categories, roles) and only run if every step before them succeeded; repeating one that already happened has no effect. An application that deletes something requires the server name in `confirm`, and the review warns about anything used by welcome messages, alerts, levels or the XP store. At the end the server is read again: what is missing stays in the draft.
- **Member actions.** `DiscordMemberActionsController` (`/api/discord/server/{guildId}/members/actions`) gives or removes a role, changes a nickname, times out, kicks, bans or lifts a timeout or ban for up to 50 people, keeps the history and undoes role changes, timeouts and bans. Kicking or banning several people requires sending how many they are; `GET /api/discord/server/{guildId}/bans` lists the banned people. `discord_member_logs` holds the optional log channel of each guild (`members/actions/log`): one message per action, posted after it is closed; a failure to post is noted in the history and does not affect the action. Each request is a row in `discord_member_actions` with the result per person, one running per guild. `DiscordMemberActionWorker` does it in the background: it checks the access of the person who asked again, rereads each member on Discord and applies `DiscordMemberRules` (never the owner, bots, the person's own accounts or anyone with a role equal to or above the person's or the bot's; administrator and integration roles cannot be given), saves after each person and resumes after a restart. Every write leaves the same result if repeated, so it can be retried.
- **Slash commands.** They are top-level commands (`/live`, `/timer`, `/stats`, `/followage`, `/song`, `/level`, `/top`, `/achievements`, `/shop`, `/spirits`, `/spirit`, `/xp`, `/torneo`), registered per guild with a bulk `PUT` when the bot joins a guild and on every start. `/xp` requires the Manage Server permission.
- **Live alerts.** The `stream.online` EventSub handler calls `LiveAlertHandler`, which posts the message (modes `instant`, `wait`, `instant_update`), tracks it, and `DiscordAlertPollingService` (every minute, each alert at its own interval of at least 10 minutes) edits it and applies the end-of-stream action (`summary`, `none`, `delete`). A 5-minute cooldown applies per channel.
- **Welcome.** `WelcomeHandler` listens to member join and leave and sends an image (editor export, then `WelcomeImageGenerator`, then a plain embed); it can also assign a role and send a DM.
- **XP.** `MessageXpHandler` and `XpService` award message XP (cooldown, hourly cap, boosts, live bonus), keep a per-server level (`100 x level^2 x difficulty` XP per level) and a global level, and feed `AchievementService`, `SeasonalService` (monthly ranking), `XpRoleService` (cumulative level roles) and the store (`StoreExpirationService` revokes timed roles and channel access every 2 minutes).

Most overlay traffic goes through the overlay hub:

```mermaid
graph TD
    subgraph Backend Services
        TimerBG["TimerBackgroundService<br/>(tick every 1s)"]
        TimerEvent["TimerEventService<br/>(bits, subs, raids, ...)"]
        EventAlerts["EventAlertsService"]
        NowPlaying["NowPlayingBGService<br/>(poll every 3s)"]
        Giveaway["GiveawayService"]
        Tips["TipsService"]
        Shoutout["ShoutoutCommand"]
        SoundAlerts["SoundAlertTriggerService"]
        Others["Wheel, Pets, Game overlays,<br/>Gacha, Chat overlay, ..."]
    end

    ONS["OverlayNotificationService<br/>(IHubContext)"]

    subgraph "SignalR Hub (/hubs/overlay)"
        Hub["OverlayHub"]
        Groups["Channel Groups<br/>overlay_{channel}"]
    end

    OBS["OBS Browser Sources<br/>(one page per overlay)"]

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

**SignalR Events (Server to Client):**

| Event | Source | Payload |
|-------|--------|---------|
| `TimerTick` | TimerBackgroundService | remaining seconds, state |
| `StartTimer` / `PauseTimer` / `ResumeTimer` / `ResetTimer` / `StopTimer` | OverlayNotificationService | timer state |
| `AddTime` | TimerEventService | seconds added, reason |
| `TimerEventAlert` | TimerEventService | event type, username, amount, media |
| `ShowEventAlert` | EventAlertsService | event type, tier, media, TTS URLs |
| `EventAlertsConfigChanged` | EventAlertsController | -- |
| `ShowShoutout` | ShoutoutCommand | user data, clip URL, config |
| `ShowSoundAlert` | SoundAlertTriggerService | reward data, media file, config |
| `ShowTipAlert` | TipsService | donor, amount, message, media |
| `NowPlayingUpdate` / `NowPlayingStopped` | NowPlayingBackgroundService | track info, album art, progress |
| `GiveawayParticipantJoined` | GiveawayService | participant info |
| `TimerStateUpdate`, `TimerCommandExecuted`, `HappyHourStarted` / `HappyHourEnded` | OverlayNotificationService, `HappyHourWatcherService` | timer state, command, happy hour window |
| `WheelSpin`, `WheelRaffleJoin`, `WheelConfigChanged` | OverlayNotificationService | spin result, participant, config |
| `GachaPull` | OverlayNotificationService | pull result |
| `PetEvent`, `PetConfigChanged` | PetService | pet event, config |
| `GameOverlayState`, `GameOverlayConfigChanged`, `LiveMatchState`, `LiveOverlayConfigChanged` | GameDataPollingService, GameOverlayConfigService, LiveOverlayService, LiveOverlaysController | match state, config |
| `ChatMessage` | ChatOverlayService | chat line with badges and emotes |
| `RefreshOverlay`, `ConfigurationChanged` | multiple controllers | -- |

---

## 5. Authentication Flow

### 5.1 Twitch OAuth Login (User Sessions)

```mermaid
sequenceDiagram
    actor User
    participant Frontend as React SPA
    participant Backend as ASP.NET Core
    participant Twitch as Twitch OAuth

    User->>Frontend: Click "Login with Twitch"
    Frontend->>Backend: GET /api/auth/login?redirect=/dashboard
    Backend->>Backend: Generate signed state (HMAC, carries the redirect)
    Backend-->>Twitch: Redirect to authorize URL<br/>(client_id, scopes, state)
    Twitch-->>User: Twitch login page
    User->>Twitch: Approve scopes
    Twitch-->>Backend: GET /api/auth/callback?code=...&state=...
    Backend->>Twitch: POST /oauth2/token<br/>(exchange code for tokens)
    Twitch-->>Backend: access_token + refresh_token
    Backend->>Backend: Upsert user in PostgreSQL
    Backend->>Backend: Generate JWT (HS256)<br/>Claims: NameIdentifier, Name, GivenName,<br/>AuthProvider, TwitchId, KickId, DiscordId,<br/>ProfileImage, Email
    Backend->>Backend: Ensure EventSub subscriptions in parallel<br/>(chat, channel points, follows, bits, subs, gift subs,<br/>raids, hype train, channel update)<br/>through the conduit (webhook transport is switched off)
    Backend->>Backend: Connect bot to channel (IRC)
    Backend->>Backend: Keep the JWT in memory for 60 s behind a one-time code
    Backend-->>Frontend: Redirect to /login?code=ONE_TIME_CODE
    Frontend->>Backend: POST /api/auth/exchange (code)
    Backend-->>Frontend: { token: JWT }
    Frontend->>Frontend: Store JWT in localStorage
    Frontend->>Backend: All subsequent requests with<br/>Authorization: Bearer JWT
```

### 5.2 Public OAuth2 API (Third-Party Apps)

```mermaid
sequenceDiagram
    actor Dev as Developer
    participant App as Third-Party App
    participant Frontend as Decatron Frontend
    participant Backend as Decatron Backend
    participant DB as PostgreSQL

    Dev->>Backend: POST /api/developer/apps<br/>(name, redirect_uri, scopes)
    Backend-->>Dev: client_id + client_secret (shown once)

    Note over App,Backend: Authorization Code Flow (with PKCE)

    App->>Backend: GET /api/oauth/authorize<br/>?client_id&redirect_uri&scope&state&code_challenge
    Backend-->>Frontend: Return app info + requested scopes
    Frontend-->>App: User approves scopes
    App->>Backend: POST /api/oauth/authorize<br/>(user approves, generates auth code)
    Backend-->>App: Redirect with ?code=...&state=...
    App->>Backend: POST /api/oauth/token<br/>(code, client_id, client_secret, code_verifier)
    Backend->>DB: Validate code, create opaque access_token + refresh_token
    Backend-->>App: access_token, refresh_token, expires_in, scope

    App->>Backend: GET /api/oauth/userinfo<br/>Authorization: Bearer ACCESS_TOKEN
    Backend->>DB: Validate token via OAuthBearerHandler
    Backend-->>App: User profile data
```

**OAuth2 Scopes (25 total in 3 categories, defined in `DecatronScopes.cs`):**

| Category | Scopes |
|----------|--------|
| Read (10) | `read:profile`, `read:timer`, `read:commands`, `read:alerts`, `read:giveaways`, `read:goals`, `read:analytics`, `read:sounds`, `read:games`, `read:stream` |
| Write (6) | `write:timer`, `write:commands`, `write:alerts`, `write:giveaways`, `write:goals`, `write:sounds` |
| Action (10) | `action:timer`, `action:alerts`, `action:chat`, `action:giveaway`, `action:goals`, `action:sounds`, `action:category`, `action:title`, `action:marker`, `action:series` |

`action:chat` (sending messages to the chat) is the only scope flagged as requiring app verification (`VerificationRequiredScopes`).

### 5.3 Permission Hierarchy

The channel owner always has `control_total`. Other users receive a level per channel (`user_channel_permissions`). `PermissionService` maps 14 sections to the minimum level required:

```mermaid
graph BT
    CMD["commands (1)<br/>sections: commands, microcommands,<br/>title, game"]
    MOD["moderation (2)<br/>sections: overlays, timers, raffles,<br/>giveaways, loyalty, chatfilters, moderation"]
    CTL["control_total (3)<br/>sections: user_management,<br/>settings, spirits"]

    CMD --> MOD --> CTL
```

Chat moderation (banned words, links, spam, raids, panic mode) has its own rules for who counts as streamer, moderator or Lead Moderator in `ModerationPermissions`; a user with `control_total` on the channel counts as the streamer there. Admin endpoints use `RequireSystemOwner`.

---

## 6. Database Schema

PostgreSQL with more than 240 tables (EF Core entities plus tables created by the SQL scripts in `Decatron.Data/Migrations/`). Below is an ER diagram of the core tables, generated from the production schema (primary keys, foreign keys and up to eight columns per table; the real tables have more columns).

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

**Notable schema characteristics:**
- Configuration tables store complex settings as JSONB blobs (`config_json`, `events_config`, `display_config`)
- Some older tables identify the channel by `username` (string) as well as by `user_id` -- for example `shoutout_configs`, `sound_alert_configs` and `sound_alert_files`
- A few tables are accessed with raw Npgsql instead of EF Core entities (for example `supporters_page_config` and `user_subscription_tiers`)
- Manual SQL migrations (not EF Core Migrations): scripts in `Decatron.Data/Migrations/`, applied by hand before the backend is restarted
- snake_case column naming convention via Fluent API

---

## 7. Module Map

Modules 01-21 come from the original codebase audit; later modules are appended below it. Line counts were removed because they go stale quickly. The Key Backend / Frontend Files columns list entry points, not every file.

| # | Module | Description | Key Backend Files | Key Frontend Files |
|---|--------|-------------|-------------------|-------------------|
| 01 | **Core / Configuration** | Application entry point, DI composition, settings POCOs, service interfaces, EF entity models, middleware | `Program.cs`, `Decatron.Core/*`, `GlobalExceptionMiddleware.cs` | -- |
| 02 | **Authentication & OAuth** | Twitch, Kick and Discord login, JWT issuance, public OAuth2 API (PKCE), Gacha auth, permissions | `AuthController`, `OAuthController`, `DeveloperController`, `GachaAuthController`, `AuthService`, `OAuthService`, `PermissionService` | `Login.tsx`, `OAuthAuthorizePage.tsx`, `DeveloperPortal.tsx` |
| 03 | **Bot / Chat** | Twitch IRC bot, command engine (built-in + custom + scripted), AI chat conversations, moderation integration | `TwitchBotService`, `CommandService`, `MessageSenderService`, `ChatController`, `ChatAdminController`, `CustomCommandsController` | -- |
| 04 | **Twitch API / EventSub** | Helix API wrapper, EventSub (conduit with WebSocket shards; the old webhook endpoint answers 200 and processes nothing), token refresh services, channel switching | `TwitchWebhookController`, `EventSubService`, `TwitchApiService`, `*TokenRefresh*` | -- |
| 05 | **Timer Extension** | Extensible stream timer (subathon-style), message timers, events, schedules, happy hours, backups, templates, media, overlay | `TimerExtensionController`, `TimerEventService`, `TimerBackgroundService`, `TimerService` | `TimerOverlay.tsx`, `TimerConfig.tsx`, 23+ tab/hook files |
| 06 | **Event Alerts** | Visual/audio alerts for Twitch events (follow, bits, sub, raid, hype train), tier system, variants, TTS, overlay editor | `EventAlertsController`, `EventAlertsService`, `FollowAlertController` | `EventAlertsOverlay.tsx`, `EventAlertsConfig.tsx`, 20+ extension files |
| 07 | **Sound Alerts** | Sound library and board: requests with channel points, chat command, tips and Twitch extension on Twitch and Kick, queue moderation, public page, ranking, statistics and OBS overlays. See [SOUND_LIBRARY.md](SOUND_LIBRARY.md) | `SoundAlertsController`, `SoundLibraryController`, `SoundBoardController`, `PublicSoundsController`, `SoundTakedownController`, `Decatron.Services/SoundLibrary/*` | `SoundAlertsGate.tsx`, `sound-library-draft/`, `SoundAlerts.tsx`, `SoundAlertsOverlay.tsx`, `SoundOverlayPage.tsx` |
| 08 | **Tips / Donations** | PayPal and Mercado Pago integration (`MercadoPagoController`, `MercadoPagoService`, `MercadoPagoCheckoutService`), donation page, tip alerts (basic/timer mode), overlay, statistics | `TipsController`, `TipsService` | `TipsConfig.tsx`, `TipsDonate.tsx`, `TipsOverlay.tsx`, `TipsOverlayEditor.tsx` |
| 09 | **Supporters** | Subscription tiers (Supporter/Premium/Patrocinador/Founder), PayPal checkout, discount codes, admin panel | `SupportersController`, `SupportersService` | `SupportersConfig.tsx`, `SupportersPublic.tsx` |
| 10 | **Giveaway / Raffle** | Weighted giveaways with anti-cheat, timer integration, raffle system, background monitoring | `GiveawayController`, `GiveawayService`, `GiveawayBackgroundService`, `RaffleController`, `RaffleService` | 14 frontend files (types, hooks, tabs) |
| 12 | **Shoutout** | Visual shoutout overlay with clip download (yt-dlp), automatic shoutouts, permissions | `ShoutoutController`, `ClipDownloadService` | `ShoutoutConfig.tsx`, `ShoutoutOverlay.tsx` |
| 13 | **Now Playing** | Spotify and Last.fm integration, background polling every 3 seconds, Spotify slot system (the plan only orders the waiting list), overlay editor | `NowPlayingController`, `SpotifyController`, `NowPlayingService`, `NowPlayingBackgroundService`, `StreamStatusService` | `NowPlayingConfig.tsx`, `now-playing-extension/`, `NowPlayingOverlay.tsx` |
| 15 | **Followers / Analytics** | Twitch and Kick followers (each follow is saved live, with a `platform` column; Kick has no follower list or unfollow events), hourly server sync against Twitch's list through a pure planner (renames by id, no unfollow detection on an incomplete, empty or suspicious list), last-sync status per channel, unfollow detection, analytics dashboard (6 tabs), watch time tracking, chat activity | `FollowersController`, `FollowersService`, `FollowersSyncService`, `FollowersAutoSyncBackgroundService`, `FollowersSyncPlanner`, `KickFollowRecorder`, `AnalyticsController`, `WatchtimeTickService`, `WatchtimeRanking`, `PublicWatchtimeController`, `ChatActivityService` | `Followers.tsx` + `followers-extension/` (Guide, Followers, Sync, Summary panel), `Analytics.tsx` + 6 tabs |
| 16 | **Scripting** | Custom DSL (set/when/send), parser, validator, executor, micro commands, game search/cache | `ScriptsController`, `ScriptingService`, `ScriptParser`, `ScriptExecutor`, `MicroCommandsController`, `GameSearchService`, `GameCacheUpdateService` | `ScriptingEditor.tsx`, `ScriptingList.tsx`, `MicroCommands.tsx`, `CustomCommands.tsx`, `DefaultCommands.tsx` |
| 17 | **Decatron AI** | AI chat via Google Gemini / OpenRouter with fallback, `!ia` command, per-channel config, admin panel | `DecatronAIController`, `DecatronAIAdminController`, `GeminiService`, `OpenRouterService`, `AIProviderService`, `DecatronAICommand` | `DecatronAIConfig.tsx`, `DecatronAIAdmin.tsx`, `AIDoc.tsx` |
| 18 | **Settings** | Bot settings, user management, language preferences, TTS generation (AWS Polly), user permissions | `SettingsController`, `SettingsService`, `LanguageController`, `TtsController`, `TtsService` | -- |
| 19 | **SignalR / Overlays** | Real-time hubs (overlay, translation, song request), overlay notification service | `OverlayHub.cs`, `TranslationHub.cs`, `SongRequestHub.cs`, `OverlayNotificationService.cs` | -- |
| 20 | **Database** | EF Core DbContext (200+ DbSets), repositories, token encryption, manual SQL migrations | `DecatronDbContext.cs`, `BotTokenRepository.cs`, `UserRepository.cs`, `Encryption/`, `Migrations/*.sql` | -- |
| 21 | **Frontend Shared** | Router, API service, contexts, hooks, Layout, overlays, docs, developer portal, Gacha pages | `App.tsx`, `api.ts`, `PermissionsContext.tsx`, `Layout.tsx`, shared components, overlay pages | All shared frontend |
| 22 | **Song Request** | Chat-driven song queue on Twitch and Kick: link/search resolvers (YouTube, SoundCloud; Spotify, Apple Music and Deezer links are matched on YouTube), request modes, filters, blacklists, review inbox, collaborative playlists with voting, listening stats, per-tier limits, public queue and playlist pages, OBS player overlay | `SongRequestController`, `Decatron.Services/SongRequest/*` (`SongResolverService`, `SongRequestChatHandler`, `SongRequestService`, `SongRequestLibraryService`, `SongRequestHub`, `SongRequestTierLimits`), Decatron Desktop channels `SongImportDesktopChannel` and `DownloadsDesktopChannel` | `SongRequestConfig.tsx`, `song-request-extension/`, `SongRequestOverlay.tsx`, `SongRequestPublicPage.tsx`, `SongRequestPlaylistPage.tsx` |
| 23 | **Wheel and Raffle** | Prize wheels and raffle wheels: weighted segments with stock, prize delivery (free spins, gacha pulls, timer time, timeout, sound alerts, manual messages) with a pending-deliveries queue, credit wallets per channel fed by bits, gifted subs, donations, channel points and deca coins, anti-farming caps and spin rules, raffles with tickets, requirements and weights, spin history and statistics, per-tier limits, public overlay. Includes the separate `!ruleta` timeout mini-game | `WheelController` (partial classes: Segments, Spins, Deliveries, History, Messages, Overlay, Raffle, Credits), `WheelService` (+ Delivery, Rules, Spins), `WheelWalletService`, `WheelRaffleService`, `Decatron.Default/Commands/WheelCommands.cs`, `RuletaCommand`, `RuletaController`, `RuletaBackgroundService` | `WheelConfig.tsx`, `features/wheel/`, `WheelOverlay.tsx`, `commands/RuletaConfig.tsx` |
| 24 | **Tournaments** | Tournament editions with brackets, registration, teams, prizes, sponsors, rules, win conditions, Riot-based and Fortnite-based formats, public pages, embeddable ranking, overlay | `Tournament*Controller` (admin, public, embed, me, overlay, Fortnite, BlueShell...), `Decatron.Services/Tournament/*`, `TournamentRiotPollingService`, Discord `TournamentSlashCommands` | `features/tournament-extension/`, `tournament-public/`, `TournamentPublicPage.tsx`, `TournamentOverlayPage.tsx`, `TournamentEmbedRankingPage.tsx` |
| 25 | **Live Translation** | Real-time speech-to-text, translation and text-to-speech of a stream for viewers, driven by the Desktop app and consumed by a browser extension | `LiveTranslationController`, `Decatron.Services/LiveTranslation/*`, `TranslationHub`, `TranslationDesktopChannel` | `LiveTranslationConfig.tsx`, `TranslatePublic.tsx`, `admin/LiveTranslationAdmin.tsx` |
| 26 | **Decatron Desktop** | Single multiplexed WebSocket for the desktop companion app; device linking by code | `DesktopController`, `DesktopWsMiddleware`, `DesktopDeviceService`, `DesktopConnectionRegistry`, `IDesktopChannel` implementations (translation, song import, downloads) | `settings/DesktopAppSettings.tsx` |
| 27 | **Kick platform** | Kick login, webhooks, API access and chat sending, so several modules work on both platforms. Event subscriptions: `KickEventSubscriptionService` keeps every linked channel subscribed (at startup and every 6 hours, and at Kick login) to follows, new/renewed/gifted subs, Kicks, stream status, chat and reward redemptions; the webhook translates the alert events with `KickEventTranslator` (Core) into a common `PlatformEvent`, drops repeated deliveries with `PlatformEventDeduper` and sends them to Event Alerts through `KickAlertDispatcher` (Timer and the other consumers are not connected yet). Settings → Account shows a notice with a retry button (`GET /api/auth/kick/events-status`, `POST /api/auth/kick/events-retry`) only when a subscription is missing | `KickAuthController`, `KickWebhookController`, `Decatron.Services/Platforms/Kick/*`, `MessageSenderRouter`, `KickTokenRefreshService` | -- |
| 28 | **Discord bot** | Slash commands, XP levels and rank cards, welcome images, live-stream alerts, account linking | `Decatron.Discord/*` (`DiscordBotService`, `DecatronSlashCommands`, `Discord*Controller`, `Services/Xp*`) | `pages/discord/`, `settings/DiscordIntegration.tsx` |
| 29 | **Moderation (chat)** | Banned words, links, spam and raid filters, strikes, permits, panic mode, action history, Twitch and Kick | `ModerationController`, `Decatron.Services/Moderation/*` (`ChatModerator`, `PanicModeService`), `Decatron.Services/Commands/*` (nuke, permit, panic, strikes) | `features/moderation/`, `ModerationHub.tsx` |
| 30 | **Fortnite / Spirits** | Fortnite account linking through Epic, spirit collection and notifications, public gallery. The current season (the default for `!spirits`, `/me/spirits` and `/sprites`) is chosen in `/admin/fortnite` and stored in the single-row global table `fortnite_settings`; `Fortnite:CurrentSeason` in `appsettings.json` is only the fallback | `FortniteController`, `AdminFortniteController`, `EpicAuthController`, `FortniteService`, `SpiritNotifySweepBackgroundService`, `SpiritsCommand` | `me/MySpiritCollection.tsx`, `SpiritCollection.tsx`, `SpritesGallery.tsx`, `settings/EpicAccountsSettings.tsx` |
| 31 | **Chat overlay and emotes** | Chat overlay for OBS with badges and emotes, channel emotes and platform-wide global emotes, public emote pages | `ChatOverlayController`, `ChannelEmotesController`, `GlobalEmotesController`, `PublicEmotesController`, `Decatron.Services/ChatOverlay/*`, `Decatron.Services/Emotes/*` | `ChatOverlay.tsx`, `features/ChatOverlayConfig.tsx`, `features/ChannelEmotes.tsx`, `ChannelEmotesPublic.tsx`, `GlobalEmotesPublic.tsx` |
| 32 | **Speak Chat / TTS** | Chat messages and channel point redemptions read aloud (filters, voice generation, overlay delivery), TTS voices (standard, Polly and Fish Audio character voices) and credits, one voice at a time per channel | `SpeakChatController`, `SpeakChatService`, `TtsVoicesController`, `TtsCredits*Controller`, `TtsCreditService`, `PiperTtsService`, `PollyVoiceCatalogService`, `FishTtsClient`, `FishVoicesController`, `FishVoicesAdminController`, `FishVoiceHealthService`, `ChannelAudioGate` | `features/SpeakChat.tsx`, `SpeakChatOverlay.tsx`, `features/fishVoices.ts`, `admin/FishVoicesAdmin.tsx` |
| 33 | **Credits and payments** | Unified credit balance for paid features (AI, TTS), credit packages, card payments (Culqi), invoices, billing profiles, DeCa coins | `CreditPurchaseController`, `CoinController`, `AiCreditGate`, `CoinService`, `BillingProfileService`, `SupporterInvoiceService` | `Credits.tsx`, `me/MeCoins.tsx`, `me/MeBilling.tsx`, `me/MeInvoices.tsx` |
| 34 | **Game overlays and Riot** | In-game data overlays (match state, live match), game accounts, promos, LoL coach | `GameOverlaysController`, `LiveOverlaysController`, `RiotAccountController`, `GameAccountsController`, `LolCoachController`, `Decatron.Services/GameData/*` | `features/game-overlays/`, `features/live-overlay/`, `GameOverlay.tsx`, `LiveOverlay.tsx`, `features/LolCoachConfig.tsx` |
| 35 | **Pets** | Pet shown on the channel overlay; channel events (alerts, chat, commands) trigger its reactions | `PetsController`, `Decatron.Services/Pets/*` | `features/pets/`, `PetsOverlay.tsx` |
| 36 | **Gacha / TCG** | Gacha pulls and collections for viewers, and trading cards (TCG) | `GachaController`, `GachaPublicController`, `GachaViewerController`, `TcgController`, `GachaService`, `TcgCardsService` | `gacha/`, `me/tcg/`, `GachaOverlay.tsx` |
| 37 | **Bot list** | Global catalog of known bots (kept by the platform owner) with per-channel changes, used to recognise bots in chat | `BotListController`, `BotListService` | `features/BotList.tsx` |
| 38 | **Brand and design system** | Logo management and the live-editable design tokens used by the dashboard and public site | `BrandController`, `DesignController`, `BrandService`, `DesignService` | `src/brand/`, `src/design/`, `components/ds/` |
| 39 | **Platform administration** | Admin-only controllers and pages (users, mods, AI costs, finance, e-mail, dev docs, project analysis). Documented here at architecture level only | `Admin*Controller`, `FinanceAdminController`, `EmailAdminController`, `DevDocsController`, `ProjectAnalysisController`, all protected by `RequireSystemOwner` | `pages/admin/*` |
| 40 | **Clip command** | `!clip` creates a clip of the live stream from chat (Twitch only; Kick has no public endpoint for it). Per-channel settings: minimum rank, blocked users, channel and per-user cooldowns, per-stream limit, duration and title rules, aliases, 22 editable messages in Spanish and English. The clip is created with the streamer's token and confirmed against Get Clips (up to 60 s). History of every attempt with a daily cleanup by retention days; optional download to the platform archive that pauses when free disk space drops below a threshold. Admin summary and monthly download cap | `ClipCommandService` (also the chat entry point `TryHandleAsync`, step 1f of `CommandService`), `ClipHistoryCleanupService`, `ClipCommandController`, `ClipCommandAdminController`, `TwitchApiService` (`CreateClipAsync`, `GetClipByIdAsync`, `IsFollowerAsync`), `ClipArgsParser`, `ClipMessages`, `ClipCommandSettings` | `commands/ClipCommandConfig.tsx`, `commands/clip/`, `admin/ClipCommandAdmin.tsx` |
| 41 | **Discord server template** | Admin-only tool that previews and loads a JSON template of the Decatron community server (roles, categories, channels, per-channel permissions, forum tags, starter messages, AutoMod rules). Stable keys are bound to Discord ids (`discord_template_bindings`), so loading again never duplicates, even after a rename. It only creates and fills in: the REST client has no delete operation, existing objects with the same name are linked without being modified, and anything that cannot be done (missing bot permissions, Community not enabled, Onboarding, rules screening) is listed as blocked or as a manual step. Forums, stages and announcement channels need Community, which needs the bot to be Administrator. A load only runs if its plan hash matches the preview and the server name is typed | `ServerTemplate`, `ServerTemplatePlanner` (preview), `ServerTemplateApplier`, `ServerTemplateService` (jobs), `DiscordRest`, `DiscordPermissionBits`, `DiscordServerAdminController`, `Resources/discord-templates/decatron-community.json` | `admin/DiscordServerAdmin.tsx` |
| 42 | **Multi-tenant platform** | Isolated spaces at `slug.decatron.top`: per-tenant credentials, plans and limits, buyer account with e-mail sign-up, transparency of permissions and plan, optional two-step verification. See [PLATFORM.md](PLATFORM.md) | `TenantMiddleware`, `PlatformSignupController`, `BuyerTenantController`, `BuyerMfaController`, `PlatformTenantInfoController`, `Decatron.Services/Tenancy/*` | `pages/platform/*`, `platform/` |
| 43 | **Promos overlay** | Optional OBS overlay with promotion pieces (bot-made, streamer cards later, third-party reserved). Phase 1 is the owner's catalog only: pieces, templates, zones and viewer-care limits in global tables `promo_pieces`, `promo_templates`, `promo_zones` and `promo_settings` (no `tenant_id`). A template is a visual design saved as JSON (a canvas plus a free list of shape, image, icon, text and QR elements, each with its own animations), edited in the same canvas editor as the other overlays and drawn by one shared renderer (`components/promo-overlay`) in the admin preview and, later, in OBS. Zones (anchor and margins on a 1920×1080 canvas) are created by the owner. Validation returns error codes the panel translates; texts allow no `<`/`>`, links are https only, icons come from a closed list. Plan module `module.ov_promo` (included in every paid plan). Switch: `PromoOverlay:Enabled` (on by default; off = the admin controller answers 404). Separate from the mandatory `!sr` / Game Overlays announcements (`game_overlay_promos`) | `PromoAdminController`, `PromoCatalogService`, `PromoValidator`, `PromoDesignValidator` (closed lists for everything that reaches CSS), `Decatron.Core/Models/Promo/*`, `PromoOverlaySettings` | `admin/PromoAdmin.tsx`, `admin/promo/*`, `components/promo-overlay/*` |
| 44 | **Gift Tree** | Per-channel Christmas advent calendar: paid gifts (PayPal or Mercado Pago) with message and drawing, slots and sack, the star, room goals, moderation (Twitch moderators and Lead Moderators), chat reminders on Twitch and Kick, OBS overlay with voice, share images, keepsake mode, message export and next year's tree. See [GIFT_TREE.md](GIFT_TREE.md) | `GiftTreeController`, `GiftTreePublicController`, `GiftTreeModController`, `GiftTreeOverlayController`, `GiftTreeSharePageController`, `Decatron.Services/GiftTree/*`, `PayPalOrders` | `GiftTreeConfig.tsx`, `gift-tree-extension/`, `GiftTreePublicPage.tsx`, `gift-tree-public/`, `GiftTreeOverlay.tsx`, `components/gift-tree/` |
| 45 | **Player queue** | Viewers sign up to play with the streamer, one queue for Twitch and Kick: chat commands (`!unirse`, `!lista`, `!listo`, `!siguiente`…, renamable) and a channel points reward the bot creates on both platforms (fulfilled when the person plays, refunded otherwise), LoL mode templates and custom modes for any game, priorities, roles, ready check, LoL auto-advance (Decatron Desktop or the Riot API), live panel over SignalR and an OBS overlay with saved designs. Plan module `module.player_queue`. See [PLAYER_QUEUE.md](PLAYER_QUEUE.md) | `PlayerQueueController`, `PlayerQueueOverlayController`, `Decatron.Services/PlayerQueue/*` | `PlayerQueueConfig.tsx`, `player-queue-extension/`, `PlayerQueueOverlay.tsx`, `components/player-queue/` |
| 46 | **Minecraft series** (being tested, pilot channels only) | The streamer creates a series (Modrinth modpack or version, own server address, rules), sets who can join (followers, subscribers, VIPs, moderators or names) and reviews requests; players and blocks per series. Plan module `module.series`. See [SERIES.md](SERIES.md) | `SeriesController`, `Decatron.Services/Series/*` | `SeriesConfig.tsx`, `series-extension/` |

---

### Character voices and the audio queue

Character voices are Fish Audio voices. They are one more engine of `TtsCreditService.GenerateWithCreditsAsync` (`provider = "fish"`), so they use the same file cache, charge and refund as Polly and Piper.

- **Catalog.** Only voices in `tts_fish_voices` with `active = true` are offered (`GET /api/tts/fish-voices`, read by the Speak Chat, Event Alerts, Tips and Timers selectors) and synthesized. Any other id (deleted, inactive or invented) is replaced by `FishAudio:DefaultVoiceId`; without a usable default or key the text is read with the standard voice. The platform owner manages the catalog at `/admin/fish-voices` (`GET/POST/PATCH /api/admin/tts-fish-voices`, `GET .../search`): search Fish, play the author's sample, approve with the licence noted (`commercial`, `noncommercial` or `unknown`; the licence is the author's and Fish does not guarantee commercial use) and activate or deactivate. Searching and listening to samples need no key and spend no balance; nothing in the catalog generates audio.
- **Requests.** Any streamer can ask for a voice from the selectors (`FishVoiceRequestBox`; `GET/POST /api/tts/fish-voice-requests`, table `tts_fish_voice_requests`): the streamer searches Fish (`GET /api/tts/fish-voices/search`, open to every rank), listens to the sample and requests the chosen voice by `referenceId`; the server re-checks it with Fish (public, not taken down, not already in the catalog, not already requested) and stores its `title` and `sample_url` so the admin can listen and approve without searching again. Free text remains as a fallback, up to 300 characters; 3 requests pending per user. If the text contains a Fish voice id (32 hex characters) it is stored with the request. The owner resolves them in `/admin/fish-voices` (`GET .../requests`, `POST .../requests/{id}/reject`): approving a voice with `requestId` marks the request approved and the voice enters the catalog with `source = request`; a rejection stores a note the streamer sees. Nothing here calls Fish except the approval check that the voice exists and is public.
- **Own voices (Patrocinador or higher).** `tier` `patrocinador`, `fundador` or `admin` (`FishVoiceAccess`) search Fish and add voices to their own list without approval: `GET /api/tts/fish-voices/search`, `POST /api/tts/fish-voices/mine`, `DELETE /api/tts/fish-voices/mine/{id}`, table `tts_fish_user_voices` (up to `FishAudio:MaxPrivateVoices`, default 10, per channel). `GET /api/tts/fish-voices` returns the global catalog plus the channel's own voices (`private = true`, `canAddPrivate`). `TtsCreditService` only synthesizes a voice that is active in the catalog or an active own voice of a user who still has the rank. The daily health check also covers own voices. The owner can deactivate any of them in `/admin/fish-voices` (`GET/PATCH /api/admin/tts-fish-voices/user-voices`); a deactivated voice (`inactive_reason = admin`) cannot be added again.
- **Health check.** `FishVoiceHealthService` asks Fish about every active voice once a day (the first run, 5 minutes after startup). A voice Fish no longer returns (404) becomes inactive with reason `missing`; one that was taken down or is no longer public becomes inactive with reason `takedown`. A network error changes nothing.
- **Cost.** Fish bills per UTF-8 byte, so the unit is bytes (the `fish` row of `credit_rates`). The platform owner's channel uses the key in `FishAudio:ApiKey`; any other tenant uses its own key (BYO) and, without one, the voice is off. Fish's API has its own prepaid balance, separate from any Fish plan. `FishAudio:MaxConcurrent` limits simultaneous requests (default 4; Fish's entry tier allows 5). If Fish still answers 429/502/503/504 the audio is retried up to 3 times with a short wait outside the semaphore (`RetryAttempts`, `RetryDelayMs`); 402, 404 and 422 are not retried.
- **One voice at a time.** `ChannelAudioGate` gives each channel one audio turn shared by Speak Chat, Event Alerts, Tips and Timers. A module asks for the turn before synthesizing (what is discarded is neither generated nor charged), keeps it while the overlay plays and releases it when the overlay calls `AudioTurnEnded` on `/hubs/overlay` or, if that never arrives, when the time the module armed runs out. Turns are served in order of arrival; up to 10 can wait per channel (the oldest is dropped when full) and one that waits more than 30 s is dropped, so the alert is shown without voice. Speak Chat and Event Alerts also skip a text that the other one read or queued less than 30 s ago.
- **Change history.** Every `POST /api/speakchat/config` stores the fields that changed (path, before, after), who saved it and when in `speak_chat_config_history` (tenant table with row-level security, last 100 rows per channel, never blocks the save). `GET /api/speakchat/history` returns the latest entries for the «Recent changes» card on the Global tab; `SpeakChatConfigDiff` computes the differences (values cut at 80 characters, at most 60 changes per save).

### Credits and payments

A channel has one credit balance (`tts_credit_balances`) and an append-only ledger (`tts_credit_ledger`). `TtsCreditService` is the only place that charges or grants.

- **Pools.** Monthly credits come from the plan (150,000, 500,000 and 800,000 for Supporter, Premium and Patrocinador; none for free or Fundador, whose credits the owner grants by hand as `grant_gift`; the former Fundador quota was converted once to purchased credits through the `tier-change` ledger marker) and are spent first; purchased credits do not expire. The permanent Patrocinador (`tier_expires_at` null) gets no monthly quota: `TtsCreditService` credits it once with 3,000,000 in the purchased pool (quota key `patrocinador_permanent`, idempotent through the unique `gateway = tier-bonus` index of the ledger). The standard voice (Piper) has its own monthly quota in characters (1, 3, 6, 8 and 10 million by plan) and never touches credits. Unlimited tiers record usage with a value of 0.
- **Rates.** What each engine costs per unit lives in `credit_rates` (edited from Finance), read through `CreditRates` with a one-minute cache; an engine without a rate is charged a deliberately high fallback. `GET /api/tts-credits/summary` returns the balance, spending by feature and the current rates for the `/credits` page.
- **Buying.** `GET /api/tts-credits/packages` lists `credit_packages`; `POST /api/tts-credits/billing-preview` shows the receipt that would be issued; `POST /api/tts-credits/buy` charges the package price converted to PEN at the platform exchange rate through Culqi (`/v2/charges`, keys from `PaymentModeService`, test or live), records a `credit_purchases` row with the billing data frozen, and grants the credits. Only the channel owner can buy, and the billing profile must exist first. A charge confirmed without a charge id is logged for manual review, and a charge that was not credited is logged as well.
- **Receipts.** `BillingProfileService` validates the profile (document type by country, RUC/DNI/CE/passport formats, RUC lookup against SUNAT) and builds the preview: boleta with IGV included (18 %), factura with IGV for a RUC holder who asks for it, or an export invoice without IGV for a foreign address. Issuing is asynchronous (`PENDING` to `ACCEPTED`); `GET /api/tts-credits/purchases` lists purchases with their receipt state and `.../download/{pdf|xml|cdr}` returns the files.

### Plans and supporters

Plans (tiers `free`, `supporter`, `premium`, `patrocinador`, `fundador`) are assigned by `SupportersService` and resolved everywhere through `TierResolver`; every module reads its own limits from the effective tier, so a plan only changes quantities.

- **Public page.** `GET /api/supporters/public-config` (title, goal, flags), `GET /api/supporters/list-public` (active supporters for the wall) and `GET /api/supporters/tier-limits`, which builds the "what changes in each plan" table from the same limit classes the bot applies (`-1` means unlimited).
- **Purchase.** The page asks `POST /api/supporters/billing-preview` first, which also runs `EvaluarCompraAsync`: a purchase may never leave the buyer with less than they had (renewing adds time from the current expiry, moving up is immediate, going down or buying over a permanent plan is blocked before charging, and monthly to permanent is an upgrade). Then `POST /api/supporters/create-culqi-charge` charges through Culqi (session and billing profile required), records the payment (`supporter_payments`), assigns the tier with the payment reference and queues the receipt. Discount codes are checked with `GET /api/supporters/validate-code` (percent or fixed amount). The PayPal order endpoints are still in the controller, but the page only uses Culqi. Free donations (`POST /api/supporters/create-culqi-donation`, from US$ 1) assign nothing.
- **Expiry.** Monthly plans are prepaid periods, not subscriptions: when `tier_expires_at` passes, the user resolves to `free` again and nothing is charged. Permanent plans have no expiry date.
- **Billing profile and receipts.** `GET`/`PUT /api/supporters/billing-profile`, `GET /api/supporters/billing-profile/ruc/{ruc}` (SUNAT lookup), and `GET /api/supporters/my-invoices` with `.../download/{pdf|xml|cdr}`; the same profile is used by credit purchases.

### Accounts, channels and language

One Decatron account can join several platform identities. The JWT carries `AuthProvider`, `TwitchId`, `KickId` and `DiscordId`; Twitch and Kick sessions get the full panel, a Discord-only session gets the profile, rank cards and DecaCoins (no bot, no access management).

- **My accounts.** Connecting has two halves. `POST /api/auth/link-twitch-start`, `POST /api/auth/kick/link-start` and `POST /api/auth/discord/link-start` record on the server who started and return the authorization address; the callback never joins anything: it leaves the proven identity in memory under a code (`ConnectFlow`). `GET /api/me/connections/pending/{code}` shows what will be joined and `POST` confirms it, only for the person who started. `GET /api/me/connections` lists the platforms and `DELETE /api/me/connections/{platform}` disconnects one (never the last). `AccountLinker` puts the `users` rows under the same `account_id` without deleting any: each channel keeps its settings; coins and cards are gathered in the owner row (`AccountResolver`, `account_merge` movement), game accounts and sign-ups change account and `TierResolver` picks the higher plan. The Discord identity lives in the main channel's row; if it had its own row, that row becomes inactive and gets the identity back when disconnecting. Every change is recorded in `account_link_events`. An editor with Full control sees the owner's accounts read-only.
- **Switching channels.** Between the account's own channels, `POST /api/auth/switch-channel` returns a new JWT for the chosen one. For channels where the user was granted access, `ChannelSwitchController` exposes `GET /api/channel/available`, `POST /api/channel/switch` and `GET /api/channel/context`.
- **Language.** `users.preferred_language` (`es` or `en`) is a single setting: `GET`/`PUT /api/language` and `GET /api/language/supported` (`LanguageService`) drive the interface, and command responses use the channel owner's language through `CommandMessagesService`. The list of languages is in `ClientApp/src/i18n/languages.ts` and in `LanguageService`; text written by the streamer is never translated.

### DecaCoins

DecaCoins are an account-level currency stored in `user_coins` with an append-only `coin_transactions` ledger. `CoinService` is the only place that grants or spends (`GiveCoinsAsync`, `SpendCoinsAsync`, `RemoveCoinsAsync`, `TransferCoinsAsync`).

- **Buying.** `CoinController` (`/api/coins`): `packages`, `validate-code` (discount codes), `billing-preview`, `buy`, `balance`, `history` and `my-invoices`. A purchase is a package or a custom amount of 100 to 5,000 coins at 100 coins per US$1; the USD price is charged in PEN at the platform exchange rate through Culqi, and the receipt follows the same billing profile and e-invoicing path as credits and plans.
- **Transfers.** `search-users` and `transfer`. The limits (minimum amount, minimum account age to send and to receive, daily count and daily amount) live in `coin_settings`; an account with a suspended economy can neither send nor receive.
- **Referrals.** `referral` and `referral/apply`: each user has a code, a referral completes once the referred account meets the minimum activity in `coin_settings`, and both sides receive the configured bonus.
- **Spending.** Pack purchases and upgrade payments in the collectible game (`TcgCardsService`), the wheel-credit exchange (`WheelService`, `!dcomprar`) and Gacha pulls (`!gcbuy`) spend coins; the first two refund automatically if delivery fails after charging. Gifts and adjustments are separate admin endpoints under `/api/admin/coins`, and no feature meant for streamers mints coins.

### Kick platform

Kick is a second platform next to Twitch. A Kick channel is its own row in `users` (`KickId`, tokens), and a Twitch and a Kick channel owned by the same person are grouped under one `Account`; overlays use the account's primary row (Twitch if it exists) so both platforms share one link and one configuration (see the multi-platform overlay pattern in `.dev`).

- **Login and linking.** `GET /api/auth/kick/login` starts OAuth with PKCE (state and verifier in cookies on `.decatron.net`); connecting a Kick channel to an existing account follows the "My accounts" flow. The JWT is handed over through the generic `/api/auth/exchange`.
- **Events.** On every Kick login `KickEventSubService` subscribes to `chat.message.sent` and `channel.reward.redemption.updated` (webhook method, Kick API `/public/v1/events/subscriptions`). `KickWebhookController` verifies the RSA signature (`Kick-Event-Signature`), then feeds chat messages to the overlay and to `CommandService` (the channel arrives as the numeric `KickId`) and reward redemptions to the sound alerts. Those two are the only events Kick sends; follows, subscriptions and raids are not received.
- **Outgoing.** `MessageSenderRouter` decides per channel whether a reply goes to Twitch or to `KickConnector`, which posts to `/public/v1/chat` with the channel's own token. `KickApiService` also deletes messages, bans and unbans for moderation and lists channel rewards.
- **Panel.** Overlays and features carry a `kickReady` or `kickVerified` flag; a Kick session shows the rest as "Próximamente en Kick". Commands without data on Kick (`followage`, `so`) are marked in the default commands catalog.
- **`!title` / `!game` / `!g` and micro commands on Kick.** `KickTitleCategoryHandler` (hooked into `CommandService` before the command lookup, so the Twitch copies stay untouched), `KickCategoryService` (alias → table `kick_category_cache` → Kick API v2, v1 as fallback) and `KickApiService` (`GetOwnChannelAsync`, `UpdateChannelAsync`, `SearchCategoriesAsync`). `ChannelSyncService` (table `title_game_sync_settings`, per-account switch, off by default) mirrors title and category changes between Twitch and Kick: Twitch changes reach it through `ChannelSyncHooks`, fired from `TitleUtils` and `GameUtils` (so every Twitch copy of the commands is covered), and Kick changes call it from the handler; an `AsyncLocal` flag stops the mirrored write from bouncing back. Micro commands are per account (stored under the principal row's login) and run from `CommandService` step 3a through `KickTitleCategoryHandler.RunMicroAsync`. The channel response includes the stream key, so it is never logged.

### Game accounts

Linked game accounts live in `linked_game_accounts` and belong to the `Account` (so Twitch and Kick channels of the same person share them), not to a channel. The same rows serve tournaments and the game overlays.

- **Providers.** `GameAccountService` links through a provider per game: `RiotLolProvider` (League of Legends, with Riot API data, region required and ownership verification) and `ManualProvider` (every other game: TFT, VALORANT, Marvel Rivals, CS2, Fortnite, Rocket League and Warzone, name only, manual rank). Linking respects the plan cap per game (`GameOverlayTierLimits`: 1, 3, 5 and 10), rejects a duplicate and rejects an account already verified by another user.
- **Riot verification.** `POST /api/me/riot-accounts` resolves the PUUID (`RiotApiClient`, platform key from `RiotApiKeys`) and assigns a random profile icon from a fixed pool; `POST /api/me/riot-accounts/{id}/verify` reads the current icon and marks the row verified when it matches (`VerifiedAt`), clearing the challenge and verifying sibling rows of the same Riot account in the same Decatron account.
- **Epic.** `GET /api/me/epic/status`, `GET /api/me/epic/login-url` and `GET /api/auth/epic/callback` run the official Epic OAuth, exchange the code, read the account id and display name and save a verified `epic` account; without Epic OAuth available, Fortnite accounts are added by name through `POST /api/me/game-accounts` and stay unverified.
- **Other endpoints.** `GET /api/me/game-accounts` (with the game catalog), `PUT` to set a manual rank, `DELETE` to unlink. Tournaments only offer verified accounts of the edition's region (`TournamentMeController`).

### LoL coach

The coach (`lol-coach` channel of the Desktop WebSocket, `LolCoachDesktopChannel`) reads the League client through Decatron Desktop and turns the match flow into comments. It lives in `Decatron.Services/GameData/LolLive`.

- **State.** The app sends the client phase, lobby, champion select and result; `LolLiveStateStore` keeps the per-channel state and feeds the Live match overlay in real time. Settings are one row per channel in `lol_coach_settings` (`GET`/`PUT /api/lol-coach/settings`, `control_total`; `GET /api/lol-coach/state`).
- **AI.** `LolCoachBrain` asks the model through OpenRouter and charges credits per call through `AiCreditGate`; without balance it does not speak. A champion select allows at most `MaxCallsPerChampSelect` (8) calls. Lobby scouting (`LolLobbyScoutService`) and history (`LolHistoryService`) provide the data of the briefing, the lobby comment and the `!vs`, `!duo` and `!pool` commands.
- **Output.** Comments go to the overlay (`Coach dice` blocks), optionally to chat (kinds `final`, `postgame`, `briefing`, `lobby`, `my_turn`, `tilt`, `pick`, split in numbered messages) and optionally to voice on the Desktop through `LolCoachVoice` (standard voice or premium, which falls back to standard without credits). Nothing is posted during the game.
- **Predictions.** `LolPredictionService` opens a prediction per game with channel prediction points (not DecaCoins), accepts `!pred` bets until the configured minute and resolves with the real result.

## 8. External Integrations

```mermaid
graph LR
    subgraph Decatron
        Auth["Auth Module"]
        Bot["Bot Service"]
        EventSub["EventSub Service"]
        Timer["Timer Event Service"]
        EA["Event Alerts Service"]
        Tips["Tips Service"]
        Supp["Supporters Service"]
        NP["NowPlaying Service"]
        AI["AI Provider Service"]
        TTS["TTS Service"]
        Clip["Clip Download Service"]
        KickSvc["Kick Services"]
        Disc["Discord Bot"]
        Culq["Credit Purchase"]
        LT["Live Translation"]
        Games["Game Data / Tournaments"]
    end

    subgraph "Twitch Platform"
        TwitchOAuth["Twitch OAuth2<br/>id.twitch.tv/oauth2"]
        TwitchHelix["Twitch Helix API<br/>api.twitch.tv/helix"]
        TwitchESub["Twitch EventSub<br/>(conduit WebSocket shards)"]
        TwitchIRC["Twitch IRC<br/>(via TwitchLib)"]
    end

    subgraph "Payment"
        PayPalOAuth["PayPal OAuth<br/>api.paypal.com/v1/oauth2"]
        PayPalOrders["PayPal Orders API<br/>api.paypal.com/v2/checkout"]
        PayPalWebhook["PayPal Webhooks"]
    end

    subgraph "Music"
        SpotifyOAuth["Spotify OAuth<br/>accounts.spotify.com"]
        SpotifyAPI["Spotify Web API<br/>api.spotify.com"]
        LastFMAPI["Last.fm API<br/>ws.audioscrobbler.com"]
    end

    subgraph "AI Providers"
        Gemini["Google Gemini<br/>generativelanguage.googleapis.com"]
        OpenRouter["OpenRouter<br/>openrouter.ai/api/v1"]
    end

    subgraph "AWS"
        Polly["AWS Polly<br/>(Text-to-Speech)"]
    end

    subgraph "Other platforms and services"
        KickAPI["Kick API"]
        DiscordAPI["Discord API"]
        CulqiAPI["Culqi"]
        Deepgram["Deepgram<br/>(speech-to-text, TTS)"]
        FishAudio["FishAudio (TTS)"]
        Riot["Riot API"]
        Epic["Epic Games OAuth"]
    end

    subgraph "System Tools"
        YtDlp["yt-dlp<br/>(video download)"]
    end

    Auth -->|OAuth2 code exchange| TwitchOAuth
    Bot -->|IRC join/message| TwitchIRC
    EventSub -->|Register subscriptions| TwitchHelix
    TwitchESub -->|WebSocket shards| EventSub
    Timer -->|Get stream status| TwitchHelix
    EA -->|Triggered by EventSub| TwitchESub

    Tips -->|Create/capture orders| PayPalOrders
    Tips -->|OAuth connect| PayPalOAuth
    PayPalWebhook -->|POST /api/tips/paypal/webhook| Tips
    Supp -->|Create/capture orders| PayPalOrders
    PayPalWebhook -->|POST /api/supporters/paypal/webhook| Supp

    NP -->|OAuth + current track| SpotifyOAuth
    NP -->|OAuth + current track| SpotifyAPI
    NP -->|Scrobble polling| LastFMAPI

    AI -->|generateContent| Gemini
    AI -->|chat/completions| OpenRouter

    TTS -->|SynthesizeSpeech| Polly

    Clip -->|Download clips| YtDlp
    KickSvc -->|OAuth, webhooks, chat| KickAPI
    Disc -->|Gateway, slash commands| DiscordAPI
    Culq -->|Card payments| CulqiAPI
    LT -->|Streaming STT / TTS| Deepgram
    LT -->|TTS| FishAudio
    Games -->|Match data| Riot
    Games -->|Account linking| Epic
```

### Integration Details

| Integration | Auth Method | Data Flow | Polling Interval |
|-------------|-----------|-----------|-----------------|
| **Twitch OAuth** | OAuth2 Authorization Code | Login, token exchange, refresh every 30 min | -- |
| **Twitch Helix API** | Bearer (user/app token) | User info, streams, clips, channel points, followers, chatters | On-demand |
| **Twitch EventSub** | App access token; conduit fed by WebSocket shards (`EventSubSettings:ShardCount`). The webhook transport (HMAC-SHA256) has been switched off since 2026-08-06: `POST /api/twitch/webhook` answers 200 and does nothing | Per user: chat, channel points, follow, bits, sub, resub message, gift sub, raid, hype train stages, channel update, stream online/offline; plus one `conduit.shard.disabled` subscription per client. Subscriptions are created on the conduit | Push-based |
| **Twitch IRC** | OAuth token via TwitchLib | Chat messages (send/receive), command processing | Persistent connection |
| **PayPal** | OAuth2 Client Credentials | Order creation, capture, webhook notifications | On-demand + webhook |
| **Spotify** | OAuth2 Authorization Code | Current track, playback state | Every 3 seconds (background) |
| **Last.fm** | API Key (query param) | Recent tracks, track info | Every 3 seconds (background) |
| **Google Gemini** | API Key (`GeminiSettings:ApiKey`) | Content generation for `!ia` command | On-demand |
| **OpenRouter** | Bearer token (header) | Chat completions (fallback provider) | On-demand |
| **AWS Polly** | AWS credentials (IAM) | Text-to-Speech audio generation with file cache | On-demand, cached |
| **yt-dlp** | None (system binary) | Twitch clip download for shoutout overlay; media resolution for Song Request (`SongRequest:YtDlpPath`) | On-demand |
| **Kick** | OAuth2 (`KickSettings`) | Login, webhooks, API calls and chat messages | Push-based + on-demand |
| **Discord** | Bot token + OAuth2 (`DiscordSettings`) | Slash commands, XP, welcome images, live alerts | Gateway + `DiscordAlertPollingService` |
| **Culqi** | API keys (`CulqiSettings`, `CulqiSettingsTest`) | Card payments for credit packages and tiers | On-demand |
| **Deepgram / FishAudio** | API keys | Live translation speech-to-text and text-to-speech; Fish also generates the character voices of Speak Chat, alerts, tips and timers | Streaming (translation), on-demand and cached (character voices) |
| **Riot API** | API keys (`RiotApi`) | Account data and match polling for tournaments and game overlays | `TournamentRiotPollingService`, `GameDataPollingService` |
| **Epic Games** | OAuth2 (`EpicSettings`) | Fortnite account linking | On-demand |

---

## 9. Background Services

More than 25 hosted services are registered in `Program.cs` and run continuously alongside the web server. They are grouped below; intervals are the ones coded in each class.

```mermaid
graph TD
    subgraph "Tokens and Twitch"
        BotRefresh["BotTokenRefreshBackgroundService<br/>every 30 min"]
        UserRefresh["UserTokenRefreshBackgroundService<br/>every 30 min"]
        EventSubBG["EventSubBackgroundService<br/>on startup: ensures subscriptions<br/>for active users"]
        EventSubWS["EventSubWebSocketService<br/>conduit shards"]
        Hydrate["StreamStatusHydrationService<br/>on startup"]
        Username["UsernameCheckBackgroundService<br/>every 12 h"]
        GameCache["GameCacheUpdateService<br/>every 24 h"]
    end

    subgraph "Stream features"
        TimerBG["TimerBackgroundService<br/>every 1 s"]
        TimerRestore["TimerStateRestorationService<br/>on startup"]
        HappyHour["HappyHourWatcherService<br/>every 10 s"]
        GiveawayBG["GiveawayBackgroundService<br/>every 5 s"]
        NowPlayingBG["NowPlayingBackgroundService<br/>every 3 s"]
        WatchTimeBG["WatchtimeTickService<br/>every 60 s"]
        Ruleta["RuletaBackgroundService<br/>every 10 s"]
        Panic["PanicModeBackgroundService<br/>every 15 s"]
        SRStats["SongListenStatsCleanupService"]
    end

    subgraph "Games, tournaments and spirits"
        GameData["GameDataPollingService"]
        RiotPoll["TournamentRiotPollingService<br/>every 3 min"]
        Spirits["SpiritNotifySweepBackgroundService<br/>every 15 min"]
    end

    subgraph "Billing and Discord"
        Invoices["SupporterInvoiceBackgroundService"]
        DiscordBot["DiscordBotService"]
        DiscordAlerts["DiscordAlertPollingService<br/>every 1 min"]
        Store["StoreExpirationService<br/>every 2 min"]
    end
```

| Service | Interval | Responsibility |
|---------|----------|---------------|
| `BotTokenRefreshBackgroundService` | 30 min | Proactively refreshes Twitch bot tokens before they expire |
| `UserTokenRefreshBackgroundService` | 30 min | Proactively refreshes user Twitch tokens (and Kick tokens, through `IKickTokenRefreshService`) before they expire |
| `EventSubBackgroundService` | Startup | Iterates all active users with the bot enabled and ensures their EventSub subscriptions on the conduit |
| `EventSubWebSocketService` | Persistent | Creates or reuses the EventSub conduit and runs its WebSocket shards (`EventSubSettings:ShardCount`) |
| `StreamStatusHydrationService` | Startup | Rebuilds the in-memory live/offline state, since `IStreamStatusService` keeps it only in memory |
| `UsernameCheckBackgroundService` | 12 h | Detects Twitch username changes |
| `GameCacheUpdateService` | 24 h | Updates the local Twitch game/category cache used by game search |
| `TimerBackgroundService` | 1 s | Sends `TimerTick` via SignalR, evaluates schedule-based auto-pause, auto-saves backups, executes message timers |
| `TimerStateRestorationService` | Startup | Restores timers that were active when the server last stopped |
| `HappyHourWatcherService` | 10 s | Tells the overlay when a Happy Hour starts or ends |
| `GiveawayBackgroundService` | 5 s | Auto-ends timed giveaways, processes winner response timeouts, promotes backup winners |
| `NowPlayingBackgroundService` | 3 s | Polls Spotify or Last.fm for each active channel and notifies the overlay |
| `WatchtimeTickService` | 60 s | Adds watch time to viewers of live channels: chat activity plus Twitch's chatters list |
| `RuletaBackgroundService` | 10 s | Restores the moderator when a `!ruleta` timeout against a moderator expires |
| `ClipHistoryCleanupService` | 24 h | Deletes `!clip` history rows older than each channel's retention days (never the downloaded videos) |
| `PanicModeBackgroundService` | 15 s | Ends expired panic modes and reloads active ones on startup |
| `SongListenStatsCleanupService` | Periodic | Cleans Song Request listening statistics |
| `GameDataPollingService` | Per plan limits | Polls game data for the game and live overlays |
| `TournamentRiotPollingService` | 3 min | Polls the Riot API for Riot-based tournament modes |
| `SpiritNotifySweepBackgroundService` | 15 min | Sends Fortnite Spirits notices (Twitch chat and Discord DM) |
| `SupporterInvoiceBackgroundService` | 2 min | Issues receipts for tier and DeCa coin purchases |
| `DiscordBotService` | Persistent | Runs the Discord bot connection and slash commands |
| `DiscordAlertPollingService` | 1 min | Checks live streams for Discord live alerts |
| `StoreExpirationService` | 2 min | Expires Discord store items |
| `FishVoiceHealthService` | 24 h | Marks a Fish character voice inactive when Fish no longer returns it or it is no longer public |
| `GiftTreeAutoOpenService` | 1 min | Opens the gifts of unlocked days in Gift Trees set to open by themselves and sends the gift notice emails |
| `GiftTreeChatService` | 1 min | Gift Tree chat reminders and announcements (only while live on each platform) |
| `PlayerQueueAutomation` | 15 s | Player queue: expired `!listo` deadlines, end of the streamer's LoL match (auto-advance) and hourly history cleanup |
| `PlayerQueueRedemptionWorker` | 15 s (or on every queue change) | Fulfills or refunds the Player queue channel points redemptions on Twitch and Kick (up to 5 tries) |

**Startup sequence in `Program.cs`** (after the app is built): seed the game cache and aliases, refresh all bot tokens, check that yt-dlp is installed (a warning is logged if not), and start `TwitchBotService` through `Task.Run()` (it is not a `BackgroundService`). The bot maintains the persistent IRC connection to Twitch and retries the connection a limited number of times (3) after a disconnect.

---

*Figures such as table counts and service counts are rounded on purpose; the code is the source of truth. Last reviewed against the code on 2026-10-10.*
