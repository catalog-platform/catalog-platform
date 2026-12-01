-- Reverso da 0004 (testado: MigrationRollbackTests). Nao toca nada da 0001, 0002 nem 0003.
DROP TRIGGER IF EXISTS trg_membership_notify_truncate ON tenant_membership;
DROP TRIGGER IF EXISTS trg_membership_notify ON tenant_membership;
CREATE OR REPLACE FUNCTION app.notify_tenant_changed() RETURNS trigger LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $$
DECLARE
  payload text;
BEGIN
  IF TG_LEVEL = 'STATEMENT' OR TG_TABLE_NAME = 'service_client' THEN
    payload := '{"all":true}';
  ELSIF TG_TABLE_NAME = 'tenant' THEN
    payload := pg_catalog.json_build_object('tenantId', COALESCE(NEW.id, OLD.id), 'hosts', '[]'::json)::text;
  ELSE
    payload := pg_catalog.json_build_object(
      'tenantId', COALESCE(NEW.tenant_id, OLD.tenant_id),
      'hosts', (SELECT pg_catalog.json_agg(DISTINCT h) FROM (SELECT NEW.hostname AS h UNION ALL SELECT OLD.hostname) x WHERE h IS NOT NULL))::text;
  END IF;
  IF pg_catalog.octet_length(payload) > 7500 THEN
    payload := '{"all":true}';
  END IF;
  PERFORM pg_catalog.pg_notify('tenant_changed', payload);
  RETURN NULL;
END
$$;

DROP POLICY IF EXISTS m_own ON tenant_membership;
CREATE POLICY m_own ON tenant_membership FOR SELECT TO catalog_app
  USING (user_id = (SELECT app.current_user_id()));

DROP POLICY IF EXISTS p_sel ON platform_audit_log;
REVOKE SELECT (id, status) ON tenant FROM catalog_definer;
GRANT SELECT (id, email_normalized, status, platform_role) ON app_user TO catalog_app;
CREATE POLICY p_sel ON platform_audit_log FOR SELECT TO catalog_app
  USING (EXISTS (SELECT 1 FROM app_user u WHERE u.id = (SELECT app.current_user_id()) AND u.platform_role = 'operator'));

GRANT CREATE ON SCHEMA app TO catalog_definer;
SET LOCAL ROLE catalog_definer;
DROP FUNCTION IF EXISTS app.is_platform_operator();
CREATE OR REPLACE FUNCTION app.accept_invitation(p_token_hash bytea, OUT o_tenant_id uuid, OUT o_role text)
  RETURNS record LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public, pg_temp AS $$
DECLARE
  v_user uuid := app.current_user_id();
  v_email text;
  v_confirmed boolean;
  v_invitation uuid;
  v_invited_by uuid;
BEGIN
  IF v_user IS NULL OR p_token_hash IS NULL THEN
    RAISE EXCEPTION 'INVITATION_INVALID' USING ERRCODE = 'CT001';
  END IF;
  SELECT u.email_normalized, u.email_confirmed INTO v_email, v_confirmed FROM public.app_user u WHERE u.id = v_user AND u.status = 'active';
  IF NOT FOUND OR NOT v_confirmed THEN
    RAISE EXCEPTION 'INVITATION_INVALID' USING ERRCODE = 'CT001';
  END IF;
  PERFORM pg_catalog.set_config('app.pending_token_hash', pg_catalog.encode(p_token_hash, 'hex'), true);
  UPDATE public.tenant_invitation i SET accepted_at = pg_catalog.now()
   WHERE i.token_hash = p_token_hash AND i.email_normalized = v_email AND i.accepted_at IS NULL AND i.expires_at > pg_catalog.now()
   RETURNING i.id, i.tenant_id, i.role, i.invited_by INTO v_invitation, o_tenant_id, o_role, v_invited_by;
  IF NOT FOUND THEN
    RAISE EXCEPTION 'INVITATION_INVALID' USING ERRCODE = 'CT001';
  END IF;
  INSERT INTO public.tenant_membership (tenant_id, user_id, role, status, created_by) VALUES (o_tenant_id, v_user, o_role, 'active', v_invited_by);
  INSERT INTO public.audit_log (tenant_id, actor_user_id, actor_kind, action, entity_type, entity_id)
    VALUES (o_tenant_id, v_user, 'user', 'invitation.accepted', 'tenant_invitation', v_invitation::text);
  PERFORM pg_catalog.set_config('app.pending_token_hash', '', true);
EXCEPTION WHEN unique_violation THEN
  RAISE EXCEPTION 'INVITATION_INVALID' USING ERRCODE = 'CT001';
END
$$;
RESET ROLE;
REVOKE CREATE ON SCHEMA app FROM catalog_definer;
