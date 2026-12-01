-- Migration 0006 (F2-01 S5b): operador cancela o PROPRIO pedido de grant (emenda S1 12). ADITIVA; executada como catalog_migrator.
-- catalog_app continua sem UPDATE direto: o operador so chega a platform_access_grant pela funcao estreita abaixo (dona catalog_definer).

GRANT UPDATE (status, revoked_at) ON platform_access_grant TO catalog_definer;
CREATE POLICY d_grant_upd ON platform_access_grant FOR UPDATE TO catalog_definer
  USING (operator_user_id = (SELECT app.current_user_id()) AND status = 'requested')
  WITH CHECK (operator_user_id = (SELECT app.current_user_id()) AND status = 'revoked');

GRANT CREATE ON SCHEMA app TO catalog_definer;          -- exigido para CREATE FUNCTION como dono; revogado ao final
SET LOCAL ROLE catalog_definer;

CREATE FUNCTION app.cancel_grant(p_grant_id uuid) RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER
  SET search_path = pg_catalog, public, pg_temp AS $$
DECLARE
  v_user uuid := app.current_user_id();
  v_tenant uuid;
BEGIN
  IF v_user IS NULL OR p_grant_id IS NULL THEN
    RETURN false;
  END IF;
  UPDATE public.platform_access_grant g
     SET status = 'revoked', revoked_at = pg_catalog.now()
   WHERE g.id = p_grant_id AND g.operator_user_id = v_user AND g.status = 'requested'
   RETURNING g.tenant_id INTO v_tenant;
  IF NOT FOUND THEN
    RETURN false;
  END IF;
  INSERT INTO public.platform_audit_log (actor_user_id, action, target_tenant_id, metadata_safe)
    VALUES (v_user, 'grant.cancelled', v_tenant, pg_catalog.jsonb_build_object('grantId', p_grant_id));
  RETURN true;
END
$$;
REVOKE EXECUTE ON FUNCTION app.cancel_grant(uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION app.cancel_grant(uuid) TO catalog_app;

RESET ROLE;
REVOKE CREATE ON SCHEMA app FROM catalog_definer;
