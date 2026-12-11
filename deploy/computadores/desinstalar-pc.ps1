<#
.SYNOPSIS
    Remove do computador o coletor de atualizacoes e o agente de acesso remoto do Ativos TI.
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\desinstalar-pc.ps1
#>
[CmdletBinding()]
param()
foreach ($s in @('uninstall-coletor.ps1', 'uninstall-remoto.ps1')) {
    $p = Join-Path $PSScriptRoot $s
    if (-not (Test-Path $p)) { $p = Join-Path (Join-Path (Split-Path $PSScriptRoot -Parent) ($(if ($s -like '*coletor*') { 'coletor' } else { 'remoto' }))) $s }
    if (Test-Path $p) { Write-Host "==> $s"; & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $p }
    else { Write-Host "Nao encontrei $s (copie a pasta 'computadores' inteira)." }
}
