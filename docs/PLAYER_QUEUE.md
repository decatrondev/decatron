# Player queue (`/features/player-queue`)

> Español: [es/PLAYER_QUEUE.md](es/PLAYER_QUEUE.md)

Viewers sign up to play with the streamer and the bot runs the turns. One queue per account serves Twitch and Kick at once: people join with a chat command and/or a channel points reward the bot creates on both platforms, the bot calls whoever is up in the chat of their own platform, and in League of Legends the queue can advance by itself when the streamer's match ends. The user-facing docs are in `/docs/player-queue` (public) and `/dashboard/docs/player-queue/*` (five guide pages).

## How it is built

| Part | Where | What it does |
|---|---|---|
| Pure rules | `Decatron.Services/PlayerQueue/PlayerQueueRules.cs`, `PlayerQueueChat.cs` | LoL templates and role synonyms, order with priorities, who gets called (missing roles, strict or loose), rotation, wait after playing, which match counts for whom; chat parsing (names, aliases, roles, Riot ID), texts, `!lista` and command name clashes. No network or database |
| Store | `PlayerQueueStore.cs` | Every operation on the tables with the clock injected: create the queue with its templates, join, leave, call, ready, miss, next match, clear, move, history cleanup |
| Service | `PlayerQueueService.cs` (singleton) | Entry point for everything: one operation at a time per channel, 20 s cache of command names for the chat, `Changed` event for panel and overlay |
| Settings | `PlayerQueueSettings.cs` | Stored in `player_queue_channels.settings` (jsonb) and normalized on save: entry, roles, priorities, followers only (`KickFollowersMode`), rotation, ready check, LoL auto-advance, stream end, commands (10 actions, up to 5 names each), roles allowed to join/manage, 46 messages, announcements, reward |
| Plan limits | `PlayerQueueTierLimits.cs` | Queue size, custom modes, overlay designs, history days and hiding the Decatron card. Admin = founder. Downgrading deletes nothing |
| Chat | `PlayerQueueChatHandler.cs` | Twitch and Kick; hooked into `CommandService` after Promotions and before custom commands, only with `module.player_queue` and an enabled queue. Each person is answered in the chat of their platform |
| Channel points | `PlayerQueueRewards.cs`, `PlayerQueueRedemptionWorker.cs` | Creates, edits, pauses and deletes the reward (`TwitchApiService`, `KickApiService`, the streamer's token); redemptions arrive through EventSub (Twitch) and the Kick webhook and join through the same path as `!unirse`. The worker fulfills (played) or refunds (did not play) with up to 5 tries |
| Automation | `PlayerQueueAutomation.cs` + `LolMatchTracker` | Every 15 s per tenant: expired `!listo` deadlines, end of the streamer's LoL match (Decatron Desktop instantly on `postgame`, or on `lobby`/`matchmaking`/`champselect` if the end screen was skipped; otherwise the Riot API every 60 s with two "not in game" readings in a row), hourly history cleanup. Stream end (Twitch `stream.offline`, Kick `livestream.status.updated`) clears and/or closes the queue unless the account is still live on the other platform |
| Real time | `PlayerQueueHub.cs` (`/hubs/playerqueue`, group `pq_{ownerId}`), `PlayerQueueNotifier` | Sends `PlayerQueueChanged` without data; the panel reloads `live` with its session (Riot IDs never travel through the hub) |
| Overlay | `PlayerQueueOverlay.cs` (singleton) | Builds the public state (no Riot ID or game ID) and pushes `PlayerQueueState` to `overlay_{key}` on `/hubs/overlay` on every change |
| Controllers | `Decatron.Controllers/PlayerQueueController.cs`, `PlayerQueueOverlayController.cs` | Panel API and overlay API (see below) |
| Panel | `ClientApp/src/pages/features/PlayerQueueConfig.tsx` + `player-queue-extension/` | Nine tabs (Guide first) plus the "OBS overlay" row (Link, Editor, Content, Style, Animations) and a live side panel |
| Overlay page | `ClientApp/src/pages/PlayerQueueOverlay.tsx` + `components/player-queue/overlay/` | `model.ts` (three base designs: list, bar, card), `QueueStage.tsx` (only people that fit entirely are shown; the rest become "… and N more") |
| Texts | `ClientApp/public/locales/{es,en}/playerqueue.json`, `docs-playerqueue.json`, `Resources/bot-messages/{es,en}.json` (`playerqueue`, `playerqueue_reward`) | Panel, overlay, documentation and bot messages |

## Data model

Migrations in `Decatron.Data/Migrations/` (idempotent; tables per tenant with row-level security and grants to `decatron_app`): `Add_PlayerQueue.sql`, `Add_PlayerQueue_Module.sql` (plan module `module.player_queue`, in every paid plan and internal), `Add_PlayerQueue_Rewards.sql`, `Add_PlayerQueue_Overlay.sql`.

| Table | Purpose |
|---|---|
| `player_queue_channels` | One queue per channel owner: open, active mode, match counter, missing roles, `settings` (jsonb), reward ids per platform (`twitch_reward_id`, `kick_reward_id`) and `overlay_show_promo` |
| `player_queue_modes` | LoL templates (`template_key`) and custom modes: game, name, slots (viewers per match), roles, asks for a game account |
| `player_queue_entries` | People in the queue: platform, user, game account (streamer and moderators only), role, priority, source (`command`, `points`, `manual`), redemption id/state/tries, status (`waiting`, `called`, `playing`…), order, games this turn, missed calls and times |
| `player_queue_profiles` | Riot ID or game ID saved per viewer and game, so it is not asked again |
| `player_queue_plays` | History of who played (mode and match number), deleted after the plan's days |
| `player_queue_designs` | Saved overlay designs (jsonb), one active per channel |

## Rules that matter

- The queue never opens by itself. Closing it does not remove anyone; switching to a mode with fewer slots does not remove anyone from the group.
- The size limit counts only people waiting, not the group that is playing.
- Priority (points, subs and VIPs) only moves people ahead; there is a single queue. Missing a turn also drops the priority.
- Someone who joins the group after the LoL match started does not get that match counted (`PlayerQueueRules.CountsForMatch`, start time from Riot's `gameStartTime` or the first "in game" reading). Advancing by hand counts for everyone.
- "Followers only": Twitch uses the stored follower list plus the live API (if Twitch does not answer, the person gets in). Kick has no API for this, so `KickFollowersMode` is `open` (anyone on Kick) by default or `known` (only follows Decatron saw arrive).
- A redemption that cannot join is answered with the reason and marked for refund. A redemption already resolved by hand on the platform is left alone. Kick has no reward pause (the reward is disabled while closed) and no Twitch-style limits. Whether rejecting a Kick redemption returns the points is not confirmed yet.
- Riot may not report custom games; in that case advancing is manual.
- Riot IDs and game IDs never appear in chat, on the overlay or in the hub.
- No rankings or player statistics in this version.

## API

| Method | Route | Access | Purpose |
|---|---|---|---|
| `GET` | `/api/player-queue` | `moderation` + module | Everything for the panel; creates the queue with its templates on first use |
| `GET` | `/api/player-queue/live` | `moderation` + module | Live state (entries with game accounts) |
| `PUT` | `/api/player-queue/settings` | `moderation` + module | Save settings; syncs the reward when entry or reward settings changed and returns a code per platform |
| `POST` | `/api/player-queue/reward/sync` | `moderation` + module | Create, update, pause or remove the reward now |
| `POST` / `PUT` / `DELETE` | `/api/player-queue/modes[/{id}]` | `moderation` + module | Custom modes (templates can be edited, not deleted) |
| `POST` | `/api/player-queue/open`, `/close`, `/next`, `/clear` | `moderation` + module | Live actions |
| `POST` | `/api/player-queue/mode/{id}` | `moderation` + module | Change the active mode |
| `POST` | `/api/player-queue/missing-roles` | `moderation` + module | Mark missing roles |
| `POST` | `/api/player-queue/entries/{id}/remove`, `/skip`, `/ready`, `/move` | `moderation` + module | Per-person actions |
| `GET` | `/api/player-queue/history` | `moderation` + module | Who played, paged, within the plan's days |
| `GET` | `/api/player-queue/overlay/{alias}` | Anonymous | Public overlay state, active design and key |
| `GET` | `/api/player-queue/overlay-status` | `overlays` | Connected overlays |
| `GET` / `POST` | `/api/player-queue/designs` | `overlays` | List and create designs (up to the plan's `MaxDesigns`) |
| `PUT` / `DELETE` | `/api/player-queue/designs/{id}` | `overlays` | Edit and delete a design |
| `POST` | `/api/player-queue/designs/{id}/activate` | `overlays` | Make a design the one shown in OBS |
| `PUT` | `/api/player-queue/overlay-promo` | `overlays` | Show or hide the Decatron card (hiding needs Supporter or higher) |

SignalR: `/hubs/playerqueue` (`Watch(ownerId)` / `Unwatch`, event `PlayerQueueChanged`) for the panel; `/hubs/overlay` group `overlay_{key}`, event `PlayerQueueState`, for the overlay.

## Overlay

`/overlay/player-queue?channel={login}` with an optional `source=twitch|kick` to show only one platform. It reads `GET /api/player-queue/overlay/{alias}`, joins `overlay_{key}` on `/hubs/overlay`, registers as `player_queue` and listens to `PlayerQueueState`. The canvas size is the active design's (list 520 × 780, bar 1920 × 110, card 440 × 390 by default). Without a saved design it shows the default list.

## Plan limits

| | Free | Supporter | Premium | Patrocinador | Founder |
|---|---|---|---|---|---|
| People waiting in the queue | 30 | 60 | 100 | 150 | 200 |
| Custom modes | 5 | 15 | 30 | 50 | 100 |
| Saved overlay designs | 3 | 10 | 25 | 50 | 100 |
| History | 30 days | 90 days | 1 year | 2 years | no limit |
| Hide the Decatron card | no | yes | yes | yes | yes |

The same numbers are served live by `GET /api/supporters/tier-limits` (`queueSize`, `queueModes`, `queueDesigns`, `queueHistoryDays`, `queueHidePromo`). Everything else is the same for every plan.

## Configuration

The queue has no `appsettings.json` section: it is enabled per account by the plan module `module.player_queue` and per channel by the panel switch. LoL auto-advance uses the existing Riot client and the accounts linked in Game Overlays.

## Tests

`Decatron.Tests/PlayerQueue*Tests.cs` (rules, store, chat, rewards, automation, overlay). Database tests run against `decatron_schema` with `DECATRON_APP_CONN` and `DECATRON_SCHEMA_CONN`; without those variables they are skipped.
