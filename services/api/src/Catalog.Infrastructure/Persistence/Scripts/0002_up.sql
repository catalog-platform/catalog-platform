-- Migration 0002 (F2-01 S2): resolucao publica de tenant. ADITIVA; executada como catalog_migrator (conexao direta).
-- Nao altera GRANTs nem politicas da 0001: catalog_app continua so com SELECT em tenant, tenant_domain e service_client.

-- Versao de publicacao do site do tenant (parte da chave de cache, T6 e do corpo de /public/site). Comeca em 1.
ALTER TABLE tenant ADD COLUMN publication_version bigint NOT NULL DEFAULT 1 CHECK (publication_version >= 1);

-- service_client: hashes SHA-256 (32 bytes) e uma linha por (nome, ambiente). Endurece; nao afrouxa nada.
ALTER TABLE service_client
  ADD CONSTRAINT ck_service_client_hash1_len CHECK (octet_length(key_hash_1) = 32),
  ADD CONSTRAINT ck_service_client_hash2_len CHECK (key_hash_2 IS NULL OR octet_length(key_hash_2) = 32),
  ADD CONSTRAINT ck_service_client_hashes_differ CHECK (key_hash_2 IS NULL OR key_hash_2 <> key_hash_1),
  ADD CONSTRAINT ux_service_client_name_env UNIQUE (name, environment);

-- NOTIFY tenant_changed NA MESMA TRANSACAO da mudanca (ADR c, I6). Payload JSON <= 8 KB (aqui sempre minusculo):
--   {"tenantId":"<uuid>","hosts":["a.com"]}  ou  {"all":true}
-- Purga por tenantId cobre tenant suspenso/reativado; hosts cobre dominio verificado/removido/trocado.
-- SECURITY INVOKER de proposito: nao le tabela alguma (usa so OLD/NEW), entao funciona para qualquer escritor
-- (migrator hoje; funcoes definer da S5c depois) sem GRANT novo.
CREATE FUNCTION app.notify_tenant_changed() RETURNS trigger LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $$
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

CREATE TRIGGER trg_tenant_notify AFTER INSERT OR UPDATE OR DELETE ON tenant
  FOR EACH ROW EXECUTE FUNCTION app.notify_tenant_changed();
CREATE TRIGGER trg_tenant_domain_notify AFTER INSERT OR UPDATE OR DELETE ON tenant_domain
  FOR EACH ROW EXECUTE FUNCTION app.notify_tenant_changed();
CREATE TRIGGER trg_service_client_notify AFTER INSERT OR UPDATE OR DELETE ON service_client
  FOR EACH ROW EXECUTE FUNCTION app.notify_tenant_changed();
CREATE TRIGGER trg_tenant_notify_truncate AFTER TRUNCATE ON tenant
  FOR EACH STATEMENT EXECUTE FUNCTION app.notify_tenant_changed();
CREATE TRIGGER trg_tenant_domain_notify_truncate AFTER TRUNCATE ON tenant_domain
  FOR EACH STATEMENT EXECUTE FUNCTION app.notify_tenant_changed();
