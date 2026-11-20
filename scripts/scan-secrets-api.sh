#!/usr/bin/env bash
# Varredura simples de segredos em services/api (S0 do F2-01). Nao substitui um scanner dedicado.
# Saida: 0 = nada encontrado; 1 = possivel segredo; 2 = erro de uso/execucao (caminho inexistente, grep falhou).
set -u
ROOT="${1:-services/api}"

if [ ! -d "$ROOT" ]; then
  echo "ERRO: caminho inexistente ou nao e diretorio: $ROOT" >&2
  exit 2
fi

PATTERNS=(
  'AKIA[0-9A-Z]{16}'
  '-----BEGIN [A-Z ]*PRIVATE KEY-----'
  'gh[pousr]_[A-Za-z0-9]{36,}'
  'xox[abprs]-[A-Za-z0-9-]{10,}'
  '(sk|rk)_live_[A-Za-z0-9]{16,}'
  'AIza[0-9A-Za-z_-]{35}'
  # Connection string: Password=..., Pwd=... (qualquer caixa)
  '(password|pwd)[[:space:]]*=[[:space:]]*[^;"'"'"'[:space:]]{3,}'
  'postgres(ql)?://[^:/@[:space:]]+:[^@[:space:]]+@'
  # JSON/appsettings/atribuicao: "Password": "x", "Jwt:Key"/"JwtKey"/"SigningKey", "ApiKey", "ClientSecret", "Token"
  '"?[A-Za-z0-9_:.-]*(password|passwd|pwd|secret|api[_-]?key|jwt[_:.-]?key|signing[_-]?key|token)"?[[:space:]]*[:=][[:space:]]*"[^"[:space:]]{8,}"'
  # Chave aninhada, ex.: "Jwt": { "Key": "..." }
  '"key"[[:space:]]*:[[:space:]]*"[A-Za-z0-9+/=_-]{16,}"'
)

found=0
for pattern in "${PATTERNS[@]}"; do
  grep -rEIin --exclude-dir=bin --exclude-dir=obj --exclude-dir=TestResults -e "$pattern" "$ROOT"
  rc=$?
  if [ "$rc" -eq 0 ]; then
    echo "ACHADO: padrao '$pattern'" >&2
    found=1
  elif [ "$rc" -ge 2 ]; then
    echo "ERRO: grep falhou (rc=$rc) para o padrao '$pattern'" >&2
    exit 2
  fi
done

if [ "$found" -ne 0 ]; then
  echo "Possivel segredo em $ROOT. Remova do codigo e use variavel de ambiente/secret store." >&2
  exit 1
fi
echo "Varredura de segredos: nenhum padrao encontrado em $ROOT."
