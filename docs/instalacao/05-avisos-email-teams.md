# 5. Avisos por e-mail e Microsoft Teams

## Quando o Ativos TI avisa

- Link de uma unidade **caiu** (LINK FORA) e quando **voltou** (com a duração).
- Equipamento marcado como **Crítico** caiu / voltou.
- O **agente parou** de mandar sinal / voltou.

Quedas que acontecem juntas (dentro de 20 segundos) chegam numa **mensagem só**.
Equipamentos "sem acesso" (atrás de um link fora) **não** geram aviso — o aviso do link já basta.

Os canais ficam no menu **Avisos** → **Novo canal**. Você pode ter vários (ex.: um e-mail e um canal do Teams).
Depois de salvar, use **Enviar teste**.

---

## Microsoft Teams (Workflows)

> Os antigos conectores **"Incoming Webhook"** (Webhook de Entrada) do Teams foram **aposentados pela
> Microsoft**. Use o aplicativo **Workflows** (Fluxos de Trabalho), como abaixo.

1. No Teams, abra o **canal** que vai receber os avisos (ex.: *TI › Monitoramento*).
2. Clique em **⋯** (Mais opções) ao lado do nome do canal → **Fluxos de trabalho**
   (ou **Workflows**). Em algumas versões: **+** → **Adicionar fluxo de trabalho**.
3. Escolha o modelo **"Postar em um canal quando uma solicitação de webhook for recebida"**
   (*Post to a channel when a webhook request is received*).
4. Dê um nome (ex.: `Ativos TI`) → **Avançar**.
5. Confirme a **Equipe** e o **Canal** → **Adicionar fluxo de trabalho**.
6. **Copie a URL** exibida no final (começa com `https://`).
7. No Ativos TI: **Avisos** → **Novo canal** → tipo **Microsoft Teams** → cole a URL → **Salvar** → **Enviar teste**.

A mensagem aparece no canal como um cartão. O fluxo fica no nome de quem o criou: se essa pessoa
sair da empresa, recrie o fluxo com outra conta.

> O servidor do Ativos TI precisa de saída para a internet (HTTPS 443) para falar com o Teams.

---

## E-mail (SMTP)

### 1. Configurar o servidor de e-mail

Edite `C:\AtivosTI\server\appsettings.Production.json` (Bloco de Notas **como Administrador**), seção `Smtp`:

```json
"Smtp": {
  "Host": "smtp.office365.com",
  "Port": 587,
  "User": "ativosti@empresa.com.br",
  "Password": "SENHA_DA_CAIXA",
  "From": "ativosti@empresa.com.br",
  "UseStartTls": true
}
```

Depois: **Gerenciador do IIS** → **Pools de Aplicativos** → **Ativos TI** → **Reciclar...**.

### 2. Criar o canal

**Avisos** → **Novo canal** → tipo **E-mail** → destinatários separados por vírgula
(ex.: `ti@empresa.com.br, noc@empresa.com.br`) → **Salvar** → **Enviar teste**.

### Microsoft 365 (smtp.office365.com)

- Use uma **caixa de correio** (pode ser compartilhada com licença, ou uma caixa de serviço) e coloque o mesmo endereço em `User` e `From`.
- Essa caixa precisa ter o **SMTP autenticado** ligado:
  **Centro de administração do Microsoft 365** → **Usuários** → **Usuários ativos** → clique na caixa →
  aba **Email** → **Gerenciar aplicativos de email** → marque **SMTP autenticado** → **Salvar alterações**.
- Se mesmo assim falhar com erro de autenticação, o tenant pode estar com os **Padrões de segurança**
  (Security defaults) ou uma política que bloqueia SMTP autenticado. Converse com o administrador do
  Microsoft 365, ou use a alternativa abaixo.

### Alternativas

- **Relay SMTP** da empresa (um servidor interno que aceita envio sem senha a partir do IP do Ativos TI):
  preencha só `Host` e `Port` (ex.: 25), deixe `User`/`Password` vazios e `UseStartTls` conforme o relay.
- Outro provedor de e-mail transacional (SendGrid, Amazon SES, Mailgun, Brevo...): use o host, a porta 587 e o usuário/senha que o provedor fornecer.

### Não chegou?

Veja [Solução de problemas → e-mail não chega](07-solucao-de-problemas.md#e-mail-não-chega).
