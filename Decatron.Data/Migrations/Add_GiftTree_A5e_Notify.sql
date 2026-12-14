-- Árbol de regalos A5e: aviso por correo a quien regaló cuando se abre su regalo.
-- notify_status: NULL = pendiente (o sin correo); 'sending' = tomado por el envío; 'sent' / 'failed' / 'skipped' = final. Un solo correo por regalo.
ALTER TABLE gift_tree_gifts ADD COLUMN IF NOT EXISTS notify_status varchar(12);
ALTER TABLE gift_tree_gifts ADD COLUMN IF NOT EXISTS notified_at timestamp;
CREATE INDEX IF NOT EXISTS ix_gift_tree_gifts_notify ON gift_tree_gifts (opened_at)
    WHERE notify_email IS NOT NULL AND notify_status IS NULL AND status = 'opened';
CREATE INDEX IF NOT EXISTS ix_gift_tree_gifts_notified ON gift_tree_gifts (notified_at) WHERE notify_status = 'sent';
