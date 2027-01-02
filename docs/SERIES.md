# Minecraft series (`/features/series`)

> Español: [es/SERIES.md](es/SERIES.md)

The streamer organizes a Minecraft series and decides who plays. They create it in the dashboard (modpack or version, their server address, rules and entry requirement) and their community asks to join from Decatron Launcher. It works the same for Twitch and Kick.

**Status: being tested.** Only pilot channels can see it (see [Configuration](#configuration)). The dashboard, the launcher and the server gate already work together.

## How it is built

| Part | Where | What it does |
|---|---|---|
| Pure rules | `Decatron.Services/Series/SeriesRules.cs` | Data validation, server address, statuses and who gets in |
| Store | `SeriesStore.cs` | Every operation on the tables with an injected clock: create, edit, change status, ask to join, accept, reject, remove and block |
| Color and links | `SeriesLook.cs` + `series-extension/accent.ts` | Which links are valid for each network, and the color adjusted so it can be read |
| Sponsors | `SeriesSponsors.cs` | What is stored for each one, their order and the plan limit |
| News | `SeriesNews.cs` | Publish, edit, pin and delete |
| Calendar | `SeriesEvents.cs` | Date calculation with its time zone, limits and changes to a single date |
| Notices | `SeriesNotices.cs` (rules), `SeriesNoticeService.cs` (sends every minute) + `SeriesController.Notices.cs` | What is announced on Discord and in the chat, its texts, the queue and the retries |
| Banner | `SeriesBanner.cs` + `series-extension/banner.ts` | What is stored of the design, and the function that draws it in the browser |
| Inside Minecraft | `SeriesGameLook.cs`, `SeriesGameLive.cs`, `SeriesGameImages.cs`, `SeriesTemplates.cs`, `SoundMediaProcessor.cs` + `series-extension/game/` | What is stored of the design, the live data, images and GIFs, the song, own templates, and the drawing in the browser |
| Service | `SeriesService.cs` (singleton) | Entry point: database context, owner, plan limits and images |
| Modpacks | `ModrinthPacks.cs` | Searches Modrinth modpacks and checks the chosen version when saving |
| Own modpack | `SeriesPackFile.cs`, `SeriesPacks.cs`, `SeriesPackDisk.cs` + `SeriesController.Packs.cs` + `series-extension/pack/` | Reads and checks the file in the browser; validates the upload, keeps the versions and publishes them |
| Server gate | `SeriesGate.cs` + `SeriesGateController.cs` | The series key and the list of Minecraft accounts that can join |
| Plan limits | `SeriesTierLimits.cs` | Active series, saved series, sponsors and players |
| Controller | `Decatron.Controllers/SeriesController.cs` | Dashboard API and public images |
| Dashboard | `ClientApp/src/pages/features/SeriesConfig.tsx` + `series-extension/` | Guide, My series and Blocked; each series has General, Look, News, Calendar, Notices, Game and server, Who gets in, Requests and Players |
| Texts | `ClientApp/public/locales/{es,en}/series.json` | Dashboard and error messages |

## Data model

Migration `Decatron.Data/Migrations/Add_Series.sql` (idempotent; tables per tenant with row-level security, plus the plan module `module.series`).

| Table | Purpose |
|---|---|
| `game_series` | The series: public code, details, status, dates, version, modpack, address, rules, question and requirement (`entry`, jsonb) |
| `game_series_members` | One row per person and series: Decatron account, Minecraft account, answer and status |
| `game_series_blocks` | The streamer's blocks; an empty `series_id` means all their series |
| `game_series_events` | Calendar events, in local time with their zone, and the canceled or moved dates (migration `Add_Series_Events.sql`) |
| `game_series_notices` | Notices sent, waiting or failed; a unique key keeps each one from going out twice (migration `Add_Series_Notices.sql`). Each series' settings live in `game_series.notices` (jsonb); empty means all off |
| `game_series_news` | The series' news (migration `Add_Series_News.sql`). Sponsors live in `game_series.sponsors` (jsonb) |
| `game_series_packs` | Versions of the own modpack: details, mods, check results, test and publication (migration `Add_Series_Packs.sql`). The published one is in `game_series.own_pack_id`; the file is on disk |
| `game_series_gates` | Server gate: key hash and last signal (migration `Add_Series_Gate.sql`). Custom messages live in `game_series.gate_messages` (`Add_Series_Gate_Messages.sql`) |
| `game_series_templates` | Own “Inside Minecraft” templates (migration `Add_Series_Game_Look.sql`). Each series' design lives in `game_series.game_look` (jsonb) |

## Important rules

- **Series statuses:** `draft`, `open` (taking requests), `closed` (no new requests; accepted players stay) and `ended` (archived). Open and closed count as active. Opening requires the Minecraft version, and an active series can't be deleted.
- **Requirement:** anyone, followers (with optional minimum days), subscribers (with a minimum tier), VIPs, moderators or only a list of names. People invited by name always get in without review.
- **Approval:** manual review, or direct entry for whoever meets the requirement while there's room.
- **A role is never guessed.** If the platform doesn't let us know it, the request stays for review with a notice. The dashboard doesn't show anyone's role.
- An accepted player who loses their role stays in the series until the streamer removes them.
- Someone rejected or removed can't ask again; the streamer can still accept them later.
- A Minecraft account can only be in each series once.
- **The server address** can only be seen and changed by the channel owner; the dashboard shows it covered. Moderators only know whether it is set and players never see it: the launcher receives it when they press “Play”. The player's computer connects to it, so hiding it completely isn't possible: what protects the server is the gate. Local network addresses are not accepted.
- Deleting a series deletes its requests, players, its own blocks and its images.

## Images

| | Thumbnail | Banner |
|---|---|---|
| Where it shows | List of series | Top of the series page |
| Size | Up to 1280×720 | Exactly 1920×480 |
| Where it is edited | General tab | Look tab |

The banner is built with the overlay editor: a background (color, two colors or an image) and up to 12 text or image layers. The browser draws it and uploads the finished image together with the design, which is stored in `banner_design` so it can be edited again (migration `Add_Series_Banner.sql`). The server cleans the design and only accepts images uploaded to that same series. Saving deletes the ones no longer used. Without a banner, the launcher shows the whole thumbnail over a blurred background.

### Logo, Home background, color and links

Edited in the Look tab (migration `Add_Series_Look.sql`).

| | Where it shows in the launcher | Rules |
|---|---|---|
| Logo (`logo_url`) | List, series page and Home | Reduced to 512×512 at most, keeping transparency. Saved on upload |
| Background (`background_url`) | Home, with the series' instance selected | Reduced to 2560×1440 at most. Without one, the thumbnail is used |
| Color (`accent`) | Buttons and details on the series page, Home and “Play” | `#rrggbb`. The launcher lightens or darkens it for each theme until it can be read; the dashboard shows the result. Empty = the launcher's color |
| Links (`links`) | Series page and Home, as buttons that open the browser | One per network: Twitch, Kick, YouTube, Discord, TikTok, Instagram, X and website. A username or a link works, and the link must belong to that network; for Discord, an invite. Stored as `https` links |

The launcher remembers the last look it saw for each series. Offline it keeps the name, color and links; images need internet.

In short windows the launcher trims a little from the top and bottom: the editor marks the area that is always visible (from 72 to 408 px).

## Inside Minecraft

The tab of the same name sets how five game screens look (loading, joining, main menu, pause and disconnected). Free on every plan. It shows with Decatron Launcher 0.2.13 or later, in series with Fabric or without mods (26.4.1, 1.21.1 and 1.20.1), NeoForge (26.4.1 and 1.21.1) and Forge (1.20.1); in other versions the game looks the same as always and the dashboard says so.

The launcher asks for the design when playing (`GET /api/launcher/series/{code}/game-look`) and downloads only the images and the song it is missing.

**Live data.** A text can show the server status; a box, the news, the rules or the next event; and the social links part, the series' own. It is chosen in the editor under “What it shows”; the factory templates come that way and saved designs don't change by themselves.

| Data | What it shows | If there is none |
|---|---|---|
| Server | Online and how many are playing, or not responding (over 75 seconds without hearing from the gate) | The text the streamer wrote |
| News | The pinned post or the latest: title and up to 160 letters of the text | The box is not shown |
| Rules | One per line, up to 11 | The box is not shown |
| Networks | Those in the Look tab | The part is not shown |
| Next event | The next one in the calendar that isn't canceled: title, day, time and, when less than 12 hours are left, how long is left. In each player's time | The box is not shown |

While the game is open, the launcher asks for them again every minute (`GET …/game-look/live`) and leaves them in a file the mod rereads; the mod never goes online. After 5 minutes without new data, it stops showing the server. A launcher older than 0.2.15 gets the design with the current data already in place and without the server (`SeriesGameLive.cs`).

The next event shows with Decatron Launcher 0.2.19 or later, which asks for it with `events=true`; older ones get the design without that box. The mod writes the time and how long is left, so it stays right even if the connection drops (`Soon.java` in the launcher's repository).

**Music.** One song per series, optional. It is uploaded in the “Music” card (MP3, WAV, OGG, M4A or AAC, up to 20 MB and 5 minutes) after confirming it can be used; the bot converts it to OGG with its volume evened out (`SoundMediaProcessor.ConvertSongAsync`). It plays with Decatron Launcher 0.2.16 or later.

- The streamer chooses the volume and the screens: joining, main menu and disconnected are on by default; pause is off. It doesn't play while loading, because Minecraft turns the sound on when loading ends.
- It replaces Minecraft's menu music. When joining the world it fades out in about 2 seconds and the game's music takes over.
- It respects each player's “Master” and “Music” volumes. The menu has a button to mute it, which can be moved but not removed; the choice is remembered per series.
- If it could not be downloaded or is damaged, the game opens anyway, without music.
- Changing the template doesn't remove the song. Up to 5 songs stored per series, counting the ones replaced that day.

- The canvas is 1920×1080. Parts: text, image or GIF, button, text box and social links; up to 60 per screen. Texts in Spanish and English; `{name}` and `{NAME}` insert the series name.
- What the game needs (Mojang logo, bar, status, reason, version, Cancel, Options, Quit, Disconnect and Go to menu) can be moved and restyled but not removed: if it is missing, the server puts it back.
- The background is shared by all screens or specific to one. The pause screen shows the world.
- Images are stored as PNG. A GIF becomes a sheet of up to 60 frames. Each screen can take up to 64 MB of memory; the dashboard shows the meter.
- Factory templates: Cinema, Adventure, Horror and Blank. Each streamer can save up to 20 of their own and use them in any of their series; images are copied.
- The design is saved with the “Save” button. Unused images are deleted the next day.

`game/draw.ts` draws the same way as the `game-look` mod in the launcher repository (`Stage.java`, `Lines.java`, `Motion.java`), and `SeriesGameLook.cs` cleans the same fields that `Design.java` reads. If one changes, all three change.

## Own modpack

Game and server tab. Only the channel owner uploads and publishes it; moderators see whether there is one. It is played with Decatron Launcher 0.2.17 or later; an earlier one shows an error and doesn't join.

1. **File:** a `.mrpack` or the `.zip` exported by Prism Launcher or MultiMC. CurseForge files don't work. Fabric, Quilt, Forge or NeoForge.
2. **Read in the browser** (`pack/`): every mod, texture pack and shader is looked up on Modrinth by its hash. Those found are downloaded from there; only the rest and the settings are uploaded. From an instance, only the modpack folders are taken; worlds, screenshots, saved servers, logs and programs are left out and listed.
3. **Check:** reads each mod's metadata and reports what is missing, versions that don't fit, mods declared incompatible, another Minecraft version and mods for another loader. Certain failures block; doubtful ones are warnings. A clash nobody declared can't be known.
4. **Permissions:** whatever isn't on Modrinth is confirmed one by one or removed. Who confirmed it is logged.
5. **Draft:** one per series. The owner tests it in their launcher. If the check says it won't open, it can only be published after testing.
6. **Publish:** sets the series' Minecraft version and loader. The last 3 published versions are kept and any can be restored. Choosing a Modrinth one replaces it.

The server doesn't trust the browser: it only accepts `.jar` files inside `mods/`, downloads from `cdn.modrinth.com`, paths that stay inside the game folder, and no programs or symbolic links. The files aren't public. Up to 10,000 files and 2 GB uncompressed. With less than 5 GB free on the server, modpacks aren't accepted.

## News and sponsors

The launcher shows them on the series page. Sponsors, never inside Minecraft; the news post, only if the design includes it.

**News** (News tab): a title of 3 to 80 letters, text of up to 1500 and an optional image, reduced to 1280×720 at most. Posts are published right away, without the “Save” button. At most one is pinned: pinning another unpins the previous one. The date is the publishing date and doesn't change when editing. Up to 30 per series, the same on every plan.

**Sponsors** (Look tab): name, website and logo, in the order the streamer chooses. Only the name is required; the website must be a public address and the logo is reduced to 512×512 at most. They are saved with the “Save” button.

| Plan | Sponsors per series |
|---|---|
| Free | 5 |
| Supporter | 10 |
| Premium | 20 |
| Patrocinador | 30 |
| Fundador | 40 |

Someone who moves to a lower plan keeps the ones they had but can't add more.

## Calendar

Calendar tab. An event has a title (3 to 80 letters), day and time, time zone, an optional length (5 minutes to 24 hours), optional details (up to 300 letters) and can repeat every week, with or without a last day. It is published right away, without the “Save” button.

- The streamer's local time is stored, not universal time: a weekly event stays at the same time when daylight saving changes. Each person sees it in their computer's time.
- A single date can be canceled or moved (up to 60 days) without touching the others, and put back. If the event's day changes, changes to dates that no longer apply are forgotten.
- The launcher receives the 8 closest dates, including canceled ones and the one in progress. An event without a length is shown for two hours from its start. An ended series sends none.
- A weekly one counts as one event. Finished ones don't count toward the limit and the last 20 are kept.

## Notices

Notices tab. Everything starts turned off and only works while the series is open or closed to requests.

| Notice | Where | When |
|---|---|---|
| Before each event | Discord; Twitch and Kick chat | 10, 30 or 60 minutes before each date. In the chat, only if the channel is live on that platform and the bot is on |
| Before each event | Decatron Launcher | 10, 30 or 60 minutes before, to accepted players who have it open |
| Changed or canceled date | Discord | One minute after the last change |
| News | Discord | One minute after publishing, with its text and image |

- **Discord:** a server already linked to the channel, a channel where the bot can write and, optionally, a role to mention. No other mention in the text notifies anyone. Only the channel owner or someone with full control can change this part; moderators see it and can change the chat part.
- **Texts:** up to 300 letters on Discord and in the chat. An empty one uses the default, in the channel's language. Data, in either language: `{event}`, `{minutes}`, `{time}`, `{date}`, `{news}`, `{series}`, `{channel}`. Discord shows each person their own time; the chat uses the event's time zone.
- **Decatron Launcher:** from version 0.2.19, with one text in Spanish and another in English; each person reads the one for their launcher, in their own time. Each one can turn off the notices of one series or all of them. The launcher asks every five minutes which events are in the next 24 hours and asks again before notifying, so it doesn't announce one that was just canceled. A moderator can change it. These notices aren't listed under “Last notice”, because each launcher shows its own.
- **Changes:** undoing one within that minute sends nothing. A moved date gets a new notice before its new time. Adding or deleting an event, changing only its title or details, or editing news isn't announced.
- **Failures:** if Discord doesn't respond it is tried again every minute, for up to one hour or until the event starts. If the channel, the role or the permission is missing it isn't tried again. The tab shows the last notice for each place and, if it failed, why.
- **Test:** the button sends the message marked as a test, without mentioning anyone. In the chat it is sent even if the channel isn't live.

## API

Everything requires a session, the `module.series` module, the `moderation` level on the channel and a channel with series available. The route list is in [API.md](API.md#series). The series images are public: `GET /api/public/series/assets/{seriesId}/{file}`.

## Decatron Launcher

Routes under `/api/launcher/series` (`LauncherSeriesController`), with the person's OAuth session and the `action:series` scope. Up to 60 requests per minute and person.

| Method | Route | What it does |
|---|---|---|
| `GET` | `/api/launcher/series` | `mine` (the person's) and `open` (public ones taking requests) |
| `GET` | `/api/launcher/series/{code}` | Details and the person's situation. Carries `hasAddress`, never the address |
| `GET` | `/api/launcher/series/{code}/game-look` | The design of the game screens. With `?live=true`, the live data comes separately in `live`; with `&events=true`, the next events too |
| `GET` | `/api/launcher/series/{code}/game-look/live` | Only the live data |
| `GET` | `/api/launcher/series/event-notices` | The events in the next 24 hours of the series where the person is accepted and the notice is on, with their texts |
| `POST` | `/api/launcher/series/{code}/play` | Gives a pass for the gate and `serverAddress`, only to an accepted player while the series is active. Repeated every `renewSeconds` while the game is open |
| `POST` | `/api/launcher/series/{code}/stop` | Returns the pass when the game closes |
| `POST` | `/api/launcher/series/minecraft-proof` | Gives a single-use `serverId`, valid for five minutes |
| `POST` | `/api/launcher/series/{code}/join` | `mcName`, `answer`, `acceptRules`: asks to join |
| `POST` | `/api/launcher/series/{code}/leave` | Leaves the series or withdraws the request |

- **The Minecraft account is verified with Mojang**, the way a Minecraft server does it: the launcher presents the `serverId` with the person's session and the bot asks who presented it. The bot never receives the Minecraft token (`MinecraftProof.cs`).
- **The role** is checked live on Twitch with the streamer's session, falling back to stored data. On Kick there is only stored data, because its API doesn't allow asking (`SeriesRoleChecker.cs`). A channel with an active series that requires a role joins the periodic role sync.
- Someone invited by name counts on each platform where the streamer has a channel.
- The streamer joins their own series without review.
- Rejection reasons: `not_open`, `rules_required`, `invalid_mc`, `proof_expired`, `proof_failed`, `mojang_down`, `not_eligible`, `full`, `blocked`, `rejected`, `removed`, `mc_taken`. When playing: `cannot_play`, `no_address`.

## Server gate

An add-on for the streamer's Minecraft server. Its code is in `server-gate/` in the Decatron Launcher repository. It exists for Paper, Purpur and Spigot (a single file, 1.20.1 and later), Fabric (26.4.1, 1.21.1 and 1.20.1), NeoForge (26.4.1 and 1.21.1) and Forge (1.20.1). Players don't install anything.

1. The streamer creates the key in “Game and server”. It is shown only once: the database stores its SHA-256. One key per series; creating another cancels the previous one.
2. The key goes in `decatron-gate.properties` (`key`, `language`), in the server's `config/` or, on Paper, in `plugins/DecatronGate/`.
3. The server calls `POST /api/series-gate/sync` every 10 seconds with `Authorization: Bearer dsg_…` and gets the accepted Minecraft accounts (`players`) and those holding a pass (`passes`). It sends its Minecraft version, the add-on version and how many are playing. The call goes out from the server: no ports to open.
4. `server.properties` needs `white-list=false`: in newer versions Minecraft's own whitelist comes turned on and also rejects accepted players.

**The pass.** It is given when pressing “Play” in the launcher, lasts 10 minutes; it is renewed while the game is open and removed when it closes (`SeriesPasses.cs`, in memory). Since add-on 0.2.0 an accepted player without a pass can't join; those already playing aren't cut off if the pass expires. Add-on 0.1.0 doesn't know about passes and lets any accepted player in. Someone who opened the game with the launcher could also connect from another program with the same account while the pass lasts.

**The messages.** The streamer writes in the dashboard what people who can't join read (`SeriesGateMessages.cs`, `gate_messages` column): without “Play” (`noPass`), not in the series (`notMember`), kicked while playing (`removed`) and series not active (`inactive`). Up to 400 characters and 8 lines each, the same on every plan. Colors are written with `&` (`&a`, `&l`, `&r`) and details in braces: `{series}`, `{channel}`, `{code}`, `{launcher}` and `{player}`. They travel in `messages` of the same call, so the server isn't restarted; empty ones use the default text, in the server's language. Add-on 0.3.0 is needed.

| Situation | Who gets in |
|---|---|
| Series open, or closed to requests | Accepted players who aren't blocked and hold a pass, and operators (ops) |
| Draft or ended | Operators only |
| Kicked out or blocked while playing | Leaves on the next round |
| Decatron doesn't respond | The last saved list applies, with its passes; without a list, operators only |
| Key changed or removed (401) | Operators only; those already playing aren't cut off |
| `online-mode=false` | Nobody: Minecraft doesn't verify who each player is |

The response carries no Decatron names, roles or server address, and the series code only if it is public or the streamer put it in a message.

## Lives and public list

For a series with its own website and its own add-on that keeps lives (`SeriesLives.cs`, migration `Add_Series_Lives.sql`). The Decatron gate doesn't keep lives.

**Sending lives:** `POST /api/series-gate/lives`, with the same gate key.

```json
{ "sentAt": 1798848000000, "players": [
  { "uuid": "00000000-0000-4000-8000-000000000001", "name": "EjemploUno", "lives": 3, "deaths": 1 },
  { "uuid": "00000000-0000-4000-8000-000000000002", "name": "EjemploDos", "lives": 0, "deaths": 5, "outSince": 1798848000000, "recovered": true } ] }
```

- Always the full list: whoever is missing is shown as “hasn't joined yet”. 0 to 4 lives, up to 500 players. `outSince` only counts with 0 lives.
- It answers `saved` and `ignored` (accounts that aren't accepted; not an error). `late: true` means a newer one had already arrived. `400 invalid_lives`: something isn't valid and nothing was saved. `401`: the key doesn't work.
- The Minecraft server is in charge. Decatron keeps a copy and never sends it back.

**Reading the list:** `GET /api/public/series/{code}/players`, without a session and from any domain. It has `maxLives`, `updatedAt`, `server` and, per player, `name`, `channel`, `lives`, `deaths`, `marked`, `outSince` and `recovered`; anything missing is `null`. It is cached for 30 seconds.

- It starts off: turn it on in the Players tab. When off, or with the series as a draft or ended, it answers 404.
- Only accepted players are listed. Never the Minecraft ID, the requests or the server address. Each person's channel can be hidden.

## Plan limits

| | Free | Supporter | Premium | Sponsor | Founder |
|---|---|---|---|---|---|
| Players per series | 100 | 100 | 100 | 100 | 100 |
| Active series at once | 1 | 2 | 3 | 5 | 10 |
| Saved series | 3 | 10 | 25 | 50 | 100 |
| Own modpack, MB per version | 50 | 75 | 100 | 150 | 200 |
| Calendar events, per series | 10 | 20 | 30 | 50 | 100 |

Anything downloaded from Modrinth doesn't count towards the modpack's size.

Moving to a lower plan deletes nothing.

## Configuration

`Series` section of `appsettings.json`, read on every request:

| Key | Purpose |
|---|---|
| `OpenToAll` | `true` opens series to every channel. Defaults to `false` |
| `PilotChannels` | Pilot channels that can see them while `OpenToAll` is `false` |
| `PacksPath` | Private folder for own modpacks. Defaults to `/var/www/html/decatron/series-packs` |
| `MinFreeGb` | Minimum free space to accept modpacks. Defaults to 5 |
