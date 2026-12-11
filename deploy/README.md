# Instalar o Ativos TI — os dois caminhos

O Ativos TI pode rodar de dois jeitos. Escolha **um**:

| | **A. Servidor local (IIS)** | **B. VPS na internet (Docker)** |
|---|---|---|
| Onde roda | Um Windows Server da empresa | Uma VPS Linux (Ubuntu 22.04/24.04) com domínio |
| Endereço | `http://ativosti.empresa.local` (rede interna) | `https://ativosti.suaempresa.com.br` (de qualquer lugar) |
| HTTPS | Opcional (certificado da empresa) | Automático (Let's Encrypt) |
| Banco | PostgreSQL instalado no Windows | PostgreSQL em container (já incluso) |
| Agente | Serviço do Windows na mesma rede | **Obrigatório dentro da rede da empresa** (a VPS não enxerga os equipamentos) |
| Guia completo | [02-instalar-servidor-iis.md](../docs/instalacao/02-instalar-servidor-iis.md) | [02b-instalar-em-vps.md](../docs/instalacao/02b-instalar-em-vps.md) |

Nos dois casos o **agente** (quem faz ping/SNMP nos equipamentos) roda **dentro da rede da empresa**:
[03-instalar-agente.md](../docs/instalacao/03-instalar-agente.md).

---

## A. Servidor local no IIS (Windows Server)

**1. Gerar os pacotes** (numa máquina com .NET 10 SDK e Node.js 22):

```powershell
powershell -ExecutionPolicy Bypass -File .\deploy\publish.ps1     # Windows
```
```bash
./deploy/publish.sh                                                # Linux
```

Saem `out/AtivosTI-Servidor.zip` (site + `install-iis.ps1` + pasta `banco/`) e
`out/AtivosTI-Agente.zip` (agente `AtivosTI.Agent.exe` + `install-agent.ps1`).

**2. No Windows Server** (PowerShell **como Administrador**):

```powershell
# PostgreSQL 16+ já instalado (https://www.postgresql.org/download/windows/)
cd C:\Temp\AtivosTI-Servidor\banco
powershell -ExecutionPolicy Bypass -File .\create-database.ps1
# Backup diario do banco (02:30, C:\AtivosTI\backups, 14 dias); restaurar: restore-database.ps1
powershell -ExecutionPolicy Bypass -File .\backup-database.ps1 -Schedule

# Instalar o ASP.NET Core 10 Hosting Bundle (o script avisa se faltar) e rodar:
cd C:\Temp\AtivosTI-Servidor
powershell -ExecutionPolicy Bypass -File .\install-iis.ps1 `
    -HostName ativosti.empresa.local `
    -AdminEmail 'ti@empresa.com.br' `
    -TenantName 'Nome da Empresa'
# As senhas (banco e admin inicial) sao perguntadas sem eco. Automacao: $env:ATIVOSTI_DB_PASSWORD / $env:ATIVOSTI_ADMIN_PASSWORD.
# HTTPS: -CertificateThumbprint ...   Chaves protegidas por certificado: -KeyCertificateThumbprint ...
```

Cria o pool e o site **AtivosTI** em `C:\AtivosTI\server`, grava `appsettings.Production.json`, libera a porta
no firewall e testa `/healthz`. Rodar de novo com um zip novo = **atualizar** (a configuração é mantida).

**3. Agente** (no mesmo servidor ou em outro que alcance as filiais):

```powershell
cd C:\Temp\AtivosTI-Agente
powershell -ExecutionPolicy Bypass -File .\install-agent.ps1 -ServerUrl 'http://ativosti.empresa.local' -Key 'CHAVE'
```

Serviço do Windows `AtivosTIAgent` ("Ativos TI - Agente"), início automático, reinicia se falhar.

---

## B. VPS Linux com domínio (Docker + HTTPS automático)

**1.** No painel de DNS do domínio: registro **A** `ativosti` → IP público da VPS.

**2.** Na VPS, como root (`sudo -i`):

```bash
curl -fsSL https://raw.githubusercontent.com/duskuller/ativos_ti/ativos-ti/deploy/vps/install-vps.sh -o install-vps.sh
bash install-vps.sh
```

> Repositório **privado**? Crie um token **somente leitura** no GitHub
> ([como](../docs/instalacao/02b-instalar-em-vps.md#repositório-privado-token-do-github)) e use:
> ```bash
> read -rsp 'Token: ' ATIVOSTI_GIT_TOKEN; echo; export ATIVOSTI_GIT_TOKEN
> curl -fsSL -H "Authorization: token $ATIVOSTI_GIT_TOKEN" \
>   https://raw.githubusercontent.com/duskuller/ativos_ti/ativos-ti/deploy/vps/install-vps.sh -o install-vps.sh
> bash install-vps.sh     # (ou: bash install-vps.sh --ask-token)
> ```
> O token fica guardado (só para o root, chmod 600) para as próximas atualizações.

O script baixa o código em `/opt/ativosti`, instala o Docker, libera 80/443 no `ufw`, pergunta domínio / e-mail / administrador, gera a senha do
banco, grava `deploy/docker/.env` (chmod 600), sobe **PostgreSQL + Ativos TI + Caddy (HTTPS)**, espera o
`/healthz` e agenda o backup diário.

**3. Dia a dia:**

```bash
sudo bash /opt/ativosti/deploy/vps/update.sh      # atualizar (backup + git pull + rebuild)
sudo bash /opt/ativosti/deploy/vps/backup.sh      # backup agora (/var/backups/ativosti, guarda 14 dias)
sudo bash /opt/ativosti/deploy/vps/restore.sh /var/backups/ativosti/ativosti-AAAA-MM-DD_HHMM.dump
```

**4. Agente dentro da rede da empresa**, apontando para `https://SEU_DOMINIO`:
Windows (`install-agent.ps1 -ServerUrl 'https://SEU_DOMINIO' -Key 'CHAVE'`) ou um Linux com Docker
(`deploy/docker/docker-compose.agent.yml`).

---

## O que tem nesta pasta

| Arquivo | Para quê |
|---|---|
| `publish.ps1` / `publish.sh` | Gera `out/AtivosTI-Servidor.zip` e `out/AtivosTI-Agente.zip` |
| `iis/install-iis.ps1` | Instala/atualiza o site no IIS |
| `agent/install-agent.ps1`, `agent/uninstall-agent.ps1` | Instala/atualiza/remove o serviço do agente no Windows |
| `coletor/install-coletor.ps1`, `coletor/uninstall-coletor.ps1`, `coletor/coletor-atualizacoes.ps1` | Coletor de SO e atualizações pendentes em cada PC Windows (tarefa agendada; vai no zip do agente, pasta `coletor`). Guia: `docs/instalacao/11-coletor-atualizacoes.md` |
| `computadores/instalar-pc.ps1`, `computadores/desinstalar-pc.ps1` | Instalação única nos PCs (GPO): coletor + acesso remoto com uma chave `atp_` (Configurações → Computadores (GPO)). No zip do agente, a pasta `computadores` já traz junto os scripts do coletor e do acesso remoto. Guia: `docs/instalacao/13-computadores-gpo.md` |
| `remoto/install-meshcentral.ps1`, `remoto/uninstall-meshcentral.ps1` | Acesso remoto: instala o MeshCentral (Node.js + serviço "Ativos TI - Acesso remoto (servidor)", porta 4430, só AES-256) no servidor do IIS e liga `Remote:*` no `appsettings.Production.json` (vai no zip do servidor, pasta `remoto`). Guia: `docs/instalacao/12-acesso-remoto.md` |
| `remoto/install-remoto.ps1`, `remoto/uninstall-remoto.ps1` | Agente de acesso remoto nos PCs (GPO); só instala em computador cadastrado em Equipamentos (vai no zip do agente, pasta `remoto`) |
| `postgres/` | PostgreSQL no Windows: guia, `create-database.ps1`, `create-database.sql`, `backup-database.ps1` (backup + `-Schedule` tarefa diária), `restore-database.ps1` (vai no zip como `banco/`) |
| `vps/install-vps.sh` | Instalador de um comando para VPS Ubuntu |
| `vps/update.sh`, `vps/backup.sh`, `vps/restore.sh` | Atualizar, fazer backup e restaurar na VPS |
| `docker/docker-compose.yml` | PostgreSQL + servidor + Caddy (HTTPS) — usado pelo `install-vps.sh` |
| `docker/docker-compose.agent.yml` | Agente em container num Linux dentro da rede da empresa |
| `docker/server.Dockerfile`, `docker/agent.Dockerfile` | Imagens do servidor e do agente |
| `docker/.env.example` | Modelo do `.env` (o instalador cria o `.env` sozinho) |
