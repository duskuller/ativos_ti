<#
.SYNOPSIS
    Remove o agente "Ativos TI - Acesso remoto" deste computador (rode como administrador).
    Se a GPO ainda estiver ligada para este computador, ele volta na proxima inicializacao.
#>
[CmdletBinding()]
param([string]$ServiceName = 'AtivosTIRemoto')
$ErrorActionPreference = 'Stop'
$svc = Get-CimInstance Win32_Service -Filter "Name='$ServiceName'" -ErrorAction SilentlyContinue
if (-not $svc) { Write-Host 'Agente de acesso remoto nao esta instalado.'; exit 0 }
$exePath = ($svc.PathName -replace '^"([^"]+)".*$', '$1') -replace '^(\S+\.exe).*$', '$1'
$p = Start-Process -FilePath $exePath -ArgumentList '-fulluninstall' -Wait -PassThru -WindowStyle Hidden
Start-Sleep -Seconds 3
if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) { Write-Host "Falhou (codigo $($p.ExitCode)). O servico ainda existe." -ForegroundColor Yellow; exit 1 }
Write-Host 'Agente de acesso remoto removido.' -ForegroundColor Green
