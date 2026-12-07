#!/usr/bin/env bash
# Ambiente leve sem Docker no Linux/macOS (equivalente a scripts/dev-up-light.ps1):
# catalog-api (JSON) + gateway + storefront + admin + Next.js. Não inicia orders-api.
#
# Uso:
#   npm run dev:up:light
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib-dev.sh"
cd "$ROOT"

NO_BROWSER=0
for arg in "$@"; do
  case "$arg" in
    -NoBrowser|--no-browser) NO_BROWSER=1 ;;
    *) fail "Opção desconhecida: $arg" ;;
  esac
done

echo "Delivery Platform - modo leve (sem Docker)"
require_node
require_dotnet
have curl || fail "curl não encontrado (sudo apt install curl)."
[ -d node_modules ] || { step "Instalando dependências (npm install)"; npm install; }

# Chave JWT descartável só para esta execução (como no script do Windows).
JWT_KEY_LOCAL="$(node -e "console.log(require('crypto').randomBytes(32).toString('hex'))")"

step "Catalog API (:5101)"
if ! port_open 5101; then
  start_bg catalog-api "$ROOT/services/catalog-api" env \
    Jwt__Key="$JWT_KEY_LOCAL" ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5101 \
    dotnet run -c Release --no-launch-profile
else
  warn "Porta 5101 já em uso - reutilizando."
fi
wait_http "http://127.0.0.1:5101/api/v1/store" 180 || fail "Catalog API não respondeu em :5101 (veja .dev/catalog-api.log)"
ok "Catalog API OK"

step "Gateway (:5100)"
if ! port_open 5100; then
  start_bg gateway "$ROOT/services/gateway" env ASPNETCORE_ENVIRONMENT=Development \
    dotnet run --launch-profile http
else
  warn "Porta 5100 já em uso - reutilizando."
fi
wait_http "http://127.0.0.1:5100/api/v1/store" 180 || fail "Gateway não respondeu em :5100 (veja .dev/gateway.log)"
ok "Gateway OK"

step "Fronts"
port_open 8080 || start_bg storefront "$ROOT/apps/storefront" npx --yes serve . -l tcp://0.0.0.0:8080
port_open 8081 || start_bg admin "$ROOT/apps/admin" npx --yes serve . -l tcp://0.0.0.0:8081
port_open 3000 || start_bg next "$ROOT" npm run dev
wait_http "http://localhost:3000/login" 120 || fail "Next.js não respondeu em :3000 (veja .dev/next.log)"

if [ "$NO_BROWSER" = 0 ]; then
  open_url "http://localhost:8080/"
  open_url "http://localhost:8081/"
  open_url "http://localhost:3000/login"
fi

echo
printf '%sCardápio  http://localhost:8080/%s\n' "$C_GREEN" "$C_RESET"
printf '%sAdmin     http://localhost:8081/  (credenciais de desenvolvimento da API)%s\n' "$C_GREEN" "$C_RESET"
echo "Admin Wa  http://localhost:3000/login"
printf '%sGateway   http://localhost:5100%s\n' "$C_GREEN" "$C_RESET"
printf '%sCatalog   http://localhost:5101/api/v1/health%s\n' "$C_GREEN" "$C_RESET"
echo
echo "Logs em .dev/*.log. Para encerrar fronts + APIs: npm run dev:down:light"
