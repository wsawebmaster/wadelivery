#!/usr/bin/env bash
# Encerra o modo leve (Next.js, storefront, admin e APIs locais) — equivalente a dev-down-light.ps1.
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib-dev.sh"
cd "$ROOT"

for name in next storefront admin gateway catalog-api; do stop_bg "$name"; done
for port in 3000 8080 8081 5100 5101; do stop_port "$port"; done
echo "Modo leve encerrado."
