#!/usr/bin/env bash
# Falha se algum pacote, direto ou transitivo, tiver falha conhecida alta ou crítica.
#   bash .github/scripts/vulnerable-packages.sh <solução ou projeto>
set -u

output=$(dotnet list "$1" package --vulnerable --include-transitive 2>&1)
status=$?
echo "$output"

if [ "$status" -ne 0 ]; then
  echo "FALHOU: não foi possível consultar os pacotes."
  exit "$status"
fi
if echo "$output" | grep -qE '^\s*>.*\b(High|Critical)\b'; then
  echo "FALHOU: há pacote com falha alta ou crítica."
  exit 1
fi
