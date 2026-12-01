-- Migration 0005 (F2-01 S5a): reset de senha, 2o fator TOTP, codigos de recuperacao e backoff do lockout. ADITIVA; executada como catalog_migrator.
-- Nao mexe em RLS, em tabela de tenant nem em GRANT de catalog_app: so catalog_auth enxerga o que e novo (identidade).

-- (1) 2o fator: ultimo passo TOTP aceito (anti-reuso: o mesmo codigo no mesmo passo e recusado). A chave TOTP continua em
-- app_user.totp_key_protected (0001), que guarda SO texto PROTEGIDO (Data Protection); a coluna nova e so um inteiro.
ALTER TABLE app_user ADD COLUMN totp_last_step bigint NULL;

-- (2) Backoff do lockout: degrau do bloqueio crescente (0 = nenhum ainda). Teto de sanidade no CHECK.
ALTER TABLE auth_lockout ADD COLUMN lock_level integer NOT NULL DEFAULT 0;
ALTER TABLE auth_lockout ADD CONSTRAINT ck_auth_lockout_level CHECK (lock_level BETWEEN 0 AND 10);

-- (3) Codigos de recuperacao: SO hash (HMAC-SHA256 com chave do servidor), uso unico (used_at).
CREATE TABLE mfa_recovery_code (
  user_id uuid NOT NULL REFERENCES app_user (id) ON DELETE CASCADE,
  code_hash bytea NOT NULL CONSTRAINT ck_mfa_recovery_hash_len CHECK (octet_length(code_hash) = 32),
  created_at timestamptz NOT NULL DEFAULT now(),
  used_at timestamptz NULL,
  PRIMARY KEY (user_id, code_hash)
);

-- Os default privileges do migrator dariam DML a catalog_app nas tabelas novas: identidade e so de catalog_auth (ADR a/b, emenda S4 9).
REVOKE ALL ON mfa_recovery_code FROM PUBLIC, catalog_app, catalog_definer, catalog_retention;
GRANT SELECT, INSERT, UPDATE, DELETE ON mfa_recovery_code TO catalog_auth;
