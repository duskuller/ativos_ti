# SLA de incidentes — desenho

Data: 03/12/2026 · Protótipo aprovado como direção: https://claude.ai/artifact/83Z1jK6up8ittorN53Qnxi

## Por quê

O dono do produto quer **mostrar para a diretoria que a TI atende no prazo**. O SLA é uma ferramenta de
prestação de contas: um número claro ("92% dos incidentes resolvidos no prazo"), a evolução mês a mês e a
separação justa entre atraso da TI e atraso da operadora de link.

## Objetivos

1. Cada queda vira um **incidente com prazo**, de forma **automática** (ninguém clica em nada).
2. Tela **SLA** no sistema com escolha de **período** (este mês, mês passado, últimos 90 dias, de/até) e botão
   **"Versão para imprimir"** (o navegador gera o PDF).
3. **Relatório mensal por e-mail** (no corpo do e-mail, HTML) para a diretoria, todo dia 1º, com o mês anterior.
4. Atrasos separados em **"TI"** e **"Operadora"** (queda de link de filial = operadora).
5. Metas configuráveis por nível e meta de disponibilidade por filial.

## Não-objetivos

- Botão "Assumir", responsável ou tempo até o primeiro atendimento (decisão do usuário: só tempo total).
- Pausa manual "aguardando terceiro" (exige clique). A culpa é separada automaticamente.
- PDF gerado no servidor ou anexado ao e-mail (decisão do usuário: opção 1, sem biblioteca de PDF).
- Multas/créditos calculados em reais.

## Anti-objetivos (seria fracasso mesmo funcionando)

- Um link de filial que cai gerar 15 incidentes (um por equipamento atrás dele) e derrubar o "% no prazo".
- Mudar uma meta hoje e reescrever o resultado dos meses passados.
- Relatório que culpa a TI por atraso da operadora.
- Verde enganoso: período com o agente parado aparecer como 100% no prazo sem aviso.

## Regras

**Incidente** = período contínuo em que um equipamento ficou fora (`Down`) ou com problema (`Degraded`).
Hoje a tabela `Outages` registra cada mudança de estado; uma sequência `Degraded → Down` do mesmo
equipamento, sem voltar a `Up` entre elas, forma **um** incidente (o nível é o mais grave atingido).

**Nível** (igual ao dos avisos, `AlertLevel`):
- **Crítico**: link **principal** da filial fora (ou link backup fora sem nenhum outro link no ar), ou equipamento marcado
  como crítico fora.
- **Alto**: link **backup** fora com outro link da filial no ar; qualquer outro equipamento fora.
- **Atenção**: problema leve (`Degraded`: impressora sem papel, link lento...).

**Prazo padrão**: Crítico 4 h, Alto 8 h, Atenção 24 h (configurável). Contagem **24 h todos os dias** ou
**só horário comercial** (padrão 08:00–18:00, seg–sáb, configurável), no fuso da empresa.

**Prazo congelado**: ao abrir o incidente grava-se o nível e o prazo (minutos + modo de contagem) vigentes
naquele momento. Mudar as metas só vale para incidentes novos. Quedas anteriores à ativação do SLA não entram
no "% no prazo" (a tela diz "SLA medido desde dd/mm/aaaa"); a disponibilidade continua sendo calculada.

**Equipamentos atrás de um link caído** não viram incidentes próprios: a queda de um equipamento que começa
enquanto o link da filial está fora (ou até 2 min antes, pela ordem de chegada dos relatórios) é absorvida pelo
incidente do link. Se o equipamento continuar fora depois que o link voltar, abre-se um incidente dele a partir
da volta do link.

**Culpa (causa)**: incidente de um link da filial (principal ou backup) = **Operadora**; todos os outros = **TI**.

**No prazo** = resolvido (voltou a `Up`) com tempo de contagem ≤ prazo. Incidente aberto que já passou do prazo
conta como **fora do prazo**; aberto dentro do prazo não entra no % (aparece como "em andamento").

**% no prazo** do período = no prazo ÷ (no prazo + fora do prazo), contando cada incidente uma vez (ver
"Decisões complementares"). Mostrado em três números: geral, só TI, só Operadora.

**Disponibilidade por filial** = tempo do período com **pelo menos um link monitorado no ar** (a filial só conta como fora
quando todos os links estão fora ao mesmo tempo), comparada à meta (padrão 99,5%), com "queda permitida restante" no período
corrente. Detalhes de operadora e vários links em "Operadoras e vários links por filial", abaixo.

**Monitoramento parado**: se o agente ficou offline no período, o relatório mostra um aviso com o total de horas
sem monitoramento (não inventa verde).

## Decisões complementares (revisão do desenho — escolhas do mantenedor, o dono pode corrigir)

- **Tabela própria de incidentes** (`SlaIncident`), com ciclo de vida próprio. Não é 1:1 com `Outages`.
- **Escalada `Degraded → Down`**: o incidente passa ao nível mais grave. O novo prazo conta **a partir da
  escalada**, mas nunca termina depois do prazo original. Grava-se o vencimento final (`DueAt`) já calculado.
  Exemplo: impressora com Atenção (24 h) que cai depois de 20 h → vence 8 h após a queda, limitado ao fim das 24 h.
- **Fim do incidente**: só **`Up`** encerra como resolvido. `Unknown` (agente reiniciando) e `Unreachable`
  continuam o mesmo incidente. Equipamento excluído, desativado ou que deixou de ser monitorado → incidente
  **cancelado**, fora do % (exceto se já tinha vencido: o atraso continua contando; ver "Correções da revisão geral").
- **Monitoramento parado**: o `AgentWatchdog` passa a gravar os intervalos sem agente (`MonitoringGap`, por
  empresa, já que agentes não são ligados a filiais). Esse tempo **pausa** o cronômetro dos incidentes abertos
  e sai do denominador da disponibilidade. O relatório mostra "X h sem monitoramento".
- **Em que período o incidente conta** (uma vez só, e o mês fechado não muda depois): resolvido no prazo →
  conta no período em que foi **resolvido**; fora do prazo → conta no período em que o **prazo venceu**.
- **Início da medição**: data em que o SLA foi ativado na empresa (gravada na primeira vez que as
  configurações de SLA são salvas, ou na migração para empresas já existentes). Sem reprocessar quedas antigas.
  O gráfico de 6 meses mostra só os meses medidos.

## Telas

- Menu **SLA** (Admin e Visualização veem; só Admin edita metas). Abas: **Resumo** (cartões: % no prazo
  geral/TI/Operadora, incidentes no período, tempo médio de solução, disponibilidade geral; gráfico dos últimos
  6 meses; tabela por nível), **Incidentes** (abertos com cronômetro do prazo e lista do período), **Filiais**
  (disponibilidade × meta, queda permitida restante), **Operadoras** (operadoras com link monitorado ou incidente no período:
  disponibilidade por link, quedas, tempo médio de reparo, fora do prazo, contato/contrato e lista para cobrança).
- **Exportar**: Excel (.xlsx, uma aba por parte do relatório) ou CSV (uma parte), gerado no navegador a partir do relatório já carregado (`web/src/lib/slaExport.ts`).
- Seletor de período no topo (presets + de/até). **Versão para imprimir**: CSS de impressão, uma página A4
  com o logotipo e o nome da empresa, sem menu.
- **Configurações → SLA**: prazos por nível, modo de contagem e horário comercial, fuso horário, meta de
  disponibilidade, destinatários do relatório mensal, liga/desliga do envio, botão "Enviar agora" (período
  escolhido), liga/desliga do quadro na TV (padrão desligado).
- **Operadora**: cadastro em Configurações → Operadoras (nome, telefone/e-mail do suporte, contrato, prazo de reparo do
  contrato); cada link (equipamento marcado "Link da filial") escolhe a operadora. O antigo campo de texto "Operadora do link"
  da filial ficou só como reserva para links sem operadora cadastrada.

## Abordagens consideradas

1. **E-mail HTML + página para imprimir** — escolhida. Simples, sem dependência nova; o PDF sai do navegador.
2. PDF anexado gerado no servidor — descartada pelo usuário: biblioteca nova, licenças (o projeto é AGPL),
   fontes na VPS.
3. (Sobre os dados) calcular tudo na hora sem gravar nada × gravar o prazo no incidente — escolhido gravar
   nível/prazo/causa, para o passado não mudar quando as metas mudam.

## Restrições

- Multiempresa: configurações de SLA por empresa (`TenantId` + filtro), cálculos sempre por empresa.
- Regras puras (junção de quedas, absorção pelo link, tempo em horário comercial, % no prazo) em `NetMap.Shared`
  (novo `SlaRules`) com testes.
- Não mexer no protocolo do agente (tudo é calculado no servidor).
- E-mail pelo SMTP já configurado em Configurações → E-mail; textos em pt-BR.
- Atualizar `docs/api-contract.md`, este desenho, o desenho da fase 1 e um guia novo em `docs/instalacao/`.

## Deixado para quem implementar

Nomes de tabelas/colunas e rotas; o horário exato
do envio mensal (sugestão 08:00 do dia 1º no fuso da empresa, com proteção contra envio duplicado); o desenho do
gráfico de 6 meses; feriados ficam fora desta versão.

## Implementação (decisões tomadas durante a construção)

- **"Link fora"** = **todos** os links monitorados da filial em `Down` (filial sem nenhum link no ar). Link `Degraded`
  (instável), ou um link fora com outro no ar, não absorve os demais equipamentos. **Volta do link** = algum link sai de `Down`
  para `Up` ou `Degraded` e a filial volta a ter link; equipamentos que continuam com problema ganham incidente próprio a partir daí.
- **Vencimento (`DueAt`) é calculado na leitura**, não gravado: pausas por monitoramento parado podem empurrá-lo.
- **Disponibilidade mostra "—"** quando não há nada medível: nenhum agente visto ainda, período inteiro sem monitoramento,
  nenhuma filial com link definido, ou período no futuro. Nunca 100% por falta de dado.
- **`MonitoringGap`** é conciliado pelo vigia (`AgentWatchdog`) a cada ciclo (15 s): abre quando nenhum agente da empresa está
  online, fecha quando algum volta. Em modo demonstração o vigia não roda.
- **A configuração (e `MeasuredSince`) é criada** na primeira mudança de estado da empresa ou no primeiro acesso à tela SLA,
  o que ocorrer primeiro.
- **Tempo médio de solução** é tempo de relógio (início → volta), não o tempo contado do prazo.
- **"Abertos agora"** lista os incidentes abertos neste momento, qualquer que seja o período escolhido (exceto os que começaram
  depois do fim do período).
- **Relatório mensal**: enviado a partir do dia 1º às 08:00 no fuso da empresa (verificação a cada 15 min), com o mês
  anterior; se falhar, tenta de novo até dar certo (guarda o último mês enviado).
- **Demonstração**: o modo demo cria 3 operadoras fictícias cadastradas (com telefone, contrato e prazo do contrato), duas filiais
  com link principal e backup (numa delas o principal fica fora: "Funcionando no backup"), incidentes dos últimos 3 meses, quedas de link correspondentes e um
  agente "visto" que o simulador mantém atualizado — só junto com um conjunto de demonstração recém-criado (nunca em cima de
  dados existentes).

### Correções da revisão geral (03/12/2026)

- **Cancelamento gravado**, não decidido na leitura (senão um mês fechado mudaria e daria para "limpar" atraso excluindo o
  equipamento): `SlaCancellation` grava `Canceled` + `EndedAt` = agora nos abertos de equipamento excluído, desativado ou fora de
  "O que monitorar". Roda logo depois das mudanças de cadastro/escopo na tela e no vigia a cada 15 s (que não roda em demo; lá as
  telas cobrem). O relatório confia no estado gravado; **cancelado que já tinha vencido** (vencimento < cancelamento) conta como
  fora do prazo no período do vencimento; cancelado ainda no prazo fica fora. Equipamento que volta a `Up` sem incidente aberto não
  faz nada (reativar não ressuscita incidente).
- **Primeira observação** de um equipamento (estado anterior `Unknown`, que o servidor só grava no estado recém-criado — o agente
  nunca envia `Unknown` e nada no servidor grava `Unknown` quando o agente para) **nunca abre incidente**: o problema pode ser
  anterior ao monitoramento.
- **Link fora** só conta links **monitorados** (um link desativado/fora do escopo gravado como `Down` não silencia a filial nem
  absorve incidentes). Com a filial sem link, a **escalada** de equipamento que não é link é ignorada (a piora é efeito do link).
- **Carência da volta do link**: incidente aberto pela regra "continua fora depois da volta do link" (coluna
  `SlaIncident.OpenedByLinkReturn`) que volta a `Up` em até 2 min (mesma janela da absorção) vira `Absorbed`, não incidente da TI.
- **Disponibilidade começa na primeira evidência de monitoramento** da empresa (o mais antigo entre `DeviceState.Since` e
  `Outage.StartedAt`; agentes e filiais não guardam data de criação, então vale para todas as filiais). Não usa `MeasuredSince`.
  Período medido ≤ 0 → "—". A queda permitida também conta só desse início.
- **Arredondamento para baixo** em todo lugar: % no prazo com 1 casa (contado com inteiros: 2 de 3 = 66,6%), disponibilidade com
  2 casas (99,996% = 99,99%). Tela e e-mail mostram o mesmo número.
- **Relatório mensal**: ligar o envio pela primeira vez (nunca enviado) marca o mês anterior como enviado (no fuso da empresa); o
  envio automático pula, sem e-mail, meses que terminaram antes de `MeasuredSince`; o e-mail diz "SLA medido desde dd/mm/aaaa"
  quando a medição começou dentro do período e mostra a disponibilidade mesmo sem incidentes. "Maiores atrasos" mostra o tempo além
  do prazo (`lateMinutes`).
- **Quadro da TV**: lista limitada a 5, mas o título usa os totais de abertos e vencidos (`slaOpenTotal`, `slaOpenLate`).

### Operadoras e vários links por filial (04/12/2026)

Desenho: `docs/superpowers/specs/2026-12-04-operadoras-multi-link-design.md`.

- **Cada link tem o próprio incidente** (causa Operadora), com operadora, circuito e papel (principal/backup) **gravados na
  abertura** (`SlaIncident.LinkProviderId|CircuitId|LinkRole`); mudar o cadastro depois não muda incidentes antigos. Incidentes de
  link nunca são absorvidos.
- **Nível do link** (`SlaRules.LinkLevel`): principal fora = **Crítico**; backup fora = **Alto** se outro link monitorado da filial
  segue no ar, senão **Crítico**. O nível é decidido **quando o link cai** e nunca é rebaixado depois, então a ordem das quedas
  importa: se o backup cai primeiro (com o principal no ar) ele fica Alto; se o principal já estava fora quando o backup caiu, o
  backup é Crítico. A escalada normal (Atenção → fora) continua valendo.
- **Absorção** dos demais equipamentos só com **todos** os links fora (ver "Link fora" acima).
- **Disponibilidade da operadora** = **por link**: soma do tempo fora de cada link dela ÷ (período × quantidade de links).
  **Disponibilidade da filial** = tempo com pelo menos um link monitorado no ar (interseção das quedas de todos os links).
- **Prazo do contrato**: se a operadora tem "prazo de reparo do contrato" (`LinkProvider.ContractRepairHours`), ele **substitui**
  o prazo do SLA no "fora do prazo" da linha dessa operadora, contado em **tempo corrido** (relógio, sem horário comercial nem
  pausas): fora do prazo = (fim, ou agora se aberto) − início > prazo do contrato. Sem prazo de contrato vale o prazo do SLA do
  nível. Os totais gerais (% no prazo, TI × Operadora) continuam usando o prazo do SLA.
- O relatório mostra, por operadora: links, filiais, disponibilidade, quedas, tempo médio de reparo, fora do prazo, telefone,
  e-mail e número do contrato; por filial, as operadoras dos links ("Vivo + Claro"); por incidente, operadora, circuito e papel.
  Filial sem operadora cadastrada no link usa o texto antigo "operadora do link" da filial, se houver.
- **Limitações conhecidas**:
  - links **desativados** (ou fora de "O que monitorar") ficam fora da disponibilidade da filial e da operadora (não têm quedas
    gravadas e pareceriam sempre no ar); filial cujo **único** link está desativado sai do relatório de filiais;
  - incidente antigo (sem `LinkProviderId` gravado) de um link **excluído** não é atribuído a nenhuma operadora (a operadora vem
    do link atual, que não existe mais); incidentes novos guardam o id da operadora e não dependem do link.
- **Desde quando é link** (`Device.LinkSince`, migração `LinkSince`): gravado com a hora atual quando o equipamento passa a ser
  link (cadastro do equipamento, `gatewayDeviceId` da filial antiga, importação do Zabbix) e apagado (null) quando deixa de
  ser. null = "sempre foi link" (links que já existiam antes da coluna, convertidos e demonstração). No relatório:
  - o link é medido a partir de `max(início do período medido, LinkSince)`; antes disso ele **não segura a filial** (conta como
    fora na interseção), então quedas do principal antes de um backup existir continuam como filial fora;
  - a filial é medida desde o link mais antigo dela (filial cujo único link foi marcado no meio do período: o tempo antes não
    entra no denominador);
  - na operadora, cada link entra com o seu próprio período (de `LinkSince` em diante) e quedas que terminaram antes de
    `LinkSince` não contam (nem em quedas nem no tempo médio de reparo);
  - desmarcar e marcar de novo recomeça a contagem (limitação aceita).

### Mostradores (03/12/2026, aprovado pelo dono)

- **Meta de % no prazo**: `SlaSettings.OnTimeTargetPercent` (padrão 90, 50–100; migração `SlaMetaNoPrazo`), em
  `SlaSettingsDto` (PUT sem o campo mantém o valor) e em `targets.onTimeTargetPercent` do relatório.
- **Faixas** (`SlaRules.GoalZone`, igual a `goalZone` na tela): verde na meta; laranja de `max(início da escala, meta − 10)` até a
  meta; vermelho abaixo. Escala do velocímetro: 50–100% (no prazo), 95–100% (disponibilidade). Sem valor = cinza, "Sem dados",
  sem ponteiro (nunca verde). O e-mail mensal pinta o % no prazo com a mesma regra e mostra "meta X%".
- **Relógio do prazo**: uma volta = `targetMinutes` (novo campo opcional da linha de incidente, só abertos: minutos contados do
  início ao vencimento). Antes de vencer, o que falta é interpolado entre a chegada dos dados e o vencimento (exato em 24 h, sem
  saltos no horário comercial); depois de vencer, conta o tempo de relógio desde o vencimento, até mais uma volta. Verde < 75%,
  laranja até 100%, vermelho depois (mostrador avermelhado + anel interno do excesso). Mesma peça no quadro da TV.
