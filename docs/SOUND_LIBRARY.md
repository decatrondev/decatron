# Sound Library

Module behind **Sound Alerts** (`/overlays/sound-alerts`): a shared library of sounds, a board of buttons per channel and several ways to request them on Twitch and Kick. The user manual is in `/dashboard/docs/features/sound-alerts`.

## Pieces

| Piece | Where |
|---|---|
| Library (upload, publish, favorites, clips, reports, appeals) | `SoundLibraryController`, `Decatron.Services/SoundLibrary/SoundLibraryRules.cs`, `SoundLibraryStore.cs` |
| Board (profiles, buttons, settings, queue, activity, statistics) | `SoundBoardController`, `SoundBoardStore.cs`, `SoundBoardRules.cs`, `SoundStats.cs` |
| Single play path (rewards, command, tips, extension, Wheel, API) | `SoundAlertTriggerService` |
| Chat command and queue moderation | `SoundBoardChat.cs`, `SoundBoardQueue.cs` |
| Channel points (wait for a turn, charge or refund) | `SoundRedemptions.cs` |
| Tips with a sound | `SoundBoardTips.cs` (called by PayPal and Mercado Pago) |
| Public page `/sonidos/{channel}` (`/sounds/{channel}`) and ranking | `PublicSoundsController`, `SoundPublicPage.cs`, `SoundRanking.cs` |
| OBS overlays: ranking, last sound, board | `SoundOverlays.cs`, `SoundOverlayPage.tsx` |
| Twitch extension | `TwitchExtensionController`, `twitch-extension/` |
| Copyright takedowns | `SoundTakedownController`, `/retiro-sonidos` (`/sound-takedown`) |
| Panel | `ClientApp/src/pages/features/sound-library-draft/`, `SoundAlertsGate.tsx` |

`SoundAlertsGate` opens this panel when `sound_board_channels.enabled` is on for the account and the previous Sound Alerts panel otherwise.

### Opening it to every account

`SoundOpening.cs`, `SoundOpeningController` (system owner only), tab "Opening" in `/admin/biblioteca-sonidos`.

- `sound_library_settings.open_to_all` (off by default). When it is on, an account moves the first time someone from the channel opens Sound Alerts (`POST /api/sound-library/open`): the board is built from its current rewards in one transaction. If it fails, the previous panel stays. Files, images and volumes do not change; a sound without its own image starts with the Decatron animation.
- `sound_board_channels.access`: empty follows the general switch; `on` / `off` is set by hand for that account.
- Turning the switch off sends every automatic account back to the previous Sound Alerts at once. Its rows are never changed and the board is kept, so turning it on again brings it back. Rewards assigned in the previous panel in between are not added to the board.

## Data

| Table | Content |
|---|---|
| `sound_library_sounds`, `sound_library_tags`, `sound_library_favorites` | Sounds, tags and favorites |
| `sound_board_channels` | One row per account: switch, `access` and `settings` (jsonb: command, moderation, points, page, ranking, chat, overlays) |
| `sound_boards`, `sound_board_buttons`, `sound_board_button_media`, `sound_board_button_rewards` | Profiles, buttons, their files and their rewards |
| `sound_board_button_effects` | Full-screen effect of a button (one at most) |
| `sound_board_plays` | Every request, also the ones that did not play, with the reason |
| `sound_board_redemptions` | Channel points redemptions waiting, to charge or to refund |
| `sound_board_bits_transactions` | Bits transactions of the extension |
| `sound_board_queue_events` | Skip, pause, resume and clear orders |
| `sound_library_reports`, `sound_library_notices`, `sound_library_settings`, `sound_library_terms_acceptances` | Moderation, notices, settings and accepted terms |

`created_at` in `sound_board_plays` is a timestamp without time zone, in UTC. `provider` stores the payment method of a tip (`paypal`, `mercadopago` or `test`); `test` never counts in statistics.

## Rules

- What a user uploads is private. Publishing requires accepted terms, a category, confirmed rights, at most 30 s and 5 MB for a sound, and at most 30 publications per day.
- Private and removed sounds stay on the boards that already had them; a final takedown stops the sound everywhere. Three final takedowns in 12 months block publishing.
- A button can have up to 20 files (one plays at random) and up to 20 rewards. Role, wait, wait per person and limit per stream belong to the button.
- Full-screen effect (`SoundButtonEffects.cs`, `EffectLayer.tsx`): a video, GIF or image that fills the whole overlay, behind the alert or in front of it, silent by default. The alert ends when the longer one ends. It is not part of the random pick, is not listed on the page or in the extension, and adds no plays. If it is 18+, the button counts as 18+; if it plays music, it cannot be charged with Bits. If it does not load or was taken down, the alert shows without it.
- The queue lives in the overlay and holds up to 100 waiting sounds. The pause is stored on the server.
- Rewards charge or refund points only if Decatron created them (a Twitch rule).
- Statistics use the browser time zone (`tz`). Amounts and `GET /api/sound-library/stats/income` require `control_total`.

## Plan limits

Plans only change quantities, never features. The values are in `TierResolver` and can be overridden per plan in `tier_features` (`sound_board_buttons`, `sound_board_profiles`).

| | Free | Supporter | Premium | Patrocinador | Fundador |
|---|---|---|---|---|---|
| Sounds turned on per profile | 30 | 60 | 100 | 200 | Unlimited |
| Board profiles | 3 | 5 | 15 | 40 | Unlimited |

There is also a technical maximum of 1,000 buttons per profile.
