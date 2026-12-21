# 5. Avisos por e-mail, Microsoft Teams e Telegram

O Ativos TI avisa quando algo importante cai **e quando volta ao normal**. Você escolhe **para onde** vão
os avisos (e-mail, um canal do Teams, um grupo do Telegram) e **quais níveis** cada canal recebe.

## Níveis de aviso

| Nível | Quando acontece | Exemplos |
|---|---|---|
| 🔴 **Crítico** | Uma filial ficou **sem nenhum link** (**LINK FORA**), equipamento marcado como **Crítico** caiu, ou o **monitoramento parou** (agente sem sinal) | "LINK FORA – Filial Recife", "Monitoramento parado" |
| 🟠 **Alto** | Um link caiu mas a filial **ainda tem outro link no ar**, ou qualquer **outro equipamento** ficou fora | "Link principal fora – Filial Recife no backup (Operadora Y)", impressora, telefone IP, câmera fora do ar |
| 🟡 **Atenção** | Algo funcionando, mas com problema | Impressora sem papel / toner baixo / tampa aberta, link lento ou com perda, link quase cheio, porta TCP fechada, garantia ou licença perto de vencer (vencida = 🟠 Alto) |
| ✅ **Normalização** | O problema acabou ("voltou", com a duração) | "Voltou – Filial Recife (fora por 12 min)" |

### Avisos dos links (filial com principal e backup)

Cada filial pode ter mais de um link ([como marcar](04-primeiro-acesso.md#dica-toda-filial-precisa-de-pelo-menos-um-link-marcado)).
Os avisos dizem exatamente o que aconteceu (`{filial}` = nome da filial, `{operadora}` = operadora do backup que está no ar):

| Situação | Aviso | Nível |
|---|---|---|
| Todos os links da filial caíram | **LINK FORA – {filial}** | 🔴 Crítico |
| A filial voltou a ter algum link no ar | **Link normalizado – {filial}** (com o tempo fora) | normalização do Crítico |
| O principal caiu e a filial segue no backup | **Link principal fora – {filial} no backup ({operadora})** (sem operadora cadastrada: **Link principal fora – {filial} no backup**) | 🟠 Alto |
| O principal caiu, outro principal segue no ar | **Link principal fora – {filial}** | 🟠 Alto |
| O backup caiu, com outro link no ar | **Link backup fora – {filial}** | 🟠 Alto |
| O principal voltou (a filial não estava sem link) | **Link principal normalizado – {filial}** | normalização do Alto |
| O backup voltou (a filial não estava sem link) | **Link backup normalizado – {filial}** | normalização do Alto |
| Um link ficou lento ou com perda / voltou ao normal | **Link instável – {filial}** / **Link estável de novo – {filial}** | 🟡 Atenção |
| Um link passou de 90% da velocidade contratada por 10 minutos / caiu abaixo de 75% | **Link quase cheio – {filial} ({operadora})** / **Link normal de novo – {filial} ({operadora})** | 🟡 Atenção |

Exemplo: o principal (Operadora X) cai → *"Link principal fora – Filial Recife no backup (Operadora Y)"*. Depois o backup
também cai → *"LINK FORA – Filial Recife"*. Quando qualquer um voltar → *"Link normalizado – Filial Recife"*.
Filial com um link só funciona como antes: **LINK FORA** e **Link normalizado**.

Links desativados (ou cujo tipo está desmarcado em **O que monitorar**) não geram aviso e não contam para o "LINK FORA".

Regras que evitam excesso de mensagens:

- Quedas que acontecem juntas (dentro de **20 segundos**) chegam numa **mensagem só**.
- Equipamentos "sem acesso" (filial sem nenhum link no ar) **não** geram aviso próprio — o aviso do link já basta.
- Equipamentos marcados como **"Pode ficar desligado"** (ex.: notebooks) **não** geram aviso quando desligam.
- Filial ou equipamento em **manutenção programada** (menu **Manutenções**) **não** gera aviso durante o período. Se
  continuar fora quando o período acabar, chega **"Continua fora após a manutenção – {equipamento}"**
  ([guia 14](14-manutencao-garantias.md)).
- Cada canal recebe **só os níveis marcados** nele. A normalização chega se **"Avisar quando normalizar"**
  estiver marcado e se o nível do problema estiver marcado.

Sugestão comum:

| Canal | Níveis |
|---|---|
| E-mail da equipe de TI | Crítico + normalização |
| Grupo do Telegram / canal do Teams do plantão | Crítico + Alto + normalização |
| Canal do Teams "Suprimentos" (impressoras) | Atenção |

---

## Criar um canal de aviso

1. Menu **Avisos** → **Novo canal**.
2. Escolha o tipo: **E-mail**, **Microsoft Teams** ou **Telegram**.
3. Dê um nome (ex.: `TI – plantão`).
4. Preencha o destino (veja cada tipo abaixo).
5. Marque os **níveis** (Crítico, Alto, Atenção) e **Avisar quando normalizar**.
6. **Salvar** → **Enviar teste**. O teste é enviado mesmo sem problema nenhum, para conferir o canal.

Você pode ter quantos canais quiser. Desmarcar **Ativo** pausa o canal sem apagá-lo.

---

## E-mail

### 1. Configurar o servidor de e-mail (uma vez)

Menu **Configurações → E-mail** (servidor SMTP):

| Campo | Microsoft 365 | Gmail / Google Workspace | Relay interno da empresa |
|---|---|---|---|
| Servidor (host) | `smtp.office365.com` | `smtp.gmail.com` | ex.: `smtp.empresa.local` |
| Porta | `587` | `587` | `25` (ou o que o relay usar) |
| Criptografia | STARTTLS (587) | STARTTLS (587) | STARTTLS se o relay aceitar; senão "Sem criptografia" |
| Usuário | `ativosti@empresa.com.br` | `seu.email@gmail.com` | (vazio) |
| Senha | senha da caixa | **senha de app** (abaixo) | (vazio) |
| Remetente (From) | o mesmo endereço do usuário | o mesmo endereço do usuário | ex.: `ativosti@empresa.com.br` |

**Criptografia**: `STARTTLS (587)` é o padrão; `TLS direto / SSL (465)` para servidores na porta 465;
`Sem criptografia` só para um relay interno que não aceita criptografia (a tela mostra um aviso: usuário, senha e
avisos passam abertos pela rede). O Ativos TI nunca cai sozinho para "sem criptografia".
O e-mail de teste pode ser enviado no máximo 5 vezes por minuto.

Clique em **Salvar** e use **Enviar teste** com o seu e-mail. A senha fica guardada **criptografada** no banco
e não aparece de novo na tela (deixe em branco para manter a atual).

> Instalações antigas configuravam o SMTP no arquivo `appsettings.Production.json` (seção `Smtp`). Ele continua
> valendo enquanto a tela **Configurações → E-mail** estiver vazia; o que for salvo na tela tem prioridade.

### 2. Criar o canal

**Avisos** → **Novo canal** → tipo **E-mail** → destinatários separados por vírgula
(ex.: `ti@empresa.com.br, noc@empresa.com.br`, até 20) → níveis → **Salvar** → **Enviar teste**.

### Microsoft 365 — precisa de "SMTP autenticado"

- Use uma **caixa de correio** (pode ser uma caixa de serviço) e coloque o mesmo endereço em Usuário e Remetente.
- Ligue o **SMTP autenticado** nessa caixa:
  **Centro de administração do Microsoft 365** → **Usuários** → **Usuários ativos** → clique na caixa →
  aba **Email** → **Gerenciar aplicativos de email** → marque **SMTP autenticado** → **Salvar alterações**.
- Se continuar com erro de autenticação (`535`), o tenant pode estar com os **Padrões de segurança**
  (Security defaults) ou uma política que bloqueia SMTP autenticado, ou a conta tem MFA obrigatório.
  Converse com o administrador do Microsoft 365, ou use um relay / outro provedor (abaixo).

### Gmail — precisa de "senha de app"

O Gmail não aceita a senha normal da conta. Gere uma **senha de app**:

1. Na conta Google usada para enviar, ative a **Verificação em duas etapas**
   (<https://myaccount.google.com/security>).
2. Abra <https://myaccount.google.com/apppasswords>, dê o nome `Ativos TI` → **Criar**.
3. Copie a senha de 16 letras (sem espaços) e use no campo **Senha** do Ativos TI.

(Google Workspace: o administrador precisa permitir senhas de app / SMTP para a conta.)

### Alternativas

- **Relay SMTP da empresa**: um servidor interno que aceita envio sem senha a partir do IP do Ativos TI.
  Preencha só servidor e porta. (Não serve para VPS, a menos que o relay aceite o IP público da VPS.)
- Provedores de e-mail transacional (SendGrid, Amazon SES, Mailgun, Brevo...): host, porta 587 e usuário/senha
  fornecidos pelo provedor. Boa opção para a VPS.

> Na VPS, alguns provedores bloqueiam a porta 25 de saída; use a **587**.

---

## Microsoft Teams (Workflows)

> Os antigos conectores **"Incoming Webhook"** (Webhook de Entrada) do Teams foram **aposentados pela
> Microsoft**. Use o aplicativo **Workflows** (Fluxos de Trabalho), como abaixo.

1. No Teams, abra o **canal** que vai receber os avisos (ex.: *TI › Monitoramento*).
2. Clique em **⋯** (Mais opções) ao lado do nome do canal → **Fluxos de trabalho** (ou **Workflows**).
   Em algumas versões: **+** → **Adicionar fluxo de trabalho**.
3. Escolha o modelo **"Postar em um canal quando uma solicitação de webhook for recebida"**
   (*Post to a channel when a webhook request is received*).
4. Dê um nome (ex.: `Ativos TI`) → **Avançar**.
5. Confirme a **Equipe** e o **Canal** → **Adicionar fluxo de trabalho**.
6. **Copie a URL** exibida no final (começa com `https://` e é longa).
7. No Ativos TI: **Avisos** → **Novo canal** → tipo **Microsoft Teams** → cole a URL → níveis → **Salvar** →
   **Enviar teste**.

A mensagem aparece no canal como um cartão (vermelho, laranja ou amarelo conforme o nível; verde ao normalizar).
O fluxo fica no nome de quem o criou: se essa pessoa sair da empresa, recrie o fluxo com outra conta.

---

## Telegram

O Telegram usa um **bot** (um "usuário robô") que manda as mensagens num **grupo** (ou para uma pessoa).
É grátis e chega rápido no celular.

### 1. Criar o bot e pegar o token

1. No Telegram (celular ou computador), procure **@BotFather** (tem o selo azul de verificado) → **Iniciar**.
2. Envie `/newbot`.
3. Nome do bot: `Ativos TI Alertas` (ou o que quiser).
4. Usuário do bot: precisa terminar em `bot`, ex.: `ativosti_suaempresa_bot`.
5. O BotFather responde com o **token**, parecido com `123456789:AAH8k...`. **Copie e guarde** — quem tiver o
   token controla o bot.

### 2. Colocar o bot no grupo

1. Crie um grupo (ex.: `TI – Alertas`) ou use um existente.
2. No grupo: nome do grupo → **Adicionar membros** → procure o usuário do bot (`@ativosti_suaempresa_bot`) → adicionar.
3. Envie no grupo uma mensagem para o bot, por exemplo: `/start@ativosti_suaempresa_bot`.

### 3. Descobrir o "chat id" do grupo

1. No navegador, abra (troque `SEU_TOKEN` pelo token do passo 1, com o `bot` na frente):

   ```
   https://api.telegram.org/botSEU_TOKEN/getUpdates
   ```

2. Procure o trecho `"chat":{"id":-100...` — o número (com o sinal de **menos**) é o **chat id** do grupo,
   ex.: `-1001234567890`.
3. Se aparecer só `{"ok":true,"result":[]}`, envie outra mensagem no grupo (passo 2.3) e recarregue a página.

> Para mandar para **uma pessoa** em vez de um grupo: a pessoa abre o bot e clica em **Iniciar**; o chat id dela
> aparece do mesmo jeito (número positivo). Para um **canal público**, adicione o bot como administrador do canal e
> use `@nome_do_canal`.

### 4. Criar o canal no Ativos TI

**Avisos** → **Novo canal** → tipo **Telegram**:

- **Token do bot**: o do passo 1 (fica guardado criptografado; ao editar, deixe vazio para manter o atual);
- **Chat id**: o do passo 3 (ex.: `-1001234567890`) ou `@canal`;
- níveis → **Salvar** → **Enviar teste**.

> O servidor do Ativos TI precisa de saída para a internet em **HTTPS 443** até `api.telegram.org`.

---

## Não chegou?

- **Enviar teste** mostra a mensagem de erro — leia com atenção.
- E-mail: veja [Solução de problemas → e-mail não chega](07-solucao-de-problemas.md#e-mail-não-chega).
- Teams: [Teams não recebe](07-solucao-de-problemas.md#teams-não-recebe).
- Telegram: [Telegram não recebe](07-solucao-de-problemas.md#telegram-não-recebe).
- O teste funcionou, mas o aviso real não chegou? Confira se o **nível** daquele problema está marcado no canal
  e se o equipamento está marcado como **Crítico** (senão a queda dele é nível **Alto**).
