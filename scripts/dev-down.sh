#!/usr/bin/env bash
# Encerra o ambiente local iniciado por scripts/dev-up.sh (equivalente a scripts/dev-down.ps1).
#
# Uso:
#   npm run dev:down
#   bash scripts/dev-down.sh --keep-docker
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib-dev.sh"
cd "$ROOT"

KEEP_DOCKER=0
for arg in "$@"; do
  case "$arg" in
    -KeepDocker|--keep-docker) KEEP_DOCKER=1 ;;
    *) fail "Opção desconhecida: $arg" ;;
  esac
done

echo "Delivery Platform - encerrando ambiente local"

step "Parando fronts (:3000 Next.js, :8080 storefront, :8081 admin)"
stop_bg next
stop_port 3000
stop_port 8080
stop_port 8081

if [ "$KEEP_DOCKER" = 0 ]; then
  step "Parando Docker Compose"
  if docker compose --profile legacy-fronts down; then
    ok "Containers parados"
  else
    warn "Docker Compose down falhou ou Docker offline."
  fi
else
  ok "Docker mantido (--keep-docker)"
fi

printf '\n%sAmbiente local encerrado.%s\n' "$C_GREEN" "$C_RESET"
