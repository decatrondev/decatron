# Biblioteca de sonidos

Módulo detrás de **Sound Alerts** (`/overlays/sound-alerts`): una biblioteca compartida de sonidos, un tablero de botones por canal y varias formas de pedirlos en Twitch y Kick. El manual de uso está en `/dashboard/docs/features/sound-alerts`.

## Piezas

| Pieza | Dónde |
|---|---|
| Biblioteca (subir, publicar, favoritos, clips, reportes, apelaciones) | `SoundLibraryController`, `Decatron.Services/SoundLibrary/SoundLibraryRules.cs`, `SoundLibraryStore.cs` |
| Tablero (perfiles, botones, ajustes, cola, actividad, estadísticas) | `SoundBoardController`, `SoundBoardStore.cs`, `SoundBoardRules.cs`, `SoundStats.cs` |
| Un solo camino para sonar (recompensas, comando, propinas, extensión, Rueda, API) | `SoundAlertTriggerService` |
| Comando del chat y moderación de la cola | `SoundBoardChat.cs`, `SoundBoardQueue.cs` |
| Puntos de canal (esperar turno, cobrar o devolver) | `SoundRedemptions.cs` |
| Propinas con sonido | `SoundBoardTips.cs` (lo llaman PayPal y Mercado Pago) |
| Página pública `/sonidos/{canal}` (`/sounds/{canal}`) y ranking | `PublicSoundsController`, `SoundPublicPage.cs`, `SoundRanking.cs` |
| Overlays de OBS: ranking, último sonido, tablero | `SoundOverlays.cs`, `SoundOverlayPage.tsx` |
| Extensión de Twitch | `TwitchExtensionController`, `twitch-extension/` |
| Retiros por derechos de autor | `SoundTakedownController`, `/retiro-sonidos` (`/sound-takedown`) |
| Panel | `ClientApp/src/pages/features/sound-library-draft/`, `SoundAlertsGate.tsx` |

`SoundAlertsGate` abre este panel si la cuenta tiene encendido `sound_board_channels.enabled`, y el panel anterior de Sound Alerts si no.

### Abrirla a todas las cuentas

`SoundOpening.cs`, `SoundOpeningController` (solo el dueño del sistema), pestaña «Apertura» en `/admin/biblioteca-sonidos`.

- `sound_library_settings.open_to_all` (apagado de base). Encendido, una cuenta pasa la primera vez que alguien del canal abre Sound Alerts (`POST /api/sound-library/open`): el tablero se arma con sus recompensas actuales en una sola transacción. Si falla, sigue el panel anterior. Archivos, imágenes y volúmenes no cambian; un sonido sin imagen propia empieza con la animación de Decatron.
- `sound_board_channels.access`: vacío sigue al interruptor general; `on` / `off` se decide a mano para esa cuenta.
- Apagar el interruptor devuelve al instante todas las cuentas automáticas al Sound Alerts anterior. Sus filas nunca se modifican y el tablero se guarda, así que al encenderlo vuelve. Las recompensas asignadas en el panel anterior mientras tanto no se agregan al tablero.

## Datos

| Tabla | Contenido |
|---|---|
| `sound_library_sounds`, `sound_library_tags`, `sound_library_favorites` | Sonidos, etiquetas y favoritos |
| `sound_board_channels` | Una fila por cuenta: interruptor, `access` y `settings` (jsonb: comando, moderación, puntos, página, ranking, chat, overlays) |
| `sound_boards`, `sound_board_buttons`, `sound_board_button_media`, `sound_board_button_rewards` | Perfiles, botones, sus archivos y sus recompensas |
| `sound_board_button_effects` | Efecto de pantalla completa de un botón (como mucho uno) |
| `sound_board_plays` | Todos los pedidos, también los que no sonaron, con el motivo |
| `sound_board_redemptions` | Canjes de puntos en espera, por cobrar o por devolver |
| `sound_board_bits_transactions` | Transacciones de Bits de la extensión |
| `sound_board_queue_events` | Órdenes de saltar, pausar, reanudar y vaciar |
| `sound_library_reports`, `sound_library_notices`, `sound_library_settings`, `sound_library_terms_acceptances` | Moderación, avisos, ajustes y términos aceptados |

`created_at` en `sound_board_plays` es una fecha sin zona horaria, en UTC. `provider` guarda el medio de pago de una propina (`paypal`, `mercadopago` o `test`); `test` nunca cuenta en las estadísticas.

## Reglas

- Lo que se sube es privado. Publicar exige términos aceptados, categoría, derechos confirmados, hasta 30 s y 5 MB por sonido, y hasta 30 publicaciones por día.
- Los sonidos que se vuelven privados o se borran siguen en los tableros que ya los tenían; un retiro firme deja de sonar en todos. Tres retiros firmes en 12 meses impiden publicar.
- Un botón admite hasta 20 archivos (suena uno al azar) y hasta 20 recompensas. El rol, la espera, la espera por persona y el límite por directo son del botón.
- Efecto de pantalla completa (`SoundButtonEffects.cs`, `EffectLayer.tsx`): un video, GIF o imagen que ocupa todo el overlay, detrás o delante de la alerta, en silencio de base. La alerta termina cuando acaba lo más largo. No se sortea, no se lista en la página ni en la extensión y no suma usos. Si es +18, el botón cuenta como +18; si lleva música que suena, no se puede cobrar con Bits. Si no carga o fue retirado, la alerta sale sin él.
- La cola vive en el overlay y guarda hasta 100 sonidos en espera. La pausa se guarda en el servidor.
- Solo se cobran o devuelven los puntos de las recompensas creadas por Decatron (regla de Twitch).
- Las estadísticas usan la zona horaria del navegador (`tz`). Los montos y `GET /api/sound-library/stats/income` exigen `control_total`.

## Límites por plan

Los planes solo cambian cantidades, nunca funciones. Los valores están en `TierResolver` y se pueden cambiar por plan en `tier_features` (`sound_board_buttons`, `sound_board_profiles`).

| | Gratis | Supporter | Premium | Patrocinador | Fundador |
|---|---|---|---|---|---|
| Sonidos encendidos por perfil | 30 | 60 | 100 | 200 | Sin tope |
| Perfiles de tablero | 3 | 5 | 15 | 40 | Sin tope |

Además hay un máximo técnico de 1000 botones por perfil.
