#!/usr/bin/env bash
# Gera os pacotes de instalacao do Ativos TI (servidor + agente) numa maquina Linux.
# Requisitos: .NET 10 SDK, Node.js 22, zip.
#
# Uso:
#   ./deploy/publish.sh                 # build completo
#   SKIP_WEB=1 ./deploy/publish.sh      # pula o build do React
#   AGENT_RUNTIME=linux-x64 ./deploy/publish.sh   # agente para Linux em vez de Windows
set -euo pipefail

CONFIGURATION="${CONFIGURATION:-Release}"
AGENT_RUNTIME="${AGENT_RUNTIME:-win-x64}"
SKIP_WEB="${SKIP_WEB:-0}"
VERSION="${VERSION:-}"   # ex.: VERSION=1.2.0 ./deploy/publish.sh (vazio = versao do .csproj)
VPROP=()
[[ -n "$VERSION" ]] && VPROP=("-p:Version=$VERSION")

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
OUT="$REPO/out"
OUT_SERVER="$OUT/server"
OUT_AGENT="$OUT/agent"

step() { printf '\n==> %s\n' "$1"; }

step "Verificando ferramentas"
command -v dotnet >/dev/null || { echo ".NET SDK nao encontrado (instale o .NET 10 SDK)"; exit 1; }
echo "    dotnet $(dotnet --version)"
if [[ "$SKIP_WEB" != "1" ]]; then
  command -v npm >/dev/null || { echo "Node.js/npm nao encontrado (instale o Node.js 22)"; exit 1; }
  echo "    node $(node --version)"
fi
HAS_ZIP=1
command -v zip >/dev/null || { HAS_ZIP=0; echo "    aviso: 'zip' nao encontrado; os pacotes .zip nao serao gerados"; }

step "Limpando out/"
rm -rf "$OUT"
mkdir -p "$OUT_SERVER" "$OUT_AGENT"

if [[ "$SKIP_WEB" != "1" ]]; then
  step "Compilando o frontend (web/)"
  (cd "$REPO/web" && npm ci && npm run build)
fi

step "Publicando NetMap.Server"
dotnet publish "$REPO/src/NetMap.Server" -c "$CONFIGURATION" -o "$OUT_SERVER" "${VPROP[@]}"
[[ -f "$OUT_SERVER/wwwroot/index.html" ]] || echo "    aviso: wwwroot/index.html ausente no pacote do servidor"

step "Publicando NetMap.Agent ($AGENT_RUNTIME, self-contained, arquivo unico)"
dotnet publish "$REPO/src/NetMap.Agent" -c "$CONFIGURATION" -r "$AGENT_RUNTIME" \
  --self-contained true -p:PublishSingleFile=true -o "$OUT_AGENT" "${VPROP[@]}"

step "Copiando scripts de instalacao"
cp "$REPO/deploy/iis/install-iis.ps1" "$OUT_SERVER/"
mkdir -p "$OUT_SERVER/banco" && cp "$REPO"/deploy/postgres/* "$OUT_SERVER/banco/"
cp "$REPO/deploy/agent/install-agent.ps1" "$REPO/deploy/agent/uninstall-agent.ps1" "$OUT_AGENT/"
# Coletor de SO/atualizacoes (vai em cada PC; ver docs/instalacao/11-coletor-atualizacoes.md)
mkdir -p "$OUT_AGENT/coletor" && cp "$REPO"/deploy/coletor/*.ps1 "$OUT_AGENT/coletor/"
# Acesso remoto: servidor (MeshCentral) no zip do servidor; instalador dos PCs (GPO) no zip do agente.
mkdir -p "$OUT_SERVER/remoto" && cp "$REPO"/deploy/remoto/*-meshcentral.ps1 "$OUT_SERVER/remoto/"
mkdir -p "$OUT_AGENT/remoto" && cp "$REPO"/deploy/remoto/*-remoto.ps1 "$OUT_AGENT/remoto/"
# Pasta unica para a GPO dos computadores: coletor + acesso remoto (instalar-pc.ps1).
mkdir -p "$OUT_AGENT/computadores" && cp "$REPO"/deploy/computadores/*.ps1 "$REPO"/deploy/coletor/*.ps1 "$REPO"/deploy/remoto/*-remoto.ps1 "$OUT_AGENT/computadores/"

if [[ "$HAS_ZIP" == "1" ]]; then
  step "Compactando"
  (cd "$OUT_SERVER" && zip -qr "$OUT/AtivosTI-Servidor.zip" .)
  (cd "$OUT_AGENT" && zip -qr "$OUT/AtivosTI-Agente.zip" .)
fi

printf '\nPronto!\n  Servidor: %s\n  Agente:   %s\n' "$OUT/AtivosTI-Servidor.zip" "$OUT/AtivosTI-Agente.zip"
