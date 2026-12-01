-- Reverso da 0008 (testado: MigrationRollbackTests). Nao toca nada da 0001 a 0007.
GRANT CREATE ON SCHEMA app TO catalog_definer;
SET LOCAL ROLE catalog_definer;
DROP FUNCTION IF EXISTS app.remove_domain(uuid, boolean);
DROP FUNCTION IF EXISTS app.verify_domain(uuid, bytea, boolean);
DROP FUNCTION IF EXISTS app.request_domain(uuid, text, bytea, boolean);
DROP FUNCTION IF EXISTS app.invite_first_owner(uuid, text, bytea);
DROP FUNCTION IF EXISTS app.set_tenant_status(uuid, boolean);
DROP FUNCTION IF EXISTS app.create_tenant(text, text);
DROP FUNCTION IF EXISTS app.platform_actor();
RESET ROLE;
REVOKE CREATE ON SCHEMA app FROM catalog_definer;
DROP POLICY IF EXISTS d_inv_pending ON tenant_invitation;
DROP POLICY IF EXISTS d_inv_ins ON tenant_invitation;
REVOKE INSERT ON tenant_invitation FROM catalog_definer;
REVOKE UPDATE (status, is_primary, verified_at, verified_by, verification_token_hash, verification_expires_at) ON tenant_domain FROM catalog_definer;
REVOKE INSERT (id, tenant_id, hostname, status, verification_token_hash, verification_expires_at) ON tenant_domain FROM catalog_definer;
REVOKE SELECT ON tenant_domain FROM catalog_definer;
REVOKE INSERT (id, slug, display_name), UPDATE (status) ON tenant FROM catalog_definer;
