# Integrations (`decatron.net/integraciones`)

A public catalog of what the Twitch and Kick APIs allow, which of it Decatron already uses, and a board where people request what is missing. It reads without an account; requesting and backing need a Twitch or Kick sign-in. The user-facing docs are in `/docs/integrations` (public) and `/dashboard/docs/integrations` (guide).

## How it is built

| Part | Where | What it does |
|---|---|---|
| Catalog | `ClientApp/src/data/integrations/catalog.json` | One entry per endpoint or event: `id`, `platform` (`twitch`/`kick`), `kind` (`endpoint`/`event`), `method`, `key` (path or event type), `goal` (topic), `scopes[]`, `url` (official page), `version` (events) |
| Texts | `ClientApp/public/locales/{es,en}/integrations.json` | Name and short description per entry id (our own summary, never copied from the platform) plus the page strings. Read as an object (`returnObjects`) because ids contain dots |
| Status | `ClientApp/src/data/integrations/status.json` | `used`/`unused` per entry, generated from the backend code |
| Page | `ClientApp/src/pages/integrations/` | `IntegrationsPage` (catalog, filters, tabs) and `RequestsTab` (board) |
| Watcher | `.dev/tools/integrations_watch.py` | Weekly check of dev.twitch.tv against the catalog |
| Board API | `Decatron.Controllers/IntegrationRequestsController.cs` | Requests, votes and moderation |

### Status tool

`python3 .dev/tools/integrations_status.py` reads the `.cs` files (excluding tests, migrations and build output) and marks an entry as `used` when it finds the call: `api.twitch.tv/helix/<path>` or `{TwitchApiBaseUrl}/<path>` with the same HTTP method, the event type as a quoted string, or `kick.com/public/vN/<path>`. A path found without a clear method is reported as `review`; two such cases were checked by hand and are fixed in the script. Run it before every frontend build (`status.json` only changes when the bot's code changes).

### Adding or editing entries

Edit `catalog.json` and both locale files together (same id). Official links must point to the platform's own page. Kick has no machine-readable catalog, so its entries are added by hand and only when the bot uses them.

## Weekly watcher

`.dev/tools/integrations_watch.py` runs from `/etc/cron.d/decatron-integrations-watch` (Mondays 05:00, user `decatron`). It reads the public Twitch pages that `robots.txt` allows: the API reference (endpoints), the EventSub subscription types, the scopes page and the change log. It compares them with the previous run and reports new or removed endpoints, events and scopes, change log entries since the last run (marking the ones that mention something in our catalog) and catalog entries that no longer exist on Twitch. The first run only sets the baseline. If a page changes shape and cannot be read, the report says so in `errors` instead of reporting "no changes".

State and report live outside git in `/var/www/html/decatron/integrations-watch/` (`state.json`, `report.json` accumulating the last 200 findings, `watch.log`). The owner reads the report in `/admin/integraciones` → Watcher (`GET /api/admin/integrations-watch`, system owner only; folder configurable with `IntegrationsWatch:Dir`). Nothing from those pages is republished.

## Data model

Migration `Decatron.Data/Migrations/Add_Integration_Requests.sql` (idempotent, global tables without `tenant_id`). Grants go to `decatron_user` and `decatron_app` (the role the backend runs as).

| Table | Purpose |
|---|---|
| `integration_requests` | A request: `user_id`, `author_name`/`author_avatar` (copied at creation), `platform` (`twitch`/`kick`/`other`), optional `catalog_id`, `title` (8–120), `body` (up to 1000), `status` (`received`/`planned`/`done`/`declined`), `admin_note` (public reply, up to 500), `hidden`, `merged_into` |
| `integration_request_votes` | One row per `(request_id, user_id)` with `voter_name`/`voter_avatar` copied at voting time |

Names and avatars are copied because `users` has per-channel row-level security and anonymous visitors cannot read it.

## API

Rules live in `Decatron.Services/IntegrationRequestRules.cs` (covered by `IntegrationRequestRulesTests`).

| Method | Route | Access |
|---|---|---|
| `GET` | `/api/integrations/requests?status=&platform=&catalogId=&sort=votes\|new&page=` | Public (adds `hasVoted`/`mine` with a session). Hidden and merged requests are not listed; the response includes `limits.requestsPerDay` |
| `POST` | `/api/integrations/requests` | JWT. The author's own vote is added automatically |
| `POST` / `DELETE` | `/api/integrations/requests/{id}/vote` | JWT. Closed (`done`/`declined`) requests do not accept votes; the author cannot remove their vote |
| `DELETE` | `/api/integrations/requests/{id}` | JWT, author only, while `received` and nobody else has voted |
| `GET` | `/api/admin/integration-requests` | System owner |
| `PATCH` | `/api/admin/integration-requests/{id}` | System owner: `status`, `adminNote`, `hidden` |
| `POST` | `/api/admin/integration-requests/{id}/merge` | System owner: moves the votes to `intoId` and hides this one |

Errors return `{ success: false, code }` with stable codes (`title_short`, `title_long`, `body_long`, `platform_invalid`, `catalog_invalid`, `links_not_allowed`, `daily_limit`, `duplicate_title`, `closed`, `has_support`, `author_vote`).

### Anti-spam

Sign-in required to write; per-account daily limits (`Integrations:MaxRequestsPerDay`, default 3, and `Integrations:MaxVotesPerDay`, default 40); one vote per request; links rejected in title and body; the same title cannot be repeated by one account; per-IP rate limit (policy `integration-requests`, 30 writes per 10 minutes). Turnstile is not used: the existing widget is bound to the `decatron.top` hostname.

## Admin

`/admin/integraciones` has two tabs: Requests (change status, write the public reply, hide, merge duplicates) and Watcher (the weekly report). Admin screens have no user guide by design.
