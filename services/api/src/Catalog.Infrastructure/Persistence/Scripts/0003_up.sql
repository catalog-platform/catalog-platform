-- Migration 0003 (F2-01 S3): sessao e login. ADITIVA; executada como catalog_migrator (conexao direta).
-- Nao altera GRANTs nem politicas: catalog_auth continua so com as tabelas de identidade (nenhum GRANT em tabela de tenant).

-- auth_lockout: janela de contagem de falhas (ADR a: "5 falhas em 15 min"). Sem esta coluna falhas antigas se somariam para sempre.
ALTER TABLE auth_lockout ADD COLUMN window_started_at timestamptz NOT NULL DEFAULT now();

-- identifier_hash e HMAC-SHA256 (32 bytes) e a contagem nunca e negativa. Endurece; nao afrouxa nada.
ALTER TABLE auth_lockout
  ADD CONSTRAINT ck_auth_lockout_hash_len CHECK (octet_length(identifier_hash) = 32),
  ADD CONSTRAINT ck_auth_lockout_count CHECK (failed_count >= 0);
ALTER TABLE auth_event
  ADD CONSTRAINT ck_auth_event_hash_len CHECK (identifier_hash IS NULL OR octet_length(identifier_hash) = 32);
