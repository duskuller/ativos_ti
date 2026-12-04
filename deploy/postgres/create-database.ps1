<#
.SYNOPSIS
    Cria o usuario "ativosti" e o banco "ativosti" no PostgreSQL instalado nesta maquina.

.DESCRIPTION
    Rode depois de instalar o PostgreSQL (instalador da EDB). Pede a senha do
    superusuario "postgres" (definida durante a instalacao) e a senha nova do
    usuario "ativosti". Se o usuario/banco ja existirem, apenas avisa.

.EXAMPLE
    .\create-database.ps1
#>
[CmdletBinding()]
param(
    [string]$DbName = 'ativosti',
    [string]$DbUser = 'ativosti',
    [string]$DbPassword = '',
    [string]$PgHost = 'localhost',
    [int]$PgPort = 5432
)

$ErrorActionPreference = 'Stop'

function Read-Secret([string]$prompt) {
    $secure = Read-Host -Prompt $prompt -AsSecureString
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
}

# Localiza o psql.exe (C:\Program Files\PostgreSQL\<versao>\bin)
$psql = (Get-Command psql -ErrorAction SilentlyContinue).Source
if (-not $psql) {
    $psql = Get-ChildItem 'C:\Program Files\PostgreSQL\*\bin\psql.exe' -ErrorAction SilentlyContinue |
        Sort-Object { [int]($_.Directory.Parent.Name -replace '\D.*$', '') } -Descending |
        Select-Object -First 1 -ExpandProperty FullName
}
if (-not $psql) { throw 'psql.exe nao encontrado. Instale o PostgreSQL 16 ou mais novo (veja deploy/postgres/README.md).' }
Write-Host "Usando $psql"

$env:PGPASSWORD = Read-Secret 'Senha do superusuario "postgres"'
if (-not $DbPassword) { $DbPassword = Read-Secret "Senha NOVA para o usuario '$DbUser' (anote, vai no install-iis.ps1)" }
$pwdSql = $DbPassword.Replace("'", "''")

function Invoke-Psql([string]$sql, [string]$db = 'postgres') {
    $out = & $psql -h $PgHost -p $PgPort -U postgres -d $db -v ON_ERROR_STOP=1 -tAc $sql 2>&1
    if ($LASTEXITCODE -ne 0) { throw "psql falhou: $out" }
    return ($out | Out-String).Trim()
}

try {
    if ((Invoke-Psql "SELECT 1 FROM pg_roles WHERE rolname = '$DbUser'") -eq '1') {
        Write-Host "Usuario '$DbUser' ja existe - atualizando a senha." -ForegroundColor Yellow
        Invoke-Psql "ALTER USER $DbUser WITH PASSWORD '$pwdSql'" | Out-Null
    } else {
        Invoke-Psql "CREATE USER $DbUser WITH PASSWORD '$pwdSql'" | Out-Null
        Write-Host "Usuario '$DbUser' criado." -ForegroundColor Green
    }

    if ((Invoke-Psql "SELECT 1 FROM pg_database WHERE datname = '$DbName'") -eq '1') {
        Write-Host "Banco '$DbName' ja existe." -ForegroundColor Yellow
    } else {
        Invoke-Psql "CREATE DATABASE $DbName OWNER $DbUser ENCODING 'UTF8' TEMPLATE template0" | Out-Null
        Write-Host "Banco '$DbName' criado." -ForegroundColor Green
    }
} finally {
    Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue
}

Write-Host ''
Write-Host 'Pronto! Use no install-iis.ps1:' -ForegroundColor Green
Write-Host "  -DbHost $PgHost -DbName $DbName -DbUser $DbUser" -ForegroundColor Green
Write-Host "  (a senha NAO vai no comando: o install-iis.ps1 pede a senha em tela oculta)" -ForegroundColor Green
