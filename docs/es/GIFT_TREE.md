# Árbol de regalos (`decatron.net/tree/{canal}`)

> English: [../GIFT_TREE.md](../GIFT_TREE.md)

Un árbol de Navidad por canal que funciona como calendario de adviento. La comunidad deja regalos pagados para un día del 1 al 25 con un mensaje y un dibujo opcional; el mensaje queda cerrado hasta que ese día se desbloquea, y el streamer abre los regalos en directo (o se abren solos) en un overlay de OBS. La documentación para usuarios está en `/docs/gift-tree` (pública) y `/dashboard/docs/gift-tree/*` (seis páginas de guía).

## Cómo está hecho

| Parte | Dónde | Qué hace |
|---|---|---|
| Reglas puras | `Decatron.Services/GiftTree/GiftTreeRules.cs`, `GiftTreeModeration.cs`, `GiftTreeChat.cs`, `GiftTreeOverlay.cs` (parte de reglas) | Tamaños, horas de desbloqueo, colocación en lugares, la estrella, «terminado», año siguiente, acceso de moderación, textos del chat y validación del overlay. Sin red ni base de datos; el reloj llega por parámetro |
| Almacén | `Decatron.Services/GiftTree/GiftTreeService.cs` (`GiftTreeStore`) | Apartar un lugar 20 minutos, marcar pagado una sola vez, lugar → otro libre → saco, la estrella y sus robos, devoluciones, apertura, reportes, evento vigente, copia al año siguiente |
| Ajustes del panel | `Decatron.Services/GiftTree/GiftTreeSettings.cs` | `GiftTreeSettings` guardado en `gift_tree_events.settings` (jsonb): modo de apertura, interruptores de contenido, roles que moderan, chat, QR/marca, voz y overlay. `GiftTreeCatalog` tiene las claves estables (20 árboles, 7 escenas, 12 decoraciones, 12 adornos, 8 papeles) |
| Pagos | `Decatron.Services/Payments/PayPalOrders.cs`, `MercadoPagoCheckoutService.CreateGiftAsync` | Órdenes de PayPal pagadas directo al streamer (mismas credenciales y modo que Tips). Mercado Pago usa el checkout de Tips con `purpose = gift` y `gift_id` |
| Tareas de fondo | `GiftTreeAutoOpenService`, `GiftTreeChatService` | Cada minuto: abre los regalos de los días desbloqueados en los canales con «Se abren solos» y manda los avisos por correo; manda recordatorios y avisos al chat |
| Overlay | `GiftTreeOverlayService` (singleton) | Foto y avisos al grupo SignalR `overlay_{clave}`, voz de apertura con `ChannelAudioGate` |
| Moderadores | `GiftTreeModerators`, `LeadModeratorTracker` | Moderadores de Twitch leídos con el token del streamer; Lead Moderators recordados por la insignia del chat (30 días) |
| Descarga | `GiftTreeExport` | ZIP con un CSV y los dibujos aprobados |
| Correo de aviso | `GiftTreeNotify` | Un correo bilingüe por regalo abierto, solo SMTP propio |
| Panel | `ClientApp/src/pages/features/GiftTreeConfig.tsx` + `gift-tree-extension/` | Diez pestañas (Guía primera) más la fila «Overlay de OBS» con nueve pestañas, resumen lateral y tarjeta de descarga |
| Página pública | `ClientApp/src/pages/GiftTreePublicPage.tsx` + `gift-tree-public/` | Árbol, días, rankings, modal de regalo, edición, panel de moderación, modal de apertura, diálogo de compartir, modo recuerdo |
| Escena y arte | `ClientApp/src/components/gift-tree/` | `TreeScene` (capas SVG, lugares desde `layout.json`), arte en `ClientApp/public/gift-tree/` (webp), imágenes para compartir en `share/`, escenario del overlay en `overlay/` |
| Textos | `ClientApp/public/locales/{es,en}/gifttree.json`, `docs-gifttree.json` | Panel, página, overlay y documentación |

## Modelo de datos

Migraciones en `Decatron.Data/Migrations/` (idempotentes; tablas por tenant con seguridad por fila, dueño `decatron_user`, permisos para `decatron_app`): `Add_GiftTree.sql`, `Add_GiftTree_A4_TestMode.sql`, `Add_GiftTree_A5_Moderation.sql`, `Add_GiftTree_A5e_Notify.sql`, `Add_GiftTree_A7_Chat.sql`.

| Tabla | Para qué |
|---|---|
| `gift_tree_events` | Un árbol por canal y año: estado (`draft`/`active`/`closed`), días, zona horaria, minuto de desbloqueo, moneda, mínimo y umbrales de tamaño en USD, interruptor de la estrella, árbol, escena, cantidad de lugares y `settings` (jsonb) |
| `gift_tree_gifts` | Un regalo: día, zona/lugar pedidos y finales (`tree`, `under`, `room`, `sack`), adorno o papel, quien regala (plataforma, id, login, nombre, avatar), anónimo, correo de aviso, mensaje, ruta y estado del dibujo, monto, moneda y USD, medio de pago y referencia, estado (`pending_payment`, `paid`, `opened`, `refunded`, `cancelled`), oculto, modo prueba, hora de apartado y fechas |
| `gift_tree_goals` | Metas del salón: cantidad de regalos, clave de la decoración y nombre opcional |
| `gift_tree_reports` | Reportes de espectadores con sesión, con motivo y revisión |
| `gift_tree_blocks` | Personas bloqueadas por canal (todos los años) |
| `gift_tree_chat_sent` | Mensajes del chat ya enviados (únicos por evento, tipo, plataforma y referencia) para no repetir |
| `twitch_lead_moderators_seen` | Última vez que se vio la insignia de Lead Moderator en el chat de un canal |
| `mercadopago_test_channels` | Canales cuyo Mercado Pago va en modo prueba (se manejan en `/admin/mercadopago-test`) |

`mercadopago_payments` suma `gift_id` y `test_mode`; `mercadopago_connections` suma `test_mode`.

Los dibujos se guardan en WebP en `gift-tree-files/{eventId}/{giftId}.webp` y las imágenes de vista previa al compartir en `gift-tree-og/` (las dos en la raíz del contenido, fuera de git).

## Reglas importantes

- Todo regalo se paga. El mínimo es 1 US$ (`PlatformMinUsd`) y el streamer puede subirlo. Los tamaños y los rankings comparan montos en USD con el tipo de cambio del día; los montos se guardan en la moneda del streamer.
- Regalar exige sesión de Twitch o Kick. Un lugar queda apartado 20 minutos; una persona puede tener como máximo 3 regalos esperando pago.
- Un regalo se marca pagado una sola vez, con lo que llegue primero (captura de PayPal, aviso de Mercado Pago o la vuelta con `mp_ref`), y solo si el monto y la moneda coinciden. Si el lugar pedido se ocupó mientras tanto, toma otro libre de la misma zona; si no queda, va al saco.
- El lugar que tiene apartado el propio regalo sin pagar no cuenta como «ocupado» para esa persona: la ventana lo ignora mientras paga (la página se recarga cada 30 s) y pedir el mismo lugar otra vez cancela el apartado viejo y se lo vuelve a dar.
- La propina más grande tiene la estrella y otra más grande se la roba.
- Un regalo pagado no dispara alertas de tip ni suma tiempo al Timer: el árbol tiene sus propios avisos.
- El árbol vigente es el evento más reciente del canal. La página pública, los moderadores y la página para compartir usan el último que no está en borrador; el dueño ve su borrador como vista previa. El primer árbol se crea con el año de la zona del streamer; el siguiente solo se crea a pedido (`POST api/gift-tree/next-year`), copiando ajustes y metas sin regalos, en borrador.
- Un árbol termina cuando se cierra o se desbloquea su último día (`IsOver`): la página pasa a recuerdo y el backend rechaza regalos nuevos (`event_closed`).
- Solo el dueño y los editores con la sección `overlays` abren regalos; los moderadores solo moderan. Los moderadores de Kick no se reconocen (se pueden agregar como editores).
- Un regalo oculto queda y cuenta, pero no se muestran el nombre, el mensaje ni el dibujo; los ocultos no se anuncian en el chat ni reciben correo de aviso.

## API

| Método | Ruta | Acceso | Para qué |
|---|---|---|---|
| `GET` | `/api/gift-tree/available` | Con sesión | Si el árbol está disponible para la cuenta (lanzamiento por etapas) |
| `GET`/`PUT` | `/api/gift-tree/config` | `overlays` | Datos del panel y guardar |
| `GET` | `/api/gift-tree/chat-status` | `overlays` | Estado en vivo y del bot por plataforma |
| `POST` | `/api/gift-tree/chat-test` | `overlays` | Manda un mensaje «[Prueba]» con el texto escrito |
| `GET` | `/api/gift-tree/export?year=&lang=` | Dueño del canal | ZIP con mensajes y dibujos aprobados |
| `POST` | `/api/gift-tree/next-year` | `overlays` | Empieza el árbol del año siguiente |
| `GET` | `/api/gift-tree/public/{canal}` | Anónimo | Árbol público |
| `POST` | `/api/gift-tree/public/{canal}/gifts` | Con sesión | Crea un regalo y empieza el pago |
| `POST` | `/api/gift-tree/public/{canal}/gifts/{id}/paypal-capture` | Con sesión | Captura la orden de PayPal |
| `POST` | `/api/gift-tree/public/{canal}/gifts/{id}/payment-failed` | Con sesión | La ventana de PayPal se cerró con un error: anota el motivo que PayPal dio al navegador y cancela el regalo sin pagar (suelta el lugar) |
| `GET`/`PUT`/`DELETE` | `/api/gift-tree/public/{canal}/gifts/{id}` | Con sesión (autor) | Ver, editar hasta el desbloqueo, cancelar mientras espera pago |
| `POST` | `/api/gift-tree/public/{canal}/gifts/{id}/report` | Con sesión | Reportar |
| `PUT`/`DELETE` | `/api/gift-tree/public/{canal}/gifts/{id}/drawing` | Con sesión (autor) | Subir o quitar el dibujo |
| `GET` | `/api/gift-tree/public/{canal}/gifts/{id}/drawing` | Anónimo (si es visible) | Imagen del dibujo |
| `GET` | `/api/gift-tree/mod/{canal}` | Moderadores | Colas de moderación |
| `POST` | `/api/gift-tree/mod/{canal}/gifts/{id}/drawing`, `/hide`, `/open` | Moderadores (`open`: dueño y editores) | Revisar dibujo, ocultar o mostrar, abrir |
| `POST`/`DELETE` | `/api/gift-tree/mod/{canal}/blocks[/{blockId}]` | Moderadores | Bloquear y desbloquear |
| `POST` | `/api/gift-tree/mod/{canal}/reports/{reportId}/dismiss` | Moderadores | Descartar un reporte |
| `GET` | `/api/gift-tree/overlay/{alias}` | Anónimo | Foto del overlay y clave |
| `GET` | `/api/gift-tree/overlay-status` | `overlays` | Overlays conectados |
| `POST` | `/api/gift-tree/overlay-simulate` | `overlays` | Aviso de ejemplo sin escribir en la base |
| `GET` | `/tree/{canal}` | Anónimo | `index.html` con las meta tags para compartir (nginx manda la ruta aquí) |
| `GET` | `/api/gift-tree/og/{tree}/{scene}.jpg` | Anónimo | Imagen de vista previa (árbol sobre la escena, guardada en disco) |

## Overlay

`/overlay/gift-tree?channel={login}` (1920 × 1080, transparente). Lee `GET /api/gift-tree/overlay/{alias}`, se une a `overlay_{clave}` en `/hubs/overlay`, se registra como `gift_tree` y escucha `GiftTreeState` (foto completa) y `GiftTreeAlert` (`kind`: `gift`, `star`, `goal`, `open`). Detalle en [OVERLAYS.md](OVERLAYS.md#overlay-del-árbol-de-regalos).

## Configuración

`appsettings.json`, sección `GiftTree`:

| Clave | Por defecto | Qué hace |
|---|---|---|
| `Enabled` | `false` hasta el lanzamiento | Con `false`, solo las cuentas de `PreviewUserIds` usan el panel, la página pública, la moderación y la página para compartir |
| `PreviewUserIds` | `[]` | Cuentas (users.id) permitidas mientras `Enabled` es `false` |
| `MaxEmailsPerDay` | `150` | Tope de correos de aviso por 24 h para todo el servidor |
| `PublicBaseUrl` | `https://decatron.net` | Base de los enlaces del chat, los correos y el QR del overlay |

El árbol no tiene límites por plan.

## Pruebas

`Decatron.Tests/GiftTree*Tests.cs` (reglas, almacén, ajustes, pública, moderación, overlay, chat, descarga, año). Las pruebas de base de datos corren contra `decatron_schema` con `DECATRON_APP_CONN` y `DECATRON_SCHEMA_CONN` y revierten lo que escriben.
