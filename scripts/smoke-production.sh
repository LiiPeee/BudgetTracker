#!/usr/bin/env bash
# Fumaça pós-deploy: espera a produção rodar o commit esperado e confere o básico.
# Só faz leituras anônimas; nenhum dado é criado ou alterado.
#
#   API_URL=https://.../api EXPECTED_COMMIT=<sha> bash scripts/smoke-production.sh
set -u

API_URL="${API_URL:?defina API_URL}"
EXPECTED_COMMIT="${EXPECTED_COMMIT:?defina EXPECTED_COMMIT}"
ATTEMPTS="${ATTEMPTS:-60}"
WAIT_SECONDS="${WAIT_SECONDS:-20}"

running=""
for attempt in $(seq 1 "$ATTEMPTS"); do
  running=$(curl -s -m 60 "$API_URL/AppConfig" | sed -n 's/.*"commit":"\([^"]*\)".*/\1/p')
  [ "$running" = "$EXPECTED_COMMIT" ] && break
  echo "tentativa $attempt: no ar '${running:-desconhecido}', esperado $EXPECTED_COMMIT"
  sleep "$WAIT_SECONDS"
done

if [ "$running" != "$EXPECTED_COMMIT" ]; then
  echo "FALHOU: a produção não passou a rodar $EXPECTED_COMMIT. Veja o log de deploy no Render."
  exit 1
fi

# 401: a API subiu, a rota existe e continua protegida.
status=$(curl -s -m 60 -o /dev/null -w '%{http_code}' "$API_URL/Category/GetAll")
if [ "$status" != "401" ]; then
  echo "FALHOU: $API_URL/Category/GetAll respondeu $status, esperado 401."
  exit 1
fi
echo "OK: produção em $EXPECTED_COMMIT."
