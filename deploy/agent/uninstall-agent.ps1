<#
.SYNOPSIS
    Remove o servico "Ativos TI - Agente" (e, opcionalmente, os arquivos).

.EXAMPLE
    .\uninstall-agent.ps1                 # remove o servico, mantem C:\AtivosTI\agent
.EXAMPLE
    .\uninstall-agent.ps1 -RemoveFiles    # remove o servico e apaga a pasta
#>
#Requires -RunAsAdministrator
[CmdletBinding()]
param(
    [string]$ServiceName = 'AtivosTIAgent',
    [string]$InstallPath = 'C:\AtivosTI\agent',
    [switch]$RemoveFiles
)

$ErrorActionPreference = 'Stop'

$svc = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($svc) {
    if ($svc.Status -ne 'Stopped') {
        Write-Host "Parando o servico $ServiceName ..."
        Stop-Service -Name $ServiceName -Force
        $svc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
    }
    & sc.exe delete $ServiceName | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "sc.exe delete falhou (codigo $LASTEXITCODE)" }
    Write-Host "Servico $ServiceName removido." -ForegroundColor Green
} else {
    Write-Host "Servico $ServiceName nao existe - nada a remover."
}

if ($RemoveFiles -and (Test-Path $InstallPath)) {
    Start-Sleep -Seconds 2
    Remove-Item $InstallPath -Recurse -Force
    Write-Host "Pasta $InstallPath apagada." -ForegroundColor Green
}

Write-Host 'Lembrete: apague tambem o agente no Ativos TI (menu Agentes) para invalidar a chave.'
