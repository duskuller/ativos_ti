# Operadoras e vários links por filial: design

Status: implementado (aprovado pelo usuário em 04/12/2026; implementado em 07/12/2026).

## Por que

Hoje cada filial tem **uma** "porta de entrada" (`Site.GatewayDeviceId`) e **um** campo de texto livre
"Operadora do link" (`Site.LinkProvider`). Na prática, filiais têm link principal e backup de operadoras
diferentes, e a TI precisa dos dados da operadora (suporte, contrato, circuito) na hora de abrir chamado e
de cobrar desconto. O usuário pediu as duas coisas: um **cadastro de operadoras** e **vários links por filial**.

## Objetivos

1. **Cadastro de operadoras** (Configurações → Operadoras, só admin), por empresa:
   - nome (único na empresa);
   - telefone de suporte e e-mail de suporte;
   - número do contrato;
   - prazo de reparo do contrato em horas (opcional);
   - observações.
2. **Vários links por filial**. Qualquer equipamento da filial pode ser marcado como **link**, ou seja, uma
   porta de entrada. Cada link tem:
   - a operadora (escolhida do cadastro);
   - o papel: **Principal** ou **Backup**;
   - a designação do circuito;
   - a velocidade contratada em Mbps.
3. A filial só fica **"Link fora"** quando **todos** os links monitorados estão fora. Com um link fora e outro
   no ar, a filial fica **Atenção**, com o texto "Link principal fora — funcionando no backup (Claro)".
4. **SLA por operadora** conta cada link separadamente. O relatório mostra o contato e o contrato da operadora.

## Fora do escopo

- Balanceamento ou roteamento: o Ativos TI só observa, não troca rotas.
- Monitorar "qual link está passando o tráfego". Nesta versão o papel Principal/Backup é só cadastro.
- Portal ou API da operadora para abrir chamado automaticamente.

## Anti-objetivos

- **Nenhum verde enganoso:** uma filial com o principal fora **não** aparece toda verde só porque o backup segurou.
- **Nenhuma enxurrada de avisos:** a queda do backup com o principal no ar gera um aviso só (nível Alto).
  Os equipamentos da filial só viram "sem acesso" quando **todos** os links caem.
- Não quebrar o protocolo do agente, porque os agentes em campo atualizam depois. O agente já recebe
  `IsGateway` por equipamento, e vários `true` na mesma filial funcionam sem mudança.

## Decisões

### Modelo de dados (migration `OperadorasMultiLink`)

- Nova entidade `LinkProvider : ITenantOwned`:
  - `Id`, `TenantId`, `Name`;
  - `SupportPhone?`, `SupportEmail?`, `ContractNumber?`;
  - `ContractRepairHours?` (double), `Notes?`.
  - Tem filtro global de empresa e índice único `(TenantId, Name)`.
- Novos campos em `Device`:
  - `IsLink` (bool; substitui `Site.GatewayDeviceId`);
  - `LinkProviderId?` (FK com SetNull);
  - `LinkRole` (`Primary`/`Backup`, padrão Primary);
  - `CircuitId?` (60) e `BandwidthMbps?` (int).
- A migration converte os dados existentes:
  - `Device.IsLink = true` para cada `Site.GatewayDeviceId`;
  - para cada nome distinto de `Site.LinkProvider` da empresa, cria uma `LinkProvider` e liga essa
    operadora ao link da filial.
- `Site.GatewayDeviceId` e `Site.LinkProvider` ficam no banco nesta versão, mas sem uso: só leitura de
  compatibilidade. Serão removidos numa versão futura.
- API de filial: `gatewayDeviceId` continua no `SiteDto`, calculado como o primeiro link Principal, para
  compatibilidade. O formulário da filial passa a listar os links. Os links são marcados no cadastro do
  equipamento: "Este equipamento é um link da filial" → operadora / papel / circuito / velocidade.

### Regras puras (`NetMap.Shared.StatusRules`, com testes)

- `SiteRules.CombinedLink(IEnumerable<DeviceStatus> links) → DeviceStatus?`:
  - sem links → `null`;
  - **todos** Down → `Down`;
  - algum Down ou Degraded → `Degraded`;
  - todos Unknown → `Unknown`;
  - senão → `Up`.
- O resultado alimenta as regras atuais no lugar de "status do gateway":
  - `Effective(...)`: equipamento atrás do link só fica Unreachable quando o combinado é `Down`;
  - `Site(...)`: combinado `Down` → `LinkDown`.
- Um link individual fora continua entrando como `Down` na lista da filial, o que resulta em `Warning`.

### SLA

- Cada queda de link abre um incidente causa **Operadora** naquele link:
  - nível **Crítico** se é Principal, ou se é o último link no ar;
  - nível **Alto** se é Backup e ainda há outro link no ar.
- A absorção de incidentes dos demais equipamentos, o bloqueio de escalonamento e a regra de "volta do link"
  passam a usar "filial com **todos** os links fora" no lugar de "gateway fora".
- Disponibilidade:
  - **da filial** = tempo com **pelo menos um** link no ar (a filial funcionando);
  - **da operadora** = tempo de cada link dela no ar, somando os links dessa operadora.
  - cada link conta só a partir do dia em que foi marcado como link (`Device.LinkSince`; null = sempre foi link). Detalhes em
    `2026-12-03-sla-design.md`.
  - Histórico (`GET /api/outages`): a disponibilidade por filial segue a mesma regra (links monitorados, todos fora ao mesmo
    tempo, desde `LinkSince`), sem descontar períodos sem monitoramento.
- Relatório (tela SLA → Operadoras, versão para imprimir e e-mail mensal):
  - cada operadora mostra nome, contato, contrato e "prazo do contrato";
  - "Reparos fora do prazo" usa o prazo do contrato quando preenchido; senão usa o prazo de SLA do nível;
  - a lista "Quedas de link para cobrar a operadora" ganha as colunas circuito e papel.

### Avisos

- Queda de um link **com outro no ar**: "Link principal fora — {filial} no backup ({operadora})",
  nível **Alto**. Se for o backup que caiu: "Link backup fora — {filial}".
- Queda do **último** link: "LINK FORA — {filial}", nível **Crítico** (como hoje).
- A volta de cada link segue a mesma lógica. Equipamentos atrás dos links só ficam em silêncio quando
  todos os links estão fora.

### Telas

- **Configurações → Operadoras**:
  - lista com nome, contato, contrato, prazo do contrato e quantidade de links;
  - criar, editar e excluir. Excluir só deixa os links "sem operadora" e pede confirmação.
- **Cadastro do equipamento**: seção "Link da filial", que só aparece quando marcado. Campos: operadora
  (lista do cadastro, mais o atalho "+ Nova operadora"), papel, circuito e velocidade.
- **Filiais** (formulário): a seção "Porta de entrada" mostra os links da filial. Exemplo:
  "Vivo · Principal · 200 Mb · circ. ABC123". Também tem o atalho para marcar um equipamento existente.
- **Painel/TV**: o cartão da filial com um link fora mostra "Funcionando no backup (Claro)" em laranja.
  O detalhe da filial lista os links com o status de cada um.

### Zabbix e demonstração

- Importar do Zabbix:
  - mantém a sugestão atual de porta de entrada, que agora marca `IsLink`;
  - a operadora fica em branco.
- Demo (Seeder): 3 operadoras com contato. Duas filiais têm principal e backup, e uma delas fica com o
  principal fora (aparece "no backup").

## Fica a critério de quem implementar

- Nomes internos, layout fino das telas e a ordem das colunas.
- Como exibir vários links no cartão da TV sem poluir. Sugestão: só mostrar quando algum estiver fora.

## Documentos a atualizar

- `docs/api-contract.md`;
- o spec da fase 1 (status da filial);
- `docs/superpowers/specs/2026-12-03-sla-design.md` (seção Operadora);
- os guias `docs/instalacao/04` (filiais/equipamentos), `05` (avisos) e `10` (SLA).
