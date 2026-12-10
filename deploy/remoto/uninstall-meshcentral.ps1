<#
.SYNOPSIS
    Remove o servico de acesso remoto (MeshCentral) do servidor e desliga o recurso no Ativos TI.
    -ApagarDados tambem apaga C:\AtivosTI\remoto (contas, chave e lista de computadores). Os agentes dos PCs
    ficam instalados, mas sem servidor; remova-os com uninstall-remoto.ps1 ou pela GPO.
#>
[CmdletBinding()]
param([string]$Caminho = 'C:\AtivosTI\remoto', [string]$AtivosTIPath = 'C:\AtivosTI\server', [string]$AppPoolName = 'AtivosTI', [switch]$ApagarDados)
$ErrorActionPreference = 'Stop'
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Rode este script como administrador.' }
$nodeExe = Join-Path $env:ProgramFiles 'nodejs\node.exe'
$svc = Get-Service | Where-Object { $_.Name -like 'meshcentral*' } | Select-Object -First 1
if ($svc) {
    if ($svc.Status -eq 'Running') { Stop-Service $svc.Name -Force }
    Push-Location $Caminho
    try { & $nodeExe node_modules\meshcentral --uninstall 2>&1 | Out-Host } finally { Pop-Location }
}
Get-NetFirewallRule -DisplayName 'Ativos TI - Acesso remoto' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
$appSettings = Join-Path $AtivosTIPath 'appsettings.Production.json'
if (Test-Path $appSettings) {
    $cur = Get-Content $appSettings -Raw | ConvertFrom-Json
    if ($cur.PSObject.Properties['Remote']) {
        $cur.Remote.Enabled = $false
        [IO.File]::WriteAllText($appSettings, ($cur | ConvertTo-Json -Depth 10), (New-Object Text.UTF8Encoding($false)))
        try { Import-Module WebAdministration -ErrorAction Stop; Restart-WebAppPool -Name $AppPoolName } catch { Write-Host "Reinicie o pool '$AppPoolName' do IIS." }
    }
}
if ($ApagarDados -and (Test-Path $Caminho)) { Remove-Item $Caminho -Recurse -Force }
Write-Host 'Servico de acesso remoto removido.' -ForegroundColor Green
