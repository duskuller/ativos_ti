# 8. Migrar para uma VPS (SaaS com domínio próprio)

Objetivo: o NetMap na internet, em `https://netmap.seudominio.com.br`, com HTTPS automático,
para atender várias empresas. Os agentes continuam **dentro da rede de cada cliente** (Windows),
falando com a VPS pela internet.

```
 Cliente A: Windows + NetMap Agent ──┐
 Cliente B: Windows + NetMap Agent ──┼── HTTPS ──► VPS: Caddy (HTTPS) → NetMap Server → PostgreSQL
 TVs / navegadores ──────────────────┘
```

## O que você precisa

- [ ] Uma **VPS Linux** (Ubuntu 24.04 LTS recomendado), 2 vCPU, 4 GB RAM, 40 GB de disco.
- [ ] Um **domínio** (ex.: registrado no Registro.br) com acesso ao painel de DNS.
- [ ] Portas **80** e **443** liberadas no firewall da VPS (o HTTPS automático precisa da 80 também).

## Passo 1 — Apontar o domínio

No painel de DNS do domínio, crie um registro:

| Tipo | Nome | Valor |
|---|---|---|
| A | `netmap` | IP público da VPS |

Espere propagar: `ping netmap.seudominio.com.br` deve mostrar o IP da VPS.

## Passo 2 — Instalar o Docker na VPS

Acesse a VPS por SSH e rode:

```bash
curl -fsSL https://get.docker.com | sudo sh
sudo usermod -aG docker $USER   # depois saia e entre de novo no SSH
docker compose version          # deve mostrar a versão
```

## Passo 3 — Levar o código e configurar

```bash
git clone <URL-DO-REPOSITORIO> netmap
cd netmap/deploy/docker
cp .env.example .env
nano .env
```

Preencha no `.env`: `DOMAIN`, `DB_PASSWORD` (só letras e números), `ADMIN_EMAIL`, `ADMIN_PASSWORD`,
`TENANT_NAME` e o SMTP. **Nunca** coloque o `.env` no Git.

## Passo 4 — Subir

```bash
docker compose up -d --build
docker compose ps            # todos "running" / "healthy"
docker compose logs -f server   # Ctrl+C para sair
```

O que sobe:

| Serviço | Função |
|---|---|
| `db` | PostgreSQL 17 (dados no volume `pgdata`) |
| `server` | NetMap (cria as tabelas sozinho no primeiro início) |
| `caddy` | Recebe as portas 80/443 e obtém o **certificado HTTPS automaticamente** (Let's Encrypt) |

Abra `https://netmap.seudominio.com.br` e entre com o admin do `.env`.

## Passo 5 — Apontar os agentes para a VPS

Em cada servidor de cliente (Windows), crie a chave no NetMap da VPS (**Agentes** → **Novo agente**) e rode:

```powershell
.\install-agent.ps1 -ServerUrl 'https://netmap.seudominio.com.br' -Key 'CHAVE'
```

O agente só faz conexões de **saída** (HTTPS 443) — não é preciso abrir portas na rede do cliente.

## Levar os dados do servidor interno (IIS) para a VPS

1. No servidor Windows, gere o backup:

   ```bat
   "C:\Program Files\PostgreSQL\17\bin\pg_dump.exe" -U netmap -h localhost -Fc -f C:\Temp\netmap.dump netmap
   ```

2. Copie `netmap.dump` para a VPS (ex.: WinSCP) na pasta `netmap/deploy/docker`.
3. Na VPS, suba **só o banco**, restaure e depois suba o resto:

   ```bash
   docker compose up -d db
   docker compose cp netmap.dump db:/tmp/netmap.dump
   docker compose exec db pg_restore -U netmap -d netmap --clean --if-exists --no-owner /tmp/netmap.dump
   docker compose up -d --build
   ```

4. Atualize o `ServerUrl` dos agentes (Passo 5) e o link da TV (**Configurações** → **Link da TV**).
5. Desligue o site antigo no IIS para não haver dois servidores ativos.

## Backup diário

Crie o script `~/backup-netmap.sh`:

```bash
#!/usr/bin/env bash
set -e
mkdir -p ~/backups
cd ~/netmap/deploy/docker
docker compose exec -T db pg_dump -U netmap -Fc netmap > ~/backups/netmap-$(date +%F).dump
find ~/backups -name 'netmap-*.dump' -mtime +14 -delete   # guarda 14 dias
```

```bash
chmod +x ~/backup-netmap.sh
crontab -e     # adicione a linha abaixo (todo dia às 3h)
0 3 * * * /home/SEU_USUARIO/backup-netmap.sh
```

Copie os backups para **fora da VPS** de vez em quando (outro servidor, armazenamento em nuvem).

Restaurar: igual ao item 3 de "Levar os dados".

## Atualizar a versão

```bash
cd ~/netmap
git pull
cd deploy/docker
docker compose up -d --build
```

As mudanças no banco são aplicadas automaticamente ao iniciar. Faça um backup antes.

## Multi-empresa (SaaS)

- O NetMap já separa os dados por empresa (**tenant**) em todas as tabelas: cada usuário e cada agente
  pertence a uma empresa e só enxerga os dados dela.
- Na fase 1, a primeira empresa é criada automaticamente (`TENANT_NAME`). **Ainda não existe** tela de
  cadastro de novas empresas nem cobrança — isso é a próxima fase. Para vender, peça ao Claude:
  "criar cadastro de empresas e usuários por empresa (super admin)".
- Cada cliente instala o **próprio agente** na rede dele, com a chave da empresa dele.
- Cada empresa tem o **próprio link da TV**.

## Segurança na internet (checklist)

- [ ] Senhas fortes no `.env`; `.env` fora do Git.
- [ ] Firewall da VPS: só 22 (SSH), 80 e 443. **Não** exponha a porta 5432 do PostgreSQL.
- [ ] SSH com chave (desative login por senha).
- [ ] `Demo:Enabled` / `DEMO_ENABLED=false` em produção.
- [ ] Atualizações do sistema: `sudo apt update && sudo apt upgrade` periodicamente.
- [ ] Backups testados (restaure um de vez em quando numa máquina de teste).
