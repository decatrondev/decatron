# Series de Minecraft (`/features/series`)

> English: [../SERIES.md](../SERIES.md)

El streamer organiza una serie de Minecraft y decide quién juega. Crea la serie en el panel (modpack o versión, dirección de su servidor, reglas y requisito para entrar) y su comunidad pide entrar desde Decatron Launcher. Sirve igual para Twitch y Kick.

**Estado: en prueba.** Solo la ven los canales de prueba (ver [Configuración](#configuración)). El panel está completo; pedir entrar desde el launcher todavía no existe, y tampoco el complemento que protege el servidor de Minecraft.

## Cómo está hecha

| Parte | Dónde | Qué hace |
|---|---|---|
| Reglas puras | `Decatron.Services/Series/SeriesRules.cs` | Validación de los datos, dirección del servidor, estados y quién entra |
| Almacén | `SeriesStore.cs` | Cada operación sobre las tablas con la hora inyectada: crear, editar, cambiar de estado, pedir entrar, aceptar, rechazar, expulsar y bloquear |
| Servicio | `SeriesService.cs` (singleton) | Puerta de entrada: contexto de la base, dueño, límites del plan e imágenes |
| Modpacks | `ModrinthPacks.cs` | Busca modpacks en Modrinth y comprueba la versión elegida al guardar |
| Límites por plan | `SeriesTierLimits.cs` | Series activas, guardadas y jugadores |
| Controlador | `Decatron.Controllers/SeriesController.cs` | API del panel e imágenes públicas |
| Panel | `ClientApp/src/pages/features/SeriesConfig.tsx` + `series-extension/` | Guía, Mis series y Bloqueados; cada serie tiene General, Juego y servidor, Quién entra, Solicitudes y Jugadores |
| Textos | `ClientApp/public/locales/{es,en}/series.json` | Panel y mensajes de error |

## Modelo de datos

Migración `Decatron.Data/Migrations/Add_Series.sql` (idempotente; tablas por tenant con seguridad por filas, y el módulo del plan `module.series`).

| Tabla | Para qué |
|---|---|
| `game_series` | La serie: código público, datos, estado, fechas, versión, modpack, dirección, reglas, pregunta y requisito (`entry`, jsonb) |
| `game_series_members` | Una fila por persona y serie: cuenta de Decatron, cuenta de Minecraft, respuesta y estado |
| `game_series_blocks` | Bloqueos del streamer; `series_id` vacío = en todas sus series |

## Reglas importantes

- **Estados de la serie:** `draft` (borrador), `open` (recibe solicitudes), `closed` (no recibe nuevas; los aceptados siguen) y `ended` (archivada). Abiertas y cerradas cuentan como activas. Para abrirla hace falta la versión de Minecraft, y para borrarla no puede estar activa.
- **Requisito:** cualquiera, seguidores (con días mínimos opcionales), suscriptores (con nivel mínimo), VIP, moderadores o solo una lista de nombres. Los invitados por nombre entran siempre y sin revisión.
- **Aceptación:** revisión manual o entrada directa de quien cumpla el requisito mientras haya lugar.
- **Nunca se adivina un rol.** Si la plataforma no permite saberlo, la solicitud queda por revisar con un aviso. El panel no muestra el rol de nadie.
- Quien ya fue aceptado y pierde su rol sigue en la serie hasta que el streamer lo saque.
- Un rechazado o expulsado no puede volver a pedir; el streamer sí puede aceptarlo después.
- Una cuenta de Minecraft solo puede estar una vez en cada serie.
- **La dirección del servidor** es para los aceptados y quienes manejan la serie. No se aceptan direcciones de red local. La dirección sola no protege el servidor.
- Borrar una serie borra sus solicitudes, jugadores, bloqueos propios e imagen.

## API

Todo exige sesión, el módulo `module.series`, el nivel `moderation` en el canal y que el canal tenga las series disponibles. La lista de rutas está en [API.md](API.md#series). La imagen de la serie es pública: `GET /api/public/series/assets/{seriesId}/{file}`.

## Límites por plan

| | Gratis | Supporter | Premium | Patrocinador | Fundador |
|---|---|---|---|---|---|
| Jugadores por serie | 100 | 100 | 100 | 100 | 100 |
| Series activas a la vez | 1 | 2 | 3 | 5 | 10 |
| Series guardadas | 3 | 10 | 25 | 50 | 100 |

Bajar de plan no borra nada.

## Configuración

Sección `Series` de `appsettings.json`; se lee en cada consulta:

| Clave | Para qué |
|---|---|
| `OpenToAll` | `true` abre las series a todos los canales. Por defecto `false` |
| `PilotChannels` | Canales de prueba que las ven mientras `OpenToAll` es `false` |
