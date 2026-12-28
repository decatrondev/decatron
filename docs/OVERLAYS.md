# Overlays Reference

> Español: [es/OVERLAYS.md](es/OVERLAYS.md)

Reference for the Decatron overlays: URLs, OBS setup, what each overlay does, its public endpoints and the real-time events it listens to. Step-by-step manuals for each module are in the app, under `/dashboard/docs`.

---

## Table of Contents

- [Overview](#overview)
- [Adding Overlays to OBS](#adding-overlays-to-obs)
- [Timer Overlay](#timer-overlay)
- [Event Alerts Overlay](#event-alerts-overlay)
- [Sound Alerts Overlay](#sound-alerts-overlay)
- [Now Playing Overlay](#now-playing-overlay)
- [Song Request Overlay](#song-request-overlay)
- [Wheel Overlay](#wheel-overlay)
- [Tips Overlay](#tips-overlay)
- [Shoutout Overlay](#shoutout-overlay)
- [Promo Overlay](#promo-overlay)
- [Giveaway](#giveaway)
- [Gift Tree Overlay](#gift-tree-overlay)
- [Player Queue Overlay](#player-queue-overlay)
- [Other Overlays](#other-overlays)
- [Speak Chat Overlay](#speak-chat-overlay)
- [Chat Overlay and Emotes](#chat-overlay-and-emotes)
- [Tournament Overlay and Widget](#tournament-overlay-and-widget)
- [Real-Time Architecture](#real-time-architecture)
- [SignalR Events Reference](#signalr-events-reference)

---

## Overview

Decatron overlays are pages of the React app that connect to the backend with SignalR for real-time updates. They are loaded as **Browser Sources** in OBS Studio (or compatible streaming software). They need no login: the channel name (and, for some overlays, a key) in the URL identifies the channel.

Most overlays follow this pattern:

1. Load the configuration from a public endpoint (`/api/{feature}/config/overlay/{channel}` or a similar one).
2. Connect to the SignalR hub `/hubs/overlay`.
3. Join the channel group with `JoinChannel(channelName)` and identify itself with `RegisterOverlay(channel, overlayType)`.
4. Listen for specific events and render them.
5. Reconnect automatically if the connection drops.

The Song Request overlay uses its own hub, `/hubs/songrequest`.

---

## Adding Overlays to OBS

1. In OBS Studio, click **+** under Sources and select **Browser**.
2. Give it a name (for example "Decatron Timer").
3. Paste the overlay URL.
4. Set the width and height that the module's page in the dashboard shows. The size is set in each module's editor (canvas), not fixed here.
5. Optionally check **Shutdown source when not visible**.
6. Click **OK**.

### Overlay URL format

```
https://your-decatron-domain.com/overlay/{type}?channel={channel_name}
```

Replace `{channel_name}` with the channel login (lowercase).

> **Tip:** the dashboard page of each module shows the exact overlay URL with your channel filled in (and any private key), with a copy button. Prefer copying it from there.

### Quick reference

| Overlay | URL | Extra parameters |
|---------|-----|------------------|
| Timer | `/overlay/timer?channel={name}` | |
| Event alerts | `/overlay/event-alerts?channel={name}` | |
| Sound alerts | `/overlay/soundalerts?channel={name}` | `source=all`, `twitch` or `kick` |
| Sound ranking | `/overlay/sounds-ranking?channel={name}` | `source=all`, `twitch` or `kick` |
| Last sound | `/overlay/sounds-last?channel={name}` | `source=all`, `twitch` or `kick` |
| Sound board | `/overlay/sounds-board?channel={name}` | `source=all`, `twitch` or `kick` |
| Now playing | `/overlay/now-playing?channel={name}` | |
| Tips | `/overlay/tips?channel={name}` | |
| Shoutout | `/overlay/shoutout?channel={name}` | |
| Promo | `/overlay/promo?channel={name}` | `source=all`, `twitch` or `kick` |
| Giveaway | `/overlay/giveaway?channel={name}` | |
| Gift Tree | `/overlay/gift-tree?channel={name}` | |
| Player queue | `/overlay/player-queue?channel={name}` | `source=all`, `twitch` or `kick` |
| Song Request (player) | `/overlay/songrequest?channel={name}&key={playerKey}` | `key` is private to the channel |
| Song Request (display only) | `/overlay/songrequest?channel={name}` | |
| Wheel | `/overlay/rueda?channel={name}&wheel={slug}` | |
| Chat | `/overlay/chat?channel={name}` | `source=all`, `twitch` or `kick` |
| Speak chat | `/overlay/speak-chat?channel={name}` | |
| Pets | `/overlay/pets?channel={name}` | `platform=twitch` (default) or `kick` |
| Games | `/overlay/games?channel={name}` | `platform`, `slug`; preview parameters: `layout`, `preset`, `view`, `preview` |
| Live match | `/overlay/live?channel={name}` | `platform`, `slug`, `layout`, `preview` |
| Gacha | `/overlay/gacha?channel={name}` | |
| Tournament | `/overlay/torneo/{token}` | The token comes from the tournament dashboard |

---

## Timer Overlay

The Timer Extension displays a visual countdown (subathon style) that viewers extend through events.

### Features

| Feature | Description |
|---------|-------------|
| Countdown display | Real-time countdown with local tick fallback |
| Progress bars | Horizontal, vertical or circular, with custom indicators |
| Event alerts | Visual and audio alerts when viewers add time |
| Panic mode | Special effects and audio playlist when time is critically low |
| Happy hours | Time multipliers that turn on by schedule, by elapsed timer time, or by time remaining |
| Auto-pause/resume | Schedule-based automatic pause (for example sleep hours) |
| Extra lives | Resurrection system with custom messages when the timer reaches zero |
| TTS | Text-to-speech for event announcements |
| Media | Custom sounds, images, videos and GIFs for alerts |
| Decatron card | Every so often a short card with the Decatron logo and a message covers the timer overlay (same catalog and rhythm as Song Request and Game Overlays). The free plan always shows it; from the Supporter plan it can be hidden (`advancedConfig.decatronCard`, `GET /api/timer/promo-card` tells the panel if the plan allows it) |

### Events that add time

| Event | Configuration |
|-------|---------------|
| Bits/cheers | Time per bit, with tier-based rules |
| Subscriptions | Time per sub (Prime, Tier 1/2/3) with custom rules |
| Gift subs | Time per gifted sub, with tier rules |
| Raids | Base time plus time per viewer, with rules |
| Hype train | Time per level |
| Follows | Fixed time with cooldown (anti-abuse) |
| Donations/tips | Multi-currency support |
| Channel points | One or more channel rewards chosen by the streamer, each with the time one redemption adds (Twitch only) |

### Happy hours

A scheduled happy hour (`/api/timer/happyhour`) has a multiplier (1 to 10), the event types it applies to (`sub`, `giftsub`, `bits`, `tip`, `raid`, `hypetrain`, `follow`, `channelpoints`; all by default) and a `mode`. If several are active at once, the highest multiplier wins.

| Mode | Turns on | Fields |
|------|----------|--------|
| `schedule` (default) | Days of the week and a time range in the channel's time zone (it can cross midnight) | `startTime`, `endTime`, `daysOfWeek` |
| `progress` | When the timer has run for a set time, not counting pauses. Ends after a duration or at a second time; once or repeating | `startAfterSeconds`, `durationSeconds` or `endAfterSeconds`, optional `repeatEverySeconds` (must be longer than the window) |
| `remaining` | While the timer has `startAfterSeconds` or less left. How it ends is set by `remainingEndMode`: `above` (default, turns off when the time left rises above the threshold and on again when it drops), `rise_to` (stays on, even with donations, until the time left reaches `endAfterSeconds`, which must be greater than the threshold; then it re-arms when it drops to the threshold), `fall_to` (turns off when the time left drops to `endAfterSeconds`, which must be lower), `duration` (lasts `durationSeconds` of timer time; re-arms after the time left rises above the threshold and drops again) | `startAfterSeconds`, `remainingEndMode`, `endAfterSeconds` or `durationSeconds` |

With the timer paused, `progress` and `remaining` happy hours stay frozen; stopping or resetting the timer sends the elapsed time back to zero. The mode cannot be changed after creation. The channel's time zone (Advanced → General) only matters for `schedule`.

### Control

- **Dashboard panel:** start, pause, resume, reset, stop, add or remove time.
- **Chat commands:** `!dstart`, `!dpause`, `!dplay`, `!dreset`, `!dstop`, `!dtimer`; information commands `!dtiempo`, `!dcuando`, `!dstats`, `!drecord`, `!dtop`. See [COMMANDS.md](COMMANDS.md).
- **API:** `POST /api/timer/control` with an action parameter.

### Configuration tabs

Guide, Basic, Events, Theme, Bar, Display, Typography, Alerts, Commands, Info Cmds, Goal, Raffles, Animations, Advanced, History, Media, Widgets and Overlay. Happy hours, schedules, templates, session history and backups (automatic every 5 minutes plus manual) are managed from these tabs.

### Timer API

| Method | Endpoint | Auth | Description |
|--------|----------|------|-------------|
| `GET` | `/api/timer/config` | JWT | Get timer configuration |
| `POST` | `/api/timer/config` | JWT | Save timer configuration |
| `POST` | `/api/timer/config/reset` | JWT | Reset to defaults |
| `GET` | `/api/timer/state/{channel}` | Anonymous | Get timer state for a channel |
| `POST` | `/api/timer/control` | JWT | Control the timer (start, pause, resume, reset, stop, add or remove time) |
| `GET` | `/api/timer/config/overlay/{channel}` | Anonymous | Get overlay config and state |
| `GET` | `/api/timer/sessions` | JWT | List timer sessions |
| `GET` | `/api/timer/sessions/{id}/logs` | JWT | Get session event logs |
| `POST` | `/api/timer/test/event` | JWT | Simulate an event |
| `GET/POST/PUT/DELETE` | `/api/timer/templates` | JWT | Configuration templates (item routes use an id) |
| `GET/POST/PUT/DELETE` | `/api/timer/schedules` | JWT | Auto-pause schedules (item routes use an id) |
| `GET/POST/PUT/DELETE` | `/api/timer/happyhour` | JWT | Happy hours (item routes use an id) |
| `POST` | `/api/timer/backup` | JWT | Create a manual backup |
| `POST` | `/api/timer/backup/restore-session` | JWT | Restore a previous session |

### Timer media

| Method | Endpoint | Description |
|--------|----------|-------------|
| `GET` | `/api/timer/media` | List media files |
| `GET` | `/api/timer/media/categories` | List categories |
| `POST` | `/api/timer/media/upload` | Upload a file |
| `PUT` | `/api/timer/media/{id}/rename` | Rename a file |
| `PUT` | `/api/timer/media/{id}/move` | Move to another category |
| `DELETE` | `/api/timer/media/{id}` | Delete a file |

---

## Event Alerts Overlay

The alert system for channel events. It shows visual and audio alerts when viewers follow, subscribe, cheer, raid, gift subs, resub or trigger hype trains.

### Supported event types

| Event type | Variables | Tier support |
|------------|-----------|--------------|
| Follow | `{username}` | No |
| Bits/cheers | `{username}`, `{amount}` | Yes (by amount) |
| Subscriptions | `{username}`, `{tier}`, `{months}` | Yes (Prime, T1/T2/T3) |
| Gift subs | `{username}`, `{amount}`, `{tier}` | Yes (by gift count) |
| Resubs | `{username}`, `{months}`, `{tier}` | Yes (by month count) |
| Raids | `{username}`, `{viewers}` | Yes (by viewer count) |
| Hype train | `{level}` | Yes (by level) |

### Tier system

Each event type can have **tiers**: different alert configurations depending on the amount.

| Condition type | Description | Example |
|----------------|-------------|---------|
| `range` | Amount falls within a range | 100-499 bits |
| `minimum` | Amount is at or above a threshold | 500+ bits |
| `exact` | Amount matches exactly | Exactly 1000 bits |

Each tier can have its own media, message, animation, sound and TTS configuration.

### Variant system

Each tier (or the base alert) can have several **variants** that rotate:

| Mode | Description |
|------|-------------|
| `random` | Pick a variant at random each time |
| `weighted` | Pick according to configured weights |
| `sequential` | Cycle through the variants in order |
| `noRepeat` | Random, but avoiding the last variants shown |

Variant limits per plan, as set in the editor: Free 5, Supporter 15, Premium effectively unlimited.

### Audio pipeline

The overlay plays audio in four layers, one after another: alert sound, video audio, TTS template, TTS of the user's message.

### Configuration tabs

Guide, General, Events, Design, Advanced, Media and Tests. The design editor places elements on a canvas; the canvas size is shared by all events and copied to every design when you save.

### Visual effects and animations

Effects: `shake`, `glow`, `float`, `pulse`, `confetti`. Entry/exit animations: `fade`, `slide`, `bounce`, `zoom`.

### Kick alerts

With a linked Kick channel the same overlay shows Kick follows, new subs, renewals, gifted subs and gifted Kicks (the webhook translates them with `KickEventTranslator` and `KickAlertDispatcher` calls `TriggerAlertAsync`). Each platform always has its own complete configuration; the overlay links are what bring platforms together or keep them apart.

- Kick's configuration lives in the Kick channel's row of the `event_alerts_configs` table. Its tiers are in Kicks and nothing is converted. Cooldowns, anti-spam and variants are stored per configuration.
- Until it exists, a Kick event uses the default values (`Decatron.Core/Resources/event-alerts-kick-defaults.json`, generated from the panel's with `.dev/tools/gen_kick_alert_defaults.mjs`), with no voice or chat message. They do not fire if the streamer turned alerts off in their main configuration.

On a Kick-only account, its configuration is that same one. Kick has no sub tiers, so subs and renewals use Tier 1 (renewals use the `resubs` alert with the months Kick reports); an anonymous gifter is shown as "Anónimo" and an anonymous follow is not announced. Kick has no raids or hype train. Voice credits are always charged to the account's main row.

Every alert carries a unique `id` and its `platform`. Twitch alerts go to the group the overlay always joined and to the account's v2 group; Kick alerts go only to the v2 group (`overlay_v2:{accountKey}`). The OBS overlay asks `GET /api/eventalerts/resolve/{channel}` which group to join, filters by platform with `?source=all|twitch|kick` (a link without `source` keeps showing only its own platform) and drops repeated ids. `GET /api/eventalerts/status` reports the connected variants, the mode and the linked channels. `GET/POST /api/eventalerts/config?platform=kick` read and save the Kick configuration, and `POST /api/eventalerts/mode` (`{"mode":"unified|separate"}`) changes the mode without deleting anything. Test alerts are sent to both groups with no platform, so every source shows them.

### Event Alerts API

| Method | Endpoint | Auth | Description |
|--------|----------|------|-------------|
| `GET` | `/api/eventalerts/config` | JWT | Get alert configuration |
| `POST` | `/api/eventalerts/config` | JWT | Save configuration |
| `POST` | `/api/eventalerts/test` | JWT | Send a test alert through SignalR |
| `GET` | `/api/eventalerts/config/overlay/{channel}` | Anonymous | Get overlay config |

---

## Sound Alerts Overlay

Plays a sound, a video or an image when a viewer requests a button of the board: channel points (Twitch and Kick), chat command, tip or Twitch extension. The Wheel and the public API use the same overlay. The architecture is in [SOUND_LIBRARY.md](SOUND_LIBRARY.md) and the manual in `/dashboard/docs/features/sound-alerts`.

### Configuration

Text lines accept `@redeemer` and `@reward`. Each button can have its own text (`{usuario}`, `{sonido}`, `{monto}`, `{plataforma}`), animation, image and full-screen effect (a clip that fills the whole source, behind the alert or in front of it). Twitch and Kick each have their own design. The queue lives in the overlay (up to 100 waiting) and can be skipped, paused, resumed or cleared from the panel or the chat.

### Ranking, last sound and board

Three separate, optional sources, configured in «OBS overlays» of the panel. The page reads `GET /api/public/sound-overlays/{alias}/{rank|last|board}` (anonymous) and reloads with the `SoundOverlaysChanged` event when the settings, the data or the board change.

### Supported media

| Category | Formats |
|----------|---------|
| Audio | MP3, WAV, OGG |
| Video | MP4, WEBM |
| Image | PNG, JPG, GIF |

### Sound Alerts API

| Method | Endpoint | Auth | Description |
|--------|----------|------|-------------|
| `GET` | `/api/soundalerts/channel-points-rewards` | JWT | Channel Points rewards from Twitch |
| `GET` | `/api/soundalerts/config` | JWT | Get configuration |
| `POST` | `/api/soundalerts/config` | JWT | Save configuration |
| `GET` | `/api/soundalerts/config/overlay/{channel}` | Anonymous | Get overlay config |
| `GET` | `/api/soundalerts/files` | JWT | List assigned files |
| `POST` | `/api/soundalerts/upload` | JWT | Upload a media file |
| `DELETE` | `/api/soundalerts/file/{rewardId}` | JWT | Delete a file assignment |
| `PATCH` | `/api/soundalerts/file/{rewardId}/volume` | JWT | Set per-file volume |
| `PATCH` | `/api/soundalerts/file/{rewardId}/toggle` | JWT | Enable or disable a file |
| `GET` | `/api/soundalerts/system-files` | JWT | List system library files |
| `POST` | `/api/soundalerts/assign-system-file` | JWT | Assign a system file to a reward |
| `POST` | `/api/soundalerts/test` | JWT | Send a test alert |

---

## Now Playing Overlay

Shows the song that is currently playing, in a customizable widget.

### Providers

| Provider | Connection | Requirements |
|----------|------------|--------------|
| **Last.fm** | Enter your Last.fm username | Any player that scrobbles to Last.fm |
| **Spotify** | OAuth2 connection | An assigned Spotify slot (see below) |

### Spotify slots

The Spotify app is in development mode, which allows 5 users (`MaxSpotifyUsers`) and requires the owner account to have Premium. Slots are assigned by the administrator, who also adds the email in the Spotify developer dashboard. Now Playing has the same features for every plan: the plan only affects the order of the waiting list for Spotify slots.

A slot is requested with the account email, with no need to connect first. Spotify does not always give the email, so it is typed by hand when requesting the slot.

### Spotify authorization

Spotify expires each authorization 6 months after it was granted; refreshing the token does not extend it. `spotify_authorized_at` stores the date (`NULL` for connections made before this change) and the panel warns 14 days before. **Reconnect Spotify** renews the authorization and keeps the slot; **Disconnect Spotify** frees the slot.

`spotify_status` stores the connection state:

| Value | Meaning | What polling does |
|-------|---------|-------------------|
| `ok` | All good | Continues every 3 seconds |
| `reauth` | Spotify answered `invalid_grant` | Stops until the person reconnects |
| `forbidden` | Spotify answered 403 | Retries with a growing wait, from 1 to 5 minutes, and returns to `ok` when Spotify answers correctly |

### Polling

`NowPlayingBackgroundService` checks every active channel every 3 seconds, compares the track with the previous one and, when it changes, sends an update through SignalR. With Spotify, a channel counts as active only if the Now Playing overlay is open (it identifies itself through `RegisterOverlay` as `now_playing`); with Last.fm, if any overlay is open.

Waits only apply when Spotify answers with an error (`SpotifyPollGuard`):

- **429:** stops every channel for the full `Retry-After`, with no cap, because the limit belongs to the app. Without `Retry-After`, the wait starts at 30 seconds and grows up to 1 hour.
- **Other temporary failures (5xx, network):** only stop that channel, from 15 seconds to 5 minutes.

### Behavior in OBS

- **Pause:** Spotify keeps reporting the song while paused, so the update carries `isPlaying: false`. With `freezeWhenPaused` on, the card stays visible and still; turned off, it counts as nothing playing. Last.fm does not report pauses.
- **Nothing playing:** with `hideWhenIdle` off, the overlay shows the same message as the preview.
- **Test in OBS:** `POST /api/nowplaying/test` sends a card marked `isTest`. It stays about 12 seconds, real updates wait, and then the current song comes back.
- **Last.fm:** time is counted from when the server detects the song, and `GET /api/nowplaying/now` returns that moment so reloading the overlay does not restart it. Without a duration, only the elapsed time shows, with no bar. Without a username, Last.fm is not queried.
- **Elements that were off:** they are stored at default coordinates, so `placement.ts` brings them into the card when turned on, and repairs saved layouts that have one left at those coordinates outside the card.

### Configuration tabs

Guide, Connection, Theme, Elements, Typography, Animations and Editor.

### Now Playing API

| Method | Endpoint | Auth | Description |
|--------|----------|------|-------------|
| `GET` | `/api/nowplaying/config` | JWT | Get configuration |
| `POST` | `/api/nowplaying/config` | JWT | Save configuration |
| `POST` | `/api/nowplaying/connect/lastfm` | JWT | Connect Last.fm |
| `POST` | `/api/nowplaying/validate/lastfm` | JWT | Validate a Last.fm username |
| `POST` | `/api/nowplaying/disconnect` | JWT | Disconnect the provider |
| `GET` | `/api/nowplaying/config/overlay/{channel}` | Anonymous | Get overlay config |
| `GET` | `/api/nowplaying/now/{channel}` | Anonymous | Get the current track |
| `POST` | `/api/nowplaying/test` | JWT | Send a test track to the overlay |
| `GET` | `/api/spotify/authorize-url` | JWT | Get the Spotify OAuth URL |
| `GET` | `/api/spotify/callback` | Anonymous | Spotify OAuth callback |
| `GET` | `/api/spotify/status` | JWT | Check the Spotify connection |

---

## Song Request Overlay

The queue player for [Song Request](COMMANDS.md#song-request-commands). It comes in two forms, each with its own design:

| Form | URL | What it does |
|------|-----|--------------|
| Player | `/overlay/songrequest?channel={name}&key={playerKey}` | Plays the audio. The queue does not advance without it. `{playerKey}` is private to the channel: do not share it, and regenerate it from the dashboard if it leaks |
| Display only | `/overlay/songrequest?channel={name}` | Shows "now playing" without audio, for another scene |

### Design

The design tabs (Theme, Elements, Typography, Animations, Editor) share the music-overlay engine: ready-made themes, per-element typography, entry/exit animations, a visual canvas editor with starting layouts and saved templates. The number of saved templates depends on the supporter tier. The overlay design is served publicly (without the player key) at `GET /api/public/song-request/{channel}/overlay`.

### Real-time

The player, the display overlay, the dashboard and the public queue page all listen to the `SongRequestHub` SignalR hub (`/hubs/songrequest`).

### Audio and VODs

Requested music can mute Twitch VODs. In OBS, enable "Control audio via OBS" on the player source, leave it on a single track in Advanced Audio Properties, and set a different track for "Twitch VOD Track".

---

## Wheel Overlay

The overlay of a prize or raffle wheel (see [Wheel and Raffle Commands](COMMANDS.md#wheel-and-raffle-commands)). Every wheel has its own link:

`/overlay/rueda?channel={name}&wheel={slug}`

The link carries no key: anyone who has it can see the overlay but cannot change anything. The background is transparent. The overlay data is public and uncached, served by `GET /api/wheel/overlay?channel={name}&wheel={slug}`; the bot decides every result and the overlay only animates it.

### Look

Colors and palette, center image, spin motion (duration, turns, easing), visibility (while spinning, always, or during sign-ups on raffle wheels), celebration (confetti, flash or none), per-event sounds and typography, plus a canvas editor to place the wheel, winner card, watermark, background and your own text and image pieces. The Decatron watermark can be hidden from the Premium tier.

---

## Tips Overlay

Shows donation alerts when viewers send tips through PayPal.

### Alert modes

| Mode | Description |
|------|-------------|
| **Basic** | Independent alert system with tiers, media, TTS and variants |
| **Timer** | Delegates the alert to the Timer Extension (adds time according to the donation amount) |

### Donation flow

```mermaid
sequenceDiagram
    participant Viewer
    participant DonationPage as /tip/{channel}
    participant PayPal
    participant Backend as Decatron Backend
    participant Overlay as Tips Overlay

    Viewer->>DonationPage: Visit donation page
    Viewer->>DonationPage: Enter name, amount, message
    DonationPage->>PayPal: Create order
    PayPal-->>Viewer: Show payment
    Viewer->>PayPal: Approve payment
    PayPal->>Backend: Capture order
    Backend->>Backend: Process tip, generate TTS
    Backend->>Overlay: SignalR alert
    Overlay->>Overlay: Play alert (sound + video + TTS)
```

### Configuration tabs

General, Page, Alerts, Timer, Security and History. General covers the PayPal connection, amounts and currency; Page the public `/tip/{channel}` donation page; Alerts the media, animation, TTS voice and tiers; Timer the time added per currency unit; History the past donations, top donors and totals.

### Tips API

| Method | Endpoint | Auth | Description |
|--------|----------|------|-------------|
| `GET` | `/api/tips/config` | JWT | Get configuration |
| `POST` | `/api/tips/config` | JWT | Save configuration |
| `GET` | `/api/tips/page/{channel}` | Anonymous | Public donation page config |
| `GET` | `/api/tips/paypal/connect` | JWT | Start the PayPal OAuth flow |
| `POST` | `/api/tips/paypal/disconnect` | JWT | Disconnect PayPal |
| `POST` | `/api/tips/paypal/create-order` | Anonymous | Create a PayPal order |
| `POST` | `/api/tips/paypal/capture-order` | Anonymous | Capture a completed payment |
| `GET` | `/api/tips/history` | JWT | Donation history |
| `GET` | `/api/tips/top-donors` | JWT | Top donors by period |
| `GET` | `/api/tips/statistics` | JWT | Donation statistics |
| `POST` | `/api/tips/test` | JWT | Send a test alert |

---

## Shoutout Overlay

Shows a visual shoutout card when a moderator or the broadcaster uses `!so @username` in chat, with the target's profile and latest clip (downloaded with `yt-dlp`).

### Features

- Profile picture and name
- Latest clip playback
- Customizable text lines
- Drag-and-drop layout editor
- Automatic shoutouts and permissions
- Duration 5-60 s and cooldown 0-300 s (validated by the backend)

### Configuration tabs

Guide, General, Clip, Theme, Elements, Text, Animations, Editor, Automatic and Permissions.

### Shoutout API

| Method | Endpoint | Auth | Description |
|--------|----------|------|-------------|
| `GET` | `/api/shoutout/config` | JWT | Get configuration |
| `POST` | `/api/shoutout/config` | JWT | Save configuration |
| `GET` | `/api/shoutout/config/overlay/{channel}` | Anonymous | Get overlay config |
| `POST` | `/api/shoutout/test` | JWT | Send a test shoutout |
| `GET` | `/api/shoutout/history` | JWT | Shoutout history |

---

## Promo Overlay

Shows Decatron cards and banners on stream on their own (`/overlay/promo`), published from a global catalog managed by the owner. The server decides which piece shows and when; the browser only draws it. Twitch and Kick share one OBS source.

### How it works

1. The overlay asks `GET /api/promo/resolve/{alias}` for the account key, the screen zones and the streamer's language, then joins `overlay_{key}` and calls `RegisterOverlay(key, "promo")` and `SetOverlayVariant`.
2. Each zone asks `GET /api/promo/next/{alias}?zone=...&source=...` and gets either a piece (design, content, seconds) or a number of seconds to wait. It draws the piece for that time, removes it and asks again.
3. Selection (`PromoPlayback`): only published pieces of the zone that are inside their dates, match the platform and the allowed channels; the highest priority wins, the previous piece is not repeated if another exists, and ties are drawn by weight.
4. Care for the chat: a minimum pause between two pieces of a zone and a cap of seconds of promotion per hour (defaults 60 s and 600 s, set by the owner). The streamer can only be more discreet, never more insistent.
5. Emergency: a published piece of kind `emergency` replaces every other piece. The overlay asks `GET /api/promo/emergency/{alias}` every 15 s; while one is active, normal rotation stops and the piece stays on screen until the owner unpublishes it or it expires. It ignores the pause between pieces, the hourly cap and what the streamer switched off, and does not count as a view.
6. `{{commands}}` is filled by the overlay with up to five public commands of the channel (`/api/public/commands/{channel}`), without one- or two-letter aliases.

### Configuration tabs

Guide, What is shown (turn pieces on or off), Timing (duration per piece), Position (drag zones on a 1920×1080 canvas; the overlay re-reads zones every 20 s), Design (template among those of the piece's zone, size and, if the template allows it, colors, fixed texts and font) and Settings (pause everything, longer pause between pieces, fewer seconds per hour, chat command). Per-streamer choices live in `promo_channel_settings` (tenant table with RLS). Each piece delivered to an overlay adds one to a daily counter (`promo_view_counts` per account, with RLS, and `promo_piece_daily` global); nothing that identifies viewers is stored. Phase 4 (statistics): both counters also add `seconds` (time on screen = the piece's duration at delivery); own cards are counted per channel in `promo_own_card_counts` (tenant table with RLS, deleted with the card). `CountViewAsync` purges the per-channel history older than 90 days once a day (`promo_purge_old_views`, SECURITY DEFINER); the global `promo_piece_daily` is never purged. The owner's «turned off in N channels» comes from `promo_disabled_counts()` (also SECURITY DEFINER, since `promo_channel_settings` has RLS). **Fixed pieces** (`promo_pieces.is_pinned`, set by the owner; not for `emergency`): on the free plan (`PromoFreeMinimum.IsFree`: no tier or `free`; paid plans have nothing mandatory) a fixed piece cannot be turned off (`PromoPlayback.EffectiveDisabled`, applied in `GET /api/promo/next`, `!dpromo list`, the catalog and `PUT promo-panel/settings`, which drops them from the list) and the streamer's duration and size cannot go below the owner's (`PromoOverrides.ApplyToPiece(..., pinnedLocked)`; `PUT promo-panel/piece/{id}` answers `pinnedFloor`). **Free plan minimum** (stage 2, migration `Add_Promo_Free_Minimum.sql`): on free accounts, `GET /api/promo/next` plays the zone's fixed piece if it never showed on that overlay or if its last showing (from the rotation or from this minimum, `PromoPlayback.State.PinnedLastShown`) was `promo_settings.free_min_interval_minutes` (default 15, 5-240) or more ago (`PromoFreeMinimum.Due`), for `free_min_duration_seconds` (default 10, 3-60; separate from the Limits minimum duration, `PromoFreeMinimum.AsMandatory`) and without waiting for the streamer's gap between pieces or hourly cap; it respects “one at a time” and the streamer's pause, and counts as a delivery. The tier comes from `TierResolver.GetEffectiveTierAsync` (1 min cache in the overlay). The panel catalog includes `freeMinimum` (`active`, `intervalMinutes`, `durationSeconds`) to explain the lock. **Clicks** (phase 4b): the QR of a piece carries the short link `https://decatron.net/r/{code}` (`PromoLinks`: `p{pieceId}-{account in base 36}` or `c{cardId}-…` for own cards; the visible text keeps the real link). `GET /r/{code}` (`PromoRedirectController`, anonymous) reads the destination from the catalog or the own card (never from the code, so it is not an open redirect; hidden cards and emergency pieces fall back to `https://decatron.net`), adds one to `clicks` in `promo_view_counts` / `promo_own_card_counts` / `promo_piece_daily` (`PromoCatalogService.CountClickAsync`, migration `Add_Promo_Clicks.sql`) and redirects with `Cache-Control: no-store`. One click per person and link per 10 minutes (a hash of IP+code kept only in memory, never stored) and link previews/crawlers (`PromoLinks.LooksAutomated`) are not counted. Needs `location /r/` proxied to the backend in nginx. Panel tab **Statistics** (`GET /api/promo-panel/stats?days=7|30|90`) and admin tab (`GET /api/admin/promo/stats?days=30|90|365`): bars per day with exact figure on hover, table view and ranking. **Third-party advertising** (phase 6): the owner can load pieces with `origin = 'tercero'` (`advertiser_name`, `advertiser_note` in `promo_pieces`; migration `Add_Promo_Third_Party.sql`). They are never fixed or emergency (`PromoValidator`). A channel only receives them if it turned on `promo_channel_settings.accept_third_party` (off by default; `PUT promo-panel/settings` field `acceptThirdParty`): `PromoPlayback.IsEligible(..., acceptThirdParty)` filters them in `GET /api/promo/next`, «Show now», triggers and `!dpromo`, and the panel catalog hides them when not accepted. `GET /api/promo/next` returns `sponsored: true` and the overlay draws the fixed «Ad» / «Publicidad» label itself (`SponsoredTag` in `PromoOverlay.tsx`), outside any template. The owner downloads a CSV (`GET /api/admin/promo/report?advertiser=&from=&to=`, `PromoReport`, max 366 days, formula-safe cells, TOTAL row) from the admin Statistics tab. **Measured audience** (phase 7 groundwork): `PromoAudienceService` (singleton + background service, all in memory) samples every 5 minutes, only accounts whose overlay asked for pieces in the last 20 minutes, whether they are live and how many viewers they have: Twitch with `Get Streams` and `Get Channel Information` (`is_branded_content`), Kick with `GET /public/v1/users/livestreams` (app token via `client_credentials` in `KickOAuthClient.GetAppTokenAsync`; no scopes). A reading older than 12 minutes (or none, e.g. after a restart) counts as «not live». `CountViewAsync(..., live, viewers)` adds `live_views` and `viewers_sum` (migration `Add_Promo_Audience.sql`) to `promo_view_counts` and `promo_piece_daily`, besides `views`/`seconds`, which do not change; average = `viewers_sum / live_views`. The CSV gains `live_views` and `avg_viewers` columns. On Twitch a third-party piece only plays if the channel has branded content enabled (`PromoAudience.ThirdPartyAllowed`; with no recent reading it does not play; Kick does not expose that field so it is not required; it can be turned off with `PromoOverlay:RequireBrandedContentOnTwitch`). The streamer panel explains it: `GET /api/promo-panel/catalog` brings `audience` and `GET /api/promo-panel/audience` refreshes it (`PromoAudience.Describe`: `ready`, `needsBranded`, `unknown`, `notRequired`); in Settings (next to «Accept third-party advertising») and in «What is shown» it shows why a piece does not play (`ThirdPartyStatus.tsx`; «branded content missing» is not an error). The owner sees in the admin Statistics tab the channels that accept third parties and their status (`GET /api/admin/promo/third-party-channels`; `promo_third_party_channels()` SECURITY DEFINER function, migration `Add_Promo_Third_Party_Channels.sql`); there is only data for accounts whose overlay was open in the last 20 minutes. No billing or payouts yet (plan §11, phase 7).

Chat command: off by default, per account (`cmd_enabled`, `cmd_name` default `dpromo`, `cmd_cooldown_seconds`, `cmd_min_role` moderator|vip|subscriber|everyone, in `promo_channel_settings`). `PromoCommandService` is called from `CommandService` (Twitch and Kick) after the clip command and only if the plan has `module.ov_promo`. Subcommands: `list`, `show <name>`, `pause`, `resume` (also in Spanish). `show` leaves the piece in the in-memory state of the account (`PromoPlayback.State.Forced`, expires in 90 s) and the next `GET /api/promo/next` for its zone returns it, ignoring pause and switched-off pieces; it does not skip an emergency. When saving, the name is rejected if it matches a bot command (`CommandService.IsReservedCommandName`) or an active custom command (`cmdReserved`, `cmdCustom`, `cmdInvalid`). The streamer and the Lead Moderator always pass the role check; replies come from `Resources/bot-messages` group `dpromo`.

Two layers: the owner sets the default and the **limits** (`promo_settings`: min/max duration, min/max size in %, maximum zone margin); the streamer saves their own changes apart (`promo_piece_overrides`: duration, template, size; `promo_zone_overrides`: anchor and margins; both tenant tables with RLS) and can go back to the owner's value by deleting the row. The owner also declares in each template's design what the streamer may change (`slots`: colors, fixed texts and fonts, each pointing at properties from a closed list of elements); the streamer saves one value per setting in `promo_template_overrides` (validated JSON: colors with the design's strict expression, fonts from the list, texts without HTML and with known variables), and `GET /api/promo/next` returns `style` with what is in force (values of settings the owner removed are dropped) so the overlay applies it on a copy of the design. **My promos** (own cards, `promo_own_cards`, tenant table with RLS): text, icon, https link and optional QR, zone, template, duration and interval; count per tier 10 / 20 / 40 / 80 / 200 (`PromoOwnCards.MaxCards`). **Image** (phase 5, `image_media_id` + `image_url` in `promo_own_cards`, migration `Add_Promo_Card_Image.sql`): one per card, `POST/DELETE /api/promo-panel/card/{id}/image`. `PromoImage.Process` looks at the content (not the extension): only real PNG/JPEG/WebP (no SVG or GIF), up to 1 MB, source up to 4096 px, resized to 1024 px, re-encoded to WebP without metadata. It is stored with a random name in the media library (`timerextensible/{channel}/promo/{guid}.webp`, `timer_media_files` category `promo`, `usage_count` 1), so it counts against the plan's storage quota (tier `media_storage_bytes` and `quota.storage_mb`, same checks as Timer); deleting the card or the image deletes the file and frees the quota. If someone deletes the file from the library the FK sets `image_media_id` to NULL and the overlay stops using it. The owner removes an image from any channel with `DELETE /api/admin/promo/own-cards/{id}/image` (`promo_own_card_clear_image`, SECURITY DEFINER). The image only shows in templates with an image element of source `piece` (default template `tarjeta-imagen`). They enter the rotation with a negative id; with `bot_per_own` = 0 (the default since 2026-11-29) there is no ratio with the bot's pieces, with a higher value they play after that many bot pieces, and if the zone has no active bot piece left they play anyway (`PromoOwnCards.OwnTurn`); none repeats before `own_min_interval_minutes` or its own interval. `!dpromo show` and `list` include them. **Variables (stage 2, F10; migration `Add_Promo_Variables.sql`):** `{{commands}}` is built on the server (`PromoCommandsText`, with the list from `PublicCommandListService`, the same as the public page, moved out of `PublicCommandsController`). On `auto`, the first `promo_settings.commands_auto_count` (5; 1-10) that anyone can use (empty or `all` restriction) show up, without 1-2 letter aliases, without the ones hidden on the public page and without those in `promo_settings.commands_excluded` (the owner's JSON list; by default Timer, `so`, `raffle` and the LoL rank/win ones, because the bot's default commands carry no permission). On `pick`, the streamer's choices show up (`promo_channel_settings.commands_mode`/`commands_pick`, up to 8, in their order, only while still active; they may also pick hidden or restricted ones). `GET /api/promo/next` returns `commandsText` (1 min cache) when the piece or its template uses `{{commands}}`; the overlay no longer calls the public list. **Own variables** (`promo_channel_settings.custom_variables`, JSON `{name: value}`; `PromoVariables`): name `^[a-z][a-z0-9_]{1,23}$` other than the system ones, value up to 120 characters without `<`/`>` or other variables; count per tier 10 / 20 / 40 / 80 / 200 (`PromoVariables.MaxCount`, row `promoVariables` in `/api/supporters/tier-limits`). Only in My promos: `PUT promo-panel/card` accepts them besides the system ones and `next` replaces them on the server (a missing one shows empty); never in bot or third-party pieces. `PromoValidator.VariableRx` and the overlay's `fillTemplate` accept digits in the name. `PromoOverrides` merges them: limits always win, the shared catalog is never modified (the merge works on a copy), and a template of another zone or a disabled one is ignored. `GET /api/promo/next` returns `scale` and uses the merged duration for the wait and for the chat command; `GET /api/promo/resolve` returns the zones with the streamer's position.

### Promo API

| Method | Endpoint | Auth | Description |
|--------|----------|------|-------------|
| `GET` | `/api/promo/resolve/{alias}` | Anonymous | Account key, zones and language for the OBS source |
| `GET` | `/api/promo/next/{alias}` | Anonymous | Next piece of a zone, or seconds to wait |
| `GET` | `/api/promo/emergency/{alias}` | Anonymous | Active emergency piece for the channel, if any |
| `GET` | `/api/promo-panel/status` | JWT + `overlays` | Connected sources by variant and warnings |
| `GET` | `/api/promo-panel/catalog` | JWT + `overlays` | Active pieces, templates, zones, limits, the streamer's choices and the free plan minimum (`freeMinimum`) |
| `GET` | `/api/promo-panel/stats` | JWT + `overlays` | Deliveries and time on screen per day, and ranking of pieces and own cards (`days` = 7, 30 or 90) |
| `PUT` | `/api/promo-panel/settings` | JWT + `overlays` | Save pause, switched-off pieces, limits, the chat command and the triggers (stream start, raid: on/off, piece, delay 0-120 s) |
| `PUT` | `/api/promo-panel/piece/{id}` | JWT + `overlays` | Streamer's own duration, template and size for a piece, within the owner's limits (all empty = back to the owner's value) |
| `PUT` | `/api/promo-panel/zone/{key}` | JWT + `overlays` | Streamer's own anchor and margins for a zone, within the owner's maximum margin |
| `DELETE` | `/api/promo-panel/zone/{key}` | JWT + `overlays` | Put the zone back where the owner placed it |
| `PUT` | `/api/promo-panel/card/{id}` | JWT + `overlays` | Creates (id 0) or edits one of the streamer's own cards (text only, https link, icon from the list); respects the tier's card count and the owner's limits |
| `DELETE` | `/api/promo-panel/card/{id}` | JWT + `overlays` | Deletes an own card |
| `POST` | `/api/promo-panel/show/{pieceId}` | JWT + `overlays` | "Show now": the overlay plays that piece on its next poll (negative id = own card); same rule as `!dpromo show` |
| `PUT` | `/api/promo-panel/commands` | JWT + `overlays` | How `{{commands}}` is built on the channel: `mode` = `auto` or `pick` and `pick` (up to 8 names, in order); returns the resulting text |
| `PUT` | `/api/promo-panel/variables` | JWT + `overlays` | Replaces the streamer's own variables (`variables` = {name: value}); count per tier |
| `PUT` | `/api/promo-panel/own-template/{id}` | JWT + `overlays` | Creates (id 0) or edits one of the streamer's own templates (`name`, `zone`, `design`, `sourceTemplateId` when duplicating); same validator as the owner with the streamer limits; count per tier |
| `DELETE` | `/api/promo-panel/own-template/{id}` | JWT + `overlays` | Deletes an own template; its promos go back to the bot template |
| `PUT` | `/api/promo-panel/template/{id}` | JWT + `overlays` | Streamer's colors, fixed texts and font for a template, only for the settings the owner declared (`slots` in the design); empty = owner's values |

**Own templates (My templates, stage 2 F11a).** Table `promo_own_templates` (tenant + RLS): name, zone, JSON design, the owner template it was duplicated from and `hidden_by_admin`. They are edited with the owner's editor, without `slots`; images are `media:<id>` from the account gallery (`timer_media_files`, checked to belong to the channel and added to its usage count) or the `asset:`/`builtin:` ones already present in an owner template. Fixed texts accept the streamer's own variables, replaced by the server when serving. Limits in `promo_settings` (`own_tpl_max_width/height`, `own_tpl_max_elements`, `own_tpl_max_kb`; defaults 1920×1080, 30 and 64 KB) and 10/20/40/80/200 per tier. An own promo uses one through `promo_own_cards.own_template_id`; if deleted, hidden or from another zone, the bot template is used. `next` returns `images` ("media:<id>" → URL) so the overlay can draw the gallery. Never used on third-party pieces.

**Own templates on bot pieces and moderation (F11b).** `promo_piece_overrides.own_template_id` stores the own template chosen for a bot piece (`PUT /api/promo-panel/piece/{id}` accepts `ownTemplateId`; never on third-party pieces). On the pinned piece of a free account the lock applies (`PromoOwnTemplates.FreeLock`): a text with `{{title}}` and a QR or a text with `{{link}}`, enabled, inside the canvas, opacity ≥ 70%, no blinking and at the owner minimum sizes, and a canvas of at least the set % of the bot template (`promo_settings.free_lock_canvas_percent`, `free_lock_title_px`, `free_lock_qr_px`, `free_lock_link_px`; defaults 60%, 20, 64 and 16 px). It is checked on save and when serving; if it fails, the bot template is used. The owner sees and hides every channel template from the admin «Streamer templates» tab (`SECURITY DEFINER` functions `promo_own_templates_all`, `promo_own_template_set_hidden` and `promo_media_public` for the image preview).

The module is `module.ov_promo`. The catalog itself (pieces, templates, zones, global limits) is edited by the owner from the admin area. The owner also sees and hides every channel's own cards from the admin tab "Own cards" (`/api/admin/promo/own-cards`); the table has RLS, so the read and the change go through the `SECURITY DEFINER` functions `promo_own_cards_all()` and `promo_own_card_set_hidden()`. **Triggers** (`promo_channel_settings.trigger_*`): `PromoTriggerService` fires on stream start (from `StreamStatusService.SetStreamOnlineAsync`, not on boot rehydration; 15 min cooldown) and on raid (from `EventAlertsService.TriggerAlertAsync("raids")`; 3 min cooldown), waits the configured delay and then either forces the chosen piece (like "Show now") or sets `RotateNowUntil` so the next rotation piece skips the wait. They respect the streamer's pause. **One piece at a time** (`promo_settings.one_at_a_time`, on by default, owner's switch in Limits): while a zone has a piece on screen, the other zones wait (`PromoPlayback.OtherZoneBusySeconds`; the wait also counts the gap), including pieces requested by command, "Show now" or a trigger. Off, each zone runs on its own. Within a zone pieces never overlap either way: the overlay loop shows one, waits for it to end and only then asks for the next.

---

## Giveaway

The giveaway overlay (`/overlay/giveaway`) shows the giveaway card with the entry command and participant count, the latest entries, a name roulette that stops on the winner, the winners with their response countdown and confetti. The roulette only runs through people who are still taking part and keeps the same names for the whole spin. It uses the same visual engine as Song Request (theme, font, enter/exit animation) and has its own editor, theme, text, animation and sound tabs. Giveaways are managed from the dashboard (tabs Create, Requirements, Weights, Active, Participants, History, Platforms, Messages, Commands, Settings, Overlay, Editor, Theme, Text, Animations, Sound and Debug).

### Features

| Feature | Description |
|---------|-------------|
| Weighted selection | Subscribers, VIPs, watch time, bits and sub streak raise the winning probability |
| Entry requirements | Follower, subscriber, minimum watch time, account age, follow age, chat messages |
| Anti-cheat | Duplicate IP detection (hashed) and multi-account detection |
| Multiple winners | Several winners plus backup winners |
| Response timeout | Re-roll or promote a backup if the winner does not answer in time |
| Winner cooldown | Recent winners cannot take part for N days |
| Chat announcements | Start, reminders, winners and no-response notices |
| Raffle system | A separate, simpler raffle with timer-session participant import |

### Giveaway API

| Method | Endpoint | Description |
|--------|----------|-------------|
| `POST` | `/api/giveaway/start` | Start a giveaway |
| `POST` | `/api/giveaway/end` | End it and select winners |
| `POST` | `/api/giveaway/cancel` | Cancel the active giveaway |
| `POST` | `/api/giveaway/reroll` | Select a winner again |
| `GET` | `/api/giveaway/active` | Active giveaway state |
| `GET` | `/api/giveaway/history` | Past giveaways |
| `GET` | `/api/giveaway/statistics` | Statistics |
| `GET` | `/api/giveaway/participants/detail` | Participants with status, weight, probability and roles |
| `POST` | `/api/giveaway/participants/{verb}` | `choose`, `reroll`, `remove`, `open`, `close` or `finish` |
| `GET` | `/api/giveaway-overlay/{alias}` | Public state snapshot for the OBS overlay |

---

## Gift Tree Overlay

The Gift Tree (`/overlay/gift-tree?channel={login}`, 1920 × 1080, transparent) shows the channel's tree on stream: gifts falling, the star being stolen, goals and each gift opening with its message, approved drawing and voice. The architecture is in [GIFT_TREE.md](GIFT_TREE.md) and the manual in `/dashboard/docs/gift-tree/overlay`.

- **Connection.** The page reads `GET /api/gift-tree/overlay/{alias}` (anonymous; snapshot and overlay key), joins `overlay_{key}` on `/hubs/overlay`, registers as `gift_tree` and declares the variant `all`: one link works for Twitch and Kick. It also works while the tree is a draft.
- **Events.** `GiftTreeState` carries the full snapshot (tree, scene, gifts, star, goals and the overlay settings) and is sent again after saving the panel or after moderation changes. `GiftTreeAlert` carries one alert with `kind`: `gift` (paid gift, never the message), `star` (star taken or stolen), `goal` (goal reached) or `open` (opened gift with message and approved drawing; an anonymous gift never reveals the account).
- **Voice.** When a gift opens, the voice configured in the panel's Voice tab is generated only if a `gift_tree` overlay is connected, and it takes the channel's audio turn (`ChannelAudioGate`). With automatic opening, only the first N gifts in a row get a voice (`overlay.maxVoicesInRow`, 10 by default).
- **Settings.** `settings.overlay` in `gift_tree_events.settings`: block positions and visibility (tree, alerts, opening, next goal, QR, Decatron brand), theme and text, animations and times, sounds, scene mode (`full`, `tree`, `snow`) with what is shown, alerts per type (switch, title with variables, layout, details, sizes, minimum USD for `gift`, filtered by the server) and the opening phases and layout (`side`, `top`, `message`, `drawing`).
- **Panel.** `/features/gift-tree`, row «OBS overlay»: Link (with «Test», `POST /api/gift-tree/overlay-simulate`, which writes nothing), Editor, Theme, Text, Animations, Sound, Scene, Alerts, Opening. `GET /api/gift-tree/overlay-status` reports connected overlays and warns when the same overlay is open more than once.

---

## Player Queue Overlay

The Player queue overlay (`/overlay/player-queue?channel={login}`, transparent) shows who is playing, who is next and how to join. The architecture is in [PLAYER_QUEUE.md](PLAYER_QUEUE.md) and the manual in `/dashboard/docs/player-queue/overlay`.

- **Connection.** The page reads `GET /api/player-queue/overlay/{alias}` (anonymous; public state, active design and overlay key), joins `overlay_{key}` on `/hubs/overlay`, registers as `player_queue` and declares its variant: `all` by default, or `twitch` / `kick` with `source=` to show only the people who joined from that platform.
- **Events.** `PlayerQueueState` carries the public state (open or closed, mode, slots, group, line with platform, role, priority and the `!listo` deadline) and is sent on every change of the queue. Riot IDs and game IDs are never included.
- **Designs.** Three base designs (full list 520 × 780, horizontal bar 1920 × 110, minimal card 440 × 390) with four blocks (header, playing now, up next, how to join) that can be moved, resized or hidden; content switches, number of people shown, custom titles, closed-queue behavior (hide or show «Queue closed»), theme, font and animations (join, called, to the end, mode change, show and hide). Only people that fit entirely are drawn; the rest become «… and N more». Designs are saved in `player_queue_designs` (up to the plan's limit) and one is active; without saved designs the overlay shows the default list.
- **Decatron card.** Shown on the free plan; it can be hidden from Supporter up (`PUT /api/player-queue/overlay-promo`).
- **Panel.** `/features/player-queue`, row «OBS overlay»: Link (three links, saved designs, Decatron card, connected overlays from `GET /api/player-queue/overlay-status`), Editor, Content, Style, Animations, with its own «Save design».

---

## Other Overlays

These overlays are configured from their own dashboard pages; their manuals are in `/dashboard/docs`.

| Overlay | What it shows | Configuration tabs |
|---------|---------------|--------------------|
| Chat (`/overlay/chat`) | Chat messages and bubbles with badges and emotes, from Twitch, Kick or both (`source`) | Guide, General, Bubbles, Messages, Sources, Emotes, Filters, Theme, Text, Animations, Editor |
| Speak chat (`/overlay/speak-chat`) | Plays chat messages and redemptions as text-to-speech | Guide, General, Activation, Voice commands, Channel voice, Voice library, Request voice, My voices, Filters, Overlay, Credits, History, Tests |
| Pets (`/overlay/pets`) | A pet that reacts to alerts, chat and commands | Pet, Behavior, Reactions, Commands, Overlay, Test |
| Games (`/overlay/games`) | Game data cards for linked game accounts | Accounts, Games, Detection, Design, Overlay |
| Live match (`/overlay/live`) | State of the match in progress | Design, Overlay |
| Gacha (`/overlay/gacha`) | Gacha pulls made by viewers | |
| Tournament (`/overlay/torneo/{token}`) | One participant's data for their stream | See [Tournament Overlay and Widget](#tournament-overlay-and-widget) |

---

## Speak Chat Overlay

Speak Chat (`/overlay/speak-chat?channel={login}`) reads chat messages aloud. The manual is in `/dashboard/docs/speak-chat`.

- **Panel.** `/features/speak-chat` (`SpeakChatConfig.tsx`, one tab per file in `speakchat/v2/`): 13 tabs with a fixed right-hand column (preview, OBS status, balance and quick test). The save button only turns on when there are changes. Texts live in `speakchat.json` (key `v2`).
- **Configuration.** One JSON document per channel in `speak_chat_configs` (`GET`/`POST /api/speakchat/config`), with the sections `global`, `activation`, `voice`, `filters` and `overlay`. Saving it sends `SpeakChatConfigChanged` to the channel's overlays; `POST /api/speakchat/overlay/reload` does the same on demand, and `GET /api/speakchat/config/overlay/{channel}` is the anonymous read used by the OBS source.
- **Activation.** `SpeakChatService.ProcessChatMessageAsync` runs for every chat message and `ProcessChannelPointRedemptionAsync` for redemptions with text. Rules are `command` (the whole command must match, followed by a space or the end of the message), `bits` (minimum bits), `channelPoints` (reward id), `roles` and `all`; the first enabled rule that matches wins. A `command` rule can carry its own `voice` (`engine` plus `standardVoice`, `pollyVoice` or `fishVoice`, merged over the channel voice), its own `cooldownSeconds` and `perUserCooldownSeconds` (absent = inherit the channel's; they use their own counters), and `noBalance` (`silence` by default or `standard`). With its own paid voice, a command checks the balance before taking the audio turn and, when it falls short, plays nothing and the bot warns in chat at most once every 5 minutes per channel and command. The number of commands with their own voice is capped by rank (`SpeakChatCommandVoice.MaxVoiceCommandsFor`: 3, 10, 30, 100, 500) and enforced on save; a config already over the cap is not trimmed, only blocked from growing. `GET /api/speakchat/config` returns `limits {max, used}`. **Twitch and Kick.** Kick chat reaches Speak Chat from `KickWebhookController` (`chat.message.sent`): the account is resolved with `AccountChannelResolver` by Kick id and the message is processed under the account's overlay key (the main row's login), so config, credits, cooldowns and the audio queue are the account's, not the platform's. `ProcessChatMessageAsync` takes `platform` (`twitch`|`kick`) and `replyChannel`; the platform is chosen with the OBS link (`?source=all|twitch|kick`, like On-screen chat), not in the config: before generating audio the service counts the connected `speak_chat` overlays that accept the message's platform (`OverlayHub.CountOverlayVariants`: `all` + that platform; an overlay with no declared variant counts as `all`) and, if there are none, the message is dropped without synthesis or charge; an old link resolves to its legacy variant (Twitch login = `twitch`), so old setups keep reading only Twitch until the «All» link is used. Bits and channel points never match Kick. A rule may still carry an optional `platform` (`all`|`twitch`|`kick`); without it the rule does not restrict, and the panel does not show it. `SpeakChatMessage` carries `platform`. The OBS overlay resolves its link with `GET /api/speakchat/resolve/{alias}`, joins `overlay_{overlayKey}`, declares its variant with `SetOverlayVariant` (`?source=all|twitch|kick`) and ignores messages of other platforms; only overlays that accept the message's platform count as listeners when releasing the audio turn. `GET /api/speakchat/status` reports connected overlays by variant and the `mixed`/`repeated` warnings. A Kick session edits the main row's config (`OwnerAsync`). Lead moderators count as moderators. A redemption can arrive twice (chat message and event), so repeats of the same channel, reward and user are dropped for 30 seconds.
- **Filters.** Global and per-user cooldowns (in memory), a maximum length that truncates at the last whole word, blocked words (case-insensitive; `filters.blockedWordsMode` is `whole` for whole words or `partial` for any fragment, and configs without the field stay partial) and blocked users. Cooldowns are only registered once the message has passed every filter.
- **Text cleanup.** `filters.cleanup` (`links`: `keep`|`remove`|`replace`, `emotes`, `repeats`, `emojis`) is applied by `SpeakChatTextCleaner` at the start of `SpeakAsync`, before `maxChars`, blocked words and charging. A config without `cleanup` is not cleaned (only Kick `[emote:id:name]` tags are fixed); a new config ships with links and emotes removed and repeated letters shortened. Emotes come from the metadata `text-without-emotes` and the account's `EmoteCatalogService` (1.5 s cap); on any failure the original text is read. `POST /api/speakchat/estimate` returns the cleaned text and the cost without generating audio, `/test` uses the same cleanup and `GET /api/speakchat/fallbacks` counts the readings of the last 7 days that fell back to the standard voice (from the credit ledger, note “Respaldo de voz premium”).
- **Voice samples.** `GET /api/tts/voice-sample?engine=piper|polly&voice=…&quality=…` (`TtsVoicesController`) synthesizes one fixed phrase per language with a catalog voice (voices outside it are refused) and returns the link; it stays in the audio cache, so only the first time costs a synthesis (Polly, one short phrase; no credits charged). The Voice library uses it to listen to standard and premium voices.
- **Usage log.** `speak_chat_usage_log` (migration `Speak_Chat_Usage_Log.sql`, per tenant, 30 days, no message text): `SpeakAsync` writes one row for every message that triggered a rule with its outcome (`spoken`, `no_audio`, `blocked_word`, `blocked_user`, `cooldown_global`, `cooldown_user`, `empty`, `no_overlay`, `no_balance`, `queue_full`, `duplicate`), engine, voice and estimated credits; a logging failure never cuts the reading. `GET /api/speakchat/usage-log?days=7|30` summarizes it by outcome, command and user. Fish synthesis can carry `FishAudio:Temperature` (0 to 1; unset = Fish's own), read live: audio already cached does not change.
- **Voice and credits.** The engine is `piper` (standard, charged to the standard quota) or `polly` (premium, charged in credits through `GenerateWithCreditsAsync`); without premium credits it falls back to the standard voice. `GET /api/speakchat/usage` returns the balance. `POST /api/speakchat/test` generates real audio for a test message and requires the feature to be on.
- **Delivery.** The generated MP3 URL goes to the overlay in a `SpeakChatMessage` event (user, text, audio URL, volume and overlay look). The overlay plays messages one at a time and keeps the balloon for the configured time. If no `speak_chat` overlay is connected the server logs a warning, since nothing will be heard.

---

## Chat Overlay and Emotes

The chat overlay (`/overlay/chat?channel={login}`, optional `source=twitch|kick`) draws the channel's chat as a list or as bubbles. The manual is in `/dashboard/docs/chat`.

- **Delivery.** `ChatOverlayService` emits `ChatMessage` to the SignalR group `overlay_{login}` only when an overlay registered itself as `chat`. Messages carry parsed fragments (text and emotes), badges and, for Twitch shared chat, the source channel (`source_broadcaster_user_*` from EventSub). Bots flagged "hide from overlay" in the bot list are dropped before emitting.
- **Configuration.** One JSON document per channel (`GET`/`PUT /api/chat-overlay/config`, section `moderation`), merged over the defaults on load so older documents keep working. `GET /api/chat-overlay/status` reports connected overlays, `POST /api/chat-overlay/test` sends a test message, and `GET /api/chat-overlay/emotes` with `POST /api/chat-overlay/emotes/refresh` expose the emote catalog used by the editor. The overlay itself reads `GET /api/chat-overlay/config/overlay/{channel}`.
- **Emote catalog.** `EmoteCatalogService` merges layers from lowest to highest priority: Decatron global set, FFZ, BTTV and 7TV globals, then the channel sets (FFZ, BTTV, 7TV) and finally the channel's own emotes. Provider results are cached (globals 6 h, channel sets 10 min, 1 min retry after an error) and the last good answer is served if a provider fails.
- **Own emotes.** `ChannelEmoteService` and `EmoteImageProcessor` validate uploads (PNG, GIF, WebP or JPEG, up to 2 MB, 8 to 2048 px, up to 150 frames), generate WebP variants at 32, 64 and 128 px tall and store them under `Emotes:AssetsPath` (served at `/uploads/emotes/{userId}/{key}/{scale}.webp`). Upload modes are `owner`, `staff` (default), `approval` and `list`; per-plan caps are 150, 400, 1000 and 3000 active emotes (`EmoteTierLimits`), with at most 100 pending per channel. Management endpoints live under `/api/channel-emotes` (section `moderation`; settings and uploaders need `control_total`).
- **Public endpoints.** `GET /api/public/emotes/{channel}` lists a channel's active emotes (absolute URLs, CORS-enabled, used by the browser extension), with upload, report and own-emote endpoints for signed-in users; the platform set is served from `/api/public/global-emotes` and managed under `/api/admin/global-emotes` (30-day trash).

---

## Tournament Overlay and Widget

Tournaments (see `/dashboard/docs/tournaments/look` in the app) have two public pieces for OBS and third-party sites. Neither needs a login and both answer with open CORS (`TournamentEmbed` policy), unlike the rest of the API.

| Piece | URL | What it is |
|-------|-----|------------|
| Participant overlay | `/overlay/torneo/{token}` | Transparent overlay for one participant's OBS. The 32-byte token is the only key; the participant (from "Mi inscripción") or the organizer can generate it, and regenerating invalidates the old one. The page polls `GET /api/overlay/torneo/{token}` (an unknown token answers 404) |
| Ranking widget | `/embed/torneo/{channel}/{edition}/ranking` | Standings for an `<iframe>` or an OBS browser source. Refreshes every 30 s. Parameters: `bg=transparent`, `layout=bar` (horizontal bar instead of a list), `limit=N` (default 20 for the list, 8 for the bar), `theme=light` or `dark`. Data: `GET /api/embed/torneo/{channel}/{edition}/ranking`, rate-limited to 60 requests per minute per IP |

Suggested sizes of the two widget links the dashboard shows: list 400 x 600, bottom bar 1920 x 80.

---

## Real-Time Architecture

Overlays communicate with the backend through SignalR hubs; most use the shared overlay hub.

### Connection flow

```mermaid
sequenceDiagram
    participant OBS as OBS Browser Source
    participant Overlay as Overlay page
    participant Hub as SignalR Hub (/hubs/overlay)
    participant Service as OverlayNotificationService
    participant Backend as Backend services

    OBS->>Overlay: Load URL
    Overlay->>Hub: Connect (automatic reconnect)
    Overlay->>Hub: JoinChannel(channel)
    Overlay->>Hub: RegisterOverlay(channel, type)
    Hub->>Hub: Add to group overlay_{channel}

    Backend->>Service: Event occurs (sub, bits, command...)
    Service->>Hub: SendToChannel(channel, event, data)
    Hub->>Overlay: Push event to the group
    Overlay->>Overlay: Render alert / update state
```

### Where events come from

```mermaid
flowchart TB
    subgraph Twitch["Twitch"]
        ES["EventSub conduit<br/>(WebSocket shards)"]
        IRC["IRC chat"]
    end

    subgraph Backend["Decatron backend (.NET 8)"]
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

    subgraph Overlays["OBS Browser Sources"]
        O["Timer, Event Alerts, Sound Alerts,<br/>Now Playing, Tips, Shoutout, Giveaway,<br/>Wheel, Chat, Pets, ..."]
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

### Key design points

1. **A shared hub with channel groups.** Overlays connect to `/hubs/overlay` and join the group `overlay_{channelName}`. Events are sent to the right group. Song Request uses `/hubs/songrequest` and live translation `/hubs/translation`.
2. **OverlayNotificationService is the central dispatcher.** Backend services use it, through `IHubContext<OverlayHub>`, to send messages without a SignalR connection of their own.
3. **Anonymous access.** Overlay endpoints and hub connections need no authentication, because OBS Browser Sources cannot send a JWT. The channel name in the URL is the routing key; the Song Request player also requires its private key.
4. **Platform variant.** After registering, an overlay can tell the hub which variant it shows (`all`, `twitch` or `kick`) with `SetOverlayVariant`.
5. **Alert queues.** Overlays that show sequential alerts (Event Alerts, Sound Alerts, Tips) keep an internal queue so alerts play one at a time, in order.

---

## SignalR Events Reference

### Hub methods (client to server) on `/hubs/overlay`

| Method | Parameters | Description |
|--------|------------|-------------|
| `JoinChannel` | `channel: string` | Subscribe to a channel's overlay group |
| `LeaveChannel` | `channel: string` | Unsubscribe from a channel's group |
| `RegisterOverlay` | `channel: string, overlayType: string` | Say which overlay this connection is (call right after `JoinChannel`) |
| `SetOverlayVariant` | `variant: string` | `all`, `twitch` or `kick` (call after `RegisterOverlay`) |

### Server to client events

| Event | Payload | Used by |
|-------|---------|---------|
| `ShowShoutout` | Shoutout data (user info, clip URL, config) | Shoutout |
| `ShowEventAlert` | Alert data (type, username, amount, media, TTS URLs) | Event Alerts |
| `EventAlertsConfigChanged` | Config data | Event Alerts |
| `ShowSoundAlert` | Media URL, config, styles | Sound Alerts |
| `ShowTipAlert` | Donor, amount, message, media, TTS | Tips |
| `ConfigurationChanged` | `{ channel }` | Overlays that reload their config |
| `RefreshOverlay` | none | Force a refresh |
| `StartTimer`, `PauseTimer`, `ResumeTimer`, `ResetTimer`, `StopTimer` | Timer state | Timer |
| `AddTime` | `{ seconds, source, username }` | Timer |
| `TimerTick` | `{ remainingSeconds }` | Timer |
| `TimerEventAlert` | Event type, username, time added, media | Timer |
| `TimerStateUpdate` | Full timer state | Timer |
| `TimerCommandExecuted` | `{ command, parameters }` | Timer |
| `HappyHourStarted`, `HappyHourEnded` | Happy hour window | Timer |
| `NowPlayingUpdate` | Title, artist, album art, progress | Now Playing |
| `NowPlayingStopped` | none | Now Playing |
| `GiveawayParticipantJoined` | Participant data | Giveaway |
| `WheelSpin`, `WheelRaffleJoin`, `WheelConfigChanged` | Spin result, participant, config | Wheel |
| `GachaPull` | Pull result | Gacha |
| `PetEvent`, `PetConfigChanged` | Pet stimulus, config | Pets |
| `GameOverlayState`, `GameOverlayConfigChanged`, `LiveMatchState`, `LiveOverlayConfigChanged` | Match state, config | Games, Live match |
| `ChatMessage` | Chat line with badges and emotes | Chat |
| `GiftTreeState`, `GiftTreeAlert` | Tree snapshot; alert (`gift`, `star`, `goal`, `open`) | Gift Tree |
| `PlayerQueueState` | Public queue state (no Riot ID or game ID) | Player queue |
