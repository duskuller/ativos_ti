<#
.SYNOPSIS
    Ativos TI - Coletor de SO e atualizações pendentes (roda em cada computador, como SYSTEM).

.DESCRIPTION
    Coleta a versão do Windows, as atualizações pendentes do Windows Update (inclui drivers e, com o
    Microsoft Update registrado, Office e outros produtos Microsoft), a versão do Office "Clique para
    Executar", os programas com versão nova (winget), o último logon, o espaço dos discos, a proteção
    (antivírus, firewall, BitLocker) e a ficha de hardware (modelo, nº de série, memória). Envia tudo ao
    servidor do Ativos TI.

    Instalado por install-coletor.ps1 como a tarefa agendada "Ativos TI - Coletor" (1x por dia + ao ligar).
    Configuração: C:\ProgramData\AtivosTI\Coletor\config.json  { "serverUrl": "...", "key": "atc_..." }
    Registro da última execução: C:\ProgramData\AtivosTI\Coletor\coletor.log

    Compatível com Windows PowerShell 5.1 (Windows 10/11 e Windows Server 2016+). Não instala nada.
#>
param(
    [string]$ConfigPath = (Join-Path $env:ProgramData 'AtivosTI\Coletor\config.json'),
    # Só carrega as funções (usado em testes); não coleta nem envia.
    [switch]$SomenteCarregar
)

$ErrorActionPreference = 'Stop'
$ColetorVersao = '1.2.0'
$MicrosoftUpdateId = '7971f918-a847-4430-9279-4a52d1efe18d'
$script:Erros = New-Object System.Collections.Generic.List[string]
$script:Log = New-Object System.Collections.Generic.List[string]

function Write-Log([string]$msg) { $script:Log.Add(('{0:yyyy-MM-dd HH:mm:ss} {1}' -f (Get-Date), $msg)) }
function Add-Erro([string]$parte, $err) {
    $texto = "${parte}: " + ($err.Exception.Message -replace '\s+', ' ')
    $script:Erros.Add($texto); Write-Log "ERRO $texto"
}
function ConvertTo-IsoDate($d) {
    if ($null -eq $d) { return $null }
    try { return ([datetime]$d).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ') } catch { return $null }
}

# ---------- Sistema operacional ----------
function Get-OsInfo {
    $os = Get-CimInstance Win32_OperatingSystem
    $cv = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -ErrorAction SilentlyContinue
    $display = if ($cv.DisplayVersion) { $cv.DisplayVersion } elseif ($cv.ReleaseId) { $cv.ReleaseId } else { $null }
    $build = if ($null -ne $cv.UBR) { '{0}.{1}' -f $os.BuildNumber, $cv.UBR } else { "$($os.BuildNumber)" }
    return [ordered]@{
        caption        = "$($os.Caption)".Trim()
        version        = "$($os.Version)"
        build          = $build
        displayVersion = $display
        architecture   = "$($os.OSArchitecture)"
        lastBootAt     = ConvertTo-IsoDate $os.LastBootUpTime
    }
}

# ---------- Último logon ----------
# Perfil usado por último (LastUseTime) + quem está logado no console agora. Contas de sistema não contam.
function Get-LastLogon {
    $atual = $null
    try { $atual = (Get-CimInstance Win32_ComputerSystem).UserName } catch { }
    $perfil = Get-CimInstance Win32_UserProfile -Filter 'Special=False' -ErrorAction Stop |
        Where-Object { $_.LastUseTime -and $_.SID -like 'S-1-5-21-*' } |
        Sort-Object LastUseTime -Descending | Select-Object -First 1
    $usuario = $null; $quando = $null
    if ($perfil) {
        try { $usuario = (New-Object System.Security.Principal.SecurityIdentifier($perfil.SID)).Translate([System.Security.Principal.NTAccount]).Value }
        catch { $usuario = Split-Path $perfil.LocalPath -Leaf }
        $quando = ConvertTo-IsoDate $perfil.LastUseTime
    }
    if (-not $usuario -and -not $atual) { return $null }
    return [ordered]@{ user = $usuario; at = $quando; currentUser = $atual }
}

# ---------- Discos (coletor 1.2.0+) ----------
# Só discos locais (DriveType=3): pendrive e unidade de rede ficam de fora.
function Get-Disks {
    $lista = New-Object System.Collections.Generic.List[object]
    foreach ($d in @(Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3')) {
        if (-not $d.Size) { continue }
        $lista.Add([ordered]@{
            drive  = "$($d.DeviceID)"
            label  = if ($d.VolumeName) { "$($d.VolumeName)" } else { $null }
            sizeGb = [math]::Round($d.Size / 1GB, 1)
            freeGb = [math]::Round($d.FreeSpace / 1GB, 1)
        })
    }
    return ,$lista.ToArray()
}

# ---------- Proteção: antivírus, firewall e BitLocker (coletor 1.2.0+) ----------
function Get-Protection {
    $av = $null; $avOn = $null; $rt = $null; $sigOk = $null; $sigAt = $null
    # Central de Segurança (só Windows de estação): mostra também antivírus de terceiros.
    try {
        $produtos = @(Get-CimInstance -Namespace 'root/SecurityCenter2' -ClassName AntiVirusProduct -ErrorAction Stop)
        $ativos = @($produtos | Where-Object { (($_.productState -shr 12) -band 0xF) -eq 1 })
        $escolhido = if ($ativos.Count -gt 0) { $ativos[0] } elseif ($produtos.Count -gt 0) { $produtos[0] } else { $null }
        if ($escolhido) {
            $av = "$($escolhido.displayName)"
            $avOn = ((($escolhido.productState -shr 12) -band 0xF) -eq 1)
            $sigOk = ((($escolhido.productState -shr 4) -band 0xF) -eq 0)
        }
    } catch { }
    # Microsoft Defender (estação e servidor). Se outro antivírus é o principal, o Defender fica passivo e não conta.
    $usaDefender = (-not $av) -or ($av -match 'Defender')
    if ($usaDefender) {
        try {
            $mp = Get-MpComputerStatus -ErrorAction Stop
            if (-not $av) { $av = 'Microsoft Defender' }
            $avOn = [bool]$mp.AntivirusEnabled
            $rt = [bool]$mp.RealTimeProtectionEnabled
            $sigAt = ConvertTo-IsoDate $mp.AntivirusSignatureLastUpdated
        } catch { }
    }

    $fwOn = $null; $fwOff = $null
    try {
        $perfis = @(Get-NetFirewallProfile -ErrorAction Stop)
        $desligados = @($perfis | Where-Object { -not $_.Enabled } | ForEach-Object { "$($_.Name)" })
        $fwOn = ($perfis.Count -gt 0 -and $desligados.Count -eq 0)
        if ($desligados.Count -gt 0) { $fwOff = [object[]]$desligados }
    } catch { }

    # BitLocker do disco do Windows. Sem o recurso (ex.: Windows Home) fica "não informado".
    $blOn = $null; $blStatus = $null
    try {
        $vol = Get-CimInstance -Namespace 'root/cimv2/Security/MicrosoftVolumeEncryption' -ClassName Win32_EncryptableVolume `
            -Filter ("DriveLetter='{0}'" -f $env:SystemDrive) -ErrorAction Stop
        if ($vol) {
            $blOn = ($vol.ProtectionStatus -eq 1)
            $blStatus = switch ([int]$vol.ProtectionStatus) { 0 { 'Desligado' } 1 { 'Ligado' } default { 'Desconhecido' } }
        }
    } catch { }

    return [ordered]@{
        antivirusName       = $av
        antivirusEnabled    = $avOn
        realTimeProtection  = $rt
        signaturesUpToDate  = $sigOk
        signaturesUpdatedAt = $sigAt
        firewallEnabled     = $fwOn
        firewallOffProfiles = $fwOff
        bitLockerOn         = $blOn
        bitLockerStatus     = $blStatus
    }
}

# ---------- Ficha de hardware (coletor 1.2.0+) ----------
function Get-Hardware {
    $cs = Get-CimInstance Win32_ComputerSystem
    $bios = $null; try { $bios = Get-CimInstance Win32_BIOS } catch { }
    $cpu = $null; try { $cpu = @(Get-CimInstance Win32_Processor)[0] } catch { }
    $os = $null; try { $os = Get-CimInstance Win32_OperatingSystem } catch { }
    $serie = if ($bios) { "$($bios.SerialNumber)".Trim() } else { $null }
    if ($serie -match '^(To be filled|Default string|System Serial Number|0+)$') { $serie = $null }
    return [ordered]@{
        manufacturer  = "$($cs.Manufacturer)".Trim()
        model         = "$($cs.Model)".Trim()
        serialNumber  = $serie
        memoryGb      = if ($cs.TotalPhysicalMemory) { [math]::Round($cs.TotalPhysicalMemory / 1GB, 1) } else { $null }
        cpu           = if ($cpu) { ("$($cpu.Name)" -replace '\s+', ' ').Trim() } else { $null }
        osInstalledAt = if ($os) { ConvertTo-IsoDate $os.InstallDate } else { $null }
        biosVersion   = if ($bios) { "$($bios.SMBIOSBIOSVersion)".Trim() } else { $null }
    }
}

function Get-Ipv4List {
    $ips = @()
    try {
        $ips = @(Get-NetIPAddress -AddressFamily IPv4 -ErrorAction Stop |
            Where-Object { $_.IPAddress -notlike '127.*' -and $_.IPAddress -notlike '169.254.*' } |
            Select-Object -ExpandProperty IPAddress)
    } catch {
        $ips = @(Get-CimInstance Win32_NetworkAdapterConfiguration -Filter 'IPEnabled=True' |
            ForEach-Object { $_.IPAddress } | Where-Object { $_ -match '^\d+\.\d+\.\d+\.\d+$' -and $_ -notlike '169.254.*' })
    }
    return @($ips | Select-Object -Unique)
}

# ---------- Windows Update (inclui drivers; Office com Microsoft Update) ----------
function Register-MicrosoftUpdate {
    try {
        $sm = New-Object -ComObject Microsoft.Update.ServiceManager
        foreach ($s in $sm.Services) { if ($s.ServiceID -eq $MicrosoftUpdateId) { return $true } }
        [void]$sm.AddService2($MicrosoftUpdateId, 7, '')
        Write-Log 'Microsoft Update registrado.'
        return $true
    } catch { Add-Erro 'Microsoft Update (registro)' $_; return $false }
}

function Get-PendingUpdates([bool]$usarMicrosoftUpdate) {
    $session = New-Object -ComObject Microsoft.Update.Session
    $session.ClientApplicationID = 'Ativos TI - Coletor'
    $searcher = $session.CreateUpdateSearcher()
    if ($usarMicrosoftUpdate) { $searcher.ServerSelection = 3; $searcher.ServiceID = $MicrosoftUpdateId }
    $result = $searcher.Search('IsInstalled=0 and IsHidden=0')
    $lista = @()
    foreach ($u in $result.Updates) {
        $cats = @(); foreach ($c in $u.Categories) { $cats += "$($c.Name)" }
        $kb = $null; if ($u.KBArticleIDs.Count -gt 0) { $kb = 'KB' + $u.KBArticleIDs.Item(0) }
        $size = $null; try { if ($u.MaxDownloadSize -gt 0) { $size = [math]::Round($u.MaxDownloadSize / 1MB, 1) } } catch { }
        $lista += ,([ordered]@{
            title      = "$($u.Title)"
            kb         = $kb
            categories = $cats
            severity   = if ($u.MsrcSeverity) { "$($u.MsrcSeverity)" } else { $null }
            isDriver   = ($u.Type -eq 2)
            sizeMb     = $size
            releasedAt = ConvertTo-IsoDate $u.LastDeploymentChangeTime
        })
    }
    # Última atualização instalada com sucesso (histórico do Windows Update).
    $last = $null
    try {
        $total = $searcher.GetTotalHistoryCount()
        if ($total -gt 0) {
            foreach ($h in $searcher.QueryHistory(0, [math]::Min($total, 100))) {
                if ($h.Operation -eq 1 -and $h.ResultCode -eq 2) { $last = ConvertTo-IsoDate $h.Date; break }
            }
        }
    } catch { }
    return @{ updates = $lista; lastInstalled = $last }
}

function Test-RebootPending {
    $chaves = @(
        'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending',
        'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired'
    )
    foreach ($k in $chaves) { if (Test-Path $k) { return $true } }
    return $false
}

# ---------- Office "Clique para Executar" (Microsoft 365): se atualiza sozinho ----------
function Get-OfficeC2R {
    $cfg = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Office\ClickToRun\Configuration' -ErrorAction SilentlyContinue
    if (-not $cfg -or -not $cfg.VersionToReport) { return $null }
    $url = if ($cfg.UpdateChannel) { $cfg.UpdateChannel } else { $cfg.CDNBaseUrl }
    $canais = @{
        '492350f6-3a01-4f97-b9c0-c7c6ddf67d60' = 'Canal Atual'
        '55336b82-a18d-4dd6-b5f6-9e5095c314a6' = 'Canal Mensal Empresarial'
        '7ffbc6bf-bc32-4f92-8982-f9dd17fd3114' = 'Canal Semestral Empresarial'
        'b8f9b850-328d-4355-9145-c59439a0c4cf' = 'Canal Semestral Empresarial (Prévia)'
        '64256afe-f5d9-4f86-8936-8840a6a4f5be' = 'Canal Atual (Prévia)'
        '5440fd1f-7ecb-4221-8110-145efaa6372f' = 'Canal Beta'
        'f2e724c1-748f-4b47-8fb8-8e0d210e9208' = 'LTSC'
    }
    $canal = $null
    if ($url) { foreach ($id in $canais.Keys) { if ($url -like "*$id*") { $canal = $canais[$id] } } }
    return @{ version = "$($cfg.VersionToReport)"; channel = $canal }
}

# ---------- Programas (winget) ----------
function Find-Winget {
    $cmd = Get-Command winget.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    # Como SYSTEM o winget não está no PATH: procura no pacote do App Installer.
    $candidatos = @(Get-ChildItem "$env:ProgramFiles\WindowsApps\Microsoft.DesktopAppInstaller_*_x64__8wekyb3d8bbwe\winget.exe" -ErrorAction SilentlyContinue |
        Sort-Object { $_.Directory.Name } -Descending)
    if ($candidatos.Count -gt 0) { return $candidatos[0].FullName }
    return $null
}

# Lê a tabela de "winget upgrade" (cabeçalho traduzido; colunas pela posição do cabeçalho).
function ConvertFrom-WingetTable([string[]]$linhas) {
    $limpas = @($linhas | ForEach-Object { ($_ -split "`r")[-1] })  # remove a animação de progresso
    $iSep = -1
    for ($i = 1; $i -lt $limpas.Count; $i++) { if ($limpas[$i] -match '^-{10,}\s*$') { $iSep = $i; break } }
    if ($iSep -lt 1) { return @() }
    $cab = $limpas[$iSep - 1]
    $cols = @([regex]::Matches($cab, '\S+') | ForEach-Object { $_.Index })
    if ($cols.Count -lt 4) { return @() }
    $apps = @()
    for ($i = $iSep + 1; $i -lt $limpas.Count; $i++) {
        $l = $limpas[$i]
        if ([string]::IsNullOrWhiteSpace($l) -or $l.Length -lt $cols[3]) { break }  # fim da tabela (linha de resumo)
        $campo = {
            param($n)
            $ini = $cols[$n]; if ($ini -ge $l.Length) { return $null }
            $fim = if ($n + 1 -lt $cols.Count) { [math]::Min($cols[$n + 1], $l.Length) } else { $l.Length }
            $v = $l.Substring($ini, $fim - $ini).Trim(); if ($v) { $v } else { $null }
        }
        $nome = & $campo 0
        if (-not $nome) { continue }
        $apps += ,([ordered]@{ name = $nome; id = (& $campo 1); currentVersion = (& $campo 2); availableVersion = (& $campo 3) })
    }
    return $apps
}

function Get-AppUpdates {
    $winget = Find-Winget
    if (-not $winget) { Write-Log 'winget não encontrado nesta máquina.'; return $null }
    [Console]::OutputEncoding = [Text.Encoding]::UTF8
    $saida = & $winget upgrade --include-unknown --accept-source-agreements --disable-interactivity 2>&1 | ForEach-Object { "$_" }
    return ,@(ConvertFrom-WingetTable $saida)
}

# ---------- Envio ----------
function Read-Config {
    if (-not (Test-Path $ConfigPath)) { throw "Configuração não encontrada: $ConfigPath (rode install-coletor.ps1)." }
    $cfg = Get-Content $ConfigPath -Raw | ConvertFrom-Json
    if (-not $cfg.serverUrl -or -not $cfg.key) { throw 'config.json sem serverUrl/key.' }
    return $cfg
}

function Send-Report($cfg, $relatorio) {
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    $json = $relatorio | ConvertTo-Json -Depth 6 -Compress
    $url = $cfg.serverUrl.TrimEnd('/') + '/api/inventory/report'
    $body = [Text.Encoding]::UTF8.GetBytes($json)
    $resp = Invoke-RestMethod -Uri $url -Method Post -Body $body -ContentType 'application/json; charset=utf-8' `
        -Headers @{ 'X-Collector-Key' = $cfg.key } -UseBasicParsing -TimeoutSec 60
    return $resp
}

if ($SomenteCarregar) { return }

# ---------- Execução ----------
$logPath = Join-Path (Split-Path $ConfigPath) 'coletor.log'
try {
    Write-Log "Coletor $ColetorVersao iniciado em $env:COMPUTERNAME."
    $cfg = Read-Config

    $os = $null; try { $os = Get-OsInfo } catch { Add-Erro 'Sistema operacional' $_ }
    $ips = @(); try { $ips = @(Get-Ipv4List) } catch { Add-Erro 'Endereços IP' $_ }
    $dominio = $null; try { $cs = Get-CimInstance Win32_ComputerSystem; if ($cs.PartOfDomain) { $dominio = $cs.Domain } } catch { }

    $mu = Register-MicrosoftUpdate
    $wu = $null
    try { $wu = Get-PendingUpdates $mu } catch {
        # Microsoft Update indisponível (proxy/política): tenta só o Windows Update.
        if ($mu) { try { $wu = Get-PendingUpdates $false; Add-Erro 'Microsoft Update (busca)' $_ } catch { Add-Erro 'Windows Update' $_ } }
        else { Add-Erro 'Windows Update' $_ }
    }
    $reboot = $null; try { $reboot = Test-RebootPending } catch { }
    $office = $null; try { $office = Get-OfficeC2R } catch { Add-Erro 'Office' $_ }
    $apps = $null; try { $apps = Get-AppUpdates } catch { Add-Erro 'Programas (winget)' $_ }
    $logon = $null; try { $logon = Get-LastLogon } catch { Add-Erro 'Último logon' $_ }
    $discos = $null; try { $discos = Get-Disks } catch { Add-Erro 'Discos' $_ }
    $protecao = $null; try { $protecao = Get-Protection } catch { Add-Erro 'Proteção' $_ }
    $hardware = $null; try { $hardware = Get-Hardware } catch { Add-Erro 'Hardware' $_ }

    # Listas atribuídas direto (não por "if" nem saída de função): o PowerShell transforma lista de 1 item em item solto.
    $updates = $null; if ($wu) { $updates = [object[]]$wu.updates }
    $errosLista = $null; if ($script:Erros.Count -gt 0) { $errosLista = [object[]]$script:Erros.ToArray() }
    $relatorio = [ordered]@{
        hostname              = $env:COMPUTERNAME
        domain                = $dominio
        ips                   = $ips
        os                    = $os
        updates               = $updates
        apps                  = $apps
        rebootPending         = $reboot
        officeVersion         = if ($office) { $office.version } else { $null }
        officeChannel         = if ($office) { $office.channel } else { $null }
        lastUpdateInstalledAt = if ($wu) { $wu.lastInstalled } else { $null }
        collectorVersion      = $ColetorVersao
        errors                = $errosLista
        lastLogon             = $logon
        disks                 = $discos
        security              = $protecao
        hardware              = $hardware
    }
    $resp = Send-Report $cfg $relatorio
    Write-Log ("Enviado: {0} atualizações, {1} programas. Vinculado a um equipamento: {2}." -f `
        @($relatorio.updates).Count, @($apps).Count, $resp.linked)
    $codigo = 0
} catch {
    Write-Log ('FALHA: ' + ($_.Exception.Message -replace '\s+', ' '))
    $codigo = 1
} finally {
    try { $script:Log | Set-Content -Path $logPath -Encoding UTF8 } catch { }
}
exit $codigo
