-- Migration 0007 (F2-01 S5b, revisao #46 item 1): cooldown e teto diario de EMERGENCIAS de operador. ADITIVA; executada como catalog_migrator.
-- app.request_grant ganha 3 parametros COM DEFAULT (os limites valem mesmo se o chamador os omitir; chamadas antigas de 5 argumentos continuam validas):
--   p_cooldown_minutes     apos o owner REVOGAR uma emergencia do mesmo (operador, tenant), nova emergencia so depois deste prazo (padrao 60);
--   p_max_per_operator_day emergencias por operador nas ultimas 24 h (padrao 3);
--   p_max_per_tenant_day   emergencias contra o mesmo tenant nas ultimas 24 h, de todos os operadores (padrao 5).
-- Recusa: CT005 (cooldown) e CT006 (teto). Serializado por advisory lock transacional (operador, depois tenant: ordem fixa, sem deadlock).

GRANT CREATE ON SCHEMA app TO catalog_definer;          -- exigido para CREATE FUNCTION como dono; revogado ao final
SET LOCAL ROLE catalog_definer;

DROP FUNCTION app.request_grant(uuid, text, text, integer, boolean);

CREATE FUNCTION app.request_grant(p_tenant_id uuid, p_scope text, p_reason text, p_minutes integer, p_emergency boolean,
                                  p_cooldown_minutes integer DEFAULT 60, p_max_per_operator_day integer DEFAULT 3, p_max_per_tenant_day integer DEFAULT 5)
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
     OR (p_emergency AND (p_scope <> 'read' OR p_minutes > 60))
     OR p_cooldown_minutes IS NULL OR p_cooldown_minutes <= 0 OR p_cooldown_minutes > 1440
     OR p_max_per_operator_day IS NULL OR p_max_per_operator_day <= 0 OR p_max_per_operator_day > 100
     OR p_max_per_tenant_day IS NULL OR p_max_per_tenant_day <= 0 OR p_max_per_tenant_day > 100 THEN
    RAISE EXCEPTION 'INVALID_GRANT_REQUEST' USING ERRCODE = 'CT003';
  END IF;
  IF p_emergency THEN
    PERFORM pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('grant-emergency-operator:' || v_user::text, 0));
    PERFORM pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('grant-emergency-tenant:' || p_tenant_id::text, 0));
    IF EXISTS (SELECT 1 FROM public.platform_access_grant g
                WHERE g.operator_user_id = v_user AND g.tenant_id = p_tenant_id AND g.emergency AND g.status = 'revoked'
                  AND g.revoked_at > v_now - pg_catalog.make_interval(mins => p_cooldown_minutes)) THEN
      RAISE EXCEPTION 'EMERGENCY_COOLDOWN' USING ERRCODE = 'CT005';
    END IF;
    IF (SELECT pg_catalog.count(*) FROM public.platform_access_grant g
         WHERE g.operator_user_id = v_user AND g.emergency AND g.created_at > v_now - interval '24 hours') >= p_max_per_operator_day
       OR (SELECT pg_catalog.count(*) FROM public.platform_access_grant g
            WHERE g.tenant_id = p_tenant_id AND g.emergency AND g.created_at > v_now - interval '24 hours') >= p_max_per_tenant_day THEN
      RAISE EXCEPTION 'EMERGENCY_LIMIT' USING ERRCODE = 'CT006';
    END IF;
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
REVOKE EXECUTE ON FUNCTION app.request_grant(uuid, text, text, integer, boolean, integer, integer, integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION app.request_grant(uuid, text, text, integer, boolean, integer, integer, integer) TO catalog_app;

RESET ROLE;
REVOKE CREATE ON SCHEMA app FROM catalog_definer;
