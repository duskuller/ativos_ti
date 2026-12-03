#!/usr/bin/env bash
# =============================================================================
#  Ativos TI - atualizar a VPS para a versao mais nova do GitHub
# =============================================================================
#  1. Faz um backup do banco (backup.sh).
#  2. Roda o install-vps.sh sem perguntas: git pull + docker compose up -d --build,
#     mantendo o deploy/docker/.env. As mudancas no banco sao aplicadas sozinhas ao iniciar.
#
#  Uso:   sudo bash /opt/ativosti/deploy/vps/update.sh
#  Parametros extras sao repassados ao install-vps.sh (ex.: --branch outro-ramo).
# =============================================================================
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DIR="$(cd "$SCRIPT_DIR/../.." && pwd)"

[[ $EUID -eq 0 ]] || { echo "Rode como root: sudo bash $0" >&2; exit 1; }
[[ -f "$DIR/deploy/docker/.env" ]] || { echo "Nao achei $DIR/deploy/docker/.env. Instale primeiro com: sudo bash $SCRIPT_DIR/install-vps.sh" >&2; exit 1; }

echo "==> Backup antes de atualizar"
bash "$SCRIPT_DIR/backup.sh" || echo "    (aviso: backup falhou - continuando a atualizacao)"

# Copia o instalador para um arquivo temporario: o git pull pode troca-lo durante a execucao.
TMP="$(mktemp /tmp/ativosti-install.XXXXXX.sh)"
cp "$SCRIPT_DIR/install-vps.sh" "$TMP"
trap 'rm -f "$TMP"' EXIT
bash "$TMP" --dir "$DIR" --yes --no-backup-cron --no-swap "$@"
