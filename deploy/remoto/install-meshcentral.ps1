<#
.SYNOPSIS
    Instala (ou atualiza) o servico de acesso remoto do Ativos TI (MeshCentral) no servidor Windows.

.DESCRIPTION
    Rode no MESMO servidor do Ativos TI (IIS), como administrador. O script:
      1. Instala o Node.js (versao fixa, instalador oficial com conferencia SHA-256) se nao existir.
      2. Baixa o MeshCentral (versao fixa) em C:\AtivosTI\remoto.
      3. Gera o config.json: so criptografia AES-256-GCM, faixa vermelha sempre ligada, aviso de permissao,
         nome "Ativos TI - Acesso remoto" no agente dos PCs.
      4. Cria a conta interna que o Ativos TI usa (ninguem faz login nela).
      5. Registra o servico do Windows "Ativos TI - Acesso remoto (servidor)", libera a porta no firewall.
      6. Grava a secao "Remote" no appsettings.Production.json do Ativos TI e reinicia o pool do IIS.
    Rodar de novo = atualizar (mantem a chave, as contas e os computadores ja instalados).

.EXAMPLE
    .\install-meshcentral.ps1 -NomeServidor ativosti.empresa.local
    # Com o certificado HTTPS do site (sem aviso de seguranca no navegador dos tecnicos):
    .\install-meshcentral.ps1 -NomeServidor ativosti.empresa.local -CertificateThumbprint 0123ABCD...
#>
[CmdletBinding()]
param(
    # Nome que os PCs e os tecnicos usam para chegar no servidor (DNS). Padrao: nome completo do servidor.
    [string]$NomeServidor = '',
    [int]$Porta = 4430,
    # Certificado (LocalMachine\My) com chave exportavel. Vazio = o MeshCentral gera um proprio (navegador avisa).
    [string]$CertificateThumbprint = '',
    # Com ninguem logado no PC, conectar sem pedir permissao.
    [bool]$ConectarSemUsuario = $true,
    # Encerra a sessao parada depois de N minutos.
    [ValidateRange(5, 240)][int]$MinutosInatividade = 15,
    [string]$Caminho = 'C:\AtivosTI\remoto',
    # Pasta do servidor do Ativos TI (onde fica o appsettings.Production.json).
    [string]$AtivosTIPath = 'C:\AtivosTI\server',
    [string]$AppPoolName = 'AtivosTI',
    # Uso interno/testes: so gera o config.json nesta pasta e sai (nao instala nada).
    [string]$SomenteGerarConfig = ''
)

$ErrorActionPreference = 'Stop'
$MeshVersion = '1.3.2'
# O MeshCentral 1.3.2 exige Node >= 22.21.1. Node mais antigo ja instalado e atualizado por cima (mesmo MSI).
$NodeVersion = '22.23.5'
$ServiceUser = 'ativosti-svc'
$ServiceDisplay = 'Ativos TI - Acesso remoto (servidor)'
$Ciphers = 'TLS_AES_256_GCM_SHA384:ECDHE-ECDSA-AES256-GCM-SHA384:ECDHE-RSA-AES256-GCM-SHA384'

function Info($m) { Write-Host "  $m" }
function Step($m) { Write-Host ""; Write-Host "==> $m" -ForegroundColor Cyan }
function Warn($m) { Write-Host "  AVISO: $m" -ForegroundColor Yellow }
function Write-Utf8NoBom([string]$path, [string]$content) { [IO.File]::WriteAllText($path, $content, (New-Object Text.UTF8Encoding($false))) }
function New-HexKey([int]$bytes) {
    $b = New-Object byte[] $bytes
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
    return (($b | ForEach-Object { $_.ToString('x2') }) -join '')
}

# Textos com acento montados por codigo (este arquivo e so ASCII).
$a = [char]0x00E1
$TxtBarra = "Sua tela est${a} sendo acessada por {0}"
$TxtPedido = "{0} quer acessar este computador para suporte. Permitir?"

function Build-MeshConfig([string]$nome, [int]$porta, [string]$chave, [bool]$semUsuario, [int]$minutos) {
    $config = [ordered]@{
        '__comment__' = 'Gerado pelo install-meshcentral.ps1 do Ativos TI. Rode o script de novo em vez de editar.'
        settings = [ordered]@{
            cert = $nome
            port = $porta
            redirPort = 0
            mpsPort = 0
            tlsCiphers = $Ciphers
            allowLoginToken = $true
            loginCookieEncryptionKey = $chave
            webRTC = $false
            allowFraming = $false
            selfUpdate = $false
            cookieIpCheck = $false
        }
        domains = [ordered]@{
            '' = [ordered]@{
                title = 'Ativos TI'
                title2 = 'Acesso remoto'
                newAccounts = $false
                userSessionIdleTimeout = $minutos
                userConsentFlags = [ordered]@{ desktopnotify = $true; desktopprivacybar = $true }
                desktopPrivacyBarText = $TxtBarra
                consentMessages = [ordered]@{
                    title = 'Ativos TI - Acesso remoto'
                    desktop = $TxtPedido
                    consentTimeout = 30
                    autoAcceptOnTimeout = $false
                    autoAcceptIfNoUser = $semUsuario
                    oldStyle = $false
                }
                agentCustomization = [ordered]@{
                    displayName = 'Ativos TI - Acesso remoto'
                    description = 'Agente de acesso remoto do Ativos TI (suporte de TI).'
                    companyName = 'Ativos TI'
                    serviceName = 'AtivosTIRemoto'
                    fileName = 'AtivosTI-AcessoRemoto'
                }
            }
        }
    }
    return ($config | ConvertTo-Json -Depth 10)
}

# ---------------------------------------------------------------- modo de teste
if ($SomenteGerarConfig) {
    if (-not $NomeServidor) { $NomeServidor = 'localhost' }
    New-Item -ItemType Directory -Force -Path $SomenteGerarConfig | Out-Null
    $out = Join-Path $SomenteGerarConfig 'config.json'
    $chave = $null
    if (Test-Path $out) { try { $chave = (Get-Content $out -Raw | ConvertFrom-Json).settings.loginCookieEncryptionKey } catch { } }
    if (-not $chave) { $chave = New-HexKey 80 }
    Write-Utf8NoBom $out (Build-MeshConfig $NomeServidor $Porta $chave $ConectarSemUsuario $MinutosInatividade)
    Write-Host $out
    return
}

# ---------------------------------------------------------------- instalacao
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Rode este script como administrador.' }
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

if (-not $NomeServidor) {
    $cs = Get-CimInstance Win32_ComputerSystem
    $NomeServidor = if ($cs.PartOfDomain) { "$($env:COMPUTERNAME).$($cs.Domain)".ToLower() } else { $env:COMPUTERNAME.ToLower() }
}
# Sem ponto no nome (ex.: SRVATIVOS) o MeshCentral entra em "modo so rede local": o agente procura o
# servidor por multicast e os PCs de outras redes/filiais nunca conectam. Exige nome completo ou IP.
if ($NomeServidor.IndexOf('.') -lt 0) {
    throw "Use o nome completo do servidor (ex.: $($NomeServidor.ToLower()).empresa.local) ou o IP em -NomeServidor. Sem ponto no nome os PCs de outras redes nao conseguem conectar."
}
$PublicUrl = "https://${NomeServidor}:$Porta"
$dataDir = Join-Path $Caminho 'meshcentral-data'
$configFile = Join-Path $dataDir 'config.json'

Step 'Parando o servico (se existir)'
$svc = Get-Service | Where-Object { $_.Name -like 'meshcentral*' } | Select-Object -First 1
if ($svc -and $svc.Status -eq 'Running') { Stop-Service $svc.Name -Force; Info "Parado: $($svc.Name)" }

Step "Node.js $NodeVersion"
$nodeExe = Join-Path $env:ProgramFiles 'nodejs\node.exe'
$nodeAtual = $null
if (Test-Path $nodeExe) {
    try { $nodeAtual = [version](((& $nodeExe --version) -replace '^v', '').Trim()) } catch { $nodeAtual = $null }
}
if ($nodeAtual -and $nodeAtual -ge [version]$NodeVersion) {
    Info "Ja instalado: v$nodeAtual"
} else {
    if ($nodeAtual) { Info "Versao instalada (v$nodeAtual) e antiga para o MeshCentral: atualizando para v$NodeVersion." }
    $msi = Join-Path $env:TEMP "node-v$NodeVersion-x64.msi"
    $base = "https://nodejs.org/dist/v$NodeVersion"
    Info "Baixando $base/node-v$NodeVersion-x64.msi"
    Invoke-WebRequest "$base/node-v$NodeVersion-x64.msi" -OutFile $msi -UseBasicParsing
    $sums = (Invoke-WebRequest "$base/SHASUMS256.txt" -UseBasicParsing).Content
    $expected = ($sums -split "`n" | Where-Object { $_ -match "node-v$NodeVersion-x64\.msi$" }) -replace '\s+.*$', ''
    $actual = (Get-FileHash $msi -Algorithm SHA256).Hash.ToLower()
    if (-not $expected -or $actual -ne $expected.Trim().ToLower()) { throw 'Instalador do Node.js com SHA-256 diferente do publicado. Abortado.' }
    $p = Start-Process msiexec.exe -ArgumentList "/i `"$msi`" /qn /norestart" -Wait -PassThru
    if ($p.ExitCode -ne 0 -and $p.ExitCode -ne 3010) { throw "Falha ao instalar o Node.js (codigo $($p.ExitCode))." }
    Remove-Item $msi -Force
}
$npm = Join-Path $env:ProgramFiles 'nodejs\npm.cmd'
# O MeshCentral chama 'node' pelo nome ao criar o servico: garante a pasta do Node no PATH desta janela
# (um PowerShell aberto antes da instalacao do Node nao enxerga o PATH novo).
$nodeDir = Split-Path $nodeExe -Parent
if (-not (($env:Path -split ';') -contains $nodeDir)) { $env:Path = "$nodeDir;$env:Path" }

Step "MeshCentral $MeshVersion em $Caminho"
New-Item -ItemType Directory -Force -Path $Caminho, $dataDir | Out-Null
Push-Location $Caminho
try {
    & $npm install --no-audit --no-fund --save-exact "meshcentral@$MeshVersion" 'node-windows@0.1.14' 'loadavg-windows@1.1.1' | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'npm install falhou.' }
} finally { Pop-Location }

Step 'Configuracao (config.json)'
$chave = $null
if (Test-Path $configFile) { try { $chave = (Get-Content $configFile -Raw | ConvertFrom-Json).settings.loginCookieEncryptionKey } catch { } }
if (-not $chave -or $chave.Length -ne 160) { $chave = New-HexKey 80; Info 'Chave nova gerada.' } else { Info 'Chave existente mantida.' }
Write-Utf8NoBom $configFile (Build-MeshConfig $NomeServidor $Porta $chave $ConectarSemUsuario $MinutosInatividade)
# So administradores e o servico leem a pasta de dados (tem a chave).
& icacls $dataDir /inheritance:r /grant:r 'SYSTEM:(OI)(CI)F' 'Administrators:(OI)(CI)F' | Out-Null

if ($CertificateThumbprint) {
    Step 'Certificado HTTPS'
    try {
        $cert = Get-Item "Cert:\LocalMachine\My\$($CertificateThumbprint -replace '\s','')"
        $rsa = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert)
        if (-not ($rsa -is [Security.Cryptography.RSACng])) { throw 'a chave nao e CNG/RSA' }
        $pk = $rsa.Key.Export([Security.Cryptography.CngKeyBlobFormat]::Pkcs8PrivateBlob)
        $pem = "-----BEGIN PRIVATE KEY-----`n" + [Convert]::ToBase64String($pk, 'InsertLineBreaks') + "`n-----END PRIVATE KEY-----`n"
        $crt = "-----BEGIN CERTIFICATE-----`n" + [Convert]::ToBase64String($cert.RawData, 'InsertLineBreaks') + "`n-----END CERTIFICATE-----`n"
        Write-Utf8NoBom (Join-Path $dataDir 'webserver-cert-private.key') $pem
        Write-Utf8NoBom (Join-Path $dataDir 'webserver-cert-public.crt') $crt
        Info "Certificado '$($cert.Subject)' copiado."
    } catch {
        Warn "Nao foi possivel usar o certificado ($($_.Exception.Message)). A chave precisa ser exportavel. Seguindo com certificado proprio do MeshCentral."
    }
}

Step 'Conta interna do Ativos TI'
Push-Location $Caminho
try {
    $senha = New-HexKey 24
    & $nodeExe node_modules\meshcentral --createaccount $ServiceUser --pass $senha --name 'Ativos TI (interno)' 2>&1 | Out-Null
    & $nodeExe node_modules\meshcentral --adminaccount $ServiceUser 2>&1 | Out-Null
    Info "Conta '$ServiceUser' pronta (senha aleatoria descartada: o Ativos TI entra por chave)."
} finally { Pop-Location }

Step "Servico '$ServiceDisplay'"
$svc = Get-Service | Where-Object { $_.Name -like 'meshcentral*' } | Select-Object -First 1
if (-not $svc) {
    Push-Location $Caminho
    try { & $nodeExe node_modules\meshcentral --install 2>&1 | Out-Host } finally { Pop-Location }
    Start-Sleep -Seconds 5
    $svc = Get-Service | Where-Object { $_.Name -like 'meshcentral*' } | Select-Object -First 1
    if (-not $svc) { throw 'O servico do MeshCentral nao foi criado.' }
}
& sc.exe config $svc.Name DisplayName= "$ServiceDisplay" start= auto | Out-Null
& sc.exe failure $svc.Name reset= 86400 actions= restart/60000/restart/60000/restart/60000 | Out-Null
Start-Service $svc.Name
Info "Servico $($svc.Name) iniciado."

Step "Firewall (TCP $Porta)"
if (-not (Get-NetFirewallRule -DisplayName 'Ativos TI - Acesso remoto' -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule -DisplayName 'Ativos TI - Acesso remoto' -Direction Inbound -Protocol TCP -LocalPort $Porta -Action Allow | Out-Null
}

Step 'Aguardando o servico responder'
$ok = $false
for ($i = 0; $i -lt 60 -and -not $ok; $i++) {
    try {
        $tcp = New-Object Net.Sockets.TcpClient
        $tcp.Connect('127.0.0.1', $Porta); $tcp.Close(); $ok = $true
    } catch { Start-Sleep -Seconds 2 }
}
if (-not $ok) { Warn "O servico ainda nao responde na porta $Porta. Veja $Caminho\meshcentral-data\mesherrors.txt." } else { Info 'Respondendo.' }

Step 'Ligando o acesso remoto no Ativos TI'
$appSettings = Join-Path $AtivosTIPath 'appsettings.Production.json'
if (-not (Test-Path $appSettings)) {
    Warn "Nao achei $appSettings. Instale o servidor (install-iis.ps1) e rode este script de novo."
} else {
    $cur = Get-Content $appSettings -Raw | ConvertFrom-Json
    $remote = [pscustomobject]@{ Enabled = $true; PublicUrl = $PublicUrl; InternalUrl = "wss://127.0.0.1:$Porta"; LoginKeyHex = $chave; ServiceUser = $ServiceUser }
    if ($cur.PSObject.Properties['Remote']) { $cur.Remote = $remote } else { $cur | Add-Member -NotePropertyName Remote -NotePropertyValue $remote }
    Write-Utf8NoBom $appSettings ($cur | ConvertTo-Json -Depth 10)
    try { Import-Module WebAdministration -ErrorAction Stop; Restart-WebAppPool -Name $AppPoolName; Info "Pool '$AppPoolName' reiniciado." }
    catch { Warn "Reinicie o pool '$AppPoolName' do IIS para ativar o acesso remoto." }
}

Write-Host ""
Write-Host "Pronto. Endereco do acesso remoto: $PublicUrl" -ForegroundColor Green
Write-Host "  - No Ativos TI: Configuracoes > Acesso remoto > Gerar chave, e use o comando da GPO mostrado la."
Write-Host "  - Libere a porta $Porta deste servidor para os computadores e para os tecnicos."
if (-not $CertificateThumbprint) { Write-Host "  - Sem -CertificateThumbprint o navegador mostra um aviso de seguranca na primeira conexao de cada tecnico." }
