# Minecraft series (`/features/series`)

> Español: [es/SERIES.md](es/SERIES.md)

The streamer organizes a Minecraft series and decides who plays. They create it in the dashboard (modpack or version, their server address, rules and entry requirement) and their community asks to join from Decatron Launcher. It works the same for Twitch and Kick.

**Status: being tested.** Only pilot channels can see it (see [Configuration](#configuration)). The dashboard is complete; asking to join from the launcher doesn't exist yet, and neither does the add-on that protects the Minecraft server.

## How it is built

| Part | Where | What it does |
|---|---|---|
| Pure rules | `Decatron.Services/Series/SeriesRules.cs` | Data validation, server address, statuses and who gets in |
| Store | `SeriesStore.cs` | Every operation on the tables with an injected clock: create, edit, change status, ask to join, accept, reject, remove and block |
| Service | `SeriesService.cs` (singleton) | Entry point: database context, owner, plan limits and images |
| Modpacks | `ModrinthPacks.cs` | Searches Modrinth modpacks and checks the chosen version when saving |
| Plan limits | `SeriesTierLimits.cs` | Active series, saved series and players |
| Controller | `Decatron.Controllers/SeriesController.cs` | Dashboard API and public images |
| Dashboard | `ClientApp/src/pages/features/SeriesConfig.tsx` + `series-extension/` | Guide, My series and Blocked; each series has General, Game and server, Who gets in, Requests and Players |
| Texts | `ClientApp/public/locales/{es,en}/series.json` | Dashboard and error messages |

## Data model

Migration `Decatron.Data/Migrations/Add_Series.sql` (idempotent; tables per tenant with row-level security, plus the plan module `module.series`).

| Table | Purpose |
|---|---|
| `game_series` | The series: public code, details, status, dates, version, modpack, address, rules, question and requirement (`entry`, jsonb) |
| `game_series_members` | One row per person and series: Decatron account, Minecraft account, answer and status |
| `game_series_blocks` | The streamer's blocks; an empty `series_id` means all their series |

## Important rules

- **Series statuses:** `draft`, `open` (taking requests), `closed` (no new requests; accepted players stay) and `ended` (archived). Open and closed count as active. Opening requires the Minecraft version, and an active series can't be deleted.
- **Requirement:** anyone, followers (with optional minimum days), subscribers (with a minimum tier), VIPs, moderators or only a list of names. People invited by name always get in without review.
- **Approval:** manual review, or direct entry for whoever meets the requirement while there's room.
- **A role is never guessed.** If the platform doesn't let us know it, the request stays for review with a notice. The dashboard doesn't show anyone's role.
- An accepted player who loses their role stays in the series until the streamer removes them.
- Someone rejected or removed can't ask again; the streamer can still accept them later.
- A Minecraft account can only be in each series once.
- **The server address** is for accepted players and those managing the series. Local network addresses are not accepted. The address alone doesn't protect the server.
- Deleting a series deletes its requests, players, its own blocks and its image.

## API

Everything requires a session, the `module.series` module, the `moderation` level on the channel and a channel with series available. The route list is in [API.md](API.md#series). The series image is public: `GET /api/public/series/assets/{seriesId}/{file}`.

## Plan limits

| | Free | Supporter | Premium | Sponsor | Founder |
|---|---|---|---|---|---|
| Players per series | 100 | 100 | 100 | 100 | 100 |
| Active series at once | 1 | 2 | 3 | 5 | 10 |
| Saved series | 3 | 10 | 25 | 50 | 100 |

Moving to a lower plan deletes nothing.

## Configuration

`Series` section of `appsettings.json`, read on every request:

| Key | Purpose |
|---|---|
| `OpenToAll` | `true` opens series to every channel. Defaults to `false` |
| `PilotChannels` | Pilot channels that can see them while `OpenToAll` is `false` |
