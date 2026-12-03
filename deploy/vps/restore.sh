#!/usr/bin/env bash
# =============================================================================
#  Ativos TI - restaurar um backup do banco na VPS (SUBSTITUI os dados atuais)
# =============================================================================
#  Uso:   sudo bash /opt/ativosti/deploy/vps/restore.sh /var/backups/ativosti/ativosti-AAAA-MM-DD_HHMM.dump
#  Serve tambem para trazer o banco do servidor Windows/IIS (arquivo gerado com pg_dump -Fc).
# =============================================================================
set -euo pipefail

DUMP="${1:-}"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DOCKER_DIR="$(cd "$SCRIPT_DIR/../docker" && pwd)"

[[ $EUID -eq 0 ]] || { echo "Rode como root: sudo bash $0 ARQUIVO.dump" >&2; exit 1; }
if [[ -z "$DUMP" || ! -s "$DUMP" ]]; then
  echo "Uso: sudo bash $0 ARQUIVO.dump" >&2
  echo "Backups disponiveis:" >&2
  ls -1t /var/backups/ativosti/*.dump 2>/dev/null | head -20 >&2 || echo "  (nenhum em /var/backups/ativosti)" >&2
  exit 1
fi

echo "ATENCAO: os dados atuais do Ativos TI serao SUBSTITUIDOS pelo backup:"
echo "  $DUMP"
if [[ -r /dev/tty ]]; then
  read -r -p "Digite RESTAURAR para continuar: " ans </dev/tty || true
  [[ "$ans" == "RESTAURAR" ]] || { echo "Cancelado."; exit 1; }
fi

cd "$DOCKER_DIR"
# Backup de seguranca do estado atual antes de restaurar
if docker compose ps --status running --services 2>/dev/null | grep -qx db; then
  bash "$SCRIPT_DIR/backup.sh" || echo "(aviso: nao foi possivel fazer o backup de seguranca)"
else
  docker compose up -d db
  echo "Aguardando o banco..."
  for _ in $(seq 1 30); do docker compose exec -T db pg_isready -U ativosti -d ativosti >/dev/null 2>&1 && break; sleep 2; done
fi

docker compose stop server
echo "Restaurando..."
# --no-owner: o backup pode ter vindo de outro servidor (ex.: Windows) com outro dono.
docker compose exec -T db pg_restore -U ativosti -d ativosti --clean --if-exists --no-owner --no-privileges < "$DUMP" \
  || echo "(avisos do pg_restore acima costumam ser normais quando o banco estava vazio)"
docker compose up -d server

LOCAL_PORT="$(grep -E '^SERVER_LOCAL_PORT=' .env | cut -d= -f2- || true)"; LOCAL_PORT="${LOCAL_PORT:-8080}"
for _ in $(seq 1 36); do
  if curl -fsS --max-time 5 "http://127.0.0.1:${LOCAL_PORT}/healthz" >/dev/null 2>&1; then
    echo "Pronto! Ativos TI respondendo com os dados do backup."; exit 0
  fi
  sleep 5
done
echo "O servidor nao respondeu. Veja: cd $DOCKER_DIR && docker compose logs --tail=100 server" >&2
exit 1
