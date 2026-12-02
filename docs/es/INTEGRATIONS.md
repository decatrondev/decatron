# Integraciones (`decatron.net/integraciones`)

Un catálogo público de lo que permiten las APIs de Twitch y Kick, cuánto de eso usa ya Decatron y un tablero donde la gente pide lo que falta. Se lee sin cuenta; pedir y apoyar exige iniciar sesión con Twitch o Kick. La documentación para el usuario está en `/docs/integrations` (pública) y `/dashboard/docs/integrations` (guía).

## Cómo está armado

| Parte | Dónde | Qué hace |
|---|---|---|
| Catálogo | `ClientApp/src/data/integrations/catalog.json` | Una entrada por endpoint o evento: `id`, `platform` (`twitch`/`kick`), `kind` (`endpoint`/`event`), `method`, `key` (ruta o tipo de evento), `goal` (tema), `scopes[]`, `url` (página oficial), `version` (eventos) |
| Textos | `ClientApp/public/locales/{es,en}/integrations.json` | Nombre y descripción corta por id (resumen propio, nunca copiado de la plataforma) y los textos de la página. Se leen como objeto (`returnObjects`) porque los ids llevan puntos |
| Estado | `ClientApp/src/data/integrations/status.json` | `used`/`unused` por entrada, generado desde el código del backend |
| Página | `ClientApp/src/pages/integrations/` | `IntegrationsPage` (catálogo, filtros, pestañas) y `RequestsTab` (tablero) |
| Vigía | `.dev/tools/integrations_watch.py` | Revisión semanal de dev.twitch.tv contra el catálogo |
| API del tablero | `Decatron.Controllers/IntegrationRequestsController.cs` | Pedidos, apoyos y moderación |

### Herramienta de estado

`python3 .dev/tools/integrations_status.py` lee los `.cs` (sin pruebas, migraciones ni salida de compilación) y marca una entrada como `used` cuando encuentra la llamada: `api.twitch.tv/helix/<ruta>` o `{TwitchApiBaseUrl}/<ruta>` con el mismo método HTTP, el tipo de evento como texto entre comillas, o `kick.com/public/vN/<ruta>`. Una ruta encontrada sin método claro sale como `review`; dos casos así se revisaron a mano y quedaron fijados en el script. Ejecutarla antes de cada compilación del frontend (`status.json` solo cambia cuando cambia el código del bot).

### Agregar o editar entradas

Se edita `catalog.json` y los dos archivos de textos a la vez (mismo id). Los enlaces oficiales deben apuntar a la página de la propia plataforma. Kick no tiene un catálogo legible por máquina: sus entradas se agregan a mano y solo cuando el bot las usa.

## Vigía semanal

`.dev/tools/integrations_watch.py` corre desde `/etc/cron.d/decatron-integrations-watch` (lunes 05:00, usuario `decatron`). Lee las páginas públicas de Twitch que permite `robots.txt`: la referencia de la API (endpoints), los tipos de suscripción de EventSub, la página de scopes y el changelog. Las compara con la corrida anterior y reporta endpoints, eventos y scopes nuevos o quitados, entradas del changelog desde la última vez (marcando las que mencionan algo de nuestro catálogo) y entradas del catálogo que ya no existen en Twitch. La primera corrida solo fija la línea base. Si una página cambia de forma y no se puede leer, el informe lo dice en `errors` en vez de reportar «sin cambios».

El estado y el informe viven fuera de git en `/var/www/html/decatron/integrations-watch/` (`state.json`, `report.json` que acumula los últimos 200 hallazgos, `watch.log`). El dueño lee el informe en `/admin/integraciones` → Vigía (`GET /api/admin/integrations-watch`, solo dueño del sistema; carpeta configurable con `IntegrationsWatch:Dir`). Nada de esas páginas se republica.

## Modelo de datos

Migración `Decatron.Data/Migrations/Add_Integration_Requests.sql` (idempotente, tablas globales sin `tenant_id`). Los permisos se dan a `decatron_user` y `decatron_app` (el rol con el que corre el backend).

| Tabla | Para qué |
|---|---|
| `integration_requests` | Un pedido: `user_id`, `author_name`/`author_avatar` (copiados al crear), `platform` (`twitch`/`kick`/`other`), `catalog_id` opcional, `title` (8–120), `body` (hasta 1000), `status` (`received`/`planned`/`done`/`declined`), `admin_note` (respuesta pública, hasta 500), `hidden`, `merged_into` |
| `integration_request_votes` | Una fila por `(request_id, user_id)` con `voter_name`/`voter_avatar` copiados al votar |

Nombre y avatar se copian porque `users` tiene seguridad por filas por canal y las visitas anónimas no pueden leerla.

## API

Las reglas están en `Decatron.Services/IntegrationRequestRules.cs` (cubiertas por `IntegrationRequestRulesTests`).

| Método | Ruta | Acceso |
|---|---|---|
| `GET` | `/api/integrations/requests?status=&platform=&catalogId=&sort=votes\|new&page=` | Público (con sesión agrega `hasVoted`/`mine`). No lista los ocultos ni los fusionados; la respuesta incluye `limits.requestsPerDay` |
| `POST` | `/api/integrations/requests` | JWT. El voto del autor se agrega solo |
| `POST` / `DELETE` | `/api/integrations/requests/{id}/vote` | JWT. Los pedidos cerrados (`done`/`declined`) no reciben votos; el autor no puede quitar el suyo |
| `DELETE` | `/api/integrations/requests/{id}` | JWT, solo el autor, mientras esté `received` y nadie más haya votado |
| `GET` | `/api/admin/integration-requests` | Dueño del sistema |
| `PATCH` | `/api/admin/integration-requests/{id}` | Dueño del sistema: `status`, `adminNote`, `hidden` |
| `POST` | `/api/admin/integration-requests/{id}/merge` | Dueño del sistema: pasa los votos a `intoId` y oculta este |

Los errores devuelven `{ success: false, code }` con códigos estables (`title_short`, `title_long`, `body_long`, `platform_invalid`, `catalog_invalid`, `links_not_allowed`, `daily_limit`, `duplicate_title`, `closed`, `has_support`, `author_vote`).

### Antispam

Sesión obligatoria para escribir; límites diarios por cuenta (`Integrations:MaxRequestsPerDay`, por defecto 3, e `Integrations:MaxVotesPerDay`, por defecto 40); un voto por pedido; enlaces rechazados en título y detalles; una cuenta no puede repetir un título; límite por IP (política `integration-requests`, 30 escrituras cada 10 minutos). No se usa Turnstile: el widget existente está atado al hostname `decatron.top`.

## Admin

`/admin/integraciones` tiene dos pestañas: Pedidos (cambiar estado, escribir la respuesta pública, ocultar, fusionar duplicados) y Vigía (el informe semanal). Las pantallas de admin no llevan guía de usuario por diseño.
