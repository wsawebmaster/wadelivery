#!/usr/bin/env bash
# Libera o site (Next :3000) e a API (gateway :5100) para aparelhos da rede local no Linux
# (equivalente a scripts/lan-expose.ps1). No Linux o Docker já publica a porta 5100 em todas as
# interfaces e o `npm run dev` escuta em todas elas: só é preciso abrir o firewall, se o UFW
# estiver ativo, e apenas para a sub-rede local.
#
# Uso:
#   bash scripts/lan-expose.sh            # detecta o IP e libera 3000/5100 para a sub-rede
#   bash scripts/lan-expose.sh --remove   # desfaz as regras
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib-dev.sh"

REMOVE=0
for arg in "$@"; do
  case "$arg" in
    -Remove|--remove) REMOVE=1 ;;
    *) fail "Opção desconhecida: $arg" ;;
  esac
done

ADDRESS="$(lan_ip || true)"
[ -n "$ADDRESS" ] || fail "Não encontrei um IP de rede local (hostname -I)."
SUBNET="$(ip -o -f inet addr show 2>/dev/null | awk -v a="$ADDRESS" '$4 ~ "^"a"/" {print $4}' | head -n1)"

if have ufw; then
  if sudo ufw status 2>/dev/null | grep -q '^Status: active'; then
    [ -n "$SUBNET" ] || fail "Não encontrei a sub-rede de $ADDRESS."
    for port in 3000 5100; do
      if [ "$REMOVE" = 1 ]; then
        sudo ufw delete allow from "$SUBNET" to any port "$port" proto tcp >/dev/null || true
      else
        sudo ufw allow from "$SUBNET" to any port "$port" proto tcp comment "WaDelivery rede local" >/dev/null
      fi
    done
    [ "$REMOVE" = 1 ] && { ok "Regras do UFW das portas 3000 e 5100 removidas."; exit 0; }
    ok "UFW: portas 3000 e 5100 liberadas só para $SUBNET"
  else
    ok "UFW inativo: nada a liberar."
  fi
else
  ok "UFW não instalado: nada a liberar (confira outro firewall, se houver)."
fi

if curl -s -o /dev/null --max-time 5 "http://${ADDRESS}:5100/api/v1/segment-palettes"; then
  ok "API respondendo em http://${ADDRESS}:5100"
else
  warn "A API não respondeu em http://${ADDRESS}:5100 — confira se o ambiente está no ar (npm run dev:up)."
fi
printf '%sNo celular (mesma rede), abra: http://%s:3000%s\n' "$C_CYAN" "$ADDRESS" "$C_RESET"
