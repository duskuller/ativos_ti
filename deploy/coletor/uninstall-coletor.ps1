<#
.SYNOPSIS
    Remove o Ativos TI - Coletor de SO e atualizacoes deste computador (tarefa agendada + pasta).
    Nao desfaz o registro do Microsoft Update (ele e inofensivo e o Windows Update continua normal).
#>
#Requires -RunAsAdministrator
param(
    [string]$InstallPath = (Join-Path $env:ProgramData 'AtivosTI\Coletor'),
    [string]$TaskName = 'Ativos TI - Coletor'
)
$ErrorActionPreference = 'Stop'
$t = Get-ScheduledTask -TaskPath '\AtivosTI\' -TaskName $TaskName -ErrorAction SilentlyContinue
if ($t) { Unregister-ScheduledTask -TaskPath '\AtivosTI\' -TaskName $TaskName -Confirm:$false; Write-Host '[OK] Tarefa removida.' -ForegroundColor Green }
if (Test-Path $InstallPath) { Remove-Item $InstallPath -Recurse -Force; Write-Host "[OK] Pasta $InstallPath removida." -ForegroundColor Green }
Write-Host 'Coletor removido. A maquina continua aparecendo no Ativos TI com a ultima coleta (marcada como antiga depois de 3 dias).'
