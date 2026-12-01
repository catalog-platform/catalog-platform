-- Migration 0004 (F2-01 S4): contexto de tenant e autorizacao. ADITIVA; executada como catalog_migrator (conexao direta).
-- (1) I4: catalog_app deixa de enumerar app_user. (2) m_own so vale sem tenant no contexto. (3) NOTIFY em tenant_membership.
-- (4) accept_invitation passa a exigir tenant ativo (emenda S1 item 13).

-- ---------------------------------------------------------------- (1) app_user fechado para catalog_app
-- Antes: SELECT (id, email_normalized, status, platform_role) para qualquer contexto = qualquer membro listava todos os usuarios.
-- Agora: NENHUM privilegio. O unico uso era a politica p_sel de platform_audit_log ("o usuario do contexto e operador"),
-- que passa a chamar uma funcao SECURITY DEFINER estreita (devolve so um boolean sobre o usuario do PROPRIO contexto).
REVOKE SELECT (id, email_normalized, status, platform_role) ON app_user FROM catalog_app;

GRANT CREATE ON SCHEMA app TO catalog_definer;          -- exigido para CREATE FUNCTION como dono; revogado ao final
SET LOCAL ROLE catalog_definer;

CREATE FUNCTION app.is_platform_operator() RETURNS boolean LANGUAGE sql STABLE SECURITY DEFINER
  SET search_path = pg_catalog, public, pg_temp
  AS $$ SELECT EXISTS (SELECT 1 FROM public.app_user u
                        WHERE u.id = app.current_user_id() AND u.platform_role = 'operator' AND u.status = 'active') $$;
REVOKE EXECUTE ON FUNCTION app.is_platform_operator() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION app.is_platform_operator() TO catalog_app;

-- ---------------------------------------------------------------- (4) accept_invitation confere tenant.status
-- Mesmo corpo da 0001 + EXISTS em tenant (a recusa continua sendo a MESMA INVITATION_INVALID / CT001, sem oraculo de status).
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
     AND EXISTS (SELECT 1 FROM public.tenant t WHERE t.id = i.tenant_id AND t.status = 'active')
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
GRANT SELECT (id, status) ON tenant TO catalog_definer;   -- tenant nao tem RLS; so o necessario para a conferencia acima

DROP POLICY p_sel ON platform_audit_log;
CREATE POLICY p_sel ON platform_audit_log FOR SELECT TO catalog_app USING ((SELECT app.is_platform_operator()));

-- ---------------------------------------------------------------- (2) m_own so sem tenant no contexto
-- Com tenant no contexto, a membership PROPRIA em OUTRO tenant deixava de ser barrada pela RLS (so pelo filtro da aplicacao).
-- A listagem das proprias memberships (login, selecao de tenant) roda SEM tenant no contexto.
DROP POLICY m_own ON tenant_membership;
CREATE POLICY m_own ON tenant_membership FOR SELECT TO catalog_app
  USING (user_id = (SELECT app.current_user_id()) AND (SELECT app.current_tenant_id()) IS NULL);

-- ---------------------------------------------------------------- (3) NOTIFY em tenant_membership (purga do cache de membership)
-- Mesma funcao da 0002 com um ramo novo: payload {"tenantId":"<uuid>","hosts":[],"kind":"membership"}. O listener purga o cache
-- de membership e NAO recarrega o snapshot de hosts (nada de dominio mudou).
CREATE OR REPLACE FUNCTION app.notify_tenant_changed() RETURNS trigger LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $$
DECLARE
  payload text;
BEGIN
  IF TG_LEVEL = 'STATEMENT' OR TG_TABLE_NAME = 'service_client' THEN
    payload := '{"all":true}';
  ELSIF TG_TABLE_NAME = 'tenant' THEN
    payload := pg_catalog.json_build_object('tenantId', COALESCE(NEW.id, OLD.id), 'hosts', '[]'::json)::text;
  ELSIF TG_TABLE_NAME = 'tenant_membership' THEN
    payload := pg_catalog.json_build_object('tenantId', COALESCE(NEW.tenant_id, OLD.tenant_id), 'hosts', '[]'::json, 'kind', 'membership')::text;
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
CREATE TRIGGER trg_membership_notify AFTER INSERT OR UPDATE OR DELETE ON tenant_membership
  FOR EACH ROW EXECUTE FUNCTION app.notify_tenant_changed();
CREATE TRIGGER trg_membership_notify_truncate AFTER TRUNCATE ON tenant_membership
  FOR EACH STATEMENT EXECUTE FUNCTION app.notify_tenant_changed();
