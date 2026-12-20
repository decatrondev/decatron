-- Biblioteca de sonidos F5.3 (2026-12-19): reporte de contenido ofensivo, solo con sesión. El sonido sigue visible hasta que decide
-- un admin (descartar, quitar de la biblioteca o marcar +18). Solo agrega. Idempotente.
BEGIN;

-- Tope de reportes al día por persona, editable por admins (decisión del usuario 2026-12-19: 10)
ALTER TABLE sound_library_settings ADD COLUMN IF NOT EXISTS report_max_per_user_day int NOT NULL DEFAULT 10;

-- sound_library_reports con kind = report: reason hate | sexual | violence | spam | other; status open | rejected | accepted | adult_marked
CREATE INDEX IF NOT EXISTS ix_sound_library_reports_reporter ON sound_library_reports (tenant_id, reporter_user_id, created_at) WHERE reporter_user_id IS NOT NULL;

COMMIT;
