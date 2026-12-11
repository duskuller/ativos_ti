<#
.SYNOPSIS
    Instala (ou atualiza) o Ativos TI no IIS de um Windows Server.

.DESCRIPTION
    Rode no Windows PowerShell COMO ADMINISTRADOR. O script pode ser executado
    varias vezes (idempotente): na primeira vez instala tudo; nas proximas,
    atualiza os arquivos e mantem a configuracao (appsettings.Production.json).

    O que ele faz:
      1. Instala os recursos do IIS: Servidor Web, Protocolo WebSocket,
         Inicializacao de Aplicativos e Console de Gerenciamento.
      2. Verifica se o "ASP.NET Core 10 Hosting Bundle" esta instalado.
      3. Copia os arquivos do pacote para C:\AtivosTI\server (usa app_offline.htm
         para o IIS soltar os arquivos durante a atualizacao).
      4. Cria/ajusta o pool de aplicativos "AtivosTI" (Sem Codigo Gerenciado,
         AlwaysRunning, sem tempo limite de ociosidade).
      5. Cria/ajusta o site "AtivosTI" com a porta/nome informados.
      6. Da permissao de leitura para a identidade do pool.
      7. Cria o appsettings.Production.json (banco, admin, URL publica, seguranca) se nao existir.
         O e-mail (SMTP), Teams e Telegram sao configurados depois, na tela do Ativos TI.
      8. Libera a porta no Firewall do Windows e testa /healthz.

.EXAMPLE
    # Primeira instalacao (rodar dentro da pasta onde o AtivosTI-Servidor.zip foi extraido).
    # As senhas (banco e primeiro admin) sao PERGUNTADAS pelo script, sem aparecer na tela nem no historico.
    .\install-iis.ps1 -HostName ativosti.empresa.local -AdminEmail ti@empresa.com.br -TenantName 'Minha Empresa'

.EXAMPLE
    # Sem perguntas (automacao): senhas por variaveis de ambiente, NUNCA na linha de comando
    # (-DbPassword/-AdminPassword ainda funcionam, mas ficam no historico do PowerShell).
    $env:ATIVOSTI_DB_PASSWORD = '...'; $env:ATIVOSTI_ADMIN_PASSWORD = '...'
    .\install-iis.ps1 -Port 8080 -AdminEmail ti@empresa.com.br

.EXAMPLE
    # HTTPS + chaves de criptografia protegidas por certificado (certificado ja instalado em Computador Local > Pessoal)
    .\install-iis.ps1 -HostName ativosti.empresa.local -CertificateThumbprint 'AB12...' -KeyCertificateThumbprint 'AB12...'

.EXAMPLE
    # Atualizar para uma nova versao (a configuracao existente e mantida)
    .\install-iis.ps1 -PackagePath C:\Temp\AtivosTI-Servidor.zip
#>
#Requires -RunAsAdministrator
[CmdletBinding()]
param(
    # Pasta ou .zip com os arquivos publicados do servidor. Padrao: a pasta deste script.
    [string]$PackagePath = $PSScriptRoot,
    [string]$InstallPath = 'C:\AtivosTI\server',
    [string]$SiteName = 'AtivosTI',
    [string]$AppPoolName = 'AtivosTI',

    # Ligacao (binding) HTTP do site
    [int]$Port = 80,
    [string]$HostName = '',

    # Opcional: impressao digital (thumbprint) de um certificado ja instalado em
    # "Computador Local > Pessoal" para criar tambem a ligacao HTTPS.
    [string]$CertificateThumbprint = '',
    [int]$HttpsPort = 443,

    # Opcional: certificado (thumbprint, em "Computador Local > Pessoal", com chave privada) que criptografa as
    # chaves de criptografia guardadas no banco (Security:KeyProtectionCertificateThumbprint). Assim um backup do
    # banco sozinho nao abre a senha do SMTP nem os tokens. Pode ser o mesmo certificado do HTTPS.
    [string]$KeyCertificateThumbprint = '',

    # URL que os usuarios digitam no navegador (usada no link da TV). Padrao: montada a partir do nome/porta.
    [string]$PublicUrl = '',

    # Banco de dados PostgreSQL
    [string]$DbHost = 'localhost',
    [int]$DbPort = 5432,
    [string]$DbName = 'ativosti',
    [string]$DbUser = 'ativosti',
    [string]$DbPassword = '',

    # Primeiro administrador (criado so se o banco ainda nao tiver usuarios)
    [string]$AdminEmail = '',
    [string]$AdminPassword = '',
    [string]$TenantName = 'Minha Empresa',

    # Para o "Default Web Site" se ele estiver usando a mesma porta/nome
    [switch]$StopDefaultWebSite,
    # Nao tenta instalar recursos do IIS
    [switch]$SkipFeatures,

    # Instala/atualiza junto o acesso remoto (MeshCentral, pasta remoto\ do pacote). So precisa na 1a vez:
    # depois de instalado, cada atualizacao do Ativos TI atualiza o acesso remoto tambem.
    [switch]$AcessoRemoto,
    # Nome (com ponto) que os PCs usam para chegar no acesso remoto. Padrao: o nome do site (ex.: ativosti.empresa.com.br).
    [string]$NomeAcessoRemoto = '',
    [string]$CaminhoAcessoRemoto = 'C:\AtivosTI\remoto'
)

$ErrorActionPreference = 'Stop'

function Step([string]$msg) { Write-Host "`n==> $msg" -ForegroundColor Cyan }
function Ok([string]$msg) { Write-Host "    [OK] $msg" -ForegroundColor Green }
function Info([string]$msg) { Write-Host "    $msg" }
function Warn([string]$msg) { Write-Host "    [ATENCAO] $msg" -ForegroundColor Yellow }
# Versao do Ativos TI de um AtivosTI.Server.dll (ex.: 1.1.6), ou $null se nao existir.
function Get-AtivosTIVersion([string]$dll) {
    if (-not (Test-Path $dll)) { return $null }
    $v = (Get-Item $dll).VersionInfo.ProductVersion
    if (-not $v) { $v = (Get-Item $dll).VersionInfo.FileVersion }
    return ($v -split '\+')[0]
}
$semAtualizar = $false

function Read-Secret([string]$prompt) {
    $secure = Read-Host -Prompt $prompt -AsSecureString
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
}

# Coloca o valor entre aspas se tiver caracteres especiais (regra de connection string).
function Format-ConnValue([string]$value) {
    if ($value -match '[;''"=\s]') { return '"' + $value.Replace('"', '""') + '"' }
    return $value
}

function Write-Utf8NoBom([string]$path, [string]$content) {
    [IO.File]::WriteAllText($path, $content, (New-Object Text.UTF8Encoding($false)))
}

# GET simples que permite definir o cabecalho Host (Invoke-WebRequest do PS 5.1 nao permite).
function Test-Url([string]$url, [string]$hostHeader) {
    try {
        $req = [Net.HttpWebRequest]::Create($url)
        $req.Timeout = 15000
        if ($hostHeader) { $req.Host = $hostHeader }
        $resp = $req.GetResponse()
        $code = [int]$resp.StatusCode
        $resp.Close()
        return $code
    } catch {
        $ex = $_.Exception
        while ($ex -and -not ($ex -is [Net.WebException])) { $ex = $ex.InnerException }
        if ($ex -and $ex.Response) { return [int]$ex.Response.StatusCode }
        return 0
    }
}

# ---------------------------------------------------------------- 1. IIS
Step 'Recursos do IIS'
if ($SkipFeatures) {
    Info 'Pulado (-SkipFeatures).'
} elseif (Get-Command Install-WindowsFeature -ErrorAction SilentlyContinue) {
    # Windows Server
    $features = 'Web-Server', 'Web-WebSockets', 'Web-AppInit', 'Web-Mgmt-Console'
    foreach ($f in $features) {
        $state = Get-WindowsFeature -Name $f
        if ($state.Installed) { Ok "$f ja instalado" }
        else {
            Info "Instalando $f ..."
            $r = Install-WindowsFeature -Name $f
            if (-not $r.Success) { throw "Nao foi possivel instalar o recurso $f" }
            if ($r.RestartNeeded -eq 'Yes') { Warn 'O Windows pede reinicializacao. Reinicie e rode o script de novo.' }
            Ok "$f instalado"
        }
    }
} else {
    # Windows 10/11 (testes)
    $features = 'IIS-WebServerRole', 'IIS-WebServer', 'IIS-WebSockets', 'IIS-ApplicationInit', 'IIS-ManagementConsole'
    foreach ($f in $features) {
        $state = Get-WindowsOptionalFeature -Online -FeatureName $f
        if ($state.State -eq 'Enabled') { Ok "$f ja habilitado" }
        else {
            Info "Habilitando $f ..."
            Enable-WindowsOptionalFeature -Online -FeatureName $f -All -NoRestart | Out-Null
            Ok "$f habilitado"
        }
    }
}

# ---------------------------------------------------------------- 2. Hosting Bundle
Step 'ASP.NET Core 10 Hosting Bundle'
$ancm = Join-Path $env:ProgramFiles 'IIS\Asp.Net Core Module\V2\aspnetcorev2.dll'
$aspnetDir = Join-Path $env:ProgramFiles 'dotnet\shared\Microsoft.AspNetCore.App'
$hasRuntime = (Test-Path $aspnetDir) -and @(Get-ChildItem $aspnetDir -Directory -Filter '10.*' -ErrorAction SilentlyContinue).Count -gt 0
$hasAncm = Test-Path $ancm
if ($hasRuntime -and $hasAncm) {
    Ok 'Hosting Bundle encontrado'
} else {
    if (-not $hasRuntime) { Warn 'Runtime do ASP.NET Core 10 nao encontrado.' }
    if (-not $hasAncm) { Warn 'Modulo do ASP.NET Core para o IIS (ANCM V2) nao encontrado.' }
    Write-Host ''
    Write-Host '    Instale o "Hosting Bundle" do ASP.NET Core 10:' -ForegroundColor Yellow
    Write-Host '      1. Abra https://dotnet.microsoft.com/download/dotnet/10.0' -ForegroundColor Yellow
    Write-Host '      2. Na coluna "ASP.NET Core Runtime", em Windows, clique em "Hosting Bundle".' -ForegroundColor Yellow
    Write-Host '      3. Execute o instalador e depois rode este script de novo.' -ForegroundColor Yellow
    Write-Host '    (Se o Hosting Bundle ja estava instalado ANTES do IIS, execute o instalador de novo e escolha "Reparar".)' -ForegroundColor Yellow
    exit 1
}

Import-Module WebAdministration

# ---------------------------------------------------------------- 3. Arquivos
Step "Arquivos em $InstallPath"
New-Item -ItemType Directory -Path $InstallPath -Force | Out-Null
$logsPath = Join-Path $InstallPath 'logs'
New-Item -ItemType Directory -Path $logsPath -Force | Out-Null

# Em alguns Windows PowerShell 5.1 o $PSScriptRoot chega vazio no valor padrao do parametro.
if (-not $PackagePath) { $PackagePath = $PSScriptRoot }
if (-not $PackagePath -and $MyInvocation.MyCommand.Path) { $PackagePath = Split-Path -Parent $MyInvocation.MyCommand.Path }
if (-not $PackagePath) { $PackagePath = (Get-Location).Path }

$source = $null
$tempExtract = $null
if ($PackagePath -and (Test-Path $PackagePath)) {
    if ((Get-Item $PackagePath).PSIsContainer) {
        $source = (Resolve-Path $PackagePath).Path
    } elseif ($PackagePath -like '*.zip') {
        $tempExtract = Join-Path $env:TEMP ("ativosti-" + [Guid]::NewGuid().ToString('N'))
        Info "Extraindo $PackagePath ..."
        Expand-Archive -Path $PackagePath -DestinationPath $tempExtract -Force
        $source = $tempExtract
    }
}

$fullInstall = [IO.Path]::GetFullPath($InstallPath).TrimEnd('\')
if (-not $source -or -not (Test-Path (Join-Path $source 'AtivosTI.Server.dll'))) {
    if (Test-Path (Join-Path $InstallPath 'AtivosTI.Server.dll')) {
        Warn "Pacote nao encontrado em '$PackagePath' (falta AtivosTI.Server.dll). Os arquivos NAO serao atualizados."
        $semAtualizar = $true
        $source = $null
    } else {
        throw "Nao encontrei AtivosTI.Server.dll em '$PackagePath'. Extraia o AtivosTI-Servidor.zip e rode o script de dentro da pasta, ou use -PackagePath."
    }
} elseif ([IO.Path]::GetFullPath($source).TrimEnd('\') -ieq $fullInstall) {
    Warn "Voce rodou o script de dentro de '$InstallPath' (a copia ja instalada): os arquivos NAO serao atualizados."
    Warn 'Para atualizar: extraia o AtivosTI-Servidor.zip NOVO em outra pasta (ex.: C:\Temp\AtivosTI-Servidor-novo) e rode o install-iis.ps1 de la.'
    $semAtualizar = $true
    $source = $null
}

$versaoAnterior = Get-AtivosTIVersion (Join-Path $InstallPath 'AtivosTI.Server.dll')
if ($source) {
    Info "Versao do pacote: $(Get-AtivosTIVersion (Join-Path $source 'AtivosTI.Server.dll')) | instalada antes: $(if ($versaoAnterior) { $versaoAnterior } else { 'nenhuma' })"
    # app_offline.htm faz o IIS parar o app e soltar os arquivos
    $offline = Join-Path $InstallPath 'app_offline.htm'
    Write-Utf8NoBom $offline '<html><body style="font-family:sans-serif;background:#111;color:#eee"><h2>Ativos TI em atualizacao. Volta em instantes...</h2></body></html>'
    Start-Sleep -Seconds 3
    Info 'Copiando arquivos (appsettings.Production.json, licenca.key e a pasta logs sao mantidos)...'
    & robocopy $source $InstallPath /MIR /R:3 /W:2 /NFL /NDL /NJH /NJS /NP /XF appsettings.Production.json app_offline.htm licenca.key /XD logs | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Falha ao copiar arquivos (robocopy codigo $LASTEXITCODE)" }
    $global:LASTEXITCODE = 0
    Ok 'Arquivos copiados'
}
if ($tempExtract) { Remove-Item $tempExtract -Recurse -Force -ErrorAction SilentlyContinue }

# ---------------------------------------------------------------- 4. Pool de aplicativos
Step "Pool de aplicativos '$AppPoolName'"
$poolPath = "IIS:\AppPools\$AppPoolName"
if (-not (Test-Path $poolPath)) {
    New-WebAppPool -Name $AppPoolName | Out-Null
    Ok 'Criado'
}
Set-ItemProperty $poolPath -Name managedRuntimeVersion -Value ''                  # Sem Codigo Gerenciado
Set-ItemProperty $poolPath -Name startMode -Value 'AlwaysRunning'
Set-ItemProperty $poolPath -Name processModel.identityType -Value 'ApplicationPoolIdentity'
Set-ItemProperty $poolPath -Name processModel.idleTimeout -Value ([TimeSpan]::Zero)
Set-ItemProperty $poolPath -Name processModel.loadUserProfile -Value $true
Set-ItemProperty $poolPath -Name recycling.periodicRestart.time -Value ([TimeSpan]::Zero)
Ok 'Sem Codigo Gerenciado, AlwaysRunning, ociosidade 0, sem reciclagem periodica'

# ---------------------------------------------------------------- 5. Permissoes
Step 'Permissoes da pasta'
$identity = "IIS AppPool\$AppPoolName"
& icacls $InstallPath /grant "${identity}:(OI)(CI)RX" /Q | Out-Null
if ($LASTEXITCODE -ne 0) { throw "icacls falhou ao dar leitura para $identity" }
& icacls $logsPath /grant "${identity}:(OI)(CI)M" /Q | Out-Null
if ($LASTEXITCODE -ne 0) { throw "icacls falhou ao dar escrita em logs para $identity" }
Ok "${identity}: leitura em $InstallPath, escrita em $logsPath"

# ---------------------------------------------------------------- 6. Configuracao
Step 'Configuracao (appsettings.Production.json)'
if (-not $PublicUrl) {
    $useHttps = [bool]$CertificateThumbprint
    $scheme = if ($useHttps) { 'https' } else { 'http' }
    $name = if ($HostName) { $HostName } else { $env:COMPUTERNAME.ToLowerInvariant() }
    $p = if ($useHttps) { $HttpsPort } else { $Port }
    $defaultPort = ($useHttps -and $p -eq 443) -or (-not $useHttps -and $p -eq 80)
    $PublicUrl = if ($defaultPort) { "${scheme}://$name" } else { "${scheme}://${name}:$p" }
}

$configFile = Join-Path $InstallPath 'appsettings.Production.json'
if (Test-Path $configFile) {
    Ok 'Ja existe - mantido sem alteracoes (edite o arquivo para mudar a senha do banco, a URL publica etc.)'
    try {
        $current = Get-Content $configFile -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($current.Demo -and $current.Demo.Enabled) { Warn 'Demo:Enabled esta true no appsettings.Production.json. Em producao deixe false!' }
        # Ativando HTTPS numa instalacao existente (com -HostName ou -PublicUrl): troca a URL publica (link da TV e dos
        # avisos) de http:// para https:// para nao precisar editar o arquivo a mao.
        $askedUrl = $PSBoundParameters.ContainsKey('PublicUrl') -or ($CertificateThumbprint -and $HostName)
        if ($askedUrl -and $current.App -and $current.App.PublicUrl -ne $PublicUrl -and $PublicUrl -like 'https://*') {
            $current.App.PublicUrl = $PublicUrl
            Write-Utf8NoBom $configFile ($current | ConvertTo-Json -Depth 10)
            Ok "App:PublicUrl atualizado para $PublicUrl"
        }
    } catch { Warn "Nao consegui ler $configFile ($($_.Exception.Message)). Confira se o JSON esta valido." }
} else {
    # Senhas: parametro (desaconselhado: fica no historico) > variavel de ambiente > pergunta sem eco.
    if (-not $DbPassword) { $DbPassword = $env:ATIVOSTI_DB_PASSWORD }
    if (-not $DbPassword) { $DbPassword = Read-Secret "Senha do usuario '$DbUser' do PostgreSQL" }
    if (-not $AdminEmail) { $AdminEmail = Read-Host 'E-mail do primeiro administrador do Ativos TI' }
    if (-not $AdminPassword) { $AdminPassword = $env:ATIVOSTI_ADMIN_PASSWORD }
    if (-not $AdminPassword) { $AdminPassword = Read-Secret 'Senha do primeiro administrador do Ativos TI' }

    $conn = "Host=$DbHost;Port=$DbPort;Database=$DbName;Username=$DbUser;Password=$(Format-ConnValue $DbPassword)"
    # O e-mail (SMTP), Teams e Telegram sao configurados na tela (Configuracoes -> E-mail / Avisos).
    # Os demais valores (Monitoring, Notifications, Smtp padrao) vem do appsettings.json do pacote.
    $config = [ordered]@{
        ConnectionStrings = [ordered]@{ Default = $conn }
        # Primeiro administrador: so e usado se o banco nao tiver usuarios. Ele troca a senha no 1o login.
        Admin = [ordered]@{ Email = $AdminEmail; Password = $AdminPassword; TenantName = $TenantName; RequirePasswordChange = $true }
        App = [ordered]@{ PublicUrl = $PublicUrl }
        Security = [ordered]@{
            # Na empresa o servidor pode chamar enderecos internos (ex.: Zabbix em 10.x).
            AllowPrivateOutbound = $true
            TeamsAllowedHosts = 'logic.azure.com,logic.azure.us,powerplatform.com'
            # IIS em processo nao precisa de proxy confiavel.
            TrustedProxies = ''
            Hsts = $true
            # Certificado que protege as chaves de criptografia no banco (vazio = sem; recomendado preencher).
            KeyProtectionCertificateThumbprint = $KeyCertificateThumbprint
        }
        Demo = [ordered]@{ Enabled = $false }
    }
    Write-Utf8NoBom $configFile ($config | ConvertTo-Json -Depth 5)
    # Arquivo com senhas: so Administradores, SYSTEM e o pool podem ler
    # (SIDs: S-1-5-32-544 = Administradores, S-1-5-18 = SYSTEM; funciona em Windows em portugues)
    & icacls $configFile /inheritance:r /grant:r '*S-1-5-32-544:F' '*S-1-5-18:F' "${identity}:R" /Q | Out-Null
    Ok "Criado com URL publica $PublicUrl"
}

# Certificado das chaves de criptografia: grava no appsettings (tambem numa atualizacao) e da leitura da
# chave privada ao pool do IIS.
if ($KeyCertificateThumbprint) {
    $KeyCertificateThumbprint = ($KeyCertificateThumbprint -replace '[^0-9A-Fa-f]', '').ToUpperInvariant()
    $kc = Get-Item "Cert:\LocalMachine\My\$KeyCertificateThumbprint" -ErrorAction SilentlyContinue
    if (-not $kc) { throw "Certificado $KeyCertificateThumbprint nao encontrado em Computador Local > Pessoal." }
    if (-not $kc.HasPrivateKey) { throw "O certificado $KeyCertificateThumbprint nao tem chave privada." }
    try {
        $rsa = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($kc)
        $keyName = if ($rsa -is [System.Security.Cryptography.RSACng]) { $rsa.Key.UniqueName } else { $rsa.CspKeyContainerInfo.UniqueKeyContainerName }
        $keyFile = @("$env:ProgramData\Microsoft\Crypto\Keys\$keyName", "$env:ProgramData\Microsoft\Crypto\RSA\MachineKeys\$keyName") |
            Where-Object { Test-Path $_ } | Select-Object -First 1
        if (-not $keyFile) { throw 'arquivo da chave privada nao encontrado' }
        & icacls $keyFile /grant "${identity}:R" /Q | Out-Null
        Ok "Pool '$AppPoolName' pode ler a chave privada do certificado $KeyCertificateThumbprint"
    } catch {
        Warn "Nao consegui dar acesso a chave privada automaticamente ($($_.Exception.Message))."
        Warn "Faca a mao: certlm.msc > Pessoal > Certificados > (certificado) > Todas as Tarefas > Gerenciar Chaves Privadas > adicionar '$identity' com Leitura."
    }
    $cur = Get-Content $configFile -Raw -Encoding UTF8 | ConvertFrom-Json
    if (-not $cur.PSObject.Properties['Security']) { $cur | Add-Member -NotePropertyName Security -NotePropertyValue ([pscustomobject]@{}) }
    if ($cur.Security.PSObject.Properties['KeyProtectionCertificateThumbprint']) { $cur.Security.KeyProtectionCertificateThumbprint = $KeyCertificateThumbprint }
    else { $cur.Security | Add-Member -NotePropertyName KeyProtectionCertificateThumbprint -NotePropertyValue $KeyCertificateThumbprint }
    Write-Utf8NoBom $configFile ($cur | ConvertTo-Json -Depth 10)
    Ok 'Security:KeyProtectionCertificateThumbprint gravado no appsettings.Production.json'
}

# ---------------------------------------------------------------- 7. Site
Step "Site '$SiteName'"
# Atualizacao sem -Port/-HostName: mantem a ligacao que o site ja tem (ex.: o nome ativosti.empresa.local
# usado na 1a instalacao). Sem isso o teste do /healthz ia para localhost:80 e caia no 'Default Web Site' (404).
if ((Test-Path "IIS:\Sites\$SiteName") -and -not $PSBoundParameters.ContainsKey('Port') -and -not $PSBoundParameters.ContainsKey('HostName')) {
    $existing = @(Get-WebBinding -Name $SiteName -Protocol http) | Select-Object -First 1
    if ($existing) {
        $parts = $existing.bindingInformation -split ':'
        $Port = [int]$parts[1]; $HostName = $parts[2]
        Ok "Mantendo a ligacao atual do site: $($existing.bindingInformation)"
    }
}
$bindingInfo = "*:${Port}:$HostName"

# Outro site usando a mesma ligacao?
$conflicts = @(Get-WebBinding -Protocol http | Where-Object {
    $_.bindingInformation -eq $bindingInfo -and $_.ItemXPath -notmatch "@name='$([Regex]::Escape($SiteName))'"
})
foreach ($c in $conflicts) {
    $otherName = if ($c.ItemXPath -match "@name='([^']+)'") { $Matches[1] } else { '?' }
    if ($otherName -eq 'Default Web Site' -and $StopDefaultWebSite) {
        Stop-Website -Name 'Default Web Site' -ErrorAction SilentlyContinue
        Set-ItemProperty 'IIS:\Sites\Default Web Site' -Name serverAutoStart -Value $false
        Ok "Site 'Default Web Site' parado (usava a mesma porta)"
    } else {
        Warn "O site '$otherName' ja usa a ligacao $bindingInfo. Use outro -Port/-HostName, ou -StopDefaultWebSite se for o 'Default Web Site'."
    }
}

$sitePath = "IIS:\Sites\$SiteName"
if (-not (Test-Path $sitePath)) {
    # -Id explicito evita um erro conhecido do New-Website quando o IIS nao tem nenhum site
    $maxId = (Get-ChildItem 'IIS:\Sites' | Measure-Object -Property id -Maximum).Maximum
    $newId = if ($maxId) { [int]$maxId + 1 } else { 1 }
    $newSite = @{ Name = $SiteName; Id = $newId; PhysicalPath = $InstallPath; ApplicationPool = $AppPoolName; Port = $Port }
    if ($HostName) { $newSite.HostHeader = $HostName }
    New-Website @newSite | Out-Null
    Ok "Criado ($bindingInfo)"
} else {
    Set-ItemProperty $sitePath -Name physicalPath -Value $InstallPath
    Set-ItemProperty $sitePath -Name applicationPool -Value $AppPoolName
    # Comparacao exata: o filtro -HostHeader '' do Get-WebBinding aceita qualquer nome.
    if (-not (@(Get-WebBinding -Name $SiteName -Protocol http) | Where-Object { $_.bindingInformation -eq $bindingInfo })) {
        New-WebBinding -Name $SiteName -Protocol http -Port $Port -HostHeader $HostName
        Ok "Ligacao $bindingInfo adicionada"
    }
    Ok 'Atualizado'
}
Set-ItemProperty $sitePath -Name applicationDefaults.preloadEnabled -Value $true
Set-ItemProperty $sitePath -Name serverAutoStart -Value $true

if ($CertificateThumbprint) {
    $thumb = ($CertificateThumbprint -replace '[^0-9A-Fa-f]', '').ToUpperInvariant()
    if (-not (Test-Path "Cert:\LocalMachine\My\$thumb")) {
        Warn "Certificado $thumb nao encontrado em Computador Local > Pessoal. HTTPS nao configurado."
    } else {
        $sslFlags = if ($HostName) { 1 } else { 0 }   # 1 = SNI (exige nome)
        if (-not (Get-WebBinding -Name $SiteName -Protocol https -Port $HttpsPort -HostHeader $HostName)) {
            New-WebBinding -Name $SiteName -Protocol https -Port $HttpsPort -HostHeader $HostName -SslFlags $sslFlags
        }
        $httpsBinding = Get-WebBinding -Name $SiteName -Protocol https -Port $HttpsPort -HostHeader $HostName
        try {
            $httpsBinding.AddSslCertificate($thumb, 'My')
            Ok "HTTPS na porta $HttpsPort com o certificado $thumb"
        } catch {
            Info "HTTPS: certificado ja associado ou em uso ($($_.Exception.Message.Trim()))"
        }
    }
}

# ---------------------------------------------------------------- 8. Firewall + iniciar
Step 'Firewall do Windows'
$ports = @($Port)
if ($CertificateThumbprint) { $ports += $HttpsPort }
foreach ($fp in $ports) {
    $ruleName = "AtivosTI (TCP $fp)"
    if (-not (Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue)) {
        New-NetFirewallRule -DisplayName $ruleName -Direction Inbound -Protocol TCP -LocalPort $fp -Action Allow -Profile Any | Out-Null
        Ok "Regra de entrada criada para TCP $fp"
    } else { Ok "Regra para TCP $fp ja existe" }
}

Step 'Iniciando'
$offline = Join-Path $InstallPath 'app_offline.htm'
if (Test-Path $offline) { Remove-Item $offline -Force }
if ((Get-WebAppPoolState -Name $AppPoolName).Value -eq 'Started') { Restart-WebAppPool -Name $AppPoolName }
else { Start-WebAppPool -Name $AppPoolName }
if ((Get-WebsiteState -Name $SiteName).Value -ne 'Started') {
    try { Start-Website -Name $SiteName }
    catch { throw "Nao foi possivel iniciar o site '$SiteName' (porta $Port ja em uso por outro site?). Detalhe: $($_.Exception.Message)" }
}
Ok 'Pool e site iniciados'

Step 'Testando /healthz (o primeiro inicio cria as tabelas do banco e pode demorar)'
$healthy = $false
for ($i = 1; $i -le 12; $i++) {
    $code = Test-Url "http://localhost:$Port/healthz" $HostName
    if ($code -eq 200) { $healthy = $true; break }
    Info "Tentativa $i/12: resposta $code. Aguardando..."
    Start-Sleep -Seconds 5
}

# ---------------------------------------------------------------- acesso remoto (opcional)
$meshConfig = Join-Path $CaminhoAcessoRemoto 'meshcentral-data\config.json'
$meshJaInstalado = Test-Path $meshConfig
$remotoOk = $null
if ($healthy -and ($AcessoRemoto -or $meshJaInstalado)) {
    Step 'Acesso remoto (MeshCentral)'
    $meshScript = Join-Path $InstallPath 'remoto\install-meshcentral.ps1'
    $nome = $NomeAcessoRemoto
    if (-not $nome -and $meshJaInstalado) {
        try { $nome = (Get-Content $meshConfig -Raw | ConvertFrom-Json).settings.cert } catch { }
    }
    if (-not $nome) { $nome = $HostName }
    if (-not (Test-Path $meshScript)) {
        Warn "Nao encontrei $meshScript (pacote antigo?). Acesso remoto nao foi instalado."
        $remotoOk = $false
    } elseif (-not $nome -or $nome.IndexOf('.') -lt 0) {
        Warn 'O acesso remoto precisa de um nome completo (com ponto) ou IP que os PCs alcancem.'
        Warn 'Rode de novo com: -AcessoRemoto -NomeAcessoRemoto ativosti.suaempresa.com.br'
        $remotoOk = $false
    } else {
        Info "Nome usado pelos PCs: $nome (porta 4430). Precisa de internet para baixar o Node.js e o MeshCentral."
        $meshArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $meshScript, '-NomeServidor', $nome,
            '-AtivosTIPath', $InstallPath, '-AppPoolName', $AppPoolName, '-Caminho', $CaminhoAcessoRemoto)
        if ($CertificateThumbprint) { $meshArgs += @('-CertificateThumbprint', $CertificateThumbprint) }
        & powershell.exe @meshArgs
        $remotoOk = ($LASTEXITCODE -eq 0)
        if ($remotoOk) { Ok 'Acesso remoto instalado/atualizado' }
        else { Warn 'O acesso remoto NAO foi instalado (veja as mensagens acima). O resto do Ativos TI segue funcionando.' }
        # O script do acesso remoto reinicia o pool: espera o site voltar.
        for ($i = 1; $i -le 12; $i++) {
            if ((Test-Url "http://localhost:$Port/healthz" $HostName) -eq 200) { break }
            Start-Sleep -Seconds 5
        }
    }
}

Write-Host ''
if ($healthy) {
    Write-Host '==================================================' -ForegroundColor Green
    Write-Host ' Ativos TI instalado e respondendo!' -ForegroundColor Green
    Write-Host "  Endereco: $PublicUrl" -ForegroundColor Green
    Write-Host "  Versao instalada: $(Get-AtivosTIVersion (Join-Path $InstallPath 'AtivosTI.Server.dll'))" -ForegroundColor Green
    Write-Host '  Se o navegador ainda mostrar a tela antiga: Ctrl+F5 na pagina do Ativos TI.' -ForegroundColor Green
    Write-Host '  Login: o e-mail/senha de administrador informados na instalacao' -ForegroundColor Green
    Write-Host '  (no primeiro login o Ativos TI pede para trocar a senha)' -ForegroundColor Green
    Write-Host '  Proximo passo: instalar o agente (docs/instalacao/03-instalar-agente.md)' -ForegroundColor Green
    if ($remotoOk -eq $true) { Write-Host '  Acesso remoto: ligado (porta 4430).' -ForegroundColor Green }
    Write-Host '  Computadores (SO, atualizacoes e acesso remoto): Configuracoes > Computadores (GPO).' -ForegroundColor Green
    Write-Host '==================================================' -ForegroundColor Green
    if ($semAtualizar) {
        Write-Host ''
        Write-Host " ATENCAO: NENHUM ARQUIVO FOI ATUALIZADO. Continua a versao $versaoAnterior." -ForegroundColor Red
        Write-Host ' Extraia o AtivosTI-Servidor.zip novo numa pasta nova e rode o install-iis.ps1 de dentro dela.' -ForegroundColor Red
    }
} else {
    Write-Host ' O site nao respondeu 200 em /healthz.' -ForegroundColor Red
    Write-Host ' Veja docs/instalacao/07-solucao-de-problemas.md (erros 500.30 / 502.5).' -ForegroundColor Red
    Write-Host ' Dica: Visualizador de Eventos > Logs do Windows > Aplicativo (origem "IIS AspNetCore Module V2").' -ForegroundColor Red
    # Mostra o erro real (o ASP.NET Core grava a saida do inicio que falhou no log Aplicativo).
    try {
        $ev = Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = (Get-Date).AddMinutes(-10) } -ErrorAction Stop |
            Where-Object { $_.ProviderName -like '*AspNetCore*' -and $_.Message -match 'exception|Exception|erro' } | Select-Object -First 1
        if ($ev) {
            Write-Host ''
            Write-Host ' Erro registrado pelo Windows (mande este texto para o suporte):' -ForegroundColor Red
            $linhas = ($ev.Message -split "`r?`n") | Where-Object { $_ -notmatch '^\s+at ' } | Select-Object -First 25
            $linhas | ForEach-Object { Write-Host "   $_" -ForegroundColor Red }
        }
    } catch { }
    exit 2
}
