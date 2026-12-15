<#
.SYNOPSIS
    Instala (ou atualiza) o Ativos TI - Agente como Servico do Windows.

.DESCRIPTION
    Rode no Windows PowerShell COMO ADMINISTRADOR, de dentro da pasta onde o
    AtivosTI-Agente.zip foi extraido. Pode ser executado de novo para atualizar:
    os arquivos sao substituidos e a configuracao existente (ServerUrl/Key) e
    mantida quando os parametros nao forem informados.

    O que ele faz:
      1. Para o servico (se ja existir) e copia os arquivos para C:\AtivosTI\agent
      2. Grava o appsettings.json com ServerUrl e Key
      3. Cria/atualiza o servico "Ativos TI - Agente" (inicio automatico)
      4. Configura a recuperacao: reinicia sozinho se falhar
      5. Inicia o servico e mostra o status

    A chave (Key) e criada no Ativos TI: menu Agentes > Novo agente.
    Ela aparece uma unica vez - copie na hora.

.EXAMPLE
    .\install-agent.ps1 -ServerUrl http://ativosti.empresa.local -Key 'COLE-A-CHAVE-AQUI'

.EXAMPLE
    # Ativos TI numa VPS (internet): o agente fica na rede da empresa e fala com o dominio por HTTPS
    .\install-agent.ps1 -ServerUrl https://ativosti.suaempresa.com.br -Key 'COLE-A-CHAVE-AQUI'

.EXAMPLE
    # Atualizar para uma nova versao mantendo a configuracao
    .\install-agent.ps1
#>
#Requires -RunAsAdministrator
[CmdletBinding()]
param(
    # Endereco do Ativos TI (o mesmo que voce abre no navegador)
    [string]$ServerUrl = '',
    # Chave do agente (menu Agentes > Novo agente)
    [string]$Key = '',
    # Pasta ou .zip com o agente publicado. Padrao: a pasta deste script.
    [string]$SourcePath = $PSScriptRoot,
    [string]$InstallPath = 'C:\AtivosTI\agent',
    [int]$MaxParallelChecks = 0,
    # Use so se o Ativos TI tiver certificado HTTPS autoassinado
    [switch]$IgnoreTlsErrors,
    [string]$ServiceName = 'AtivosTIAgent',
    [string]$DisplayName = 'Ativos TI - Agente'
)

$ErrorActionPreference = 'Stop'

function Step([string]$msg) { Write-Host "`n==> $msg" -ForegroundColor Cyan }
function Ok([string]$msg) { Write-Host "    [OK] $msg" -ForegroundColor Green }
function Info([string]$msg) { Write-Host "    $msg" }
function Warn([string]$msg) { Write-Host "    [ATENCAO] $msg" -ForegroundColor Yellow }

function Write-Utf8NoBom([string]$path, [string]$content) {
    [IO.File]::WriteAllText($path, $content, (New-Object Text.UTF8Encoding($false)))
}

function Read-JsonFile([string]$path) {
    if (Test-Path $path) {
        try { return (Get-Content $path -Raw -Encoding UTF8 | ConvertFrom-Json) } catch { Warn "Nao consegui ler $path ($($_.Exception.Message))" }
    }
    return $null
}

function Set-Prop($obj, [string]$name, $value) {
    if ($obj.PSObject.Properties[$name]) { $obj.$name = $value }
    else { $obj | Add-Member -NotePropertyName $name -NotePropertyValue $value }
}

$exeName = 'AtivosTI.Agent.exe'
$exePath = Join-Path $InstallPath $exeName
$configPath = Join-Path $InstallPath 'appsettings.json'
# Configuracao DESTA instalacao (endereco, chave, ajustes). O pacote nunca traz este arquivo, entao extrair/copiar o
# zip por cima de C:\AtivosTI\agent nao apaga a configuracao. O agente le appsettings.json e depois este (vence).
$localConfigPath = Join-Path $InstallPath 'appsettings.Production.json'

# ---------------------------------------------------------------- Origem
Step 'Localizando o pacote do agente'
$source = $null
$tempExtract = $null
# Em alguns Windows PowerShell 5.1 o $PSScriptRoot chega vazio no valor padrao do parametro.
if (-not $SourcePath) { $SourcePath = $PSScriptRoot }
if (-not $SourcePath -and $MyInvocation.MyCommand.Path) { $SourcePath = Split-Path -Parent $MyInvocation.MyCommand.Path }
if (-not $SourcePath) { $SourcePath = (Get-Location).Path }
if ($SourcePath -and (Test-Path $SourcePath)) {
    if ((Get-Item $SourcePath).PSIsContainer) { $source = (Resolve-Path $SourcePath).Path }
    elseif ($SourcePath -like '*.zip') {
        $tempExtract = Join-Path $env:TEMP ("ativosti-agente-" + [Guid]::NewGuid().ToString('N'))
        Expand-Archive -Path $SourcePath -DestinationPath $tempExtract -Force
        $source = $tempExtract
    }
}
if (-not $source -or -not (Test-Path (Join-Path $source $exeName))) {
    throw "Nao encontrei $exeName em '$SourcePath'. Extraia o AtivosTI-Agente.zip e rode o script de dentro da pasta."
}
$sameFolder = [IO.Path]::GetFullPath($source).TrimEnd('\') -ieq [IO.Path]::GetFullPath($InstallPath).TrimEnd('\')
Ok "Pacote: $source"

# Configuracao atual (para manter ServerUrl/Key numa atualizacao)
# Versoes ate 1.1.15 guardavam tudo no appsettings.json; agora fica no appsettings.Production.json (que vence).
$existing = Read-JsonFile $configPath
$existingLocal = Read-JsonFile $localConfigPath
$oldAgent = $null
foreach ($cfg in @($existing, $existingLocal)) {
    if (-not $cfg -or -not $cfg.Agent) { continue }
    if (-not $oldAgent) { $oldAgent = New-Object PSObject }
    foreach ($p in $cfg.Agent.PSObject.Properties) {
        $v = $p.Value
        # Valor vazio ou o endereco de exemplo do pacote nao apagam um valor real ja lido.
        if (($v -is [string]) -and ((-not $v.Trim()) -or ($v -match '(?i)ativosti\.empresa\.local'))) {
            if ($oldAgent.PSObject.Properties[$p.Name]) { continue }
        }
        Set-Prop $oldAgent $p.Name $v
    }
}
# Tira espacos e aspas coladas junto (ex.: 'nmk_...' digitado com aspas no prompt).
function Clean-Value([string]$v) { if ($null -eq $v) { return '' }; return $v.Trim().Trim([char]39, [char]34).Trim() }
# Endereco de exemplo do pacote (appsettings.json padrao) nao vale como configuracao.
function Is-Placeholder([string]$u) { return $u -match '(?i)ativosti\.empresa\.local' }
$ServerUrl = Clean-Value $ServerUrl
$Key = Clean-Value $Key
if (-not $ServerUrl -and $oldAgent) { $ServerUrl = Clean-Value ([string]$oldAgent.ServerUrl) }
if (Is-Placeholder $ServerUrl) { $ServerUrl = '' }
if (-not $Key -and $oldAgent) { $Key = Clean-Value ([string]$oldAgent.Key) }
if (-not $ServerUrl) { $ServerUrl = Clean-Value (Read-Host 'Endereco do Ativos TI (o mesmo que voce abre no navegador, ex.: http://ativosti.suaempresa.com.br)') }
if (-not $Key) { $Key = Clean-Value (Read-Host 'Chave do agente (menu Agentes > Novo agente; cole SEM aspas)') }
if (-not $ServerUrl -or -not $Key) { throw 'ServerUrl e Key sao obrigatorios.' }
if (Is-Placeholder $ServerUrl) { throw 'Informe o endereco real do Ativos TI (ativosti.empresa.local e so um exemplo).' }
if ($Key -notmatch '^nmk_[A-Za-z0-9]+$') { Warn "A chave nao parece uma chave de agente (deve comecar com nmk_ e nao ter espacos ou aspas)." }
$ServerUrl = $ServerUrl.TrimEnd('/')

# ---------------------------------------------------------------- Parar servico
$svc = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($svc -and $svc.Status -ne 'Stopped') {
    Step 'Parando o servico atual'
    Stop-Service -Name $ServiceName -Force
    $svc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
    Ok 'Parado'
}

# ---------------------------------------------------------------- Arquivos
Step "Copiando arquivos para $InstallPath"
New-Item -ItemType Directory -Path $InstallPath -Force | Out-Null
if (-not $sameFolder) {
    & robocopy $source $InstallPath /MIR /R:5 /W:2 /NFL /NDL /NJH /NJS /NP /XF appsettings.json appsettings.Production.json /XD logs | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Falha ao copiar arquivos (robocopy codigo $LASTEXITCODE)" }
    $global:LASTEXITCODE = 0
    Ok 'Arquivos copiados'
} else { Ok 'Os arquivos ja estao na pasta de instalacao' }

# ---------------------------------------------------------------- Configuracao
Step 'Gravando a configuracao'
# appsettings.json = o do pacote (padroes da versao, sem chave). A configuracao desta instalacao vai para
# appsettings.Production.json, que nenhum pacote traz e o agente le por cima.
$base = Read-JsonFile (Join-Path $source 'appsettings.json')
if (-not $base) { $base = New-Object PSObject }
if ($base.PSObject.Properties['Agent'] -and $base.Agent) {
    Set-Prop $base.Agent 'ServerUrl' ''
    Set-Prop $base.Agent 'Key' ''
}
$config = New-Object PSObject
Set-Prop $config 'Agent' (New-Object PSObject)
# Mantem ajustes que ja existiam na secao Agent instalada
if ($oldAgent) {
    foreach ($p in $oldAgent.PSObject.Properties) { Set-Prop $config.Agent $p.Name $p.Value }
}
# http:// para outro computador: a chave do agente vai aberta na rede.
try { $srvUri = [Uri]$ServerUrl } catch { $srvUri = $null }
if ($srvUri -and $srvUri.Scheme -eq 'http' -and -not $srvUri.IsLoopback -and $srvUri.Host -ne 'localhost') {
    Warn "ServerUrl usa http:// ($ServerUrl): a CHAVE DO AGENTE e os dados trafegam SEM CRIPTOGRAFIA na rede."
    Warn 'Recomendado: ativar HTTPS no IIS (install-iis.ps1 -CertificateThumbprint ...) e usar https:// aqui.'
    Warn 'Veja docs\instalacao\03-instalar-agente.md, secao "Usar HTTPS".'
}
Set-Prop $config.Agent 'ServerUrl' $ServerUrl
Set-Prop $config.Agent 'Key' $Key
if ($MaxParallelChecks -gt 0) { Set-Prop $config.Agent 'MaxParallelChecks' $MaxParallelChecks }
elseif (-not $config.Agent.PSObject.Properties['MaxParallelChecks']) { Set-Prop $config.Agent 'MaxParallelChecks' 128 }
if ($PSBoundParameters.ContainsKey('IgnoreTlsErrors')) { Set-Prop $config.Agent 'IgnoreTlsErrors' ([bool]$IgnoreTlsErrors) }
elseif (-not $config.Agent.PSObject.Properties['IgnoreTlsErrors']) { Set-Prop $config.Agent 'IgnoreTlsErrors' $false }

Write-Utf8NoBom $configPath ($base | ConvertTo-Json -Depth 10)
Write-Utf8NoBom $localConfigPath ($config | ConvertTo-Json -Depth 10)
# A chave e um segredo: so Administradores e SYSTEM (o servico roda como SYSTEM) leem os arquivos.
foreach ($f in @($configPath, $localConfigPath)) {
    & icacls $f /inheritance:r /grant:r '*S-1-5-32-544:F' '*S-1-5-18:F' /Q | Out-Null
}
Ok "ServerUrl = $ServerUrl"
Ok "Configuracao em $localConfigPath (atualizacoes nao mexem nela)"

# ---------------------------------------------------------------- Servico
Step "Servico '$DisplayName'"
$binPath = "`"$exePath`""
$svcInfo = Get-CimInstance Win32_Service -Filter "Name='$ServiceName'" -ErrorAction SilentlyContinue
if ($svcInfo -and $svcInfo.PathName -ne $binPath) {
    Info 'Caminho do executavel mudou; recriando o servico...'
    & sc.exe delete $ServiceName | Out-Null
    Start-Sleep -Seconds 2
    $svcInfo = $null
}
if (-not $svcInfo) {
    New-Service -Name $ServiceName -BinaryPathName $binPath -DisplayName $DisplayName -StartupType Automatic `
        -Description 'Ativos TI: verifica links e equipamentos (ping, TCP, SNMP) e envia o status ao servidor Ativos TI.' | Out-Null
    Ok 'Criado'
} else {
    Set-Service -Name $ServiceName -StartupType Automatic -DisplayName $DisplayName
    Ok 'Ja existia - atualizado'
}

# Recuperacao: reinicia apos 5 s, 10 s e 60 s; zera a contagem depois de 1 dia
& sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/10000/restart/60000 | Out-Null
if ($LASTEXITCODE -ne 0) { Warn 'Nao foi possivel configurar a recuperacao do servico (sc.exe failure).' }
& sc.exe failureflag $ServiceName 1 | Out-Null
$global:LASTEXITCODE = 0
Ok 'Recuperacao: reiniciar em caso de falha'

# ---------------------------------------------------------------- Iniciar
Step 'Iniciando'
Start-Service -Name $ServiceName
Start-Sleep -Seconds 5
$svc = Get-Service -Name $ServiceName
if ($svc.Status -eq 'Running') { Ok "Servico em execucao ($($svc.Status))" }
else { Warn "Status do servico: $($svc.Status). Veja o Visualizador de Eventos > Logs do Windows > Aplicativo." }

if ($tempExtract) { Remove-Item $tempExtract -Recurse -Force -ErrorAction SilentlyContinue }

Step 'Testando acesso ao servidor'
try {
    $r = Invoke-WebRequest -Uri "$ServerUrl/healthz" -UseBasicParsing -TimeoutSec 15
    Ok "$ServerUrl/healthz respondeu $($r.StatusCode)"
} catch {
    Warn "Nao consegui acessar $ServerUrl/healthz a partir desta maquina: $($_.Exception.Message)"
    Warn 'Confira o endereco, o DNS/arquivo hosts e o firewall. (Com certificado autoassinado este teste falha; use -IgnoreTlsErrors.)'
}

Write-Host ''
Write-Host 'Pronto! Em ate 1 minuto o agente deve aparecer como "online" no menu Agentes.' -ForegroundColor Green
Write-Host "Status do servico a qualquer momento:  Get-Service $ServiceName" -ForegroundColor Green
