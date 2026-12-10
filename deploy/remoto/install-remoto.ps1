<#
.SYNOPSIS
    Instala o agente "Ativos TI - Acesso remoto" neste computador, SO se ele estiver cadastrado no Ativos TI.

.DESCRIPTION
    Feito para a GPO (Scripts de Inicializacao do computador), mas tambem roda na mao como administrador.
      1. Pergunta ao Ativos TI se este computador (nome/IP) esta cadastrado em Equipamentos.
         Nao cadastrado = nao instala nada (so registra no log) e sai sem erro.
      2. Ja instalado no grupo certo = nao faz nada.
      3. Senao baixa o agente pelo proprio Ativos TI (ja com o grupo da empresa) e instala como servico.
    Log: C:\ProgramData\AtivosTI\Remoto\install.log

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\install-remoto.ps1 -ServerUrl http://ativosti.empresa.local -Key atr_...
#>
[CmdletBinding()]
param(
    # Endereco do Ativos TI (o mesmo que voce abre no navegador)
    [string]$ServerUrl = '',
    # Chave do acesso remoto (Configuracoes > Acesso remoto). Tambem pode vir da variavel ATIVOSTI_REMOTE_KEY.
    [string]$Key = '',
    [string]$ServiceName = 'AtivosTIRemoto'
)

$ErrorActionPreference = 'Stop'
$logDir = Join-Path $env:ProgramData 'AtivosTI\Remoto'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$logFile = Join-Path $logDir 'install.log'
function Log([string]$m) {
    $line = '{0:yyyy-MM-dd HH:mm:ss} {1}' -f (Get-Date), $m
    Write-Host $line
    Add-Content -Path $logFile -Value $line -Encoding UTF8
}
# Log nao cresce sem fim (GPO roda a cada inicializacao).
if ((Test-Path $logFile) -and (Get-Item $logFile).Length -gt 512KB) { Move-Item $logFile "$logFile.old" -Force }

try {
    if (-not $Key -and $env:ATIVOSTI_REMOTE_KEY) { $Key = $env:ATIVOSTI_REMOTE_KEY }
    if (-not $ServerUrl -or -not $Key) { Log 'ERRO: informe -ServerUrl e -Key.'; exit 0 }
    $ServerUrl = $ServerUrl.TrimEnd('/')
    if ($ServerUrl -like 'http://*' -and $ServerUrl -notmatch '^http://(localhost|127\.)') { Log 'AVISO: endereco http (sem HTTPS). Prefira https://.' }
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

    $cs = Get-CimInstance Win32_ComputerSystem
    $ips = @()
    try {
        $ips = @(Get-NetIPAddress -AddressFamily IPv4 -ErrorAction Stop |
            Where-Object { $_.IPAddress -notlike '127.*' -and $_.IPAddress -notlike '169.254.*' } | Select-Object -ExpandProperty IPAddress)
    } catch {
        $ips = @(Get-CimInstance Win32_NetworkAdapterConfiguration -Filter 'IPEnabled=True' |
            ForEach-Object { $_.IPAddress } | Where-Object { $_ -match '^\d+\.\d+\.\d+\.\d+$' -and $_ -notlike '169.254.*' })
    }
    $body = @{ hostname = $env:COMPUTERNAME; domain = $(if ($cs.PartOfDomain) { $cs.Domain } else { $null }); ips = [object[]]$ips } | ConvertTo-Json
    $headers = @{ 'X-Remote-Key' = $Key }

    try {
        $r = Invoke-RestMethod -Method Post -Uri "$ServerUrl/api/remote/enroll" -Headers $headers -Body $body -ContentType 'application/json' -UseBasicParsing -TimeoutSec 30
    } catch {
        $code = $null; try { $code = [int]$_.Exception.Response.StatusCode } catch { }
        if ($code -eq 401) { Log 'ERRO: chave do acesso remoto invalida (foi trocada?). Atualize a GPO com a chave nova.' }
        else { Log ("ERRO: nao consegui falar com o Ativos TI em $ServerUrl ($($_.Exception.Message)).") }
        exit 0
    }
    if (-not $r.install) { Log ("Nao instalado: " + $r.reason + " (nome $env:COMPUTERNAME, IPs " + ($ips -join ', ') + ').'); exit 0 }

    # Ja instalado no grupo certo?
    $svc = Get-CimInstance Win32_Service -Filter "Name='$ServiceName'" -ErrorAction SilentlyContinue
    if ($svc) {
        $exePath = ($svc.PathName -replace '^"([^"]+)".*$', '$1') -replace '^(\S+\.exe).*$', '$1'
        $msh = Get-ChildItem -Path (Split-Path $exePath) -Filter *.msh -ErrorAction SilentlyContinue | Select-Object -First 1
        $meshId = $null
        if ($msh) { $meshId = (Get-Content $msh.FullName | Where-Object { $_ -like 'MeshID=*' } | Select-Object -First 1) -replace '^MeshID=0x', '' }
        if ($meshId -and $r.meshIdHex -and $meshId.ToUpper() -eq $r.meshIdHex.ToUpper()) {
            if ($svc.State -ne 'Running') { Start-Service $ServiceName; Log 'Agente ja instalado; servico estava parado e foi iniciado.' }
            exit 0
        }
        Log 'Agente instalado em outro grupo/servidor: reinstalando.'
    }

    $exe = Join-Path $env:TEMP 'AtivosTI-AcessoRemoto.exe'
    Invoke-WebRequest -Method Post -Uri "$ServerUrl/api/remote/agent" -Headers $headers -Body $body -ContentType 'application/json' -OutFile $exe -UseBasicParsing -TimeoutSec 180
    if ((Get-Item $exe).Length -lt 100KB) { Log 'ERRO: download do agente veio incompleto.'; exit 0 }
    $p = Start-Process -FilePath $exe -ArgumentList '-fullinstall' -Wait -PassThru -WindowStyle Hidden
    Remove-Item $exe -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 3
    if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) { Log "Agente instalado (codigo $($p.ExitCode))." }
    else { Log "ERRO: instalador terminou (codigo $($p.ExitCode)) mas o servico $ServiceName nao apareceu." }
} catch {
    Log ('ERRO inesperado: ' + ($_.Exception.Message -replace '\s+', ' '))
}
exit 0
