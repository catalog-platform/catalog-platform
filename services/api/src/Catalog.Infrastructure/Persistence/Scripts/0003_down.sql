-- Reverso da 0003 (testado: MigrationRollbackTests). Nao toca nada da 0001 nem da 0002.
ALTER TABLE auth_event DROP CONSTRAINT IF EXISTS ck_auth_event_hash_len;
ALTER TABLE auth_lockout
  DROP CONSTRAINT IF EXISTS ck_auth_lockout_count,
  DROP CONSTRAINT IF EXISTS ck_auth_lockout_hash_len;
ALTER TABLE auth_lockout DROP COLUMN IF EXISTS window_started_at;
