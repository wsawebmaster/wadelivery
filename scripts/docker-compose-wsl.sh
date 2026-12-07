#!/usr/bin/env bash
# No Linux/macOS o Docker é nativo: repassa os argumentos ao `docker compose` na raiz do repo.
# (No Windows, scripts/docker-compose-wsl.ps1 executa o mesmo comando dentro do Ubuntu WSL.)
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."
exec docker compose "$@"
