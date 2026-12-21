# Ativos TI — Monitoramento de unidades e equipamentos em mapa (Fase 1)

> Nome do produto: **Ativos TI** (antes chamado provisoriamente de "NetMap"; os projetos de código continuam `NetMap.*`).

## Intenção

A empresa tem filiais espalhadas pelo Nordeste. Hoje usa Zabbix, mas o visual é
ultrapassado e há atraso entre a queda e a visualização. Queremos um painel
**amigável, em tempo real e confiável**, exibido numa **TV da TI**, que mostre:

- um **mapa** com todas as unidades interligadas à matriz (linhas coloridas);
- **quadros por categoria** (Links, Switches, Impressoras, Telefones IP, …)
  agregando todas as filiais, verdes quando tudo está ok e, quando há problema,
  listando **filial – setor – IP – motivo**;
- **avisos** por **e-mail** e **Microsoft Teams** quando um link ou equipamento
  crítico cai e quando volta.

Fase 1 roda num servidor interno com **IIS**. Depois o mesmo produto vai para
uma VPS com domínio próprio e é vendido como **SaaS** para outras empresas.

Quem mantém o código é o Claude, a partir de pedidos do usuário (vibe coding):
priorizar simplicidade, uma linguagem só no backend e documentação para retomada.

## Objetivos (Fase 1)

1. Mapa (Leaflet, tema escuro) com unidades e linhas Matriz → Filial.
   Unidade verde (ok), amarela (algum equipamento com problema), vermelha (link fora).
2. Quadros por categoria com lista de problemas (filial – setor – IP – motivo).
3. Agente coletor checando cada equipamento a cada **5 s** (ping; porta TCP como
   alternativa). DOWN após **3 falhas seguidas**, UP após **2 sucessos**.
4. **Link fora x equipamento fora**: cada unidade tem um ou mais equipamentos marcados
   como **link da filial** (antes "porta de entrada": roteador/firewall/link), cada um
   principal ou backup, com operadora (cadastro de operadoras). Se **todos** caem, a unidade
   fica "LINK FORA" e os demais equipamentos dela ficam cinza ("sem acesso"), gerando um
   alerta só. Se só alguns caem, ela fica em Atenção ("Funcionando no backup (operadora)").
5. **SNMP**: estado de impressoras (sem papel, atolada, tampa aberta, toner baixo
   com %, offline); latência/perda nos links (amarelo antes de cair); status de
   portas dos switches.
6. **Diagnóstico pela porta do switch**: se um equipamento não responde e tem
   switch/porta cadastrados, consultar a porta: apagada ⇒ "desligado ou cabo
   desconectado"; acesa ⇒ "travado ou IP alterado".
7. Histórico de quedas com duração e disponibilidade (%).
8. Avisos por e-mail + Teams (Workflows webhook) para: link de unidade, equipamento
   marcado como **crítico**, agente parado. Também avisa a volta (com duração).
   Quedas simultâneas são agrupadas numa mensagem só.
9. Faixa "Monitoramento parado" no painel se o agente parar de mandar sinal.
10. Importação de unidades e equipamentos do **Zabbix 6.0** via API (token de leitura),
    com prévia e revisão; geolocalização por endereço/CEP ou clique no mapa.
11. Cadastro simples pela tela (unidades, equipamentos, canais de aviso, agentes).
12. Modo TV: link com chave que abre o painel sem login.

## Não-objetivos (Fase 1)

- WhatsApp (entra depois via API oficial; canais de aviso já são plugáveis).
- Telegram (empresa não usa).
- Cobrança/planos do SaaS, cadastro self-service de empresas.
- Auto-discovery de rede (varredura de sub-rede) e descoberta automática de porta
  do switch via tabela MAC/LLDP — porta é informada no cadastro.
- Gráficos detalhados de séries históricas (o Zabbix continua existindo para isso).

## Anti-objetivos

- **Verde enganoso**: nunca mostrar ok quando o monitoramento parou.
- **Enxurrada de alertas**: grupo que recebe 40 mensagens por queda passa a ser ignorado.
- **Monitoramento que morre junto com o IIS** (reciclagem de app pool).
- Dependência do Zabbix para funcionar (impediria vender o SaaS).

## Restrições

- Fase 1: Windows Server + IIS na matriz; o servidor da matriz **alcança** os
  equipamentos das filiais (VPN/MPLS) ⇒ um único agente na matriz basta.
- Depois: VPS (Linux ou Windows) com domínio externo, multi-empresa.
- Zabbix 6.0.40 existente; Microsoft 365 + Teams disponíveis.

## Abordagens consideradas

| Abordagem | Prós | Contras | Decisão |
|---|---|---|---|
| **A. Site ASP.NET Core no IIS + agente separado (Serviço do Windows)** | Agente sobrevive à reciclagem do IIS; é o mesmo agente que cada cliente do SaaS instalará; uma instalação web só | Duas peças para instalar | **Escolhida** |
| B. Tudo dentro do site (BackgroundService no IIS) | Instalação única | IIS recicla/desliga o site ⇒ monitoramento para sem aviso | Descartada |
| C. Só camada visual lendo o Zabbix | Mais rápido | Herda atraso, sem diagnóstico, não vendável sem Zabbix | Descartada |

Usuário delegou as escolhas técnicas ao Claude.

## Arquitetura

```
 ┌────────────── Servidor da matriz ──────────────┐
 │  IIS ─ NetMap.Server (ASP.NET Core .NET 10)    │◄── TV / navegador (React + SignalR)
 │        API REST + SignalR + SPA React          │──► E-mail (SMTP) / Teams (webhook)
 │        PostgreSQL                              │◄── Zabbix API (importação)
 │                     ▲ HTTPS (chave do agente)  │
 │  Serviço Windows ─ NetMap.Agent ───────────────┼──► ping / TCP / SNMP nos equipamentos
 └────────────────────────────────────────────────┘     das filiais (via VPN/MPLS)
```

### Peças

- **NetMap.Shared** — DTOs do protocolo agente↔servidor, enums e regras puras
  (histerese, status efetivo da unidade, decodificação de erros de impressora).
- **NetMap.Server** — ASP.NET Core: EF Core + PostgreSQL, autenticação por cookie,
  SignalR (`/hubs/status`), API de cadastro, API do agente, importação Zabbix,
  geocodificação (ViaCEP + Nominatim), notificações (MailKit + Teams Adaptive Card),
  vigia de agente parado. Serve a SPA React compilada em `wwwroot`.
- **NetMap.Agent** — Worker Service (Serviço do Windows): baixa a configuração
  (lista de equipamentos) a cada 30 s, checa a cada 5 s em paralelo, mantém a
  histerese, faz SNMP (impressoras 60 s, links/qualidade contínua), diagnóstico de
  porta do switch quando algo cai, e envia ao servidor **apenas mudanças** + um
  snapshot completo a cada 30 s (heartbeat).
- **web/** — React + TypeScript + Vite, react-leaflet, @microsoft/signalr.

### Multi-empresa desde o início

Todas as tabelas têm `TenantId`. Usuário e agente pertencem a um tenant; filtros
globais do EF garantem isolamento. Fase 1 cria um tenant único na primeira execução.

### Modelo de dados (principal)

- `Tenant` (Nome, TvToken)
- `User` (Email, Nome, SenhaHash, Papel Admin/Viewer)
- `Site` — unidade (Nome, Cidade, UF, Endereço, Lat/Lon, ÉMatriz, GatewayDeviceId)
- `Device` — equipamento (Unidade, Nome, Setor, IP, Categoria, Método de checagem,
  Porta TCP, Crítico, SNMP habilitado/community, Switch de uplink + porta, ZabbixHostId)
- `DeviceState` — estado atual (Status, Motivo, Latência, Perda, Desde, Detalhes JSON)
- `Outage` — histórico de quedas (início, fim, duração, motivo)
- `Agent` — agentes (Nome, hash da chave, último sinal, versão)
- `NotificationChannel` — canais (Email | Teams, destino, ativo)

### Status

`Up` (verde) · `Degraded` (amarelo: impressora com erro, link lento/com perda) ·
`Down` (vermelho) · `Unreachable` (cinza: atrás de um link fora) · `Unknown`.

Equipamento com **"Pode ficar desligado"** (`Device.MayBeOff`, padrão para notebooks; nunca em links): `Down` vira `Unknown`
no painel (cinza "Desligado"), sem aviso e sem incidente de SLA. A tela Agentes avisa agentes com versão menor que a do
servidor (`VersionRules.IsOutdated`).

Status da unidade: **todos** os links monitorados Down ⇒ **LinkDown** ("LINK FORA");
senão algum link ou equipamento Down/Degraded ⇒ **Warning** (Atenção); senão **Ok**.
Com vários links, o status combinado dos links (`SiteRules.CombinedLink`) é: todos Down = Down;
algum Down/Degraded = Degraded; senão Up. Os demais equipamentos só ficam `Unreachable` com a
filial sem nenhum link no ar. Algum link fora, nenhum principal no ar e um backup no ar ⇒ o
cartão mostra "Funcionando no backup (operadora)". Detalhes:
`docs/superpowers/specs/2026-12-04-operadoras-multi-link-design.md`.

### Avisos

Disparam em: unidade LinkDown/volta, equipamento crítico Down/volta, agente parado/volta, e queda/volta de
um link com outro link da filial no ar (aviso Alto "Link principal fora – … no backup (operadora)" / "Link backup fora – …").
Janela de agrupamento de 20 s por empresa. Equipamentos `Unreachable` não geram aviso.
Teams: Workflow "Ao receber uma solicitação de webhook, postar em um canal/chat".

## Decidido pelo usuário

- Painel na TV + avisos por e-mail e Teams. Telegram descartado; WhatsApp depois.
- Quadros por categoria agregando todas as filiais, listando filial – setor – IP – motivo.
- SNMP de impressoras/links **e** diagnóstico pela porta do switch já na fase 1.
- Importar do Zabbix 6.0.
- Rodar primeiro no IIS, depois VPS como SaaS.

## Decisões do Claude (podem ser revistas)

- C# / ASP.NET Core .NET 10 (LTS), PostgreSQL, React + Vite, Leaflet com mapa
  OpenStreetMap (a CARTO passou a exigir chave), SignalR, MailKit.
- Intervalos: checagem 5 s, config 30 s, heartbeat 30 s, agente "parado" após 90 s,
  SNMP de impressora 60 s. Link amarelo com perda ≥ 20 % ou latência ≥ 300 ms
  (janela das últimas 20 checagens).
- Agrupamento de avisos: 20 s.
- Modo TV por URL com chave (`/tv?k=...`), sem login.

## Deixado para quem constrói

Layout fino das telas, mensagens exatas, estrutura de pastas, testes.

## Atualização (02/12/2026) — Painel por lojas e "O que monitorar" (aprovado pelo dono)

- **TV por lojas** (protótipo aprovado: `docs/design/painel-lojas-prototipo.html`, telas `docs/design/aprovado-*.png`),
  tema claro no estilo Apple (fonte do sistema, cores de sistema), três visões no topo:
  **Destaques** (manchete do LINK FORA mais antigo com cronômetro, cartões "Precisam de atenção", lojas OK em chips verdes),
  **Completa** (lojas com problema em cartões com as subcategorias + itens; lojas OK em blocos verdes pequenos; cabe 54 lojas
  em 1920×1080) e **Mapa** (visão anterior). TV aceita `?visao=` (via `/api/tv/enter?k=…&visao=…`).
- **Ordem estável**: gravidade (link fora → atenção → ok → sem dados), empate alfabético; uma loja que melhora só desce
  depois de 120 s.
- **Renomear loja** inline (admin): 1–60 caracteres (grupos/tipos renomeados: 40), sem repetir (ignora maiúsculas/acentos), Desfazer; avisos agrupam por
  `SiteId` para não duplicar quando a loja é renomeada durante uma queda.
- **O que monitorar** (Configurações): tipos padrão (agora 13: + Desktops, Balanças, Leitores de código de barras, TVs;
  Access Points viraram "Antenas / Wi-Fi") podem ser desligados (`Tenant.DisabledCategories`); grupos da empresa
  (`DeviceGroup`: nome, ícone, monitorado) e `Device.GroupId`. Desligado = o agente não verifica e o painel não mostra.
  Os tipos novos chegam aos agentes antigos como `Other` (compatibilidade do protocolo).
- "Unidades" passa a se chamar **Lojas** na interface.

## Atualização 03/12/2026 — SLA de incidentes

Cada queda vira um incidente com prazo (Crítico 4 h, Alto 8 h, Atenção 24 h), com a culpa separada entre TI e Operadora,
tela **SLA**, relatório mensal por e-mail e quadro opcional na TV. Os limiares desta fase (5 s, 3 falhas, 2 OK, 90 s...)
continuam valendo; o protocolo do agente não mudou. Desenho e decisões: `docs/superpowers/specs/2026-12-03-sla-design.md`;
rotas: `docs/api-contract.md` (seção SLA); guia: `docs/instalacao/10-sla.md`.

## Atualização 21/12/2026 — Janela de manutenção, garantias e licenças (pedido do dono)

- **Janela de manutenção**: filial inteira ou um equipamento, início/fim (até 31 dias) e motivo. Ativa = sem aviso e sem
  incidente de SLA novo (o que já estava aberto segue); painel/TV mostram "Em manutenção até HH:MM" e o selo MANUTENÇÃO; filial
  em manutenção não vira a manchete da visão Destaques. Ao terminar, quem continuar fora/com problema avisa ("Continua fora
  após a manutenção") e abre incidente — a queda não fica escondida. Ninguém fica "verde" por estar em manutenção: o status
  real continua aparecendo.
- **Garantia** (nº de série + "garantia até" no equipamento) e **licenças** (nome, fornecedor, quantidade, vencimento):
  aviso com 60, 30, 7 dias e no vencimento (Atenção; vencida = Alto), uma vez por marco.
- Sem mudança no protocolo do agente. Rotas: `docs/api-contract.md` (Manutenções; Garantias e licenças).
- Próximas fases combinadas: tráfego dos links (SNMP, alerta perto de 100% da velocidade contratada), clientes por antena
  Extreme + mapa de calor na planta baixa, backup diário da configuração de switches/firewalls.

## Atualização 21/12/2026 — Velocidade dos links (leiaute aprovado pelo dono)
- O agente lê por SNMP, a cada 60 s, os contadores de bytes da porta do roteador/firewall ligada à operadora (ou do próprio link)
  e calcula download/upload em Mb/s. No cadastro do link: "Ler o tráfego em" (equipamento) + "Porta ligada à operadora" (lista
  lida do equipamento de hora em hora, ou digitada). Em branco = não mede.
- Página da filial: barras de download/upload × velocidade contratada (verde < 75%, laranja < 90%, vermelho ≥ 90%) e gráfico das
  últimas 24 h (média de 5 min, pico, linha do contratado). Histórico guardado 90 dias.
- Aviso "Link quase cheio – {filial} ({operadora})" (Atenção) acima de 90% por 10 minutos seguidos; "Link normal de novo"
  abaixo de 75%. Sem velocidade contratada ou em manutenção: não avisa. Painel/TV: "Link Vivo cheio · 94%" no cartão da filial.
- Protocolo: só campos opcionais (`AgentDevice.traffic/listInterfaces`, `DeviceDetails.traffic`) e rota nova
  `POST /api/agent/interfaces`; agentes antigos continuam funcionando (sem tráfego).

## Atualização 21/12/2026 — Antenas Wi-Fi / ExtremeCloud IQ (leiaute aprovado pelo dono)
- O **servidor** (serviço de fundo `WifiPoller`, não o agente: é uma API na nuvem, não teste de equipamento) lê o ExtremeCloud IQ
  a cada 5 min com a chave da API (Configurações → Antenas, guardada cifrada). Cada AP é ligado ao equipamento cadastrado por nº de
  série, IP ou nome. Grava aparelhos por antena (estado atual + blocos de 5 min, 90 dias).
- Plantas baixas por filial/andar (imagem ou PDF; PDF vira imagem no navegador, uma planta por página), antenas posicionadas
  arrastando. Mapa de calor: verde até 20, laranja 21–40, vermelho acima de 40 aparelhos (limites ajustáveis por antena).
- Página da filial (andares, mapa de calor/antenas, controle de 24 h, painel lateral), visão **Wi-Fi** no painel e na TV (fundo
  escuro no modo escuro, rodízio de andares a cada 20 s, faixa vermelha "AP-X cheia · N aparelhos"), linha "Wi-Fi: N aparelhos ·
  AP-X cheia" no cartão da filial, relatório de horário de pico (Relatórios → Wi-Fi, Excel).
- Sem aviso por e-mail/Teams de antena cheia nesta fase (só painel/TV). Sem mudança no protocolo do agente.
