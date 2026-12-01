-- Migration 0008 (F2-01 S5c): ciclo de vida do tenant e dominios pelo operador/owner. ADITIVA; executada como catalog_migrator.
-- catalog_app continua SEM escrita em tenant e tenant_domain (I2): toda escrita passa por funcoes SECURITY DEFINER (dona catalog_definer),
-- que gravam platform_audit_log (acoes de plataforma) ou audit_log (acoes do owner) na MESMA transacao. NOTIFY: triggers da 0002.
-- Erros: CT002 acesso negado; CT003 parametro invalido; CT004 inexistente; CT007 duplicado; CT008 limite; CT012 estado invalido.

-- ---------------------------------------------------------------- privilegios minimos do definer
GRANT INSERT (id, slug, display_name), UPDATE (status) ON tenant TO catalog_definer;   -- SELECT (id, status) ja vem da 0004
GRANT SELECT ON tenant_domain TO catalog_definer;
GRANT INSERT (id, tenant_id, hostname, status, verification_token_hash, verification_expires_at) ON tenant_domain TO catalog_definer;
GRANT UPDATE (status, is_primary, verified_at, verified_by, verification_token_hash, verification_expires_at) ON tenant_domain TO catalog_definer;
GRANT INSERT ON tenant_invitation TO catalog_definer;

-- Convite do PRIMEIRO owner pelo operador: so papel owner e invited_by = o usuario do contexto. A contagem de pendentes (limite de 3 por operador e tenant)
-- le SO os convites de owner do PROPRIO operador do contexto (sem usuario no contexto, nenhuma linha): d_inv_sel segue expondo so o convite do token em uso.
CREATE POLICY d_inv_ins ON tenant_invitation FOR INSERT TO catalog_definer
  WITH CHECK (role = 'owner' AND invited_by = (SELECT app.current_user_id()));
CREATE POLICY d_inv_pending ON tenant_invitation FOR SELECT TO catalog_definer
  USING (role = 'owner' AND accepted_at IS NULL AND expires_at > now() AND invited_by = (SELECT app.current_user_id()));

GRANT CREATE ON SCHEMA app TO catalog_definer;          -- exigido para CREATE FUNCTION como dono; revogado ao final
SET LOCAL ROLE catalog_definer;

-- Operador ativo do contexto (ou CT002). Usada so por outras funcoes definer (sem EXECUTE para catalog_app).
CREATE FUNCTION app.platform_actor() RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER
  SET search_path = pg_catalog, public, pg_temp AS $$
DECLARE
  v_user uuid := app.current_user_id();
  v_role text;
BEGIN
  IF v_user IS NULL THEN
    RAISE EXCEPTION 'ACCESS_DENIED' USING ERRCODE = 'CT002';
  END IF;
  SELECT u.platform_role INTO v_role FROM public.app_user u WHERE u.id = v_user AND u.status = 'active';
  IF v_role IS DISTINCT FROM 'operator' THEN
    RAISE EXCEPTION 'ACCESS_DENIED' USING ERRCODE = 'CT002';
  END IF;
  RETURN v_user;
END
$$;

CREATE FUNCTION app.create_tenant(p_slug text, p_display_name text) RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER
  SET search_path = pg_catalog, public, pg_temp AS $$
DECLARE
  v_actor uuid := app.platform_actor();
  v_id uuid := gen_random_uuid();
BEGIN
  IF p_slug IS NULL OR p_display_name IS NULL OR pg_catalog.btrim(p_display_name) = '' OR pg_catalog.length(p_display_name) > 100 THEN
    RAISE EXCEPTION 'INVALID_TENANT' USING ERRCODE = 'CT003';
  END IF;
  INSERT INTO public.tenant (id, slug, display_name) VALUES (v_id, p_slug, pg_catalog.btrim(p_display_name));
  INSERT INTO public.platform_audit_log (actor_user_id, action, target_tenant_id, metadata_safe)
    VALUES (v_actor, 'tenant.created', v_id, pg_catalog.jsonb_build_object('slug', p_slug));
  RETURN v_id;
EXCEPTION
  WHEN unique_violation THEN
    RAISE EXCEPTION 'CONFLICT' USING ERRCODE = 'CT007';
  WHEN check_violation THEN
    RAISE EXCEPTION 'INVALID_TENANT' USING ERRCODE = 'CT003';
END
$$;

-- Suspender (active -> suspended) ou reativar (suspended -> active). offboarding nao muda por aqui. Devolve o status novo.
CREATE FUNCTION app.set_tenant_status(p_tenant_id uuid, p_suspend boolean) RETURNS text LANGUAGE plpgsql SECURITY DEFINER
  SET search_path = pg_catalog, public, pg_temp AS $$
DECLARE
  v_actor uuid := app.platform_actor();
  v_status text;
  v_new text;
BEGIN
  IF p_tenant_id IS NULL OR p_suspend IS NULL THEN
    RAISE EXCEPTION 'INVALID_TENANT' USING ERRCODE = 'CT003';
  END IF;
  SELECT t.status INTO v_status FROM public.tenant t WHERE t.id = p_tenant_id FOR UPDATE;
  IF NOT FOUND THEN
    RAISE EXCEPTION 'TENANT_NOT_FOUND' USING ERRCODE = 'CT004';
  END IF;
  IF p_suspend AND v_status = 'active' THEN
    v_new := 'suspended';
  ELSIF NOT p_suspend AND v_status = 'suspended' THEN
    v_new := 'active';
  ELSE
    RAISE EXCEPTION 'STATE_INVALID' USING ERRCODE = 'CT012';
  END IF;
  UPDATE public.tenant SET status = v_new WHERE id = p_tenant_id;
  INSERT INTO public.platform_audit_log (actor_user_id, action, target_tenant_id, metadata_safe)
    VALUES (v_actor, CASE WHEN p_suspend THEN 'tenant.suspended' ELSE 'tenant.reactivated' END, p_tenant_id, '{}'::jsonb);
  RETURN v_new;
END
$$;

-- Convite do primeiro owner: so tenant ativo e SEM owner ativo; no maximo 3 convites pendentes por operador e tenant; validade 7 dias. O e-mail nao vai ao audit.
CREATE FUNCTION app.invite_first_owner(p_tenant_id uuid, p_email_normalized text, p_token_hash bytea) RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER
  SET search_path = pg_catalog, public, pg_temp AS $$
DECLARE
  v_actor uuid := app.platform_actor();
  v_status text;
  v_id uuid := gen_random_uuid();
BEGIN
  IF p_tenant_id IS NULL OR p_email_normalized IS NULL OR pg_catalog.length(p_email_normalized) NOT BETWEEN 3 AND 254
     OR pg_catalog.strpos(p_email_normalized, '@') < 2 OR p_token_hash IS NULL OR pg_catalog.octet_length(p_token_hash) <> 32 THEN
    RAISE EXCEPTION 'INVALID_INVITATION' USING ERRCODE = 'CT003';
  END IF;
  SELECT t.status INTO v_status FROM public.tenant t WHERE t.id = p_tenant_id;
  IF NOT FOUND THEN
    RAISE EXCEPTION 'TENANT_NOT_FOUND' USING ERRCODE = 'CT004';
  END IF;
  IF v_status <> 'active' OR EXISTS (SELECT 1 FROM public.tenant_membership m WHERE m.tenant_id = p_tenant_id AND m.role = 'owner' AND m.status = 'active') THEN
    RAISE EXCEPTION 'STATE_INVALID' USING ERRCODE = 'CT012';
  END IF;
  PERFORM pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('owner-invite:' || p_tenant_id::text, 0));
  IF (SELECT pg_catalog.count(*) FROM public.tenant_invitation i WHERE i.tenant_id = p_tenant_id AND i.invited_by = v_actor AND i.accepted_at IS NULL AND i.expires_at > pg_catalog.now()) >= 3 THEN
    RAISE EXCEPTION 'LIMIT_REACHED' USING ERRCODE = 'CT008';
  END IF;
  INSERT INTO public.tenant_invitation (id, tenant_id, email_normalized, role, token_hash, expires_at, invited_by)
    VALUES (v_id, p_tenant_id, p_email_normalized, 'owner', p_token_hash, pg_catalog.now() + interval '7 days', v_actor);
  INSERT INTO public.platform_audit_log (actor_user_id, action, target_tenant_id, metadata_safe)
    VALUES (v_actor, 'tenant.owner_invited', p_tenant_id, pg_catalog.jsonb_build_object('invitationId', v_id));
  RETURN v_id;
EXCEPTION WHEN unique_violation THEN
  RAISE EXCEPTION 'INVALID_INVITATION' USING ERRCODE = 'CT003';
END
$$;

-- Pedido de dominio (nasce pending, 7 dias). p_as_operator: operador registra para qualquer tenant; senao o chamador tem de ser OWNER ATIVO
-- do tenant. O hostname chega ja normalizado pela API (minusculo, punycode); o CHECK da tabela e o indice unico (nao removido) valem de qualquer jeito.
CREATE FUNCTION app.request_domain(p_tenant_id uuid, p_hostname text, p_token_hash bytea, p_as_operator boolean) RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER
  SET search_path = pg_catalog, public, pg_temp AS $$
DECLARE
  v_user uuid;
  v_status text;
  v_id uuid := gen_random_uuid();
BEGIN
  IF p_as_operator IS NULL THEN
    RAISE EXCEPTION 'INVALID_DOMAIN' USING ERRCODE = 'CT003';
  END IF;
  IF p_as_operator THEN
    v_user := app.platform_actor();
  ELSE
    v_user := app.current_user_id();
    IF v_user IS NULL OR p_tenant_id IS NULL OR NOT EXISTS (
         SELECT 1 FROM public.tenant_membership m JOIN public.app_user u ON u.id = m.user_id
          WHERE m.tenant_id = p_tenant_id AND m.user_id = v_user AND m.role = 'owner' AND m.status = 'active' AND u.status = 'active') THEN
      RAISE EXCEPTION 'ACCESS_DENIED' USING ERRCODE = 'CT002';
    END IF;
  END IF;
  IF p_tenant_id IS NULL OR p_hostname IS NULL OR p_hostname <> pg_catalog.lower(p_hostname) OR pg_catalog.length(p_hostname) NOT BETWEEN 3 AND 253
     OR p_token_hash IS NULL OR pg_catalog.octet_length(p_token_hash) <> 32 THEN
    RAISE EXCEPTION 'INVALID_DOMAIN' USING ERRCODE = 'CT003';
  END IF;
  SELECT t.status INTO v_status FROM public.tenant t WHERE t.id = p_tenant_id;
  IF NOT FOUND THEN
    RAISE EXCEPTION 'TENANT_NOT_FOUND' USING ERRCODE = 'CT004';
  END IF;
  IF v_status <> 'active' THEN
    RAISE EXCEPTION 'STATE_INVALID' USING ERRCODE = 'CT012';
  END IF;
  -- pending vencido libera o hostname (squatting): vira removed antes de contar e de inserir.
  UPDATE public.tenant_domain d SET status = 'removed', verification_token_hash = NULL
   WHERE d.status = 'pending' AND d.verification_expires_at <= pg_catalog.now() AND (d.hostname = p_hostname OR d.tenant_id = p_tenant_id);
  PERFORM pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('domain-request:' || p_tenant_id::text, 0));
  IF (SELECT pg_catalog.count(*) FROM public.tenant_domain d WHERE d.tenant_id = p_tenant_id AND d.status = 'pending') >= 5 THEN
    RAISE EXCEPTION 'LIMIT_REACHED' USING ERRCODE = 'CT008';
  END IF;
  INSERT INTO public.tenant_domain (id, tenant_id, hostname, status, verification_token_hash, verification_expires_at)
    VALUES (v_id, p_tenant_id, p_hostname, 'pending', p_token_hash, pg_catalog.now() + interval '7 days');
  IF p_as_operator THEN
    INSERT INTO public.platform_audit_log (actor_user_id, action, target_tenant_id, metadata_safe)
      VALUES (v_user, 'domain.registered', p_tenant_id, pg_catalog.jsonb_build_object('domainId', v_id, 'hostname', p_hostname));
  ELSE
    INSERT INTO public.audit_log (tenant_id, actor_user_id, actor_kind, action, entity_type, entity_id, metadata_safe)
      VALUES (p_tenant_id, v_user, 'user', 'domain.requested', 'tenant_domain', v_id::text, pg_catalog.jsonb_build_object('hostname', p_hostname));
  END IF;
  RETURN v_id;
EXCEPTION WHEN unique_violation THEN
  RAISE EXCEPTION 'CONFLICT' USING ERRCODE = 'CT007';
END
$$;

-- Verificacao (so operador): confirma o TOKEN que o operador viu no DNS (prova de controle manual, T7). Devolve 'verified', 'mismatch' ou 'expired'
-- (expirado vira removed e libera o hostname; por isso e retorno e nao excecao: a excecao desfaria a mudanca).
CREATE FUNCTION app.verify_domain(p_domain_id uuid, p_token_hash bytea, p_primary boolean) RETURNS text LANGUAGE plpgsql SECURITY DEFINER
  SET search_path = pg_catalog, public, pg_temp AS $$
DECLARE
  v_actor uuid := app.platform_actor();
  v_tenant uuid;
  v_status text;
  v_hash bytea;
  v_expires timestamptz;
  v_host text;
  v_tenant_status text;
  v_primary boolean;
BEGIN
  IF p_domain_id IS NULL OR p_token_hash IS NULL OR pg_catalog.octet_length(p_token_hash) <> 32 OR p_primary IS NULL THEN
    RAISE EXCEPTION 'INVALID_DOMAIN' USING ERRCODE = 'CT003';
  END IF;
  SELECT d.tenant_id, d.status, d.verification_token_hash, d.verification_expires_at, d.hostname
    INTO v_tenant, v_status, v_hash, v_expires, v_host
    FROM public.tenant_domain d WHERE d.id = p_domain_id FOR UPDATE;
  IF NOT FOUND OR v_status <> 'pending' THEN
    RAISE EXCEPTION 'DOMAIN_NOT_FOUND' USING ERRCODE = 'CT004';
  END IF;
  SELECT t.status INTO v_tenant_status FROM public.tenant t WHERE t.id = v_tenant;
  IF v_tenant_status IS DISTINCT FROM 'active' THEN
    RAISE EXCEPTION 'STATE_INVALID' USING ERRCODE = 'CT012';
  END IF;
  IF v_expires IS NULL OR v_expires <= pg_catalog.now() THEN
    UPDATE public.tenant_domain SET status = 'removed', verification_token_hash = NULL WHERE id = p_domain_id;
    INSERT INTO public.platform_audit_log (actor_user_id, action, target_tenant_id, metadata_safe)
      VALUES (v_actor, 'domain.expired', v_tenant, pg_catalog.jsonb_build_object('domainId', p_domain_id, 'hostname', v_host));
    RETURN 'expired';
  END IF;
  IF v_hash IS NULL OR v_hash <> p_token_hash THEN
    INSERT INTO public.platform_audit_log (actor_user_id, action, target_tenant_id, metadata_safe)
      VALUES (v_actor, 'domain.verify_failed', v_tenant, pg_catalog.jsonb_build_object('domainId', p_domain_id, 'hostname', v_host));
    RETURN 'mismatch';
  END IF;
  v_primary := p_primary OR NOT EXISTS (SELECT 1 FROM public.tenant_domain d WHERE d.tenant_id = v_tenant AND d.is_primary AND d.status = 'verified');
  IF v_primary THEN
    UPDATE public.tenant_domain SET is_primary = false WHERE tenant_id = v_tenant AND is_primary;
  END IF;
  UPDATE public.tenant_domain
     SET status = 'verified', verified_at = pg_catalog.now(), verified_by = v_actor, is_primary = v_primary,
         verification_token_hash = NULL, verification_expires_at = NULL
   WHERE id = p_domain_id;
  INSERT INTO public.platform_audit_log (actor_user_id, action, target_tenant_id, metadata_safe)
    VALUES (v_actor, 'domain.verified', v_tenant, pg_catalog.jsonb_build_object('domainId', p_domain_id, 'hostname', v_host, 'primary', v_primary));
  RETURN 'verified';
END
$$;

-- Remocao: o operador remove qualquer dominio nao removido; o owner so cancela um PENDING do proprio tenant. Libera o hostname.
CREATE FUNCTION app.remove_domain(p_domain_id uuid, p_as_operator boolean) RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER
  SET search_path = pg_catalog, public, pg_temp AS $$
DECLARE
  v_user uuid;
  v_tenant uuid;
  v_host text;
BEGIN
  IF p_domain_id IS NULL OR p_as_operator IS NULL THEN
    RAISE EXCEPTION 'INVALID_DOMAIN' USING ERRCODE = 'CT003';
  END IF;
  IF p_as_operator THEN
    v_user := app.platform_actor();
    UPDATE public.tenant_domain SET status = 'removed', is_primary = false, verification_token_hash = NULL
     WHERE id = p_domain_id AND status <> 'removed' RETURNING tenant_id, hostname INTO v_tenant, v_host;
  ELSE
    v_user := app.current_user_id();
    IF v_user IS NULL THEN
      RAISE EXCEPTION 'ACCESS_DENIED' USING ERRCODE = 'CT002';
    END IF;
    UPDATE public.tenant_domain d SET status = 'removed', is_primary = false, verification_token_hash = NULL
     WHERE d.id = p_domain_id AND d.status = 'pending'
       AND EXISTS (SELECT 1 FROM public.tenant_membership m JOIN public.app_user u ON u.id = m.user_id
                    WHERE m.tenant_id = d.tenant_id AND m.user_id = v_user AND m.role = 'owner' AND m.status = 'active' AND u.status = 'active')
     RETURNING d.tenant_id, d.hostname INTO v_tenant, v_host;
  END IF;
  IF NOT FOUND THEN
    RAISE EXCEPTION 'DOMAIN_NOT_FOUND' USING ERRCODE = 'CT004';
  END IF;
  IF p_as_operator THEN
    INSERT INTO public.platform_audit_log (actor_user_id, action, target_tenant_id, metadata_safe)
      VALUES (v_user, 'domain.removed', v_tenant, pg_catalog.jsonb_build_object('domainId', p_domain_id, 'hostname', v_host));
  ELSE
    INSERT INTO public.audit_log (tenant_id, actor_user_id, actor_kind, action, entity_type, entity_id, metadata_safe)
      VALUES (v_tenant, v_user, 'user', 'domain.cancelled', 'tenant_domain', p_domain_id::text, pg_catalog.jsonb_build_object('hostname', v_host));
  END IF;
  RETURN true;
END
$$;

REVOKE EXECUTE ON FUNCTION app.platform_actor() FROM PUBLIC;
REVOKE EXECUTE ON FUNCTION app.create_tenant(text, text), app.set_tenant_status(uuid, boolean), app.invite_first_owner(uuid, text, bytea),
  app.request_domain(uuid, text, bytea, boolean), app.verify_domain(uuid, bytea, boolean), app.remove_domain(uuid, boolean) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION app.create_tenant(text, text), app.set_tenant_status(uuid, boolean), app.invite_first_owner(uuid, text, bytea),
  app.request_domain(uuid, text, bytea, boolean), app.verify_domain(uuid, bytea, boolean), app.remove_domain(uuid, boolean) TO catalog_app;

RESET ROLE;
REVOKE CREATE ON SCHEMA app FROM catalog_definer;
