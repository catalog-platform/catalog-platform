-- Bootstrap de papeis e esquemas (ADR-0003 d). Roda UMA vez por banco, por um administrador (nao pelo runtime),
-- ANTES da migration 0001. Idempotente. Papeis sao criados por SQL: no Neon, papeis criados por CREATE ROLE
-- nao herdam neon_superuser (que inclui BYPASSRLS). Senhas NAO ficam aqui: o operador define com
-- ALTER ROLE ... PASSWORD '...' a partir do secret store (nunca no git).
DO $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'catalog_migrator') THEN
    CREATE ROLE catalog_migrator LOGIN NOSUPERUSER NOBYPASSRLS NOINHERIT NOCREATEROLE NOCREATEDB NOREPLICATION;
  END IF;
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'catalog_app') THEN
    CREATE ROLE catalog_app LOGIN NOSUPERUSER NOBYPASSRLS NOINHERIT NOCREATEROLE NOCREATEDB NOREPLICATION;
  END IF;
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'catalog_auth') THEN
    CREATE ROLE catalog_auth LOGIN NOSUPERUSER NOBYPASSRLS NOINHERIT NOCREATEROLE NOCREATEDB NOREPLICATION;
  END IF;
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'catalog_definer') THEN
    CREATE ROLE catalog_definer NOLOGIN NOSUPERUSER NOBYPASSRLS NOINHERIT NOCREATEROLE NOCREATEDB NOREPLICATION;
  END IF;
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'catalog_retention') THEN
    CREATE ROLE catalog_retention NOLOGIN NOSUPERUSER NOBYPASSRLS NOINHERIT NOCREATEROLE NOCREATEDB NOREPLICATION;
  END IF;
END
$$;

-- O migrator precisa poder mudar o dono das funcoes para catalog_definer (SET) e remove-las no script reverso
-- via SET LOCAL ROLE. Sem INHERIT: nao herda privilegios do definer.
GRANT catalog_definer TO catalog_migrator WITH INHERIT FALSE, SET TRUE;

DO $$
BEGIN
  EXECUTE format('REVOKE ALL ON DATABASE %I FROM PUBLIC', current_database());
  EXECUTE format('GRANT CONNECT ON DATABASE %I TO catalog_migrator, catalog_app, catalog_auth', current_database());
END
$$;

REVOKE CREATE ON SCHEMA public FROM PUBLIC;
GRANT USAGE, CREATE ON SCHEMA public TO catalog_migrator;
GRANT USAGE ON SCHEMA public TO catalog_app, catalog_auth, catalog_definer, catalog_retention;

CREATE SCHEMA IF NOT EXISTS app AUTHORIZATION catalog_migrator;
GRANT USAGE ON SCHEMA app TO catalog_app, catalog_auth, catalog_definer, catalog_retention;
-- CREATE e exigido para ALTER FUNCTION ... OWNER TO catalog_definer; o papel e NOLOGIN e so e alcancado via SET ROLE do migrator.
GRANT CREATE ON SCHEMA app TO catalog_definer;
