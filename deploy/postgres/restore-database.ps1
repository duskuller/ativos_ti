<#
.SYNOPSIS
    Restaura um backup do banco do Ativos TI (feito pelo backup-database.ps1).

.DESCRIPTION
    ATENCAO: substitui TODOS os dados atuais do Ativos TI pelos do backup.
    1. Pede para digitar RESTAURAR (confirmacao).
    2. Faz uma copia de seguranca do banco atual (antes-de-restaurar-AAAAMMDD-HHMM.dump na pasta de backups).
    3. Para o site do Ativos TI no IIS (pool "AtivosTI"), restaura com pg_restore e liga o site de novo.
    Sem -File, usa o backup mais novo da pasta de backups.

    Rode no PowerShell como Administrador.

.EXAMPLE
    .\restore-database.ps1                                         # backup mais novo
.EXAMPLE
    .\restore-database.ps1 -File C:\AtivosTI\backups\ativosti-20261201-0230.dump
#>
[CmdletBinding()]
param(
    [string]$File = '',
    [string]$BackupPath = 'C:\AtivosTI\backups',
    [string]$ConfigPath = 'C:\AtivosTI\server\appsettings.Production.json',
    [string]$AppPoolName = 'AtivosTI'
)

$ErrorActionPreference = 'Stop'
function Ok($m)   { Write-Host "  [OK] $m" -ForegroundColor Green }
function Warn($m) { Write-Host "  [!] $m" -ForegroundColor Yellow }

$id = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not (New-Object Security.Principal.WindowsPrincipal $id).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Rode este script no PowerShell como Administrador.'
}

# Reaproveita as funcoes do script de backup (mesma pasta): Find-PgTool, Read-Connection.
$backupScript = Join-Path $PSScriptRoot 'backup-database.ps1'
if (-not (Test-Path $backupScript)) { throw "backup-database.ps1 precisa estar na mesma pasta ($PSScriptRoot)." }
$ast = [Management.Automation.Language.Parser]::ParseFile($backupScript, [ref]$null, [ref]$null)
foreach ($fn in $ast.FindAll({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -in 'Find-PgTool', 'Read-Connection' }, $true)) {
    Invoke-Expression $fn.Extent.Text
}

if (-not $File) {
    $latest = Get-ChildItem $BackupPath -Filter 'ativosti-*.dump' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $latest) { throw "Nenhum backup ativosti-*.dump em $BackupPath. Informe -File." }
    $File = $latest.FullName
}
if (-not (Test-Path $File)) { throw "Arquivo nao encontrado: $File" }

$conn = Read-Connection $ConfigPath
$pgDump = Find-PgTool 'pg_dump.exe'
$pgRestore = Find-PgTool 'pg_restore.exe'
$info = Get-Item $File

Write-Host ''
Write-Host "Backup escolhido: $($info.FullName)" -ForegroundColor Cyan
Write-Host "  de $($info.LastWriteTime.ToString('dd/MM/yyyy HH:mm')), $([math]::Round($info.Length / 1MB, 1)) MB" -ForegroundColor Cyan
Write-Host "Banco que sera SUBSTITUIDO: $($conn.Database) em $($conn.Host):$($conn.Port)" -ForegroundColor Yellow
Write-Host 'Tudo o que foi cadastrado/registrado depois desse backup sera perdido.' -ForegroundColor Yellow
if ((Read-Host 'Digite RESTAURAR para continuar') -cne 'RESTAURAR') { Write-Host 'Cancelado.'; return }

$env:PGPASSWORD = $conn.Password
$poolStopped = $false
try {
    # 1. Copia de seguranca do banco atual
    if (-not (Test-Path $BackupPath)) { New-Item -ItemType Directory -Path $BackupPath -Force | Out-Null }
    $safety = Join-Path $BackupPath ("antes-de-restaurar-{0}.dump" -f (Get-Date -Format 'yyyyMMdd-HHmm'))
    $out = & $pgDump -h $conn.Host -p $conn.Port -U $conn.User -d $conn.Database -Fc -f $safety 2>&1
    if ($LASTEXITCODE -ne 0) { throw "Nao consegui fazer a copia de seguranca do banco atual: $($out | Out-String)" }
    Ok "Copia do banco atual: $safety"

    # 2. Para o site (ninguem gravando durante a restauracao)
    Import-Module WebAdministration -ErrorAction SilentlyContinue
    if ((Get-Command Get-WebAppPoolState -ErrorAction SilentlyContinue) -and (Test-Path "IIS:\AppPools\$AppPoolName")) {
        if ((Get-WebAppPoolState -Name $AppPoolName).Value -ne 'Stopped') {
            Stop-WebAppPool -Name $AppPoolName
            for ($i = 0; $i -lt 30 -and (Get-WebAppPoolState -Name $AppPoolName).Value -ne 'Stopped'; $i++) { Start-Sleep -Seconds 1 }
        }
        $poolStopped = $true
        Ok "Site parado (pool '$AppPoolName')"
    } else { Warn "Pool '$AppPoolName' nao encontrado no IIS: restaurando com o site ligado." }

    # 3. Restaura (apaga e recria as tabelas do backup)
    $out = & $pgRestore -h $conn.Host -p $conn.Port -U $conn.User -d $conn.Database --clean --if-exists --no-owner --no-privileges $File 2>&1
    if ($LASTEXITCODE -ne 0) {
        Warn "pg_restore terminou com avisos/erros:"
        $out | Select-Object -Last 20 | ForEach-Object { Write-Host "    $_" }
        Warn "Se algo ficou errado, restaure a copia: .\restore-database.ps1 -File `"$safety`""
    } else { Ok 'Banco restaurado' }
} finally {
    Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue
    if ($poolStopped) { Start-WebAppPool -Name $AppPoolName; Ok 'Site ligado de novo' }
}
Write-Host ''
Write-Host 'Pronto. Abra o Ativos TI e confira os cadastros.' -ForegroundColor Green
