-- Cola de jugadores (F2, 2026-12-17): módulo del plan para los tenants de la plataforma.
-- Igual que Promociones: incluido en todo plan de pago (nivel semilla, sort 20), sin precio suelto. Sandbox cuenta como semilla; el interno lo tiene todo.
-- Idempotente. Aplicar en decatron_prod y decatron_schema antes de reiniciar el backend.
BEGIN;

INSERT INTO capabilities (key, kind, group_key, default_value, meter, description, active, sort)
VALUES ('module.player_queue', 'flag', 'modulos', 1, 'none', 'Cola de jugadores (cupos para jugar con el streamer)', true, 540)
ON CONFLICT (key) DO NOTHING;

INSERT INTO plan_entitlements (plan_id, capability_key, value)
SELECT p.id, 'module.player_queue', 1 FROM plans p
WHERE p.is_internal OR (CASE WHEN p.key = 'sandbox' THEN 20 ELSE p.sort END) >= 20
ON CONFLICT DO NOTHING;

COMMIT;
