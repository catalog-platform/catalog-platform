-- Reverso da 0002 (testado: MigrationRollbackTests). Nao toca nada da 0001.
DROP TRIGGER IF EXISTS trg_tenant_domain_notify_truncate ON tenant_domain;
DROP TRIGGER IF EXISTS trg_tenant_notify_truncate ON tenant;
DROP TRIGGER IF EXISTS trg_service_client_notify ON service_client;
DROP TRIGGER IF EXISTS trg_tenant_domain_notify ON tenant_domain;
DROP TRIGGER IF EXISTS trg_tenant_notify ON tenant;
DROP FUNCTION IF EXISTS app.notify_tenant_changed();
ALTER TABLE service_client
  DROP CONSTRAINT IF EXISTS ux_service_client_name_env,
  DROP CONSTRAINT IF EXISTS ck_service_client_hashes_differ,
  DROP CONSTRAINT IF EXISTS ck_service_client_hash2_len,
  DROP CONSTRAINT IF EXISTS ck_service_client_hash1_len;
ALTER TABLE tenant DROP COLUMN IF EXISTS publication_version;
