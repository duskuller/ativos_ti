# 1. Visão geral da instalação

Este guia explica **o que** é instalado, **onde** e **o que precisa estar liberado na rede**.
Leia antes de começar — leva 5 minutos e evita surpresas.

## Dois jeitos de instalar

| | **Servidor local (IIS)** | **VPS na internet** |
|---|---|---|
| Para quem | Quer tudo dentro da empresa | Quer acessar de qualquer lugar, com HTTPS automático |
| Onde fica o site | Windows Server da empresa (IIS + PostgreSQL) | VPS Linux Ubuntu com domínio (Docker: PostgreSQL + Ativos TI + Caddy) |
| Como instala | `install-iis.ps1` | `install-vps.sh` (um comando) |
| Guia | [2. Servidor local (IIS)](02-instalar-servidor-iis.md) | [2b. VPS](02b-instalar-em-vps.md) |

Nos dois casos o **agente** fica **dentro da rede da empresa**, porque é ele quem alcança os equipamentos.
Na VPS isso é obrigatório: um servidor na internet não enxerga os IPs internos das filiais.

## As peças

| Peça | O que faz | Onde fica |
|---|---|---|
| **Ativos TI Server** (site) | Mostra o painel, o mapa e os cadastros; recebe os dados do agente; envia os avisos por e-mail, Teams e Telegram; faz o login (local ou Active Directory). | IIS (`C:\AtivosTI\server`) **ou** VPS (container `server`) |
| **PostgreSQL** (banco de dados) | Guarda filiais, equipamentos, usuários, logotipo, histórico de quedas. | Mesmo servidor (IIS) ou container `db` (VPS) |
| **Ativos TI - Agente** | A cada 5 segundos testa todos os links e equipamentos (ping, porta TCP, SNMP), faz a "procura na rede" e manda o resultado ao site. | Uma máquina **da empresa** que **alcança as filiais**: serviço do Windows (`C:\AtivosTI\agent`) ou container num Linux |
| **TV / navegador** | Abre o painel. A TV usa um link especial que não pede senha. | Qualquer computador/TV da rede |

Por que o agente é separado do site? Porque ele precisa estar perto dos equipamentos, e porque o IIS desliga e recicla sites de tempos em tempos.
Se o monitoramento rodasse dentro do site, ele pararia sem avisar. Como serviço do Windows,
o agente fica ligado sempre e, se travar, o Windows reinicia sozinho.

## Desenho (instalação local no IIS)

Na VPS o desenho é o mesmo, trocando o "Servidor da matriz" pela VPS na internet
([desenho da VPS](02b-instalar-em-vps.md#como-fica)).

```
                       ┌──────────── Servidor da matriz (Windows Server) ────────────┐
                       │                                                             │
 TV da TI  ──HTTP(S)──►│  IIS ── site "AtivosTI" (C:\AtivosTI\server)                │──► Internet: e-mail (SMTP 587),
 Navegadores ─────────►│           │  painel, cadastros, avisos, login (local/AD)    │    Teams/Telegram (HTTPS 443),
                       │           │                                                 │    CEP/mapa (HTTPS 443)
                       │           ├──► PostgreSQL (localhost:5432)                  │
                       │           ▲                                                 │──► Zabbix API (só na importação)
                       │           │ HTTP(S) + chave do agente                       │──► AD (LDAP 389/636, opcional)
                       │  Serviço "Ativos TI - Agente" (C:\AtivosTI\agent)           │
                       └───────────┼─────────────────────────────────────────────────┘
                                   │ ping (ICMP), TCP, SNMP (UDP 161)
                                   ▼  via VPN / MPLS
                 Filiais: roteadores, firewalls, switches, impressoras, telefones IP...
```

## Requisitos

Requisitos da VPS: veja o [guia 2b](02b-instalar-em-vps.md#o-que-você-precisa).

### Servidor local (IIS + banco)

- [ ] Windows Server 2019, 2022 ou 2025 (64 bits), com acesso de **Administrador**.
- [ ] 2 vCPU, 4 GB de RAM e 10 GB livres em disco (sobra para algumas centenas de equipamentos).
- [ ] IIS com **Protocolo WebSocket** (o script instala).
- [ ] **ASP.NET Core 10 Hosting Bundle** (você baixa da Microsoft — explicado no passo 2).
- [ ] **PostgreSQL 16 ou mais novo** ([guia](../../deploy/postgres/README.md)).
- [ ] Saída para a internet (para e-mail, Teams, Telegram e busca de endereço/CEP).

### Agente

- [ ] Windows Server (ou Windows 10/11) 64 bits que **alcança as filiais** pela VPN/MPLS
  (ou um Linux com Docker — [veja](03-instalar-agente.md#agente-em-linux--docker-opcional)).
  Teste: do servidor, `ping` no roteador de uma filial deve responder.
- [ ] Não precisa instalar .NET: o agente já vem completo num único `.exe`.

### Para gerar os pacotes (uma vez por versão)

- [ ] Um computador com **.NET 10 SDK** e **Node.js 22** (pode ser seu notebook).
  Quem mantém o código (o Claude) normalmente já entrega os `.zip` prontos.

### TV

- [ ] Navegador moderno (Edge ou Chrome) e **acesso à internet** — as imagens do mapa vêm da internet (OpenStreetMap, `tile.openstreetmap.org`).

## Portas e liberações

| De → Para | Porta | Para quê |
|---|---|---|
| Navegadores/TV → servidor Ativos TI | TCP 80 (HTTP) e/ou 443 (HTTPS) | Abrir o painel (inclui WebSocket do tempo real) |
| Agente → servidor Ativos TI | TCP 80/443 (VPS: 443) | Enviar os resultados (se estiverem na mesma máquina, nada a liberar) |
| Agente → equipamentos das filiais | ICMP (ping) | Teste principal |
| Agente → equipamentos | TCP (porta cadastrada, ex.: 80, 443, 9100) | Teste alternativo quando o ping é bloqueado |
| Agente → impressoras, switches e roteadores/firewalls | UDP 161 (SNMP) | Estado das impressoras, diagnóstico pela porta do switch e velocidade usada dos links |
| Servidor Ativos TI → internet | TCP 587 (SMTP) | Avisos por e-mail |
| Servidor Ativos TI → internet | TCP 443 | Teams, Telegram (`api.telegram.org`), ViaCEP e OpenStreetMap (geolocalização); antenas Wi-Fi (`api.extremecloudiq.com`, só se usar) |
| Servidor Ativos TI → controlador de domínio | TCP 389 / 636 | Só com login pelo Active Directory |
| Servidor Ativos TI → Zabbix | TCP 80/443 | Só durante a importação |
| TV/navegador → internet | TCP 443 | Imagens do mapa (OpenStreetMap: `tile.openstreetmap.org`) |
| Servidor Ativos TI → PostgreSQL | TCP 5432 | Local (`localhost`), nada a liberar |

> **Firewall do Windows**: as **saídas** (ping, SNMP) normalmente já são permitidas. O script do IIS
> cria a regra de **entrada** para a porta do site. Do lado dos equipamentos, confira se o
> SNMP aceita consultas vindas do IP do servidor do agente (ACL/community) — muitas vezes só o IP do Zabbix
> está liberado. Lista completa e exemplos: [Rede e firewall](03-instalar-agente.md#rede-e-firewall-pré-requisitos--leia-antes-de-cadastrar).

## Ordem da instalação

**Servidor local (IIS):**

1. [Instalar o PostgreSQL](../../deploy/postgres/README.md)
2. [Instalar o servidor no IIS](02-instalar-servidor-iis.md)
3. [Instalar o agente](03-instalar-agente.md)

**VPS:**

1. [Instalar na VPS](02b-instalar-em-vps.md) (o banco já vem junto)
2. [Instalar o agente dentro da rede da empresa](03-instalar-agente.md)

**Depois, nos dois casos:**

4. [Primeiro acesso, filiais, equipamentos, procurar na rede, O que monitorar](04-primeiro-acesso.md)
5. [Avisos por e-mail, Teams e Telegram (níveis)](05-avisos-email-teams-telegram.md)
6. [TV em modo painel (Destaques / Completa / Mapa)](06-tv-modo-painel.md)
7. [Usuários e login pelo Active Directory](09-usuarios-e-ad.md)
8. [SLA de incidentes (prazos, relatório mensal para a diretoria)](10-sla.md)
9. [Coletor de atualizações (SO e atualizações pendentes dos PCs)](11-coletor-atualizacoes.md)
10. [Acesso remoto (conectar na tela dos computadores, instalação por GPO)](12-acesso-remoto.md)
11. [Computadores: SO, atualizações e acesso remoto com uma GPO só](13-computadores-gpo.md)
12. [Manutenções programadas, garantias e licenças](14-manutencao-garantias.md)

Se algo der errado: [Solução de problemas](07-solucao-de-problemas.md).
Levar uma instalação do IIS para a VPS / vender como serviço: [Migrar para VPS/SaaS](08-migrar-para-vps-saas.md).

## O menu do Ativos TI

**Painel · Filiais · Equipamentos · Servidores · SLA · Histórico · Relatórios · Manutenções · Garantias e licenças · Importar planilha · Importar do Zabbix · Avisos · Agentes · Configurações**
(com **Usuários**, **E-mail**, **Active Directory** e **SLA**), e embaixo **Minha senha** e **Sair**.
Usuários com perfil *Visualização* veem só o **Painel**, o **SLA**, **Manutenções** e **Garantias e licenças** (sem poder alterar).
