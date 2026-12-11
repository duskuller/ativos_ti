<#
.SYNOPSIS
    Gera os pacotes de instalacao do Ativos TI (servidor + agente).

.DESCRIPTION
    Roda numa maquina de desenvolvimento/compilacao que tenha:
      - .NET 10 SDK  (https://dotnet.microsoft.com/download/dotnet/10.0)
      - Node.js 22   (https://nodejs.org)

    Passos:
      1. web/: npm ci + npm run build  (gera src/NetMap.Server/wwwroot)
      2. dotnet publish do NetMap.Server -> out/server
      3. dotnet publish do NetMap.Agent (win-x64, self-contained, arquivo unico) -> out/agent
      4. Compacta em out/AtivosTI-Servidor.zip e out/AtivosTI-Agente.zip
      5. Copia os scripts de instalacao junto (deploy/iis e deploy/agent)

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\deploy\publish.ps1

.EXAMPLE
    .\deploy\publish.ps1 -SkipWeb    # pula o build do React (usa o wwwroot existente)
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$AgentRuntime = 'win-x64',
    [switch]$SkipWeb
)

$ErrorActionPreference = 'Stop'

function Step([string]$msg) { Write-Host "`n==> $msg" -ForegroundColor Cyan }

function Invoke-Checked([string]$exe, [string[]]$arguments) {
    Write-Host "    $exe $($arguments -join ' ')" -ForegroundColor DarkGray
    & $exe @arguments
    if ($LASTEXITCODE -ne 0) { throw "Falhou: $exe $($arguments -join ' ') (codigo $LASTEXITCODE)" }
}

$repo = Split-Path -Parent $PSScriptRoot
# No Windows, chama npm.cmd direto (evita o npm.ps1 e a politica de execucao)
$npm = if ($env:OS -eq 'Windows_NT') { 'npm.cmd' } else { 'npm' }
$out = Join-Path $repo 'out'
$outServer = Join-Path $out 'server'
$outAgent = Join-Path $out 'agent'

Step 'Verificando ferramentas'
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw '.NET SDK nao encontrado. Instale o .NET 10 SDK.' }
Write-Host "    dotnet $(dotnet --version)"
if (-not $SkipWeb) {
    if (-not (Get-Command npm -ErrorAction SilentlyContinue)) { throw 'Node.js/npm nao encontrado. Instale o Node.js 22.' }
    Write-Host "    node $(node --version)"
}

Step 'Limpando a pasta out/'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Path $outServer, $outAgent -Force | Out-Null

if (-not $SkipWeb) {
    Step 'Compilando o frontend (web/)'
    Push-Location (Join-Path $repo 'web')
    try {
        Invoke-Checked $npm @('ci')
        Invoke-Checked $npm @('run', 'build')
    } finally { Pop-Location }
}

Step 'Publicando NetMap.Server'
Invoke-Checked 'dotnet' @('publish', (Join-Path $repo 'src/NetMap.Server'), '-c', $Configuration, '-o', $outServer)

if (-not (Test-Path (Join-Path $outServer 'wwwroot/index.html'))) {
    Write-Warning 'wwwroot/index.html nao foi encontrado no pacote do servidor. O site vai abrir sem a tela (rode sem -SkipWeb).'
}

Step "Publicando NetMap.Agent ($AgentRuntime, self-contained, arquivo unico)"
Invoke-Checked 'dotnet' @('publish', (Join-Path $repo 'src/NetMap.Agent'), '-c', $Configuration,
    '-r', $AgentRuntime, '--self-contained', 'true', '-p:PublishSingleFile=true', '-o', $outAgent)

Step 'Copiando scripts de instalacao para dentro dos pacotes'
Copy-Item (Join-Path $repo 'deploy/iis/install-iis.ps1') $outServer -Force
New-Item -ItemType Directory -Force -Path (Join-Path $outServer 'banco') | Out-Null
Copy-Item (Join-Path $repo 'deploy/postgres/*') (Join-Path $outServer 'banco') -Force
Copy-Item (Join-Path $repo 'deploy/agent/install-agent.ps1') $outAgent -Force
Copy-Item (Join-Path $repo 'deploy/agent/uninstall-agent.ps1') $outAgent -Force
# Coletor de SO/atualizacoes (vai em cada PC; ver docs/instalacao/11-coletor-atualizacoes.md)
New-Item -ItemType Directory -Force -Path (Join-Path $outAgent 'coletor') | Out-Null
Copy-Item (Join-Path $repo 'deploy/coletor/*.ps1') (Join-Path $outAgent 'coletor') -Force
# Acesso remoto: servidor (MeshCentral) no zip do servidor; instalador dos PCs (GPO) no zip do agente.
New-Item -ItemType Directory -Force -Path (Join-Path $outServer 'remoto'), (Join-Path $outAgent 'remoto') | Out-Null
Copy-Item (Join-Path $repo 'deploy/remoto/*-meshcentral.ps1') (Join-Path $outServer 'remoto') -Force
Copy-Item (Join-Path $repo 'deploy/remoto/*-remoto.ps1') (Join-Path $outAgent 'remoto') -Force
# Pasta unica para a GPO dos computadores: coletor + acesso remoto (instalar-pc.ps1).
$outPcs = Join-Path $outAgent 'computadores'
New-Item -ItemType Directory -Force -Path $outPcs | Out-Null
Copy-Item (Join-Path $repo 'deploy/computadores/*.ps1'), (Join-Path $repo 'deploy/coletor/*.ps1'), (Join-Path $repo 'deploy/remoto/*-remoto.ps1') $outPcs -Force

Step 'Compactando'
$zipServer = Join-Path $out 'AtivosTI-Servidor.zip'
$zipAgent = Join-Path $out 'AtivosTI-Agente.zip'
Compress-Archive -Path (Join-Path $outServer '*') -DestinationPath $zipServer -Force
Compress-Archive -Path (Join-Path $outAgent '*') -DestinationPath $zipAgent -Force

Write-Host "`nPronto!" -ForegroundColor Green
Write-Host "  Servidor: $zipServer"
Write-Host "  Agente:   $zipAgent"
Write-Host 'Copie os dois .zip para o Windows Server e siga docs/instalacao/02-instalar-servidor-iis.md'
