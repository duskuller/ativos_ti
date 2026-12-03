# Ativos TI

**Monitoramento de lojas, links e equipamentos em tempo real, feito para a TV da TI.**

O Ativos TI mostra num painel único, em tela cheia, se os **links das lojas/filiais** e os **equipamentos**
(roteadores, switches, impressoras, telefones IP, câmeras, servidores, balanças...) estão funcionando — e avisa
por **e-mail**, **Microsoft Teams** e **Telegram** quando algo cai e quando volta.

![Painel do Ativos TI na TV](docs/img/painel-tv.png)

| Visão **Destaques** (padrão da TV) | Visão **Completa** |
|---|---|
| ![Destaques](docs/design/aprovado-destaques.png) | ![Completa](docs/design/aprovado-completa.png) |

## O que ele faz

- **Painel da TV** com três visões: **Destaques** (o problema mais grave em destaque), **Completa** (todas as
  lojas) e **Mapa** (lojas ligadas à matriz, tema escuro). Link próprio da TV, sem senha, com `&visao=`.
- **Checagem a cada 5 segundos** (ping ou porta TCP), com confirmação: cai após 3 falhas, volta após 2 sucessos.
- **Link fora × equipamento fora**: se o roteador da loja cai, a loja vira **LINK FORA**, os demais equipamentos
  ficam "sem acesso" e sai **um aviso só**.
- **Adicionar por IP** (detecta o tipo sozinho) e **Procurar na rede** (varre uma faixa como `10.2.1.0/24`).
- **O que monitorar**: liga/desliga tipos de equipamento e cria grupos próprios (ex.: "Catracas").
- **SNMP**: impressoras (sem papel, atolada, tampa aberta, toner com %), qualidade dos links
  (latência/perda → amarelo antes de cair) e **diagnóstico pela porta do switch**
  ("desligado ou cabo desconectado" × "travado ou IP alterado").
- **Avisos por nível** — Crítico, Alto, Atenção e normalização — por **e-mail**, **Teams** (Workflows) e
  **Telegram**, agrupando quedas simultâneas. Servidor de e-mail configurado **na tela**.
- **Usuários** (Administrador / Visualização), **login com o usuário da rede (Active Directory)** e troca de
  senha obrigatória no primeiro acesso.
- **Logotipo e nome da empresa** no painel, na TV e no login.
- **Histórico** de quedas com duração e **disponibilidade (%)**.
- Faixa **"Monitoramento parado"** se o agente parar — nunca um verde enganoso.
- **Importação do Zabbix 6.0** (lojas e equipamentos) com prévia e revisão.
- **Servidores**: serviços de cada servidor (portas), uso de **CPU, memória e disco** por SNMP com limites, e
  destaque próprio na TV (com problema = cartão grande; OK = quadradinho verde, cabem dezenas).
- **Nobreaks** (na bateria, carga e autonomia pelo UPS-MIB/APC) e **sensores de temperatura** (OID e limites
  de atenção/crítico) — avisa quando falta energia ou o data center esquenta.
- **23 tipos de equipamento**, incluindo PDVs, SAT/NFC-e, DVR/NVR, relógios de ponto, controle de acesso,
  rádios/enlaces, PABX e storage/NAS.
- Pronto para **várias empresas** (multi-tenant) — base para o SaaS.

Apresentação: [PDF](docs/apresentacao/Ativos-TI-apresentacao.pdf) ·
[vídeo com música](docs/apresentacao/Ativos-TI-apresentacao.mp4) ·
[vídeo sem áudio](docs/apresentacao/Ativos-TI-apresentacao-sem-audio.mp4).

## Como funciona

```
 TV / navegador ──► Ativos TI Server (ASP.NET Core 10 + SignalR + React) ──► PostgreSQL
                          ▲          └──► e-mail / Teams / Telegram
                          │ HTTPS + chave do agente
 Ativos TI - Agente (dentro da rede da empresa) ──► ping / TCP / SNMP nos equipamentos das lojas
```

- **Servidor** — site com API, tempo real (SignalR), telas e avisos. Roda no **IIS** (Windows Server) ou numa
  **VPS Linux** (Docker, HTTPS automático).
- **Agente** — testa tudo e envia só as mudanças. Fica **dentro da rede da empresa** (serviço do Windows
  `AtivosTIAgent` ou container Linux), separado do site para não parar quando o IIS recicla.
- **PostgreSQL** — banco de dados.

## Instalação

Dois caminhos — resumo com os comandos em **[deploy/README.md](deploy/README.md)**:

| | Servidor local (Windows + IIS) | VPS na internet (Linux + Docker) |
|---|---|---|
| Guia | [Instalar no IIS](docs/instalacao/02-instalar-servidor-iis.md) | [Instalar na VPS](docs/instalacao/02b-instalar-em-vps.md) |
| Comando | `install-iis.ps1` | `install-vps.sh` (um comando: Docker, HTTPS, backup) |

Guias passo a passo (em português):

| # | Guia |
|---|---|
| 1 | [Visão geral, requisitos e portas](docs/instalacao/01-visao-geral.md) |
| — | [Instalar o PostgreSQL (Windows)](deploy/postgres/README.md) |
| 2 | [Instalar o servidor no IIS (Windows Server)](docs/instalacao/02-instalar-servidor-iis.md) |
| 2b | [Instalar numa VPS Linux com domínio e HTTPS](docs/instalacao/02b-instalar-em-vps.md) |
| 3 | [Instalar o agente (Windows ou Linux)](docs/instalacao/03-instalar-agente.md) |
| 4 | [Primeiro acesso, lojas, equipamentos, procurar na rede, O que monitorar](docs/instalacao/04-primeiro-acesso.md) |
| 5 | [Avisos por e-mail, Teams e Telegram (níveis)](docs/instalacao/05-avisos-email-teams-telegram.md) |
| 6 | [TV em modo painel](docs/instalacao/06-tv-modo-painel.md) |
| 7 | [Solução de problemas](docs/instalacao/07-solucao-de-problemas.md) |
| 8 | [Migrar do IIS para a VPS / SaaS](docs/instalacao/08-migrar-para-vps-saas.md) |
| 9 | [Usuários e login pelo Active Directory](docs/instalacao/09-usuarios-e-ad.md) |

Gerar os pacotes do IIS (`out/AtivosTI-Servidor.zip` e `out/AtivosTI-Agente.zip`):

```powershell
powershell -ExecutionPolicy Bypass -File .\deploy\publish.ps1     # Windows
```
```bash
./deploy/publish.sh                                                # Linux
```

## Como usar

1. **Entre** no endereço do servidor com o administrador criado na instalação (o sistema pede para trocar a
   senha no primeiro acesso).
2. **Lojas**: cadastre a matriz e as filiais (ou importe do Zabbix em *Importar do Zabbix*).
3. **Agentes**: crie a chave do agente e instale o agente numa máquina dentro da rede
   ([guia 3](docs/instalacao/03-instalar-agente.md)).
4. **Equipamentos**: use **Adicionar por IP** ou **Procurar na rede**; marque o roteador de cada loja como
   *porta de entrada* (é ele que define "LINK FORA").
5. **Configurações → O que monitorar**: deixe ligados só os tipos que interessam.
6. **Avisos**: crie os canais (e-mail, Teams, Telegram) e escolha os níveis de cada um. Configure o servidor de
   e-mail em *Configurações → E-mail*.
7. **TV**: copie o *link da TV* em *Configurações* e abra no navegador da TV em tela cheia
   ([guia 6](docs/instalacao/06-tv-modo-painel.md)).

## Segurança

- **Nenhum segredo fica no repositório.** Os arquivos `appsettings.json` e `.env.example` trazem só valores de
  exemplo (`TROQUE-ESTA-SENHA`); as senhas reais são pedidas pelos instaladores e gravadas em
  `appsettings.Production.json` (IIS) ou `deploy/docker/.env` (VPS), que estão no `.gitignore`.
- `appsettings.Development.json` tem apenas credenciais de **desenvolvimento local** (`admin123`, banco
  `netmap/netmap`) — nunca use em produção.
- Chaves de agente são guardadas com *hash*; senha do e-mail e tokens do Telegram/Teams ficam cifrados no banco.
- Os nomes de lojas, IPs e equipamentos que aparecem nas imagens e no modo demonstração são **fictícios**.
- Encontrou uma falha de segurança? Avise o mantenedor em particular (não abra uma *issue* pública).

## Para desenvolvedores

Requisitos: .NET 10 SDK, Node.js 22, PostgreSQL 16+. Os projetos de código mantêm o nome interno `NetMap.*`.

```bash
# 1. Banco (uma vez) - usuário/banco de desenvolvimento netmap/netmap
sudo -u postgres psql -c "CREATE USER netmap WITH PASSWORD 'netmap';" -c "CREATE DATABASE netmap OWNER netmap;"

# 2. Servidor (cria as tabelas sozinho; em Development liga o modo demonstração)
dotnet run --project src/NetMap.Server --urls http://localhost:5080

# 3. Frontend com recarga automática (outro terminal) -> http://localhost:5173
cd web && npm install && npm run dev

# 4. Testes
dotnet test
```

- Login de desenvolvimento: `admin@ativosti.local` / `admin123` (veja `src/NetMap.Server/appsettings.Development.json`).
- **Modo demonstração** (`Demo:Enabled = true`): cria lojas de exemplo e simula quedas e voltas —
  útil para apresentar o produto sem rede real. Nunca ligue em produção.
- O Vite encaminha `/api` e `/hubs` para `http://localhost:5080`.
- `npm run build` (em `web/`) gera a tela dentro de `src/NetMap.Server/wwwroot`.

Documentos de projeto:

- [Desenho da fase 1](docs/superpowers/specs/2026-11-30-netmap-monitoramento-design.md)
- [Contrato da API](docs/api-contract.md)
- [CLAUDE.md](CLAUDE.md) — guia para quem mantém o código (o Claude).

## Licença

Distribuído sob a licença **MIT** — veja [LICENSE](LICENSE). Você pode usar, copiar, modificar e distribuir,
mantendo o aviso de copyright. O software é fornecido "como está", sem garantia.

A trilha sonora do vídeo de apresentação pertence aos seus autores e **não** está coberta pela licença MIT.
