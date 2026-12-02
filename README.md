# Ativos TI

**Monitoramento de unidades e equipamentos em mapa, em tempo real, feito para a TV da TI.**

O Ativos TI mostra num painel único, em tela cheia, se os **links das filiais** e os **equipamentos**
(switches, impressoras, telefones IP, câmeras, servidores...) estão funcionando — e avisa por
**e-mail** e **Microsoft Teams** quando algo importante cai e quando volta.

![Painel do Ativos TI na TV](docs/img/painel-tv.png)

> *(Imagem ilustrativa — coloque uma captura do painel em `docs/img/painel-tv.png`.)*

## O que a fase 1 entrega

- **Mapa** (tema escuro) com a matriz e as filiais ligadas por linhas coloridas:
  verde (ok), amarelo (algum equipamento com problema), vermelho (**LINK FORA**).
- **Quadros por categoria** (Links, Switches, Impressoras, Telefones IP...) somando todas as filiais;
  quando há problema, lista **filial – setor – IP – motivo**.
- **Checagem a cada 5 segundos** (ping ou porta TCP), com confirmação: cai após 3 falhas, volta após 2 sucessos.
- **Link fora × equipamento fora**: se o roteador da filial cai, a filial vira "LINK FORA",
  os demais equipamentos ficam cinza ("sem acesso") e sai **um aviso só**.
- **SNMP**: impressoras (sem papel, atolada, tampa aberta, toner baixo com %), qualidade dos links
  (latência/perda → amarelo antes de cair), portas dos switches.
- **Diagnóstico pela porta do switch**: "desligado ou cabo desconectado" × "travado ou IP alterado".
- **Histórico** de quedas com duração e **disponibilidade (%)**.
- **Avisos** por e-mail e Teams (Workflows), agrupando quedas simultâneas.
- Faixa **"Monitoramento parado"** se o agente parar — nunca um verde enganoso.
- **Importação do Zabbix 6.0** (unidades e equipamentos) com prévia e revisão.
- **Modo TV**: link com chave que abre o painel sem login.
- Pronto para **várias empresas** (multi-tenant) — base para o SaaS.

## Como funciona

```
 TV / navegador ──► IIS: NetMap.Server (ASP.NET Core 10 + SignalR + React) ──► PostgreSQL
                                   ▲                     └──► E-mail / Teams
                                   │ HTTPS + chave
            Serviço do Windows: NetMap.Agent ──► ping / TCP / SNMP nos equipamentos das filiais
```

- **NetMap.Server** — site no IIS: API, tempo real (SignalR), telas, avisos.
- **NetMap.Agent** — serviço do Windows separado, que testa tudo e envia só as mudanças.
  Fica separado para não morrer quando o IIS recicla o site.
- **PostgreSQL** — banco de dados.

## Instalação (passo a passo, em português)

| # | Guia |
|---|---|
| 1 | [Visão geral, requisitos e portas](docs/instalacao/01-visao-geral.md) |
| — | [Instalar o PostgreSQL](deploy/postgres/README.md) |
| 2 | [Instalar o servidor no IIS](docs/instalacao/02-instalar-servidor-iis.md) |
| 3 | [Instalar o agente](docs/instalacao/03-instalar-agente.md) |
| 4 | [Primeiro acesso, cadastros, importar do Zabbix, link da TV](docs/instalacao/04-primeiro-acesso.md) |
| 5 | [Avisos por e-mail e Teams](docs/instalacao/05-avisos-email-teams.md) |
| 6 | [TV em modo painel](docs/instalacao/06-tv-modo-painel.md) |
| 7 | [Solução de problemas](docs/instalacao/07-solucao-de-problemas.md) |
| 8 | [Migrar para VPS / SaaS](docs/instalacao/08-migrar-para-vps-saas.md) |

Gerar os pacotes de instalação (`out/AtivosTI-Servidor.zip` e `out/AtivosTI-Agente.zip`):

```powershell
powershell -ExecutionPolicy Bypass -File .\deploy\publish.ps1     # Windows
```
```bash
./deploy/publish.sh                                                # Linux
```

## Para desenvolvedores

Requisitos: .NET 10 SDK, Node.js 22, PostgreSQL 16+.

```bash
# 1. Banco (uma vez)
sudo -u postgres psql -c "CREATE USER ativosti WITH PASSWORD 'ativosti';"
sudo -u postgres psql -c "CREATE DATABASE ativosti OWNER ativosti;"

# 2. Servidor (cria as tabelas sozinho; em Development liga o modo demonstração)
dotnet run --project src/NetMap.Server --urls http://localhost:5080

# 3. Frontend com recarga automática (outro terminal) -> http://localhost:5173
cd web && npm install && npm run dev

# 4. Testes
dotnet test
```

- Login de desenvolvimento: `admin@ativosti.local` / `admin123` (veja `src/NetMap.Server/appsettings.Development.json`).
- **Modo demonstração** (`Demo:Enabled = true`): cria filiais de exemplo no Nordeste e simula quedas e voltas —
  útil para apresentar o produto sem rede real. Nunca ligue em produção.
- O Vite encaminha `/api` e `/hubs` para `http://localhost:5080`.
- `npm run build` (em `web/`) gera a tela dentro de `src/NetMap.Server/wwwroot`.

Documentos de projeto:

- [Desenho da fase 1](docs/superpowers/specs/2026-11-30-netmap-monitoramento-design.md)
- [Contrato da API](docs/api-contract.md)
- [CLAUDE.md](CLAUDE.md) — guia para quem mantém o código (o Claude).
