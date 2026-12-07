#!/usr/bin/env bash
# Funções comuns dos scripts de ambiente local no Linux/macOS (equivalentes aos .ps1 do Windows).
# Carregado com `source` pelos scripts dev-*.sh; não execute diretamente.

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RUN_DIR="$ROOT/.dev"

if [ -t 1 ]; then
  C_CYAN=$'\e[36m'; C_GREEN=$'\e[32m'; C_YELLOW=$'\e[33m'; C_RED=$'\e[31m'; C_RESET=$'\e[0m'
else
  C_CYAN=''; C_GREEN=''; C_YELLOW=''; C_RED=''; C_RESET=''
fi

step() { printf '\n%s==> %s%s\n' "$C_CYAN" "$1" "$C_RESET"; }
ok()   { printf '    %s%s%s\n' "$C_GREEN" "$1" "$C_RESET"; }
warn() { printf '    %s%s%s\n' "$C_YELLOW" "$1" "$C_RESET"; }
fail() { printf '%s%s%s\n' "$C_RED" "$1" "$C_RESET" >&2; exit 1; }

have() { command -v "$1" >/dev/null 2>&1; }

# PIDs escutando numa porta TCP (só processos visíveis ao usuário atual).
port_pids() {
  local port="$1"
  if have lsof; then
    lsof -t -iTCP:"$port" -sTCP:LISTEN 2>/dev/null | sort -u
  elif have ss; then
    ss -ltnpH "sport = :$port" 2>/dev/null | grep -o 'pid=[0-9]*' | cut -d= -f2 | sort -u
  elif have fuser; then
    fuser "$port"/tcp 2>/dev/null | tr -s ' ' '\n' | grep -E '^[0-9]+$'
  fi
}

port_open() {
  local port="$1"
  if have ss; then
    [ -n "$(ss -ltnH "sport = :$port" 2>/dev/null)" ]
  elif have lsof; then
    lsof -iTCP:"$port" -sTCP:LISTEN >/dev/null 2>&1
  else
    (exec 3<>"/dev/tcp/127.0.0.1/$port") >/dev/null 2>&1
  fi
}

stop_port() {
  local port="$1" pid
  for pid in $(port_pids "$port"); do
    local comm
    comm="$(ps -o comm= -p "$pid" 2>/dev/null || echo '?')"
    kill "$pid" 2>/dev/null || true
    ok "Porta $port - encerrado PID $pid ($comm)"
  done
}

# wait_http URL SEGUNDOS [HEADER...] → 0 quando responder 2xx.
wait_http() {
  local url="$1" seconds="${2:-90}"; shift 2 || true
  local headers=() h
  for h in "$@"; do headers+=(-H "$h"); done
  local deadline=$((SECONDS + seconds)) code
  while [ "$SECONDS" -lt "$deadline" ]; do
    code="$(curl -s -o /dev/null -w '%{http_code}' --max-time 3 "${headers[@]}" "$url" 2>/dev/null || true)"
    case "$code" in 2??) return 0 ;; esac
    sleep 2
  done
  return 1
}

# start_bg NOME DIRETÓRIO COMANDO... → roda em segundo plano, log em .dev/NOME.log.
start_bg() {
  local name="$1" dir="$2"; shift 2
  mkdir -p "$RUN_DIR"
  (cd "$dir" && exec setsid "$@" >"$RUN_DIR/$name.log" 2>&1 < /dev/null) &
  echo $! >"$RUN_DIR/$name.pid"
  ok "$name iniciando (log: .dev/$name.log)"
}

stop_bg() {
  local name="$1" file="$RUN_DIR/$1.pid" pid
  [ -f "$file" ] || return 0
  pid="$(cat "$file")"
  if kill -0 "$pid" 2>/dev/null; then
    kill -- "-$pid" 2>/dev/null || kill "$pid" 2>/dev/null || true
    ok "$name encerrado (PID $pid)"
  fi
  rm -f "$file"
}

open_url() {
  if have xdg-open; then xdg-open "$1" >/dev/null 2>&1 &
  elif have open; then open "$1" >/dev/null 2>&1 &
  fi
}

lan_ip() {
  if have hostname && hostname -I >/dev/null 2>&1; then
    hostname -I | tr ' ' '\n' | grep -E '^(10\.|192\.168\.|172\.(1[6-9]|2[0-9]|3[01])\.)' | grep -v '^172\.17\.' | head -n1
  elif have ipconfig; then
    ipconfig getifaddr en0 2>/dev/null
  fi
}

# Next.js 15 + Tailwind 4 precisam de Node 20 ou mais novo (o Node 18 do apt do Ubuntu não serve).
require_node() {
  have node || fail "Node.js não encontrado. Instale o Node 20+ (ex.: 'mise use node@22' ou nvm)."
  local major
  major="$(node -p 'process.versions.node.split(".")[0]')"
  if [ "$major" -lt 20 ]; then
    fail "Node $(node -v) é antigo demais: use Node 20 ou mais novo (o projeto traz .nvmrc e mise.toml)."
  fi
}

require_dotnet() {
  have dotnet || fail ".NET SDK não encontrado. Instale o .NET 10 SDK (ex.: 'mise use dotnet@10')."
  dotnet --list-sdks 2>/dev/null | grep -Eq '^(1[0-9]|[2-9][0-9])\.' \
    || fail "É preciso o .NET 10 SDK ou mais novo (dotnet --list-sdks)."
}
