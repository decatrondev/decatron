-- Biblioteca de sonidos (F1, 2026-12-18): media_file_id se creó como bigint pero timer_media_files.id es integer
-- (EF no deja relacionar long con int). La tabla estaba vacía al corregirlo. Idempotente.
-- Add_SoundLibrary.sql ya trae integer para instalaciones nuevas.
BEGIN;
DO $$
BEGIN
    IF (SELECT data_type FROM information_schema.columns WHERE table_name = 'sound_library_sounds' AND column_name = 'media_file_id') = 'bigint' THEN
        ALTER TABLE sound_library_sounds ALTER COLUMN media_file_id TYPE integer;
    END IF;
END $$;
COMMIT;
