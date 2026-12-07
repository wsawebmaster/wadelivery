#!/usr/bin/env bash
# Sobe o ambiente local completo no Linux/macOS (equivalente a scripts/dev-up.ps1).
# - Docker: PostgreSQL, catalog-api, orders-api, gateway
# - Next.js (:3000) em segundo plano, log em .dev/next.log
# - Fronts legados opcionais: storefront (:8080) e admin (:8081) com -LegacyFronts
#
# Uso (na raiz do repo):
#   npm run dev:up
#   npm run dev:up:build          # rebuild das imagens .NET
#   npm run dev:up:legacy
#   bash scripts/dev-up.sh --build --no-browser
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib-dev.sh"
cd "$ROOT"

BUILD=0; LEGACY=0; NO_BROWSER=0
for arg in "$@"; do
  case "$arg" in
    -Build|--build) BUILD=1 ;;
    -SkipBuild|--skip-build) BUILD=0 ;;
    -LegacyFronts|--legacy-fronts) LEGACY=1 ;;
    -NoBrowser|--no-browser) NO_BROWSER=1 ;;
    *) fail "Opção desconhecida: $arg" ;;
  esac
done

echo "Delivery Platform - ambiente local"
echo "Raiz: $ROOT"

step "Verificando pré-requisitos"
require_node
have curl || fail "curl não encontrado (sudo apt install curl)."
[ -f .env ] || fail "Arquivo .env não encontrado. Rode 'cp .env.example .env' e preencha as senhas (veja o README)."
docker version >/dev/null 2>&1 || fail "Docker não está disponível. Inicie o Docker (sudo systemctl start docker) e confira se seu usuário está no grupo 'docker'."
docker compose version >/dev/null 2>&1 || fail "Docker Compose v2 não encontrado (sudo apt install docker-compose-plugin)."
ok "Node $(node -v), Docker OK"
[ -d node_modules ] || { step "Instalando dependências (npm install)"; npm install; }

step "Subindo banco e APIs (PostgreSQL, catalog-api, orders-api, Gateway)"
if [ "$BUILD" = 1 ]; then
  ok "Build habilitado (-Build)."
  docker compose up --build --detach postgres catalog-api orders-api gateway
else
  ok "Inicialização rápida (sem rebuild). Use -Build se mudou código .NET/Dockerfile."
  docker compose up --detach postgres catalog-api orders-api gateway
fi

step "Aguardando Gateway em :5100"
BASE="http://localhost:5100"
wait_http "$BASE/api/v1/health" 90 || warn "Health do gateway ainda não respondeu. Tentando catalog..."
if ! wait_http "$BASE/api/v1/health/catalog" 60; then
  warn "Catalog health ainda falhou - reiniciando catalog/orders..."
  docker compose restart catalog-api orders-api >/dev/null
  sleep 10
  CATALOG_OK=0; wait_http "$BASE/api/v1/health/catalog" 60 && CATALOG_OK=1
else
  CATALOG_OK=1
fi
if [ "$CATALOG_OK" = 1 ] && wait_http "$BASE/api/v1/store" 45 "X-Tenant-Slug: fabin"; then
  ok "Gateway OK (catalog/store disponíveis)"
elif [ "$CATALOG_OK" = 1 ]; then
  warn "Catalog OK, mas store tenant-aware ainda não respondeu. Rode: docker compose logs --tail 80 catalog-api"
else
  warn "Gateway/catalog ainda falhou. Rode: docker compose logs --tail 80 catalog-api orders-api gateway"
fi

step "Subindo fronts"
STOREFRONT_OK=0; ADMIN_OK=0
if [ "$LEGACY" = 1 ]; then
  docker compose --profile legacy-fronts up --detach storefront admin >/dev/null
  wait_http "http://localhost:8080/" 45 && STOREFRONT_OK=1
  wait_http "http://localhost:8081/" 45 && ADMIN_OK=1
else
  ok "Fronts legados 8080/8081 não iniciados (use -LegacyFronts se precisar)."
fi

NEXT_OK=0
if ! port_open 3000; then
  start_bg next "$ROOT" npm run dev
  wait_http "http://localhost:3000/login" 120 && NEXT_OK=1
else
  if wait_http "http://localhost:3000/login" 10; then NEXT_OK=1
  else warn "Porta 3000 ocupada, mas /login não respondeu; verifique o processo Next.js atual."
  fi
fi

if [ "$NO_BROWSER" = 0 ]; then
  [ "$LEGACY" = 1 ] && [ "$STOREFRONT_OK" = 1 ] && open_url "http://localhost:8080/"
  [ "$LEGACY" = 1 ] && [ "$ADMIN_OK" = 1 ] && open_url "http://localhost:8081/"
  [ "$NEXT_OK" = 1 ] && open_url "http://localhost:3000/login"
fi

echo
printf '%sServiços disponíveis:%s\n' "$C_GREEN" "$C_RESET"
if [ "$NEXT_OK" = 1 ]; then
  echo "  Next.js      http://localhost:3000/"
  echo "  Admin Wa     http://localhost:3000/login"
  echo "  Admin legado http://localhost:3000/admin/legado"
else
  warn "Next.js não iniciou; veja .dev/next.log ou execute npm run dev em outro terminal."
fi
if [ "$LEGACY" = 1 ]; then
  [ "$STOREFRONT_OK" = 1 ] && echo "  Cardápio     http://localhost:8080/" || warn "Cardápio não iniciou; confira se a porta 8080 está livre."
  [ "$ADMIN_OK" = 1 ] && echo "  Admin        http://localhost:8081/   (credenciais configuradas no .env)" || warn "Admin não iniciou; confira se a porta 8081 está livre."
fi
echo "  Gateway API  $BASE/api/v1/health"

LAN="$(lan_ip || true)"
if [ -n "$LAN" ]; then
  echo
  printf '%sNa rede (celular):%s\n' "$C_CYAN" "$C_RESET"
  echo "  Admin Wa     http://${LAN}:3000/login"
  echo "  (API usa automaticamente http://${LAN}:5100 - com firewall ativo, rode: bash scripts/lan-expose.sh)"
fi
echo
echo "Para encerrar:  npm run dev:down"
