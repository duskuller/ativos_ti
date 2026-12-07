<#
.SYNOPSIS
    Backup do banco do Ativos TI (PostgreSQL no Windows), com agendamento diario opcional.

.DESCRIPTION
    Le a conexao do banco do appsettings.Production.json do servidor (C:\AtivosTI\server), roda o pg_dump
    e grava um arquivo ativosti-AAAAMMDD-HHMM.dump na pasta de backups (C:\AtivosTI\backups).
    Apaga os backups com mais de 14 dias (-KeepDays). A pasta de backups fica acessivel so para
    Administradores e SYSTEM (o backup tem os dados da empresa).

    -Schedule  copia este script para C:\AtivosTI\scripts e cria a tarefa agendada
               "AtivosTI - Backup do banco" (todo dia as 02:30, conta SYSTEM). Rode de novo para mudar o horario.
    -Unschedule remove a tarefa agendada.
    Sem nenhum dos dois: faz um backup agora.

    Rode no PowerShell como Administrador. Log: <pasta de backups>\backup.log

.EXAMPLE
    .\backup-database.ps1                 # backup agora
.EXAMPLE
    .\backup-database.ps1 -Schedule       # agenda todo dia as 02:30
.EXAMPLE
    .\backup-database.ps1 -Schedule -At 23:00 -KeepDays 30 -BackupPath D:\Backups\AtivosTI
#>
[CmdletBinding()]
param(
    [string]$BackupPath = 'C:\AtivosTI\backups',
    [int]$KeepDays = 14,
    [string]$ConfigPath = 'C:\AtivosTI\server\appsettings.Production.json',
    [switch]$Schedule,
    [string]$At = '02:30',
    [switch]$Unschedule
)

$ErrorActionPreference = 'Stop'
$TaskName = 'AtivosTI - Backup do banco'
$ScriptsPath = 'C:\AtivosTI\scripts'

function Ok($m)   { Write-Host "  [OK] $m" -ForegroundColor Green }
function Warn($m) { Write-Host "  [!] $m" -ForegroundColor Yellow }

function Assert-Admin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not (New-Object Security.Principal.WindowsPrincipal $id).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Rode este script no PowerShell como Administrador.'
    }
}

# Localiza um executavel do PostgreSQL (C:\Program Files\PostgreSQL\<versao>\bin), a versao mais nova primeiro.
function Find-PgTool([string]$exe) {
    $cmd = (Get-Command $exe -ErrorAction SilentlyContinue).Source
    if ($cmd) { return $cmd }
    $found = Get-ChildItem "C:\Program Files\PostgreSQL\*\bin\$exe" -ErrorAction SilentlyContinue |
        Sort-Object { [int]($_.Directory.Parent.Name -replace '\D.*$', '') } -Descending |
        Select-Object -First 1 -ExpandProperty FullName
    if (-not $found) { throw "$exe nao encontrado. Instale o PostgreSQL com 'Command Line Tools' (veja README.md desta pasta)." }
    return $found
}

# Le Host/Port/Database/Username/Password da connection string (aceita valores entre aspas).
function Read-Connection([string]$path) {
    if (-not (Test-Path $path)) { throw "Nao encontrei $path. Informe -ConfigPath com o appsettings.Production.json do servidor." }
    $json = Get-Content $path -Raw -Encoding UTF8 | ConvertFrom-Json
    $cs = $json.ConnectionStrings.Default
    if (-not $cs) { throw "ConnectionStrings:Default vazio em $path." }
    $map = @{}
    foreach ($m in [regex]::Matches($cs, '\s*([^=;]+?)\s*=\s*("(?:[^"]|"")*"|''(?:[^'']|'''')*''|[^;]*)\s*(;|$)')) {
        $k = $m.Groups[1].Value.Trim().ToLowerInvariant() -replace '\s', ''
        $v = $m.Groups[2].Value
        if ($v.StartsWith('"')) { $v = $v.Substring(1, $v.Length - 2).Replace('""', '"') }
        elseif ($v.StartsWith("'")) { $v = $v.Substring(1, $v.Length - 2).Replace("''", "'") }
        $map[$k] = $v
    }
    $get = { param($names, $default) foreach ($n in $names) { if ($map.ContainsKey($n) -and $map[$n]) { return $map[$n] } }; $default }
    [pscustomobject]@{
        Host     = & $get @('host', 'server') 'localhost'
        Port     = & $get @('port') '5432'
        Database = & $get @('database', 'db') 'ativosti'
        User     = & $get @('username', 'userid', 'user', 'uid') 'ativosti'
        Password = & $get @('password', 'pwd') ''
    }
}

# Pasta de backups so para Administradores e SYSTEM (sem heranca).
function Protect-Folder([string]$path) {
    if (-not (Test-Path $path)) { New-Item -ItemType Directory -Path $path -Force | Out-Null }
    # *S-1-5-32-544 = Administradores, *S-1-5-18 = SYSTEM (funciona em Windows em qualquer idioma)
    $out = & icacls $path /inheritance:r /grant:r '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' 2>&1
    if ($LASTEXITCODE -ne 0) { Warn "Nao consegui restringir o acesso a $path ($($out | Out-String))" }
}

function Write-Log([string]$msg) {
    $line = "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $msg"
    try { Add-Content -Path (Join-Path $BackupPath 'backup.log') -Value $line -Encoding UTF8 } catch { }
    Write-Host $line
}

Assert-Admin

if ($Unschedule) {
    if (Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue) {
        Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false
        Ok "Tarefa '$TaskName' removida."
    } else { Warn "Tarefa '$TaskName' nao existe." }
    return
}

if ($Schedule) {
    $time = [datetime]::ParseExact($At, 'HH:mm', [Globalization.CultureInfo]::InvariantCulture)
    Read-Connection $ConfigPath | Out-Null   # confere o arquivo antes de agendar
    Find-PgTool 'pg_dump.exe' | Out-Null
    # Copia o script para uma pasta fixa (a pasta do zip extraido pode ser apagada depois).
    New-Item -ItemType Directory -Path $ScriptsPath -Force | Out-Null
    $target = Join-Path $ScriptsPath 'backup-database.ps1'
    if ($PSCommandPath -ne $target) { Copy-Item $PSCommandPath $target -Force }
    foreach ($extra in 'restore-database.ps1') {
        $src = Join-Path $PSScriptRoot $extra
        if ((Test-Path $src) -and $src -ne (Join-Path $ScriptsPath $extra)) { Copy-Item $src $ScriptsPath -Force }
    }
    Protect-Folder $ScriptsPath
    $taskArgs = "-NoProfile -ExecutionPolicy Bypass -File `"$target`" -BackupPath `"$BackupPath`" -KeepDays $KeepDays -ConfigPath `"$ConfigPath`""
    $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument $taskArgs
    $trigger = New-ScheduledTaskTrigger -Daily -At $time
    $principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
    $settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -ExecutionTimeLimit (New-TimeSpan -Hours 2)
    Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings `
        -Description 'Backup diario do banco do Ativos TI (pg_dump).' -Force | Out-Null
    Ok "Tarefa '$TaskName' criada: todo dia as $($time.ToString('HH:mm')), backups em $BackupPath (guarda $KeepDays dias)."
    Write-Host '  Para testar agora: Agendador de Tarefas > Biblioteca > (tarefa) > Executar, e confira a pasta de backups.'
    return
}

# ---- Backup agora
Protect-Folder $BackupPath
$conn = Read-Connection $ConfigPath
$pgDump = Find-PgTool 'pg_dump.exe'
$file = Join-Path $BackupPath ("ativosti-{0}.dump" -f (Get-Date -Format 'yyyyMMdd-HHmm'))

$env:PGPASSWORD = $conn.Password
try {
    $out = & $pgDump -h $conn.Host -p $conn.Port -U $conn.User -d $conn.Database -Fc -f $file 2>&1
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $file) -or (Get-Item $file).Length -eq 0) {
        if (Test-Path $file) { Remove-Item $file -Force }
        Write-Log "ERRO: pg_dump falhou: $($out | Out-String)"
        exit 1
    }
} finally {
    Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue
}
$sizeMb = [math]::Round((Get-Item $file).Length / 1MB, 1)
Write-Log "OK: $file ($sizeMb MB)"

# Limpa os antigos (nunca apaga o que acabou de ser feito).
$limit = (Get-Date).AddDays(-$KeepDays)
Get-ChildItem $BackupPath -Filter 'ativosti-*.dump' | Where-Object { $_.LastWriteTime -lt $limit -and $_.FullName -ne $file } | ForEach-Object {
    Remove-Item $_.FullName -Force
    Write-Log "Apagado (mais de $KeepDays dias): $($_.Name)"
}
