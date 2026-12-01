-- Reverso da 0007 (testado: MigrationRollbackTests): volta a app.request_grant da 0001 (5 argumentos, sem cooldown nem teto).
GRANT CREATE ON SCHEMA app TO catalog_definer;
SET LOCAL ROLE catalog_definer;
DROP FUNCTION IF EXISTS app.request_grant(uuid, text, text, integer, boolean, integer, integer, integer);

CREATE FUNCTION app.request_grant(p_tenant_id uuid, p_scope text, p_reason text, p_minutes integer, p_emergency boolean)
  RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public, pg_temp AS $$
DECLARE
  v_user uuid := app.current_user_id();
  v_role text;
  v_id uuid := gen_random_uuid();
  v_now timestamptz := pg_catalog.now();
BEGIN
  IF v_user IS NULL THEN
    RAISE EXCEPTION 'ACCESS_DENIED' USING ERRCODE = 'CT002';
  END IF;
  SELECT u.platform_role INTO v_role FROM public.app_user u WHERE u.id = v_user AND u.status = 'active';
  IF v_role IS DISTINCT FROM 'operator' THEN
    RAISE EXCEPTION 'ACCESS_DENIED' USING ERRCODE = 'CT002';
  END IF;
  IF p_tenant_id IS NULL OR p_scope IS NULL OR p_scope NOT IN ('read', 'write') OR p_reason IS NULL OR pg_catalog.btrim(p_reason) = ''
     OR p_minutes IS NULL OR p_minutes <= 0 OR p_minutes > 240 OR p_emergency IS NULL
     OR (p_emergency AND (p_scope <> 'read' OR p_minutes > 60)) THEN
    RAISE EXCEPTION 'INVALID_GRANT_REQUEST' USING ERRCODE = 'CT003';
  END IF;
  INSERT INTO public.platform_access_grant (id, tenant_id, operator_user_id, reason, scope, status, emergency, starts_at, expires_at)
    VALUES (v_id, p_tenant_id, v_user, p_reason, p_scope, CASE WHEN p_emergency THEN 'approved' ELSE 'requested' END,
            p_emergency, v_now, v_now + pg_catalog.make_interval(mins => p_minutes));
  INSERT INTO public.platform_audit_log (actor_user_id, action, target_tenant_id, metadata_safe)
    VALUES (v_user, CASE WHEN p_emergency THEN 'grant.emergency' ELSE 'grant.requested' END, p_tenant_id,
            pg_catalog.jsonb_build_object('grantId', v_id, 'scope', p_scope, 'minutes', p_minutes, 'emergency', p_emergency));
  RETURN v_id;
EXCEPTION WHEN foreign_key_violation THEN
  RAISE EXCEPTION 'TENANT_NOT_FOUND' USING ERRCODE = 'CT004';
END
$$;
REVOKE EXECUTE ON FUNCTION app.request_grant(uuid, text, text, integer, boolean) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION app.request_grant(uuid, text, text, integer, boolean) TO catalog_app;
RESET ROLE;
REVOKE CREATE ON SCHEMA app FROM catalog_definer;
