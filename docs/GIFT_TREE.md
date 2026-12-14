# Gift Tree (`decatron.net/tree/{channel}`)

> Español: [es/GIFT_TREE.md](es/GIFT_TREE.md)

A per-channel Christmas tree that works as an advent calendar. Viewers leave paid gifts for a day from 1 to 25 with a message and an optional drawing; the message stays sealed until that day unlocks, and the streamer opens the gifts live (or they open by themselves) on an OBS overlay. The user-facing docs are in `/docs/gift-tree` (public) and `/dashboard/docs/gift-tree/*` (six guide pages).

## How it is built

| Part | Where | What it does |
|---|---|---|
| Pure rules | `Decatron.Services/GiftTree/GiftTreeRules.cs`, `GiftTreeModeration.cs`, `GiftTreeChat.cs`, `GiftTreeOverlay.cs` (rules section) | Sizes, unlock times, slot placement, the star, "is over", next year, moderation access, chat texts and overlay validation. No network or database; the clock is a parameter |
| Store | `Decatron.Services/GiftTree/GiftTreeService.cs` (`GiftTreeStore`) | Hold a spot for 20 minutes, mark paid exactly once, spot → another free spot → sack, star and star steals, refunds, opening, reports, current event, copy to next year |
| Panel settings | `Decatron.Services/GiftTree/GiftTreeSettings.cs` | `GiftTreeSettings` stored in `gift_tree_events.settings` (jsonb): opening mode, content switches, moderator roles, chat, QR/brand, voice and overlay. `GiftTreeCatalog` holds the stable keys (20 trees, 7 scenes, 12 decorations, 12 ornaments, 8 wraps) |
| Payments | `Decatron.Services/Payments/PayPalOrders.cs`, `MercadoPagoCheckoutService.CreateGiftAsync` | PayPal orders paid straight to the streamer (same credentials and mode as Tips). Mercado Pago uses the Tips checkout with `purpose = gift` and `gift_id` |
| Background | `GiftTreeAutoOpenService`, `GiftTreeChatService` | Every minute: opens the gifts of unlocked days in channels set to "they open by themselves" and sends the email notices; sends chat reminders and announcements |
| Overlay | `GiftTreeOverlayService` (singleton) | Snapshot and alerts to the SignalR group `overlay_{key}`, opening voice through `ChannelAudioGate` |
| Moderators | `GiftTreeModerators`, `LeadModeratorTracker` | Twitch moderators read with the streamer's token; Lead Moderators remembered from the chat badge (30 days) |
| Export | `GiftTreeExport` | ZIP with a CSV and the approved drawings |
| Notice email | `GiftTreeNotify` | One bilingual email per opened gift, own SMTP only |
| Panel | `ClientApp/src/pages/features/GiftTreeConfig.tsx` + `gift-tree-extension/` | Ten tabs (Guide first) plus the "OBS overlay" row of nine tabs, side summary, export card |
| Public page | `ClientApp/src/pages/GiftTreePublicPage.tsx` + `gift-tree-public/` | Tree, days, rankings, gift modal, editing, moderation panel, opening modal, share dialog, keepsake mode |
| Scene and art | `ClientApp/src/components/gift-tree/` | `TreeScene` (SVG layers, slots from `layout.json`), art in `ClientApp/public/gift-tree/` (webp), share images in `share/`, overlay stage in `overlay/` |
| Texts | `ClientApp/public/locales/{es,en}/gifttree.json`, `docs-gifttree.json` | Panel, page, overlay and documentation |

## Data model

Migrations in `Decatron.Data/Migrations/` (idempotent; tables per tenant with row-level security, owner `decatron_user`, grants to `decatron_app`): `Add_GiftTree.sql`, `Add_GiftTree_A4_TestMode.sql`, `Add_GiftTree_A5_Moderation.sql`, `Add_GiftTree_A5e_Notify.sql`, `Add_GiftTree_A7_Chat.sql`.

| Table | Purpose |
|---|---|
| `gift_tree_events` | One tree per channel and year: status (`draft`/`active`/`closed`), days, time zone, unlock minute, currency, minimum and size thresholds in USD, star switch, tree, scene, slot counts and `settings` (jsonb) |
| `gift_tree_gifts` | A gift: day, requested and final zone/slot (`tree`, `under`, `room`, `sack`), ornament or wrap, donor (platform, id, login, display, avatar), anonymous, notice email, message, drawing path and status, amount, currency and USD, provider and payment reference, status (`pending_payment`, `paid`, `opened`, `refunded`, `cancelled`), hidden, test mode, hold time and dates |
| `gift_tree_goals` | Room goals: number of gifts, decoration key and optional label |
| `gift_tree_reports` | Reports from signed-in viewers with reason and review |
| `gift_tree_blocks` | People blocked per channel (all years) |
| `gift_tree_chat_sent` | Chat messages already sent (unique by event, kind, platform and reference) so nothing repeats |
| `twitch_lead_moderators_seen` | Last time a Lead Moderator badge was seen in a channel's chat |
| `mercadopago_test_channels` | Channels whose Mercado Pago runs in test mode (managed in `/admin/mercadopago-test`) |

`mercadopago_payments` gains `gift_id` and `test_mode`; `mercadopago_connections` gains `test_mode`.

Drawings are stored as WebP under `gift-tree-files/{eventId}/{giftId}.webp` and the share-preview images under `gift-tree-og/` (both in the content root, outside git).

## Rules that matter

- Every gift is paid. The minimum is US$1 (`PlatformMinUsd`) and the streamer can raise it. Sizes and rankings compare amounts in USD with the day's exchange rate; amounts are stored in the streamer's currency.
- Giving needs a Twitch or Kick session. A spot is held for 20 minutes; a viewer can have at most 3 gifts waiting for payment.
- A gift is marked paid once, whichever arrives first (PayPal capture, Mercado Pago webhook or the viewer's return with `mp_ref`), and only if the amount and currency match. If the requested spot was taken meanwhile, it gets another free spot of the same zone, otherwise the sack.
- A spot held by the viewer's own unpaid gift is not "taken" for them: the modal ignores it while paying (the page reloads every 30 s), and asking for the same spot again cancels the old hold and gives it back.
- The biggest tip holds the star and can be stolen by a bigger one.
- A paid gift does not trigger tip alerts or add Timer time: the tree has its own alerts.
- The current tree is the most recent event of the channel. Public pages, moderators and the share page use the latest one that is not a draft; the owner sees their draft as a preview. The first tree is created with the year of the streamer's time zone; the next one is only created on request (`POST api/gift-tree/next-year`), copying settings and goals without gifts, as a draft.
- A tree is over when it is closed or its last day has unlocked (`IsOver`): the page turns into a keepsake and the backend refuses new gifts (`event_closed`).
- Only the owner and editors with the `overlays` section open gifts; moderators only moderate. Kick moderators are not recognized (they can be added as editors).
- A hidden gift stays and counts, but name, message and drawing are not shown; hidden gifts are not announced in chat and get no notice email.

## API

| Method | Route | Access | Purpose |
|---|---|---|---|
| `GET` | `/api/gift-tree/available` | Signed in | Whether the tree is available to the account (staged launch) |
| `GET`/`PUT` | `/api/gift-tree/config` | `overlays` | Panel data and saving |
| `GET` | `/api/gift-tree/chat-status` | `overlays` | Live and bot status per platform |
| `POST` | `/api/gift-tree/chat-test` | `overlays` | Sends a «[Test]» message with the written text |
| `GET` | `/api/gift-tree/export?year=&lang=` | Channel owner | ZIP with messages and approved drawings |
| `POST` | `/api/gift-tree/next-year` | `overlays` | Starts next year's tree |
| `GET` | `/api/gift-tree/public/{channel}` | Anonymous | Public tree |
| `POST` | `/api/gift-tree/public/{channel}/gifts` | Signed in | Creates a gift and starts payment |
| `POST` | `/api/gift-tree/public/{channel}/gifts/{id}/paypal-capture` | Signed in | Captures the PayPal order |
| `POST` | `/api/gift-tree/public/{channel}/gifts/{id}/payment-failed` | Signed in | The PayPal window closed with an error: logs the reason PayPal gave the browser and cancels the unpaid gift (frees the spot) |
| `GET`/`PUT`/`DELETE` | `/api/gift-tree/public/{channel}/gifts/{id}` | Signed in (author) | Read, edit until unlock, cancel while pending payment |
| `POST` | `/api/gift-tree/public/{channel}/gifts/{id}/report` | Signed in | Report |
| `PUT`/`DELETE` | `/api/gift-tree/public/{channel}/gifts/{id}/drawing` | Signed in (author) | Upload or remove the drawing |
| `GET` | `/api/gift-tree/public/{channel}/gifts/{id}/drawing` | Anonymous (if visible) | Drawing image |
| `GET` | `/api/gift-tree/mod/{channel}` | Moderators | Moderation queues |
| `POST` | `/api/gift-tree/mod/{channel}/gifts/{id}/drawing`, `/hide`, `/open` | Moderators (`open`: owner and editors) | Review drawing, hide or show, open |
| `POST`/`DELETE` | `/api/gift-tree/mod/{channel}/blocks[/{blockId}]` | Moderators | Block and unblock |
| `POST` | `/api/gift-tree/mod/{channel}/reports/{reportId}/dismiss` | Moderators | Dismiss a report |
| `GET` | `/api/gift-tree/overlay/{alias}` | Anonymous | Overlay snapshot and key |
| `GET` | `/api/gift-tree/overlay-status` | `overlays` | Connected overlays |
| `POST` | `/api/gift-tree/overlay-simulate` | `overlays` | Sample alert without writing to the database |
| `GET` | `/tree/{channel}` | Anonymous | `index.html` with share meta tags (nginx sends the route here) |
| `GET` | `/api/gift-tree/og/{tree}/{scene}.jpg` | Anonymous | Share preview image (tree over scene, cached on disk) |

## Overlay

`/overlay/gift-tree?channel={login}` (1920 × 1080, transparent). It reads `GET /api/gift-tree/overlay/{alias}`, joins `overlay_{key}` on `/hubs/overlay`, registers as `gift_tree` and listens to `GiftTreeState` (full snapshot) and `GiftTreeAlert` (`kind`: `gift`, `star`, `goal`, `open`). Details in [OVERLAYS.md](OVERLAYS.md#gift-tree-overlay).

## Configuration

`appsettings.json`, section `GiftTree`:

| Key | Default | Meaning |
|---|---|---|
| `Enabled` | `false` until launch | With `false`, only the accounts in `PreviewUserIds` can use the panel, the public page, moderation and the share page |
| `PreviewUserIds` | `[]` | Accounts (users.id) allowed while `Enabled` is `false` |
| `MaxEmailsPerDay` | `150` | Cap of notice emails per 24 h for the whole server |
| `PublicBaseUrl` | `https://decatron.net` | Base for links in chat, emails and overlay QR |

The tree has no per-plan limits.

## Tests

`Decatron.Tests/GiftTree*Tests.cs` (rules, store, settings, public, moderation, overlay, chat, export). Database tests run against `decatron_schema` with `DECATRON_APP_CONN` and `DECATRON_SCHEMA_CONN` and roll back what they write.
