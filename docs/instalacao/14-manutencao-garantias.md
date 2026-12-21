# 14 — Manutenções, garantias e licenças

## Janela de manutenção

Use quando você **sabe** que algo vai ficar fora: troca de switch, mudança do rack, parada programada da operadora,
atualização de firmware. Durante o período:

- **não chega aviso** (e-mail, Teams, Telegram) das quedas daquela filial ou daquele equipamento;
- **não abre incidente de SLA** (não conta contra a TI nem contra a operadora);
- o painel e a TV continuam mostrando o estado real, com a nota azul **"Em manutenção até 15:30"** na filial e o selo
  **MANUTENÇÃO** no equipamento. Filial em manutenção não vira a manchete vermelha da TV.

Quando o período acaba (ou você clica em **Encerrar**), o que **continuar fora** gera o aviso
**"Continua fora após a manutenção – {equipamento}"** e abre o incidente de SLA normalmente. Assim nada fica escondido.

### Como programar

1. Menu **Manutenções** → **Nova manutenção**.
2. Escolha **A filial inteira** (todos os equipamentos e links dela) ou **Um equipamento**.
3. Informe **início**, **fim** (no máximo 31 dias) e o **motivo** (ex.: "troca do switch do 2º andar").
4. **Salvar**. Se o início já passou, vale a partir de agora.

Na lista aparecem as manutenções **Em andamento**, **Agendadas** e as **Encerradas** nos últimos 30 dias.
- **Encerrar** (manutenção em andamento): termina agora.
- **Excluir** (agendada ou encerrada): tira da lista.

Só administradores criam e encerram; usuários de visualização só veem a lista.

> Um incidente de SLA que **já estava aberto** antes da manutenção continua contando normalmente.

## Garantia dos equipamentos

No cadastro do equipamento (**Equipamentos** → editar), seção **Garantia**:

- **Número de série** (opcional);
- **Garantia até** — a data em que termina a garantia ou o contrato de suporte do fabricante.

## Licenças e assinaturas

Menu **Garantias e licenças** → **Nova licença**: nome (ex.: antivírus, Microsoft 365, licença do firewall, certificado
SSL, domínio), fornecedor, quantidade, **data de vencimento** e observações.

## Avisos de vencimento

O Ativos TI avisa pelos canais configurados em **Avisos** ([guia 05](05-avisos-email-teams-telegram.md)):

| Quando | Aviso | Nível |
|---|---|---|
| Faltam 60, 30 e 7 dias | "Garantia vence em 30 dias – SW-CORE-01" / "Licença vence em 7 dias – Antivírus" | 🟡 Atenção |
| No dia | "… vence hoje – …" | 🟡 Atenção |
| Já venceu | "Licença vencida há 2 dias – …" | 🟠 Alto |

Cada marco avisa **uma vez**. Se você mudar a data (renovou), os avisos recomeçam pela nova data. Para receber esses
avisos, o canal precisa ter o nível **Atenção** (e **Alto** para os vencidos) marcado.

A tela **Garantias e licenças** mostra tudo em ordem de vencimento, com cores: vermelho = vencida, laranja = até 30 dias,
azul = até 60 dias, verde = em dia.
