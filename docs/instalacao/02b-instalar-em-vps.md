# 2b. Instalar o Ativos TI numa VPS (internet, com domínio e HTTPS)

Use este guia se você quer o Ativos TI **na internet**, num endereço como
`https://ativosti.suaempresa.com.br`, acessível de qualquer lugar (celular, casa, outras empresas).
Se for instalar num servidor Windows da empresa, use o [guia do IIS](02-instalar-servidor-iis.md).

Tempo estimado: 20 minutos (a maior parte é esperar a compilação).

## Como fica

```
 REDE DA EMPRESA                               INTERNET
 ┌───────────────────────────────┐             ┌───────────── VPS (Ubuntu + Docker) ─────────────┐
 │ Agente (Windows ou Linux)     │─ HTTPS 443 ►│ Caddy (HTTPS automático, Let's Encrypt)         │
 │   │ ping / TCP / SNMP         │             │   └─► Ativos TI ──► PostgreSQL                  │
 │   ▼                           │             │          └─► e-mail / Teams / Telegram          │
 │ filiais, switches, impressoras  │             └─────────────────────────────────────────────────┘
 └───────────────────────────────┘                        ▲
                      TVs e navegadores ── HTTPS 443 ─────┘
```

> **Importante — a VPS não enxerga os equipamentos da empresa.** Ela está na internet; os IPs `10.x`,
> `192.168.x` das filiais não são alcançáveis de lá. Por isso o **agente** (quem faz o ping/SNMP) precisa ser
> instalado **dentro da rede da empresa** — num Windows (serviço) ou num Linux com Docker — apontando para
> `https://SEU_DOMINIO`. O agente só faz conexões de **saída** (HTTPS 443): não é preciso abrir portas na empresa.

## O que você precisa

- [ ] Uma **VPS Linux Ubuntu 22.04 ou 24.04** (Hostinger, Contabo, DigitalOcean, Hetzner, Locaweb...).
  Mínimo **2 vCPU, 2 GB de RAM** (4 GB recomendado) e **20 GB** de disco. Acesso **root** por SSH.
- [ ] Um **domínio** (ex.: registrado no Registro.br) com acesso ao painel de DNS.
- [ ] Portas **80 e 443** liberadas no firewall do **painel do provedor** da VPS (o HTTPS automático usa as duas).
- [ ] Um programa de SSH: no Windows 10/11 o próprio **PowerShell** (`ssh root@IP`) ou o **PuTTY**.

## Passo 1 — Apontar o domínio para a VPS

No painel de DNS do seu domínio, crie um registro:

| Tipo | Nome | Valor | TTL |
|---|---|---|---|
| A | `ativosti` | IP público da VPS (ex.: `203.0.113.10`) | 300 (ou o padrão) |

O endereço fica `ativosti.suaempresa.com.br`. Espere alguns minutos e teste no seu computador:

```
ping ativosti.suaempresa.com.br
```

Deve aparecer o IP da VPS. (Se o ping não responder mas mostrar o IP certo, está ok.)

## Passo 2 — Entrar na VPS

No PowerShell do seu computador:

```
ssh root@203.0.113.10
```

(troque pelo IP da VPS; na primeira vez responda `yes`). Se o provedor deu um usuário comum em vez de root,
entre com ele e rode `sudo -i` para virar root.

## Passo 3 — Rodar o instalador

Copie e cole (é um comando só por linha):

```bash
curl -fsSL https://raw.githubusercontent.com/duskuller/ativos_ti/ativos-ti/deploy/vps/install-vps.sh -o install-vps.sh
bash install-vps.sh
```

Ele vai perguntar:

| Pergunta | Exemplo | Observação |
|---|---|---|
| Domínio do Ativos TI | `ativosti.suaempresa.com.br` | O mesmo do Passo 1. |
| E-mail do primeiro administrador | `ti@suaempresa.com.br` | É o login. |
| E-mail para o Let's Encrypt | (Enter = o mesmo) | Recebe avisos sobre o certificado HTTPS. |
| Nome da empresa | `Minha Empresa` | Aparece no painel (dá para mudar depois). |
| Senha inicial do administrador | (Enter = gerar uma) | Se gerar, ela aparece no final — **anote**. |
| Subir o Ativos TI agora? | `S` | |

O que o script faz sozinho:

- [ ] instala o **Docker** (do repositório oficial) se ainda não tiver;
- [ ] libera as portas **22, 80 e 443** no `ufw` (se o ufw estiver ligado);
- [ ] baixa o código do Ativos TI em **`/opt/ativosti`**;
- [ ] gera uma **senha forte para o banco** e grava tudo em `/opt/ativosti/deploy/docker/.env` (só o root lê);
- [ ] compila e sobe **PostgreSQL + Ativos TI + Caddy** (o Caddy pega o **certificado HTTPS** sozinho);
- [ ] espera o Ativos TI responder e **agenda o backup diário** (03:17);
- [ ] em VPS com pouca memória, cria um arquivo de *swap* de 2 GB para a compilação não falhar.

No final aparece **"Ativos TI instalado!"** com o endereço e o login.

> A primeira vez demora (5 a 15 minutos), porque compila o sistema dentro da VPS.

### Sem perguntas (para quem prefere um comando só)

```bash
bash install-vps.sh --domain ativosti.suaempresa.com.br --admin-email ti@suaempresa.com.br \
    --tenant 'Minha Empresa' --yes
```

Sem `--admin-password`, o instalador gera uma senha inicial forte e mostra no final. **Evite passar senhas e tokens
como parâmetro** (ficam no histórico do terminal e aparecem na lista de processos). Se precisar definir a senha
sem perguntas, use variável de ambiente: `ATIVOSTI_ADMIN_PASSWORD='...' bash install-vps.sh ...`.

Outros parâmetros: `bash install-vps.sh --help`.

### Repositório privado (token do GitHub)

Se o repositório do Ativos TI no GitHub for **privado**, a VPS precisa de um token **somente leitura**:

1. No GitHub: foto (canto superior direito) → **Settings** → **Developer settings** →
   **Personal access tokens** → **Fine-grained tokens** → **Generate new token**.
2. Nome: `VPS Ativos TI`. Expiração: a mais longa que a empresa permitir.
   **Repository access** → **Only select repositories** → escolha `ativos_ti`.
   **Permissions** → **Repository permissions** → **Contents: Read-only** → **Generate token**.
3. Copie o token (começa com `github_pat_`) e, na VPS (o `read -s` pede o token sem mostrar na tela):

```bash
read -rsp 'Token do GitHub: ' ATIVOSTI_GIT_TOKEN; echo; export ATIVOSTI_GIT_TOKEN
curl -fsSL -H "Authorization: token $ATIVOSTI_GIT_TOKEN" \
  https://raw.githubusercontent.com/duskuller/ativos_ti/ativos-ti/deploy/vps/install-vps.sh -o install-vps.sh
bash install-vps.sh
unset ATIVOSTI_GIT_TOKEN
```

O token fica guardado em `/root/.config/ativosti/git-credentials` (só o root lê) e é usado nas atualizações.
Quando ele expirar, rode `bash /opt/ativosti/deploy/vps/install-vps.sh --ask-token` (pergunta o token novo sem
mostrar na tela). Não use `--token TOKEN` na linha de comando: fica no histórico.

## Passo 4 — Primeiro acesso

1. Abra `https://ativosti.suaempresa.com.br` (o cadeado do HTTPS deve aparecer).
2. Entre com o e-mail e a senha inicial do administrador.
3. O Ativos TI pede para **trocar a senha** (mínimo 10 caracteres).
4. Continue em [Primeiro acesso e cadastros](04-primeiro-acesso.md).

Se o endereço não abrir, veja [Problemas na VPS](#problemas-na-vps) no fim desta página.

## Passo 5 — Instalar o agente DENTRO da rede da empresa

Sem agente, o painel mostra **"Nenhum agente instalado"** — a VPS sozinha não testa nada.

1. No Ativos TI: **Agentes** → **Novo agente** → copie a chave.
2. Escolha uma máquina **da empresa** que alcance as filiais (VPN/MPLS) e instale:
   - **Windows** (recomendado): gere o `AtivosTI-Agente.zip` (veja o [guia do agente](03-instalar-agente.md)) e rode
     ```powershell
     powershell -ExecutionPolicy Bypass -File .\install-agent.ps1 -ServerUrl 'https://ativosti.suaempresa.com.br' -Key 'CHAVE'
     ```
   - **Linux com Docker**: veja [Agente em Linux / Docker](03-instalar-agente.md#agente-em-linux--docker-opcional).
3. Em até 1 minuto o agente aparece **online** no menu **Agentes**.

A máquina do agente só precisa de **saída para a internet na porta 443** até a VPS.

## Atualizar para a versão mais nova

```bash
sudo bash /opt/ativosti/deploy/vps/update.sh
```

Ele faz um **backup**, baixa a versão nova do GitHub, recompila e reinicia. A configuração (`.env`) é mantida
e as mudanças no banco são aplicadas sozinhas. O painel fica fora do ar por alguns segundos.

## Backup e restauração

- **Automático**: todo dia às 03:17 em `/var/backups/ativosti` (guarda **14 dias**). Log em
  `/var/log/ativosti-backup.log`. O agendamento fica em `/etc/cron.d/ativosti-backup`.
- **Agora**: `sudo bash /opt/ativosti/deploy/vps/backup.sh`
- **Restaurar** (substitui os dados atuais; pede para digitar `RESTAURAR`):

  ```bash
  ls -lt /var/backups/ativosti/                       # escolha o arquivo
  sudo bash /opt/ativosti/deploy/vps/restore.sh /var/backups/ativosti/ativosti-2026-12-01_0317.dump
  ```

- Cada backup leva junto uma cópia do `.env` (`env-*.txt`) — guarde-a com cuidado, tem senhas.
- **Os backups são confidenciais**: além dos dados da empresa, levam a senha do e-mail e os tokens do Telegram
  (criptografados — mas, sem o certificado abaixo, a chave que os abre está no próprio backup). Guarde-os com acesso restrito.
- **Copie os backups para fora da VPS** de vez em quando (ex.: WinSCP para um servidor da empresa).
  Se a VPS for perdida, os backups dentro dela vão junto.

O logotipo, as senhas de SMTP/Telegram (criptografadas) e as chaves de login ficam **dentro do banco**: o
backup do banco já leva tudo.

### Proteger os segredos com um certificado (recomendado)

Assim, um backup do banco sozinho **não** abre a senha do e-mail nem os tokens:

```bash
cd /opt/ativosti/deploy/docker
openssl req -x509 -newkey rsa:3072 -nodes -days 3650 -subj "/CN=AtivosTI chaves" -keyout k.pem -out c.pem
read -rsp 'Senha do .pfx: ' P; echo
openssl pkcs12 -export -inkey k.pem -in c.pem -out keys/ativosti-keys.pfx -passout "pass:$P" && rm -f k.pem c.pem
chown 1654 keys/ativosti-keys.pfx && chmod 400 keys/ativosti-keys.pfx    # 1654 = usuário do container
```

No `.env`: `KEY_CERT_PATH=/run/ativosti-keys/ativosti-keys.pfx` e `KEY_CERT_PASSWORD=` com a senha escolhida;
depois `docker compose up -d`. O log (`docker compose logs server | grep -i chaves`) mostra
"Chaves de criptografia protegidas pelo certificado". **Guarde uma cópia do `.pfx` e da senha fora da VPS**
(separada dos backups): sem eles, numa restauração em outra máquina será preciso digitar de novo a senha do e-mail
e os tokens. As chaves antigas (sem certificado) são trocadas automaticamente em até 90 dias.

### Trazer os dados de um servidor IIS para a VPS

1. No Windows: `"C:\Program Files\PostgreSQL\17\bin\pg_dump.exe" -U ativosti -h localhost -Fc -f C:\Temp\ativosti.dump ativosti`
2. Copie o `ativosti.dump` para a VPS (WinSCP) em `/root/`.
3. Na VPS: `sudo bash /opt/ativosti/deploy/vps/restore.sh /root/ativosti.dump`
4. Troque o `ServerUrl` dos agentes para `https://SEU_DOMINIO` (rode o `install-agent.ps1 -ServerUrl ...` de novo)
   e copie o **novo link da TV** em **Configurações → Link da TV**.
5. Desligue o site antigo no IIS para não haver dois servidores ativos.

## Configuração (`/opt/ativosti/deploy/docker/.env`)

| Item | Para que serve |
|---|---|
| `DOMAIN` | Endereço público. O HTTPS é emitido para ele. |
| `ACME_EMAIL` | E-mail do Let's Encrypt (vazio = `ADMIN_EMAIL`). |
| `DB_PASSWORD` | Senha do banco (gerada). **Não troque** depois de instalado (o banco já foi criado com ela). |
| `ADMIN_EMAIL`, `ADMIN_PASSWORD`, `TENANT_NAME` | Primeiro administrador e empresa. Só valem no **primeiro início** (banco vazio). Mudar aqui depois **não** muda a senha de ninguém — troque pelo sistema (**Minha senha** / **Configurações → Usuários**). |
| `SMTP_*` | Opcional. O normal é configurar o e-mail na tela (**Configurações → E-mail**). `SMTP_SECURITY`: `StartTls` (587), `SslOnConnect` (465) ou `None` (sem criptografia); vazio = pela porta. |
| `KEY_CERT_PATH`, `KEY_CERT_PASSWORD` | Opcional (recomendado): certificado `.pfx` que protege as chaves de criptografia no banco ([acima](#proteger-os-segredos-com-um-certificado-recomendado)). |
| `ALLOW_PRIVATE_OUTBOUND` | `false` (padrão na VPS): o servidor não acessa endereços de rede privada — protege a VPS. Vale também para o servidor de e-mail (SMTP) e o Active Directory digitados na tela: com `false`, eles precisam ter endereço público. Só coloque `true` se a VPS tiver VPN com a empresa e você precisar de um Zabbix, SMTP ou AD interno. |
| `DEMO_ENABLED` | Sempre `false` (o `true` cria filiais falsas de demonstração). |

Depois de editar: `cd /opt/ativosti/deploy/docker && docker compose up -d`.

## Segurança (checklist)

- [ ] O `.env` tem senhas: fica com permissão `600` (só root). Nunca coloque no Git.
- [ ] Firewall: só **22 (SSH), 80 e 443** abertos — no `ufw` **e** no painel do provedor. O PostgreSQL **não**
  é exposto (só existe dentro do Docker) e a porta 8080 só responde dentro da própria VPS (`127.0.0.1`).
- [ ] `Security:AllowPrivateOutbound=false` já vem ligado no `docker-compose.yml` (impede que alguém use o
  Ativos TI para acessar a rede interna do provedor ou os metadados da nuvem).
- [ ] HTTPS obrigatório com HSTS (o Caddy redireciona `http://` para `https://`).
- [ ] SSH com chave e senha de root forte (ou login por senha desativado).
- [ ] Atualize o sistema de vez em quando: `apt update && apt upgrade -y` (e reinicie se pedir).
- [ ] Troque a senha do administrador no primeiro acesso (o sistema obriga) e crie um usuário para cada pessoa
  (**Configurações → Usuários**).
- [ ] Faça um teste de restauração de backup de vez em quando.

## Comandos úteis

```bash
cd /opt/ativosti/deploy/docker
docker compose ps                    # situação dos containers (db, server, caddy)
docker compose logs -f server        # log do Ativos TI (Ctrl+C para sair)
docker compose logs --tail=50 caddy  # log do HTTPS
docker compose restart server        # reiniciar o Ativos TI
curl http://127.0.0.1:8080/healthz   # deve responder {"status":"ok"}
```

## Problemas na VPS

| Sintoma | O que fazer |
|---|---|
| `https://` não abre, mas `curl http://127.0.0.1:8080/healthz` responde | Problema de DNS ou porta. Confira o registro **A** (Passo 1), libere **80 e 443** no painel do provedor e veja `docker compose logs --tail=50 caddy`. O Let's Encrypt só emite depois que o DNS aponta para a VPS. |
| Erro de certificado / "too many certificates" | Muitas tentativas com DNS errado. Corrija o DNS e espere 1 hora; depois `docker compose restart caddy`. |
| A compilação para com "killed" / falta de memória | VPS com pouca RAM. Rode o instalador de novo (ele cria swap) ou aumente o plano para 2–4 GB. |
| `git clone` / `git fetch` falha | Repositório privado: use `--ask-token` ou `ATIVOSTI_GIT_TOKEN` ([acima](#repositório-privado-token-do-github)). |
| `healthz` não responde | `docker compose logs --tail=100 server`. Mensagens de banco: confira se o container `db` está "healthy" (`docker compose ps`). |
| Painel mostra "Nenhum agente instalado" / "Monitoramento parado" | Instale/confira o agente na rede da empresa (Passo 5). |

Mais casos em [Solução de problemas](07-solucao-de-problemas.md).

## Instalação manual (sem o script)

Se preferir fazer à mão: instale o Docker ([docs.docker.com/engine/install/ubuntu](https://docs.docker.com/engine/install/ubuntu/)),
clone o repositório e:

```bash
cd ativos_ti/deploy/docker
cp .env.example .env && chmod 600 .env
nano .env                            # preencha DOMAIN, DB_PASSWORD, ADMIN_EMAIL, ADMIN_PASSWORD...
docker compose up -d --build
```
