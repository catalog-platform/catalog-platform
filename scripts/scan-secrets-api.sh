#!/usr/bin/env bash
# Varredura simples de segredos em services/api (S0 do F2-01). Nao substitui um scanner dedicado.
# Padroes: chaves de nuvem/provedores, chave privada PEM, connection string com senha, atribuicao de segredo literal.
set -u
ROOT="${1:-services/api}"
PATTERNS=(
  'AKIA[0-9A-Z]{16}'
  '-----BEGIN [A-Z ]*PRIVATE KEY-----'
  'gh[pousr]_[A-Za-z0-9]{36,}'
  'xox[abprs]-[A-Za-z0-9-]{10,}'
  '(sk|rk)_live_[A-Za-z0-9]{16,}'
  'AIza[0-9A-Za-z_-]{35}'
  '(Password|Pwd)[[:space:]]*=[[:space:]]*[^;"'"'"'[:space:]]{3,}'
  'postgres(ql)?://[^:/@[:space:]]+:[^@[:space:]]+@'
  '(api[_-]?key|secret|token|passw(or)?d)"?[[:space:]]*[:=][[:space:]]*"[A-Za-z0-9+/_-]{16,}"'
)
found=0
for pattern in "${PATTERNS[@]}"; do
  if grep -rEIn --exclude-dir=bin --exclude-dir=obj --exclude-dir=TestResults -e "$pattern" "$ROOT"; then
    echo "ACHADO: padrao '$pattern'" >&2
    found=1
  fi
done
if [ "$found" -ne 0 ]; then
  echo "Possivel segredo em $ROOT. Remova do codigo e use variavel de ambiente/secret store." >&2
  exit 1
fi
echo "Varredura de segredos: nenhum padrao encontrado em $ROOT."
