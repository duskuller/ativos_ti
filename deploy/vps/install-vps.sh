#!/usr/bin/env bash
# =============================================================================
#  Ativos TI - instalador para VPS Linux (Ubuntu 22.04 / 24.04, como root)
# =============================================================================
#  O que ele faz (pode rodar de novo: na 2a vez ele ATUALIZA e mantem a configuracao):
#    1. Instala o Docker Engine + plugin "docker compose" (repositorio oficial do Docker), se faltar.
#    2. Libera as portas 80 e 443 no ufw (se o ufw estiver ativo).
#    3. Baixa (git clone) ou atualiza (git pull) o codigo do Ativos TI.
#    4. Pergunta (ou recebe por parametro) dominio, e-mail do Let's Encrypt e o primeiro administrador;
#       gera uma senha forte para o banco e grava deploy/docker/.env (chmod 600).
#    5. docker compose up -d --build  (PostgreSQL + Ativos TI + Caddy com HTTPS automatico).
#    6. Espera o /healthz responder, agenda o backup diario e mostra o endereco e os proximos passos.
#
#  Uso mais simples (repositorio ja baixado):
#    sudo bash /opt/ativosti/deploy/vps/install-vps.sh
#
#  Sem perguntas:
#    sudo bash install-vps.sh --domain ativosti.empresa.com.br --email ti@empresa.com.br \
#         --admin-email ti@empresa.com.br --admin-password 'SenhaForte!2026' --tenant 'Minha Empresa'
#
#  Parametros:
#    --repo URL            repositorio git (padrao: https://github.com/duskuller/ativos_ti.git)
#    --branch NOME         ramo (padrao: ativos-ti)
#    --dir PASTA           onde fica o codigo (padrao: o repositorio deste script, ou /opt/ativosti)
#    --ask-token           repositorio PRIVADO: pergunta o token do GitHub (so leitura) sem mostrar na tela
#                          (ou defina a variavel ATIVOSTI_GIT_TOKEN). Evite --token TOKEN: fica no historico.
#    --token TOKEN         (desaconselhado) token na linha de comando
#    --domain DOMINIO      ex.: ativosti.empresa.com.br (o DNS tipo A ja deve apontar para esta VPS)
#    --email EMAIL         e-mail para o Let's Encrypt (padrao: o do administrador)
#    --admin-email EMAIL   e-mail do primeiro administrador
#    --admin-password SENHA  (desaconselhado) senha inicial do administrador; prefira ATIVOSTI_ADMIN_PASSWORD
#                          ou deixe vazio (gera uma forte; troca no 1o login)
#    --tenant NOME         nome da empresa (padrao: Minha Empresa)
#    --no-backup-cron      nao agenda o backup diario
#    --no-swap             nao cria arquivo de swap em VPS com pouca memoria
#    -y, --yes             nao pede confirmacao
# =============================================================================
set -euo pipefail

# Tudo entre { } e lido pelo bash ANTES de executar: assim o "git pull" pode trocar este
# arquivo no meio da execucao sem quebrar nada.
{

REPO_URL="https://github.com/duskuller/ativos_ti.git"
BRANCH="ativos-ti"
DIR=""
# Segredos de preferencia por variavel de ambiente (nao ficam no historico do shell nem no "ps").
TOKEN="${ATIVOSTI_GIT_TOKEN:-}"
ASK_TOKEN=0
DOMAIN=""
ACME_EMAIL=""
ADMIN_EMAIL=""
ADMIN_PASSWORD="${ATIVOSTI_ADMIN_PASSWORD:-}"
TENANT_NAME=""
BACKUP_CRON=1
MAKE_SWAP=1
ASSUME_YES=0

say()  { printf '\n\033[1;36m==> %s\033[0m\n' "$*"; }
ok()   { printf '    \033[32m[OK]\033[0m %s\n' "$*"; }
info() { printf '    %s\n' "$*"; }
warn() { printf '    \033[33m[ATENCAO]\033[0m %s\n' "$*"; }
die()  { printf '\n\033[31m[ERRO]\033[0m %s\n' "$*" >&2; exit 1; }

usage() { sed -n '2,37p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; exit 0; }

while [[ $# -gt 0 ]]; do
  case "$1" in
    --repo) REPO_URL="${2:?}"; shift 2 ;;
    --branch) BRANCH="${2:?}"; shift 2 ;;
    --dir) DIR="${2:?}"; shift 2 ;;
    --token) TOKEN="${2:?}"; shift 2 ;;
    --ask-token) ASK_TOKEN=1; shift ;;
    --domain) DOMAIN="${2:?}"; shift 2 ;;
    --email) ACME_EMAIL="${2:?}"; shift 2 ;;
    --admin-email) ADMIN_EMAIL="${2:?}"; shift 2 ;;
    --admin-password) ADMIN_PASSWORD="${2:-}"; shift 2 ;;
    --tenant) TENANT_NAME="${2:?}"; shift 2 ;;
    --no-backup-cron) BACKUP_CRON=0; shift ;;
    --no-swap) MAKE_SWAP=0; shift ;;
    -y|--yes) ASSUME_YES=1; shift ;;
    -h|--help) usage ;;
    *) die "Parametro desconhecido: $1 (use --help)" ;;
  esac
done

[[ $EUID -eq 0 ]] || die "Rode como root:  sudo bash $0"

# Perguntas: le do terminal mesmo quando o script vem por "curl ... | bash".
TTY=""
if [[ -r /dev/tty ]] && { : </dev/tty; } 2>/dev/null; then TTY=/dev/tty; fi
ask() { # ask VAR "Pergunta" "padrao"
  local __var="$1" __q="$2" __def="${3:-}" __ans=""
  if [[ -z "$TTY" ]]; then
    [[ -n "$__def" ]] || die "Falta o valor de: $__q (passe por parametro; veja --help)"
    printf -v "$__var" '%s' "$__def"; return
  fi
  if [[ -n "$__def" ]]; then read -r -p "    $__q [$__def]: " __ans <"$TTY" || true; else read -r -p "    $__q: " __ans <"$TTY" || true; fi
  printf -v "$__var" '%s' "${__ans:-$__def}"
}
ask_secret() { # ask_secret VAR "Pergunta"
  local __var="$1" __q="$2" __ans=""
  [[ -n "$TTY" ]] || { printf -v "$__var" '%s' ""; return; }
  read -r -s -p "    $__q: " __ans <"$TTY" || true; echo
  printf -v "$__var" '%s' "$__ans"
}

# ------------------------------------------------------------------ 0. Sistema
say "Verificando o sistema"
# shellcheck disable=SC1091
. /etc/os-release
OS_ID="${ID:-}"
case "$OS_ID" in
  ubuntu)
    case "${VERSION_ID:-}" in 22.04|24.04) ok "Ubuntu ${VERSION_ID}" ;; *) warn "Testado em Ubuntu 22.04/24.04 (este e ${VERSION_ID:-?}). Continuando." ;; esac ;;
  debian) warn "Debian ${VERSION_ID:-?}: deve funcionar, mas o testado e Ubuntu 22.04/24.04." ;;
  *) die "Sistema nao suportado (${PRETTY_NAME:-?}). Use Ubuntu 22.04 ou 24.04." ;;
esac
export DEBIAN_FRONTEND=noninteractive

need_pkgs=()
for p in git curl ca-certificates openssl; do dpkg -s "$p" >/dev/null 2>&1 || need_pkgs+=("$p"); done
if [[ ${#need_pkgs[@]} -gt 0 ]]; then
  info "Instalando: ${need_pkgs[*]}"
  apt-get update -qq
  apt-get install -y -qq "${need_pkgs[@]}" >/dev/null
fi
ok "git, curl, openssl"

MEM_MB=$(awk '/MemTotal/ {print int($2/1024)}' /proc/meminfo)
info "Memoria: ${MEM_MB} MB"
if [[ $MEM_MB -lt 1800 ]]; then warn "Recomendado: 2 GB de RAM ou mais (a compilacao usa bastante memoria)."; fi
if [[ $MAKE_SWAP -eq 1 && $MEM_MB -lt 3500 ]] && ! swapon --show=NAME --noheadings | grep -q .; then
  if [[ ! -f /swapfile ]]; then
    info "Pouca memoria e sem swap: criando /swapfile de 2 GB (ajuda na compilacao)..."
    if fallocate -l 2G /swapfile 2>/dev/null || dd if=/dev/zero of=/swapfile bs=1M count=2048 status=none; then
      chmod 600 /swapfile && mkswap /swapfile >/dev/null && swapon /swapfile
      grep -q '^/swapfile ' /etc/fstab || echo '/swapfile none swap sw 0 0' >> /etc/fstab
      ok "Swap de 2 GB ativado"
    else
      warn "Nao foi possivel criar o swap (continuando)."
    fi
  fi
fi

# ------------------------------------------------------------------ 1. Docker
say "Docker"
if command -v docker >/dev/null 2>&1 && docker compose version >/dev/null 2>&1; then
  ok "$(docker --version | head -1); $(docker compose version | head -1)"
else
  info "Instalando o Docker Engine pelo repositorio oficial (download.docker.com)..."
  for old in docker.io docker-doc docker-compose docker-compose-v2 podman-docker containerd runc; do
    dpkg -s "$old" >/dev/null 2>&1 && apt-get remove -y -qq "$old" >/dev/null || true
  done
  install -m 0755 -d /etc/apt/keyrings
  curl -fsSL "https://download.docker.com/linux/${OS_ID}/gpg" -o /etc/apt/keyrings/docker.asc
  chmod a+r /etc/apt/keyrings/docker.asc
  CODENAME="${UBUNTU_CODENAME:-${VERSION_CODENAME:-}}"
  [[ -n "$CODENAME" ]] || die "Nao consegui descobrir a versao do sistema (codename)."
  echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.asc] https://download.docker.com/linux/${OS_ID} ${CODENAME} stable" \
    > /etc/apt/sources.list.d/docker.list
  apt-get update -qq
  apt-get install -y -qq docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin >/dev/null
  systemctl enable --now docker >/dev/null 2>&1 || true
  docker compose version >/dev/null 2>&1 || die "O Docker foi instalado mas o 'docker compose' nao responde."
  ok "$(docker --version | head -1)"
fi

# ------------------------------------------------------------------ 2. Firewall
say "Firewall (ufw)"
if command -v ufw >/dev/null 2>&1 && ufw status 2>/dev/null | grep -q "Status: active"; then
  ufw allow OpenSSH >/dev/null 2>&1 || ufw allow 22/tcp >/dev/null
  ufw allow 80/tcp >/dev/null
  ufw allow 443/tcp >/dev/null
  ufw allow 443/udp >/dev/null
  ok "ufw ativo: liberadas as portas 22 (SSH), 80 e 443"
else
  info "ufw inativo ou ausente - nada a fazer aqui."
  info "Confira tambem o firewall do PAINEL do provedor da VPS: libere 80 e 443 (TCP)."
fi

# ------------------------------------------------------------------ 3. Codigo
say "Codigo do Ativos TI"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" 2>/dev/null && pwd || true)"
if [[ -z "$DIR" ]]; then
  if [[ -n "$SCRIPT_DIR" && -f "$SCRIPT_DIR/../docker/docker-compose.yml" ]] && git -C "$SCRIPT_DIR/../.." rev-parse --is-inside-work-tree >/dev/null 2>&1; then
    DIR="$(cd "$SCRIPT_DIR/../.." && pwd)"
  else
    DIR="/opt/ativosti"
  fi
fi
info "Pasta: $DIR"

if [[ "$ASK_TOKEN" == 1 && -z "$TOKEN" ]]; then
  ask_secret TOKEN "Token do GitHub (so leitura; nao aparece na tela)"
  [[ -n "$TOKEN" ]] || die "Token vazio (sem terminal? use a variavel ATIVOSTI_GIT_TOKEN)."
fi

CRED_FILE="/root/.config/ativosti/git-credentials"
setup_token() { # guarda o token so para este repositorio (git pull futuro funciona)
  [[ -n "$TOKEN" ]] || return 0
  local host; host="$(printf '%s' "$REPO_URL" | sed -E 's#^https?://([^/]+)/.*#\1#')"
  mkdir -p "$(dirname "$CRED_FILE")"; chmod 700 "$(dirname "$CRED_FILE")"
  printf 'https://x-access-token:%s@%s\n' "$TOKEN" "$host" > "$CRED_FILE"
  chmod 600 "$CRED_FILE"
}
git_auth=()
if [[ -n "$TOKEN" ]]; then
  [[ "$REPO_URL" == https://* ]] || die "--token so funciona com URL https://"
  setup_token
  git_auth=(-c "credential.helper=store --file=$CRED_FILE")
fi

if [[ -d "$DIR/.git" ]]; then
  git config --global --add safe.directory "$DIR" >/dev/null 2>&1 || true
  [[ -n "$TOKEN" ]] && git -C "$DIR" config credential.helper "store --file=$CRED_FILE"
  if [[ -n "$(git -C "$DIR" status --porcelain --untracked-files=no)" ]]; then
    warn "Ha arquivos alterados a mao em $DIR (git status). Nao vou atualizar o codigo para nao perder nada."
  else
    info "Atualizando (git pull)..."
    cur_branch="$(git -C "$DIR" rev-parse --abbrev-ref HEAD)"
    git "${git_auth[@]}" -C "$DIR" fetch --quiet origin "$BRANCH" \
      || die "Falha no git fetch. Repositorio privado? Use --ask-token (veja docs/instalacao/02b-instalar-em-vps.md)."
    if [[ "$cur_branch" != "$BRANCH" ]]; then git -C "$DIR" checkout --quiet "$BRANCH" 2>/dev/null || git -C "$DIR" checkout --quiet -b "$BRANCH" "origin/$BRANCH"; fi
    git -C "$DIR" merge --ff-only --quiet "origin/$BRANCH" || die "Nao foi possivel atualizar com fast-forward. Resolva o git em $DIR."
    ok "Versao: $(git -C "$DIR" log -1 --format='%h %cd %s' --date=short)"
  fi
else
  [[ ! -e "$DIR" || -z "$(ls -A "$DIR" 2>/dev/null)" ]] || die "$DIR existe e nao e um repositorio git. Use --dir com outra pasta."
  info "Baixando $REPO_URL (ramo $BRANCH)..."
  if ! git "${git_auth[@]}" clone --quiet --branch "$BRANCH" "$REPO_URL" "$DIR"; then
    die "Falha no git clone. Se o repositorio for PRIVADO, crie um token de leitura no GitHub e rode de novo com --ask-token."
  fi
  [[ -n "$TOKEN" ]] && git -C "$DIR" config credential.helper "store --file=$CRED_FILE"
  ok "Versao: $(git -C "$DIR" log -1 --format='%h %cd %s' --date=short)"
fi

DOCKER_DIR="$DIR/deploy/docker"
ENV_FILE="$DOCKER_DIR/.env"
# Pasta do certificado opcional das chaves (montada no container, somente leitura; fora do Git).
mkdir -p "$DOCKER_DIR/keys" && chmod 755 "$DOCKER_DIR/keys"
[[ -f "$DOCKER_DIR/docker-compose.yml" ]] || die "Nao achei $DOCKER_DIR/docker-compose.yml"

# ------------------------------------------------------------------ 4. Configuracao (.env)
say "Configuracao (deploy/docker/.env)"
env_get() { # le um valor do .env (tira aspas simples/duplas)
  local v; v="$(grep -E "^$1=" "$ENV_FILE" 2>/dev/null | tail -1 | cut -d= -f2-)" || true
  v="${v%\"}"; v="${v#\"}"; v="${v%\'}"; v="${v#\'}"; printf '%s' "$v"
}
sq() { printf "'%s'" "$1"; } # aspas simples: o compose nao interpreta $ dentro delas

if [[ -f "$ENV_FILE" ]]; then
  ok "Ja existe - mantido (para mudar algo, edite $ENV_FILE e rode de novo)"
  DOMAIN="$(env_get DOMAIN)"
  [[ -n "$DOMAIN" ]] || die "DOMAIN vazio em $ENV_FILE"
  # Chaves novas de versoes recentes
  grep -qE '^ACME_EMAIL=' "$ENV_FILE" || { printf '\n# E-mail do Let'"'"'s Encrypt (vazio = ADMIN_EMAIL)\nACME_EMAIL=%s\n' "${ACME_EMAIL}" >> "$ENV_FILE"; info "Acrescentado ACME_EMAIL"; }
  grep -qE '^SERVER_LOCAL_PORT=' "$ENV_FILE" || { printf 'SERVER_LOCAL_PORT=8080\n' >> "$ENV_FILE"; info "Acrescentado SERVER_LOCAL_PORT"; }
  grep -qE '^SMTP_SECURITY=' "$ENV_FILE" || { printf '# StartTls | SslOnConnect | None (vazio = pela porta)\nSMTP_SECURITY=\n' >> "$ENV_FILE"; info "Acrescentado SMTP_SECURITY"; }
  grep -qE '^KEY_CERT_PATH=' "$ENV_FILE" || { printf '# Opcional: .pfx em deploy/docker/keys/ que protege as chaves no banco (veja .env.example)\nKEY_CERT_PATH=\nKEY_CERT_PASSWORD=\n' >> "$ENV_FILE"; info "Acrescentado KEY_CERT_PATH/KEY_CERT_PASSWORD"; }
  chmod 600 "$ENV_FILE"
  GENERATED_ADMIN_PASSWORD=""
else
  [[ -n "$DOMAIN" ]] || ask DOMAIN "Dominio do Ativos TI (ex.: ativosti.suaempresa.com.br)"
  DOMAIN="$(printf '%s' "$DOMAIN" | tr '[:upper:]' '[:lower:]' | sed -E 's#^https?://##; s#/.*$##')"
  [[ "$DOMAIN" =~ ^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)+$ ]] || die "Dominio invalido: '$DOMAIN'"
  [[ -n "$ADMIN_EMAIL" ]] || ask ADMIN_EMAIL "E-mail do primeiro administrador (login)"
  [[ "$ADMIN_EMAIL" == *@*.* ]] || die "E-mail invalido: '$ADMIN_EMAIL'"
  [[ -n "$ACME_EMAIL" ]] || ask ACME_EMAIL "E-mail para o Let's Encrypt (avisos do certificado)" "$ADMIN_EMAIL"
  [[ -n "$TENANT_NAME" ]] || ask TENANT_NAME "Nome da empresa" "Minha Empresa"
  GENERATED_ADMIN_PASSWORD=""
  if [[ -z "$ADMIN_PASSWORD" ]]; then
    ask_secret ADMIN_PASSWORD "Senha inicial do administrador (Enter = gerar uma)"
  fi
  if [[ -z "$ADMIN_PASSWORD" ]]; then
    ADMIN_PASSWORD="$(openssl rand -base64 18 | tr -dc 'A-Za-z0-9' | head -c 16)"
    GENERATED_ADMIN_PASSWORD="$ADMIN_PASSWORD"
  fi
  [[ ${#ADMIN_PASSWORD} -ge 8 ]] || die "A senha do administrador precisa ter pelo menos 8 caracteres."
  [[ "$ADMIN_PASSWORD" != *"'"* ]] || die "A senha do administrador nao pode conter aspas simples (')."
  [[ "$TENANT_NAME" != *"'"* ]] || die "O nome da empresa nao pode conter aspas simples (')."
  DB_PASSWORD="$(openssl rand -hex 24)"

  umask 077
  cat > "$ENV_FILE" <<EOF
# Gerado por deploy/vps/install-vps.sh em $(date '+%Y-%m-%d %H:%M'). Contem senhas: NAO coloque no Git.
DOMAIN=$DOMAIN
ACME_EMAIL=$ACME_EMAIL
DB_PASSWORD=$DB_PASSWORD
ADMIN_EMAIL=$ADMIN_EMAIL
ADMIN_PASSWORD=$(sq "$ADMIN_PASSWORD")
TENANT_NAME=$(sq "$TENANT_NAME")
# E-mail (SMTP): configure na tela (Configuracoes -> E-mail). Estes so valem se a tela estiver vazia.
SMTP_HOST=
SMTP_PORT=587
SMTP_USER=
SMTP_PASSWORD=
SMTP_FROM=
SMTP_USE_STARTTLS=true
SMTP_SECURITY=
# false = o servidor nao chama enderecos de rede privada (protecao para VPS/SaaS)
ALLOW_PRIVATE_OUTBOUND=false
DEMO_ENABLED=false
SERVER_LOCAL_PORT=8080
# Opcional: .pfx em deploy/docker/keys/ que protege as chaves de criptografia no banco (veja .env.example)
KEY_CERT_PATH=
KEY_CERT_PASSWORD=
AGENT_KEY=
EOF
  umask 022
  chmod 600 "$ENV_FILE"
  ok "Criado $ENV_FILE (senha do banco gerada automaticamente)"
fi
LOCAL_PORT="$(env_get SERVER_LOCAL_PORT)"; LOCAL_PORT="${LOCAL_PORT:-8080}"

# DNS: o dominio aponta para esta VPS? (so avisa)
PUBLIC_IP="$(curl -4 -fsS --max-time 6 https://api.ipify.org 2>/dev/null || true)"
DNS_IP="$(getent ahostsv4 "$DOMAIN" 2>/dev/null | awk 'NR==1 {print $1}' || true)"
if [[ -z "$DNS_IP" ]]; then
  warn "O dominio $DOMAIN ainda nao resolve no DNS. Crie o registro tipo A -> ${PUBLIC_IP:-IP desta VPS}."
  warn "O site sobe, mas o certificado HTTPS so sai depois que o DNS propagar."
elif [[ -n "$PUBLIC_IP" && "$DNS_IP" != "$PUBLIC_IP" ]]; then
  warn "$DOMAIN aponta para $DNS_IP, mas o IP publico desta VPS parece ser $PUBLIC_IP. Confira o registro A."
else
  ok "DNS: $DOMAIN -> $DNS_IP"
fi

if [[ $ASSUME_YES -eq 0 && -n "$TTY" ]]; then
  ans=""; read -r -p "    Subir o Ativos TI agora? [S/n]: " ans <"$TTY" || true
  [[ -z "$ans" || "$ans" =~ ^[SsYy] ]] || die "Cancelado. Nada foi iniciado (o .env ficou salvo)."
fi

# ------------------------------------------------------------------ 5. Subir
say "Compilando e subindo (a primeira vez demora alguns minutos)"
cd "$DOCKER_DIR"
docker compose up -d --build --remove-orphans
ok "Containers iniciados"
docker image prune -f >/dev/null 2>&1 || true

# ------------------------------------------------------------------ 6. Testes
say "Aguardando o Ativos TI responder (/healthz)"
healthy=0
for _ in $(seq 1 60); do
  if curl -fsS --max-time 5 "http://127.0.0.1:${LOCAL_PORT}/healthz" >/dev/null 2>&1; then healthy=1; break; fi
  sleep 5
done
if [[ $healthy -eq 1 ]]; then
  ok "Servidor respondendo"
else
  warn "O servidor nao respondeu em 5 minutos. Veja o log:  cd $DOCKER_DIR && docker compose logs --tail=100 server"
fi

https_ok=0
for _ in $(seq 1 24); do
  if curl -fsS --max-time 8 "https://${DOMAIN}/healthz" >/dev/null 2>&1; then https_ok=1; break; fi
  sleep 5
done
if [[ $https_ok -eq 1 ]]; then
  ok "HTTPS ok: https://${DOMAIN}"
else
  warn "https://${DOMAIN} ainda nao respondeu. Normal se o DNS acabou de ser criado."
  warn "Confira: DNS tipo A -> esta VPS, portas 80/443 liberadas. Log: docker compose logs --tail=50 caddy"
fi

# ------------------------------------------------------------------ 7. Backup diario
if [[ $BACKUP_CRON -eq 1 ]]; then
  say "Backup diario"
  cat > /etc/cron.d/ativosti-backup <<EOF
# Ativos TI: backup diario do banco as 03:17 (guarda 14 dias em /var/backups/ativosti)
SHELL=/bin/bash
PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin
17 3 * * * root /bin/bash $DIR/deploy/vps/backup.sh >> /var/log/ativosti-backup.log 2>&1
EOF
  chmod 644 /etc/cron.d/ativosti-backup
  ok "Agendado: todo dia as 03:17 -> /var/backups/ativosti (log em /var/log/ativosti-backup.log)"
fi

# ------------------------------------------------------------------ Fim
ADMIN_SHOW="$(env_get ADMIN_EMAIL)"
echo
printf '\033[1;32m==================================================================\033[0m\n'
printf '\033[1;32m  Ativos TI instalado!\033[0m\n'
printf '  Endereco:  https://%s\n' "$DOMAIN"
printf '  Login:     %s\n' "$ADMIN_SHOW"
if [[ -n "${GENERATED_ADMIN_PASSWORD:-}" ]]; then
  printf '  Senha inicial (gerada): %s   <- anote agora\n' "$GENERATED_ADMIN_PASSWORD"
fi
printf '  No primeiro login o Ativos TI pede para trocar a senha.\n'
printf '\033[1;32m==================================================================\033[0m\n'
cat <<EOF

Proximos passos:
  1. Abra https://$DOMAIN e entre como administrador.
  2. IMPORTANTE: a VPS NAO enxerga os equipamentos da empresa. Instale um AGENTE dentro da
     rede da empresa (menu Agentes -> Novo agente -> copie a chave):
       Windows:  .\\install-agent.ps1 -ServerUrl 'https://$DOMAIN' -Key 'CHAVE'
       Linux:    deploy/docker/docker-compose.agent.yml (veja docs/instalacao/03-instalar-agente.md)
  3. Configuracoes -> E-mail (SMTP) e menu Avisos (E-mail, Teams, Telegram).

Comandos uteis:
  Atualizar:   sudo bash $DIR/deploy/vps/update.sh
  Backup agora: sudo bash $DIR/deploy/vps/backup.sh
  Ver o log:   cd $DOCKER_DIR && docker compose logs -f server
  Situacao:    cd $DOCKER_DIR && docker compose ps
Guia completo: docs/instalacao/02b-instalar-em-vps.md
EOF

exit 0
}
