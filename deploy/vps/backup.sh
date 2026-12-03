#!/usr/bin/env bash
# =============================================================================
#  Ativos TI - backup do banco (PostgreSQL do container "db") na VPS
# =============================================================================
#  Gera /var/backups/ativosti/ativosti-AAAA-MM-DD_HHMM.dump (formato custom do pg_dump)
#  e uma copia do deploy/docker/.env; apaga backups com mais de 14 dias.
#
#  Uso:   sudo bash /opt/ativosti/deploy/vps/backup.sh
#  Variaveis opcionais: BACKUP_DIR (padrao /var/backups/ativosti), KEEP_DAYS (padrao 14)
#
#  Agendar (o install-vps.sh ja faz isso em /etc/cron.d/ativosti-backup):
#    17 3 * * * root /bin/bash /opt/ativosti/deploy/vps/backup.sh >> /var/log/ativosti-backup.log 2>&1
#
#  Copie os backups para FORA da VPS de vez em quando (outro servidor, nuvem).
# =============================================================================
set -euo pipefail

BACKUP_DIR="${BACKUP_DIR:-/var/backups/ativosti}"
KEEP_DAYS="${KEEP_DAYS:-14}"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DOCKER_DIR="$(cd "$SCRIPT_DIR/../docker" && pwd)"

[[ $EUID -eq 0 ]] || { echo "Rode como root: sudo bash $0" >&2; exit 1; }
[[ -f "$DOCKER_DIR/.env" ]] || { echo "Nao achei $DOCKER_DIR/.env - o Ativos TI foi instalado com o install-vps.sh?" >&2; exit 1; }

cd "$DOCKER_DIR"
if ! docker compose ps --status running --services 2>/dev/null | grep -qx db; then
  echo "$(date '+%F %T') ERRO: o container do banco (db) nao esta rodando. Rode: cd $DOCKER_DIR && docker compose up -d" >&2
  exit 1
fi

mkdir -p "$BACKUP_DIR"
chmod 700 "$BACKUP_DIR"
STAMP="$(date +%F_%H%M)"
FILE="$BACKUP_DIR/ativosti-$STAMP.dump"
TMP="$FILE.partial"

umask 077
if docker compose exec -T db pg_dump -U ativosti -d ativosti -Fc > "$TMP"; then
  mv "$TMP" "$FILE"
else
  rm -f "$TMP"
  echo "$(date '+%F %T') ERRO: pg_dump falhou" >&2
  exit 1
fi
[[ -s "$FILE" ]] || { echo "$(date '+%F %T') ERRO: backup vazio ($FILE)" >&2; rm -f "$FILE"; exit 1; }
cp "$DOCKER_DIR/.env" "$BACKUP_DIR/env-$STAMP.txt"

# Rotacao
find "$BACKUP_DIR" -maxdepth 1 -type f \( -name 'ativosti-*.dump' -o -name 'env-*.txt' \) -mtime +"$KEEP_DAYS" -delete

SIZE="$(du -h "$FILE" | cut -f1)"
echo "$(date '+%F %T') Backup OK: $FILE ($SIZE). Guardando $KEEP_DAYS dias em $BACKUP_DIR."
if [[ -t 1 ]]; then
  cat <<FIM

Para RESTAURAR este backup (substitui os dados atuais!):
  sudo bash $SCRIPT_DIR/restore.sh $FILE

Ou a mao:
  cd $DOCKER_DIR
  docker compose stop server
  docker compose exec -T db pg_restore -U ativosti -d ativosti --clean --if-exists --no-owner < $FILE
  docker compose start server
FIM
fi
