<#
.SYNOPSIS
    Ativos TI nos computadores: instala (ou atualiza) o coletor de SO/atualizacoes E o acesso remoto, com UMA chave.

.DESCRIPTION
    Feito para UMA GPO (Configuracao do Computador > Scripts de Inicializacao), mas tambem roda na mao como administrador.
      1. Coletor de atualizacoes (coluna SO e Atualizacoes em Equipamentos): instala/atualiza a tarefa agendada.
      2. Acesso remoto: so instala se o acesso remoto estiver ligado no servidor E o computador estiver cadastrado
         em Equipamentos. Senao, so anota o motivo no log.
    Nunca trava a inicializacao do computador: sempre termina com codigo 0.
    Log: C:\ProgramData\AtivosTI\instalar-pc.log (detalhes do acesso remoto: C:\ProgramData\AtivosTI\Remoto\install.log)
    Chave: Configuracoes > Computadores (GPO) no Ativos TI (comeca com atp_).

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\instalar-pc.ps1 -ServerUrl http://ativosti.empresa.local -Key atp_... -ColetarAgora
#>
[CmdletBinding()]
param(
    # Endereco do Ativos TI (o mesmo que voce abre no navegador)
    [string]$ServerUrl = '',
    # Chave dos computadores (Configuracoes > Computadores). Tambem pode vir da variavel ATIVOSTI_PC_KEY.
    [string]$Key = '',
    # Faz a primeira coleta de SO/atualizacoes logo apos instalar (use quando rodar na mao)
    [switch]$ColetarAgora,
    # Pula uma das partes, se quiser
    [switch]$SemColetor,
    [switch]$SemAcessoRemoto
)

$ErrorActionPreference = 'Continue'
$logDir = Join-Path $env:ProgramData 'AtivosTI'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$logFile = Join-Path $logDir 'instalar-pc.log'
function Log([string]$m) {
    $line = '{0:yyyy-MM-dd HH:mm:ss} {1}' -f (Get-Date), $m
    Write-Host $line
    try {
        if ((Test-Path $logFile) -and (Get-Item $logFile).Length -gt 1MB) { Remove-Item $logFile -Force }
        Add-Content -Path $logFile -Value $line -Encoding ASCII -ErrorAction SilentlyContinue
    } catch { }
}

# Acha um script ao lado deste (pacote) ou na pasta vizinha (repositorio: ..\coletor, ..\remoto).
function Find-Script([string]$name, [string]$folder) {
    foreach ($p in @((Join-Path $PSScriptRoot $name), (Join-Path (Join-Path (Split-Path $PSScriptRoot -Parent) $folder) $name))) {
        if (Test-Path $p) { return $p }
    }
    return $null
}

# Arquivos extraidos de um zip baixado ficam marcados como "da internet"; com politica RemoteSigned da empresa (GPO)
# o -ExecutionPolicy Bypass e ignorado e os scripts filhos nao rodam. Tira a marca (sem erro em compartilhamento so leitura).
function Unblock-Scripts {
    foreach ($d in @($PSScriptRoot, (Join-Path (Split-Path $PSScriptRoot -Parent) 'coletor'), (Join-Path (Split-Path $PSScriptRoot -Parent) 'remoto'))) {
        if (Test-Path $d) { Get-ChildItem -Path $d -Filter *.ps1 -ErrorAction SilentlyContinue | ForEach-Object { try { Unblock-File $_.FullName -ErrorAction Stop } catch { } } }
    }
}

function Run-Part([string]$titulo, [string]$script, [string[]]$extra) {
    if (-not $script) { Log "$titulo : script nao encontrado ao lado do instalar-pc.ps1 (copie a pasta 'computadores' inteira)."; return }
    Log "$titulo : iniciando..."
    $args2 = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $script, '-ServerUrl', $ServerUrl, '-Key', $Key) + $extra
    try {
        $ps = 'powershell.exe'
        if (-not (Get-Command $ps -ErrorAction SilentlyContinue)) { $ps = 'pwsh' } # so para testes fora do Windows
        $out = & $ps @args2 2>&1
        foreach ($l in $out) { if ("$l".Trim()) { Log ("   " + "$l".Trim()) } }
        Log "$titulo : terminou (codigo $LASTEXITCODE)."
    } catch {
        Log "$titulo : ERRO $($_.Exception.Message)"
    }
}

try {
    if (-not $Key) { $Key = $env:ATIVOSTI_PC_KEY }
    $ServerUrl = "$ServerUrl".Trim().TrimEnd('/')
    $Key = "$Key".Trim()
    Log "==== Ativos TI nos computadores ($env:COMPUTERNAME) ===="
    # Na GPO (inicializacao) roda como SYSTEM; na mao precisa do PowerShell "Executar como administrador".
    $ehAdmin = $true
    try { $ehAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) } catch { }
    if (-not $ehAdmin) {
        Log 'ERRO: este PowerShell NAO esta como administrador. Feche, clique com o botao direito no PowerShell > "Executar como administrador" e rode o comando de novo.'
        exit 0
    }
    Unblock-Scripts
    if (-not $ServerUrl -or -not $Key) { Log 'ERRO: informe -ServerUrl e -Key (Configuracoes > Computadores no Ativos TI).'; exit 0 }
    if ($Key -notmatch '^atp_[0-9a-f]{48}$') { Log 'ATENCAO: a chave nao comeca com atp_. Use a chave de Configuracoes > Computadores (GPO).' }

    if (-not $SemColetor) {
        $extra = @(); if ($ColetarAgora) { $extra += '-ColetarAgora' }
        Run-Part 'Coletor de atualizacoes' (Find-Script 'install-coletor.ps1' 'coletor') $extra
    }
    if (-not $SemAcessoRemoto) {
        Run-Part 'Acesso remoto' (Find-Script 'install-remoto.ps1' 'remoto') @()
    }
    Log '==== fim ===='
} catch {
    Log "ERRO inesperado: $($_.Exception.Message)"
}
exit 0
