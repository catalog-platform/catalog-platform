-- Reverso da 0005 (testado: MigrationRollbackTests). Nao toca nada da 0001 a 0004.
DROP TABLE IF EXISTS mfa_recovery_code;
ALTER TABLE auth_lockout DROP CONSTRAINT IF EXISTS ck_auth_lockout_level;
ALTER TABLE auth_lockout DROP COLUMN IF EXISTS lock_level;
ALTER TABLE app_user DROP COLUMN IF EXISTS totp_last_step;
