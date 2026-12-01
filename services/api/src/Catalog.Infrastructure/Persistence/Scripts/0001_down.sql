-- Reverso da 0001 (testado: ver MigrationRollbackTests). Remove objetos da 0001; papeis e esquemas do bootstrap ficam.
DROP TABLE IF EXISTS
  public.data_protection_key, public.service_client, public.auth_event, public.platform_audit_log, public.audit_log,
  public.platform_access_grant, public.tenant_invitation, public.tenant_membership, public.auth_lockout,
  public.app_user_token, public.app_user_login, public.app_user_claim, public.tenant_domain, public.app_user,
  public.tenant CASCADE;

-- Funcoes SECURITY DEFINER pertencem a catalog_definer: so o dono pode remove-las.
SET LOCAL ROLE catalog_definer;
DROP FUNCTION IF EXISTS app.accept_invitation(bytea);
DROP FUNCTION IF EXISTS app.request_grant(uuid, text, text, integer, boolean);
RESET ROLE;

DROP FUNCTION IF EXISTS app.grant_status_guard();
DROP FUNCTION IF EXISTS app.pending_token_hash();
DROP FUNCTION IF EXISTS app.can_write();
DROP FUNCTION IF EXISTS app.current_user_id();
DROP FUNCTION IF EXISTS app.current_tenant_id();

ALTER DEFAULT PRIVILEGES FOR ROLE catalog_migrator IN SCHEMA public REVOKE SELECT, INSERT, UPDATE, DELETE ON TABLES FROM catalog_app;
ALTER DEFAULT PRIVILEGES FOR ROLE catalog_migrator GRANT EXECUTE ON FUNCTIONS TO PUBLIC;
