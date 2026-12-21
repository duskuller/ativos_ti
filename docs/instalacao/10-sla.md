# 10 · SLA de incidentes

O **SLA** responde a uma pergunta simples da diretoria: *"a TI está resolvendo os problemas no prazo?"*
O Ativos TI mede isso sozinho, sem ninguém precisar clicar em nada.

## O que é

- Toda vez que um equipamento cai (ou fica com problema), o sistema abre um **incidente** com um **prazo**.
- Quando o equipamento volta ao normal, o incidente é encerrado e o sistema confere se foi **no prazo** ou **fora do prazo**.
- No menu **SLA** você vê o resultado: % no prazo, evolução mês a mês, disponibilidade de cada filial e quais quedas foram culpa da operadora.

## Como os incidentes são criados (automático)

| Situação | Nível | Prazo padrão |
|---|---|---|
| Link **principal** da filial fora, ou equipamento marcado como **crítico** fora | **Crítico** | 4 horas |
| Link **backup** fora enquanto outro link da filial está no ar | **Alto** | 8 horas |
| Qualquer outro equipamento fora | **Alto** | 8 horas |
| Problema leve (impressora sem papel, link lento...) | **Atenção** | 24 horas |

- Cada link da filial tem o **seu** incidente. O nível do link é decidido **na hora em que ele cai** e não muda depois: se o backup cai com o principal no ar, é **Alto**; se o backup cai quando o principal já estava fora (a filial ficou sem link), é **Crítico**.
- Se um problema leve piora e o equipamento cai, o incidente sobe de nível. O novo prazo conta a partir da queda, mas nunca passa do prazo original.
- Só o equipamento voltar a **funcionar (Verde)** encerra o incidente. Equipamento excluído, desativado ou que deixou de ser monitorado tem o incidente **cancelado** na hora (não entra na conta). Exceção: se o prazo **já tinha estourado** quando o equipamento foi excluído/desativado, o atraso continua contando como **fora do prazo** (no mês em que venceu). Assim ninguém "limpa" um atraso apagando o equipamento, e um mês fechado não muda.
- Reativar o equipamento depois não reabre o incidente cancelado.
- Quando o sistema vê um equipamento **pela primeira vez** (acabou de ser cadastrado ou o agente acabou de começar) e ele já está com problema, **não abre incidente**: o problema pode ser anterior ao monitoramento. Uma queda depois disso, sim.
- Equipamento marcado como **"Pode ficar desligado"** (ex.: notebook) **não** abre incidente quando desliga.
- Filial ou equipamento em **manutenção programada** (menu **Manutenções**) **não** abre incidente durante o período. Se
  continuar fora quando o período acabar, o incidente abre nessa hora ([guia 14](14-manutencao-garantias.md)).
- Você pode mudar os prazos em **Configurações → SLA**.

## 24 horas ou horário comercial

Em **Configurações → SLA → Como contar o prazo** escolha:

- **24 horas, todos os dias** (padrão): o relógio nunca para.
- **Só no horário comercial**: o relógio só corre no horário e nos dias que você definir (padrão 08:00 às 18:00, segunda a sábado). Uma queda às 19h só começa a contar às 8h do dia seguinte.

O horário usa o **fuso horário** da empresa, escolhido na mesma tela.

## Como a culpa é dividida (TI × Operadora)

- Queda de um **link da filial** (principal ou backup) = culpa da **Operadora**.
- Qualquer outro equipamento = culpa da **TI**.
- **Equipamentos atrás de um link caído não contam.** Se a filial fica **sem nenhum link** (todos caíram), os 15 equipamentos dela ficam sem resposta, mas isso não vira incidente da TI: só contam os incidentes dos links. Se só o principal cai e o backup segue no ar, os equipamentos continuam respondendo normalmente.
- Se algum equipamento continuar com problema **depois** que a filial voltar a ter link, ele ganha um incidente próprio a partir da volta do link. Se ele voltar em até **2 minutos** (só estava reconectando), esse incidente é descartado.
- Enquanto a filial está sem link, um equipamento que piora (ex.: de "Atenção" para "fora") **não** sobe de nível: a piora é efeito do link.
- Um link **desativado** ou fora de "O que monitorar" não conta como link fora (não esconde os problemas da filial).

Assim o relatório nunca culpa a TI por um atraso da operadora.

## "Monitoramento parado"

Se o agente ficar parado (servidor desligado, rede fora...), o sistema **não sabe** o que aconteceu com os equipamentos. Por isso esse tempo:

- **pausa** o relógio dos incidentes abertos;
- **não entra** na conta da disponibilidade;
- aparece num aviso amarelo: *"Monitoramento parado por X h neste período"*.

O sistema nunca mostra um verde falso por causa disso.

## Escolhendo o período

No alto da tela SLA: **Este mês**, **Mês passado**, **Últimos 90 dias** ou **Personalizado** (de/até, no máximo 366 dias).
Cada incidente conta **uma vez só**: se foi resolvido no prazo, conta no período em que foi resolvido; se estourou o prazo, conta no período em que o prazo venceu. Por isso um mês fechado não muda depois.

As abas:

- **Resumo**: velocímetros do % no prazo (geral, só TI, só Operadora) e da disponibilidade geral, total de incidentes, tempo médio de solução, gráfico dos últimos 6 meses e tabela por nível.
- **Incidentes**: os **abertos agora**, cada um com o **relógio do prazo**, e a lista do período.
- **Filiais**: disponibilidade de cada filial contra a meta (padrão 99,5%), as operadoras dos links (ex.: *"Operadora X + Operadora Y"*) e quanto de queda ainda é permitido. A filial só conta como fora quando **todos** os links dela estão fora ao mesmo tempo: se o principal cai e o backup segura, a filial continua 100% no ar.
- **Operadoras**: para cada operadora, quantos links e filiais ela atende, disponibilidade, número de quedas, tempo médio de reparo, **fora do prazo**, telefone/e-mail do suporte e número do contrato, e a lista de quedas (com circuito e papel do link) para **cobrar a operadora**.

### Velocímetros (Resumo)

O ponteiro mostra o resultado do período comparado com a **meta**, marcada com ▲:

- **verde** — na meta ou acima (*Dentro da meta*);
- **laranja** — até 10 pontos abaixo da meta (*Abaixo da meta*);
- **vermelho** — mais de 10 pontos abaixo (*Muito abaixo da meta*).

A escala do % no prazo vai de 50% a 100% e a da disponibilidade de 95% a 100% (valores menores ficam no começo da escala). As metas
ficam em **Configurações → SLA → Metas**: **Meta de % no prazo** (padrão 90%, de 50 a 100) e **Meta de disponibilidade** (padrão
99,5%). Sem incidentes contados (ou sem disponibilidade medida) o velocímetro fica cinza, sem ponteiro, com *Sem dados*.

### Relógio do prazo (Incidentes e TV)

Cada incidente aberto tem um relógio: **uma volta inteira é o prazo dele** (4 h, 8 h ou 24 h). O ponteiro sai do 12 e anda
conforme o prazo é consumido; o anel fica **verde** até 75% do prazo e **laranja** até vencer. Depois do vencimento o relógio fica
**vermelho** e um anel interno mostra quanto já passou (até mais uma volta). Ao lado aparece *"vence em …"* ou *"estourou há …"* e
quanto do prazo já foi usado. O relógio se atualiza sozinho a cada 30 segundos.

## Exportar para Excel ou CSV

O botão **Exportar** (ao lado de *Versão para imprimir*) gera o relatório do período escolhido:

- **Excel (.xlsx)** — um arquivo com uma aba para cada parte: *Resumo*, *Incidentes*, *Abertos agora*, *Filiais*,
  *Operadoras* e *Quedas de link*. Durações em minutos (números), prontas para somar ou fazer gráfico.
- **CSV** — uma parte por arquivo: incidentes do período, disponibilidade das filiais, operadoras ou quedas de link
  (esta última é a que se anexa ao pedido de desconto à operadora).

## Versão para imprimir (PDF)

Clique em **Versão para imprimir**. O navegador abre a impressão com o logotipo e o nome da empresa, sem o menu. Em *Destino* escolha **Salvar como PDF**. Serve para anexar à reunião da diretoria ou a um pedido de desconto à operadora.

## Relatório mensal por e-mail

Em **Configurações → SLA**:

1. Ligue **Enviar o relatório todo mês** e informe os e-mails dos destinatários (separe por vírgula).
2. Salve. Na própria tela, em **Enviar o relatório agora**, escolha o período e clique em **Enviar agora** para testar (salve antes).

O e-mail mostra o % no prazo com a **meta** ao lado e na mesma cor dos velocímetros.

O envio automático acontece **todo dia 1º, a partir das 8h** (fuso da empresa), com o mês anterior. Se o envio falhar, o sistema tenta de novo até conseguir.
Ao ligar o envio pela primeira vez, o primeiro e-mail automático é o do **mês corrente** (enviado no dia 1º do mês seguinte); o mês anterior, que não foi medido inteiro, não é enviado (use **Enviar agora** se quiser). Meses inteiros antes de *"SLA medido desde"* nunca são enviados. Se a medição começou no meio do mês, o e-mail avisa *"SLA medido desde dd/mm/aaaa"*. A disponibilidade aparece mesmo quando não houve incidente.

**Importante:** é preciso ter o e-mail configurado em **Configurações → E-mail** (servidor SMTP). Sem isso o relatório não sai.

## Quadro na TV

Em **Configurações → SLA** ligue **Mostrar o quadro "SLA · prazos" na TV** (vem desligado). O painel da TV passa a mostrar o quadro com até 5 incidentes abertos (só aparece quando há incidente aberto), o que vence primeiro à frente, com o tempo que falta. O título mostra o **total** de abertos e de vencidos, mesmo quando há mais de 5. Cada incidente aparece com o mesmo relógio do prazo da tela de SLA (laranja quando está acabando, vermelho depois de vencer).

## Operadoras

As operadoras são cadastradas em **Configurações → Operadoras** (nome, telefone e e-mail do suporte, número do contrato e
**prazo de reparo do contrato**). Em cada link (equipamento marcado como **Link da filial**), escolha a operadora e o papel
(**Principal** ou **Backup**). Passo a passo: [Operadoras dos links](04-primeiro-acesso.md#operadoras-dos-links).

- **Disponibilidade da operadora** é medida **por link**: uma operadora com 10 links, em que um ficou fora 1 hora, perde só
  a parte desse link (não a de todos).
- **Prazo do contrato**: se a operadora tem **prazo de reparo do contrato** preenchido (ex.: 4 horas), é ele que decide o
  **fora do prazo** na aba **Operadoras**, contado em **tempo corrido** (o relógio não para à noite nem no fim de semana,
  mesmo com "só horário comercial" ligado). Sem prazo no contrato, vale o prazo do SLA do nível (Crítico/Alto).
  O % no prazo do **Resumo** (geral, TI, Operadora) continua usando os prazos do SLA.
- O incidente guarda a operadora, o circuito e o papel do link **do momento da queda**: trocar a operadora do link depois não
  muda as quedas antigas. Excluir uma operadora tira a linha dela do relatório, mas não apaga os incidentes.
- Filiais cadastradas antes do cadastro de operadoras: se o link ainda não tem operadora escolhida, o relatório usa o texto
  antigo "Operadora do link" da filial (se havia). Escolha a operadora no link para aparecerem telefone e contrato.

**Limitações conhecidas:**

- Um link **desativado** (ou com o tipo desmarcado em **O que monitorar**) não entra na disponibilidade. Se era o único link da
  filial, ela sai da aba **Filiais**.
- Um link só conta **a partir do dia em que foi marcado como link** (caixa "Link da filial" no equipamento, filial antiga ou
  importação do Zabbix). Se você cadastrar um **backup no meio do mês**, as quedas do principal antes disso continuam
  aparecendo como filial fora, e a operadora do backup só é medida a partir desse dia. Uma filial cujo primeiro link foi
  marcado no meio do mês é medida a partir desse dia (o tempo antes não conta nem como fora, nem como no ar).
- Links que **já existiam antes desta atualização** contam como se sempre tivessem sido links. Desmarcar e marcar de novo
  "Link da filial" recomeça a contagem desse link no dia em que foi marcado de novo.
- Queda antiga (de antes do cadastro de operadoras) de um link que depois foi **excluído** não é atribuída a nenhuma
  operadora (não há mais de onde saber qual era); as quedas novas guardam a operadora e continuam aparecendo.

## Perguntas comuns

**Por que aparece "—" no lugar do número?**
Porque não há nada para medir, e o sistema prefere mostrar "—" a inventar 100%. Acontece quando: nenhum agente enviou sinal ainda, o período inteiro ficou sem monitoramento (ou é anterior ao início do monitoramento), nenhuma filial tem link marcado (e monitorado), ou o período está no futuro. Nos percentuais de prazo, "—" significa que nenhum incidente foi contado no período.

**Mudei os prazos. Por que os meses passados não mudaram?**
Cada incidente guarda o prazo que valia quando abriu. Mudar a meta só vale para incidentes **novos**. Assim ninguém "melhora" o resultado do passado mudando a regra.

**Por que o % só conta a partir de "medido desde"?**
O SLA começa a medir na data em que foi ativado na empresa (aparece como *"SLA medido desde dd/mm/aaaa"*). Quedas anteriores não entram no % no prazo. A disponibilidade das filiais continua sendo calculada com o histórico, mas só a partir do dia em que o monitoramento começou (o tempo antes disso não conta como "no ar").

**Por que 99,99% e não 100%?**
Os percentuais são sempre arredondados **para baixo** (% no prazo com 1 casa, disponibilidade com 2): 1999 de 2000 no prazo aparece como 99,9%, nunca 100%. A tela e o e-mail mostram o mesmo número.

**O gráfico mostra poucos meses.**
Ele mostra só os meses desde o início da medição (no máximo 6).

**Um incidente aberto já passou do prazo. Conta?**
Sim, conta como **fora do prazo** mesmo antes de ser resolvido. Aberto dentro do prazo ainda não entra no % (aparece como "em andamento").

**Quem pode ver e quem pode alterar?**
Qualquer usuário logado vê a tela SLA. Só o **Administrador** altera metas, destinatários e a opção da TV.
