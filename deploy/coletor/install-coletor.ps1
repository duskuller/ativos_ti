<#
.SYNOPSIS
    Instala (ou atualiza) o Ativos TI - Coletor de SO e atualizacoes neste computador.

.DESCRIPTION
    Rode COMO ADMINISTRADOR (ou como script de inicializacao do computador via GPO, que ja roda como SYSTEM).
    Pode ser executado de novo para atualizar: o script e substituido e a configuracao existente
    (ServerUrl/Key) e mantida quando os parametros nao forem informados.

    O que ele faz:
      1. Copia o coletor para C:\ProgramData\AtivosTI\Coletor
      2. Grava config.json (endereco do Ativos TI + chave do coletor), legivel so por SYSTEM/Administradores
      3. Registra o Microsoft Update (para o Windows Update listar tambem Office e outros produtos Microsoft)
      4. Cria a tarefa agendada "Ativos TI - Coletor": 1x por dia (12h-14h, horario sorteado) e 15 min depois de ligar
      5. (opcional, -ColetarAgora) roda a primeira coleta na hora

    A chave do coletor e criada no Ativos TI: Configuracoes > Coletor de atualizacoes > Gerar chave.
    Ela e diferente da chave do agente e so serve para enviar SO/atualizacoes.

.EXAMPLE
    .\install-coletor.ps1 -ServerUrl http://ativosti.empresa.local -Key 'atc_COLE-A-CHAVE' -ColetarAgora

.EXAMPLE
    # GPO (Configuracao do Computador > Scripts > Inicializacao), arquivos numa pasta compartilhada:
    # Script: \\servidor\AtivosTI\coletor\install-coletor.ps1
    # Parametros: -ServerUrl http://ativosti.empresa.local -Key atc_COLE-A-CHAVE

.EXAMPLE
    # Atualizar o coletor mantendo a configuracao
    .\install-coletor.ps1
#>
#Requires -RunAsAdministrator
[CmdletBinding()]
param(
    # Endereco do Ativos TI (o mesmo que voce abre no navegador)
    [string]$ServerUrl = '',
    # Chave do coletor (Configuracoes > Coletor de atualizacoes). Tambem pode vir da variavel ATIVOSTI_COLLECTOR_KEY.
    [string]$Key = '',
    [string]$InstallPath = (Join-Path $env:ProgramData 'AtivosTI\Coletor'),
    [string]$TaskName = 'Ativos TI - Coletor',
    # Roda a primeira coleta logo apos instalar
    [switch]$ColetarAgora
)

$ErrorActionPreference = 'Stop'
function Step([string]$msg) { Write-Host "`n==> $msg" -ForegroundColor Cyan }
function Ok([string]$msg) { Write-Host "    [OK] $msg" -ForegroundColor Green }
function Warn([string]$msg) { Write-Host "    [ATENCAO] $msg" -ForegroundColor Yellow }

$configPath = Join-Path $InstallPath 'config.json'
$scriptSrc = Join-Path $PSScriptRoot 'coletor-atualizacoes.ps1'
if (-not (Test-Path $scriptSrc)) { throw "coletor-atualizacoes.ps1 nao encontrado ao lado deste instalador ($PSScriptRoot)." }

# ---------- Configuracao ----------
$old = $null
if (Test-Path $configPath) { try { $old = Get-Content $configPath -Raw | ConvertFrom-Json } catch { } }
if (-not $Key -and $env:ATIVOSTI_COLLECTOR_KEY) { $Key = $env:ATIVOSTI_COLLECTOR_KEY }
if (-not $ServerUrl -and $old) { $ServerUrl = $old.serverUrl }
if (-not $Key -and $old) { $Key = $old.key }
if (-not $ServerUrl) { $ServerUrl = Read-Host 'Endereco do Ativos TI (ex.: http://ativosti.empresa.local)' }
if (-not $Key) {
    $sec = Read-Host 'Chave do coletor (Configuracoes > Coletor de atualizacoes)' -AsSecureString
    $Key = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec))
}
$ServerUrl = $ServerUrl.Trim().TrimEnd('/')
$Key = $Key.Trim()
if ($ServerUrl -notmatch '^https?://') { throw 'ServerUrl precisa comecar com http:// ou https://' }
if ($Key -notmatch '^at[cp]_[0-9a-f]{48}$') { Warn 'A chave nao parece uma chave do Ativos TI (comeca com atp_). Confira em Configuracoes > Computadores (GPO).' }

Step "Copiando o coletor para $InstallPath"
New-Item -ItemType Directory -Force -Path $InstallPath | Out-Null
Copy-Item $scriptSrc (Join-Path $InstallPath 'coletor-atualizacoes.ps1') -Force
# Tira a marca de 'baixado da internet' (vem junto na copia): com politica RemoteSigned da empresa a tarefa nao rodaria.
try { Unblock-File (Join-Path $InstallPath 'coletor-atualizacoes.ps1') -ErrorAction Stop } catch { }
$json = [ordered]@{ serverUrl = $ServerUrl; key = $Key } | ConvertTo-Json
[IO.File]::WriteAllText($configPath, $json, (New-Object Text.UTF8Encoding($false)))
# So SYSTEM e Administradores leem a pasta (a chave fica no config.json).
& icacls.exe $InstallPath /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' | Out-Null
Ok 'Arquivos e configuracao gravados.'

Step 'Registrando o Microsoft Update (Office e outros produtos Microsoft no Windows Update)'
try {
    $sm = New-Object -ComObject Microsoft.Update.ServiceManager
    $ja = $false; foreach ($s in $sm.Services) { if ($s.ServiceID -eq '7971f918-a847-4430-9279-4a52d1efe18d') { $ja = $true } }
    if (-not $ja) { [void]$sm.AddService2('7971f918-a847-4430-9279-4a52d1efe18d', 7, '') }
    Ok 'Microsoft Update registrado.'
} catch {
    Warn "Nao foi possivel registrar o Microsoft Update ($($_.Exception.Message)). O coletor tenta de novo a cada execucao."
}

Step "Criando a tarefa agendada '$TaskName'"
$exe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$arg = '-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + (Join-Path $InstallPath 'coletor-atualizacoes.ps1') + '"'
$action = New-ScheduledTaskAction -Execute $exe -Argument $arg
$daily = New-ScheduledTaskTrigger -Daily -At '12:00' -RandomDelay (New-TimeSpan -Hours 2)
$boot = New-ScheduledTaskTrigger -AtStartup
$boot.Delay = 'PT15M'
$principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
    -ExecutionTimeLimit (New-TimeSpan -Minutes 30) -MultipleInstances IgnoreNew -Priority 7
Register-ScheduledTask -TaskName $TaskName -TaskPath '\AtivosTI\' -Action $action -Trigger @($daily, $boot) `
    -Principal $principal -Settings $settings -Description 'Envia ao Ativos TI a versao do Windows e as atualizacoes pendentes.' -Force | Out-Null
Ok 'Tarefa criada (diaria entre 12h e 14h + 15 min depois de ligar).'

if ($ServerUrl -like 'http://*' -and $ServerUrl -notmatch '^http://(localhost|127\.0\.0\.1)') {
    Warn 'Endereco sem HTTPS: a chave do coletor trafega sem criptografia na rede interna. Prefira https:// quando houver certificado.'
}

if ($ColetarAgora) {
    Step 'Rodando a primeira coleta (pode levar alguns minutos)'
    Start-ScheduledTask -TaskPath '\AtivosTI\' -TaskName $TaskName
    Ok "Coleta iniciada. Resultado em $(Join-Path $InstallPath 'coletor.log')."
}
Write-Host "`nPronto. A maquina aparece no Ativos TI (Equipamentos > colunas SO e Atualizacoes) apos a primeira coleta." -ForegroundColor Green
