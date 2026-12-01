-- Reverso da 0006 (testado: MigrationRollbackTests). Nao toca nada da 0001 a 0005.
GRANT CREATE ON SCHEMA app TO catalog_definer;
SET LOCAL ROLE catalog_definer;
DROP FUNCTION IF EXISTS app.cancel_grant(uuid);
RESET ROLE;
REVOKE CREATE ON SCHEMA app FROM catalog_definer;
DROP POLICY IF EXISTS d_grant_upd ON platform_access_grant;
REVOKE UPDATE (status, revoked_at) ON platform_access_grant FROM catalog_definer;
