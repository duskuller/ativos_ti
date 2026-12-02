# 4. Primeiro acesso e cadastros

## Entrar

1. Abra o Ativos TI no navegador (ex.: `http://ativosti.empresa.local`).
2. Entre com o **e-mail** e a **senha de administrador** usados na instalação.
3. No primeiro acesso o sistema pede para **trocar a senha** (tela **Minha senha**). A nova senha precisa ter pelo
   menos 10 caracteres, não pode conter o seu e-mail nem sequências fáceis (como `1234567890`).
4. Depois de trocar, apague a senha inicial do arquivo `C:\AtivosTI\server\appsettings.Production.json`
   (campo `Admin` → `Password`, deixe `""`). Ela só é usada para criar o primeiro administrador.

Para trocar a senha depois, use **Minha senha**, no canto inferior esquerdo do menu. Ao trocar, os outros
computadores que estavam logados com a sua conta são desconectados.

O menu fica na lateral esquerda:
**Painel · Unidades · Equipamentos · Histórico · Importar do Zabbix · Avisos · Agentes · Configurações** (e, embaixo,
**Minha senha** e **Sair**).

## Ordem recomendada

- [ ] 1. **Agentes** → criar a chave e instalar o agente ([passo 3](03-instalar-agente.md)).
- [ ] 2. **Unidades** → cadastrar (ou importar do Zabbix) a matriz e as filiais.
- [ ] 3. **Equipamentos** → cadastrar (ou importar) e marcar a **porta de entrada** de cada unidade.
- [ ] 4. **Avisos** → e-mail e/ou Teams ([passo 5](05-avisos-email-teams.md)).
- [ ] 5. **Configurações** → copiar o **Link da TV** ([passo 6](06-tv-modo-painel.md)).

Se tiver Zabbix, comece pela importação (abaixo) — ela cria unidades e equipamentos de uma vez.

---

## Opção A — Importar do Zabbix (recomendado)

O Ativos TI só **lê** o Zabbix; nada é alterado lá.

### No Zabbix 6.0: criar um token de leitura

1. (Recomendado) Crie um usuário só para isso, com papel **somente leitura** e acesso de leitura
   aos grupos de hosts das filiais: **Usuários → Usuários → Criar usuário**.
2. Vá em **Administração → Geral → Tokens de API** → **Criar token de API**.
3. Escolha o usuário de leitura, dê um nome (ex.: `Ativos TI`), desmarque *Definir data de expiração*
   (ou defina uma longa) → **Adicionar**.
4. **Copie o token** que aparece (só aparece uma vez).

### No Ativos TI

1. Menu **Importar do Zabbix**.
2. **URL do Zabbix**: o endereço da tela do Zabbix, ex.: `http://zabbix.empresa.local/zabbix`.
3. **Token de API**: cole o token → avance.
4. Na **prévia e revisão**:
   - cada **grupo de hosts** vira uma **unidade** (desmarque grupos que não são filiais, como "Templates" ou "Linux servers");
   - cada **host** vira um **equipamento**: confira a **categoria** sugerida e preencha o **setor** se quiser;
   - hosts já importados aparecem como **JÁ IMPORTADO**.
5. Confirme. Aparece **Importação concluída** com o total criado.

Depois da importação, confira cada unidade (próximas seções): **localização no mapa** e
**porta de entrada**.

> O servidor do Ativos TI precisa alcançar o endereço do Zabbix.

---

## Opção B — Cadastrar à mão

### Unidades

Menu **Unidades** → **Nova unidade**:

| Campo | Exemplo | Observação |
|---|---|---|
| Nome | `Filial Recife` | Como vai aparecer no painel. |
| Cidade / UF | `Recife` / `PE` | |
| Endereço | `Av. Boa Viagem, 1000` ou só o CEP | Use **Localizar** para achar no mapa. |
| Localização no mapa | — | Se a busca não achar, **clique no mapa** no lugar certo. |
| Matriz | marcado só na matriz | As linhas do mapa saem da matriz para as filiais. |

> A busca de endereço usa ViaCEP e OpenStreetMap, por isso o **servidor** precisa de internet.

### Equipamentos

Menu **Equipamentos** → **Novo equipamento** (ou, dentro de uma unidade, **Gerenciar equipamentos**):

| Campo | O que colocar |
|---|---|
| Unidade, Nome, Setor | Ex.: `Filial Recife`, `Impressora RH`, `RH` |
| IP | IP ou nome do equipamento |
| Categoria | Link, Firewall, Switch, Impressora, Telefone IP, Access Point, Câmera, Servidor, Outro |
| **Porta de entrada** | Marque no **roteador/firewall do link** da unidade. Se ele cair, a unidade fica **LINK FORA** e os demais equipamentos dela ficam cinza ("sem acesso"), gerando **um aviso só**. |
| **Crítico (gera aviso)** | Marque nos equipamentos que devem avisar por e-mail/Teams quando caírem (ex.: servidor, central telefônica). |
| Método de checagem | **Automático** (ping; se falhar, porta TCP) · **Ping** · **Porta TCP** (para equipamentos que bloqueiam ping). |
| Porta TCP | Ex.: `80`, `443`, `9100` (impressoras), `22`. |
| SNMP + Community | Ligue para impressoras (papel, toner, tampa) e switches (diagnóstico de porta). Use a mesma community do Zabbix. A qualidade dos links (perda/latência) vem do ping e não precisa de SNMP. |
| Ligação no switch | Switch e porta onde o equipamento está ligado. Quando ele parar de responder, o Ativos TI olha a porta: **apagada** ⇒ "desligado ou cabo desconectado"; **acesa** ⇒ "travado ou IP alterado"; **desativada** ⇒ "porta em shutdown". Escreva a porta como o switch mostra (`Gi1/0/12`, `GE0/0/1`, `ether5`, `1/1/12`) ou só o número (`12`). |

Em até 30 segundos o equipamento novo começa a ser testado.

### Dica: toda unidade precisa de uma porta de entrada

Sem ela, o Ativos TI não sabe diferenciar "o link caiu" de "vários equipamentos caíram"
e pode mandar vários avisos em vez de um.

---

## Nome e logotipo da empresa

**Configurações** → **Empresa**: altere o nome e envie o logotipo (PNG, JPG ou WebP, até 512 KB). Ele aparece no topo
do painel, na TV e na tela de login.

## Usuários

**Configurações** → **Usuários** → **Novo usuário**: nome, e-mail, perfil e uma senha inicial (a pessoa troca no
primeiro acesso).

- **Administrador**: vê e altera tudo.
- **Visualização**: só vê o painel.

Desmarcar **Ativo** bloqueia a pessoa na hora (as sessões abertas caem). Sempre fica pelo menos um administrador ativo.

## Entrar com o usuário da rede (Active Directory)

**Configurações** → **Active Directory**:

1. **Servidor**: um controlador de domínio (ex.: `dc01.empresa.local`). Porta **389** (ou **636** com "Usar LDAPS").
2. **Domínio** (ex.: `empresa.local`) e **Nome NetBIOS** (ex.: `EMPRESA`).
3. **Grupo dos administradores**: um grupo do AD (ex.: `TI-Admins`). Quem estiver nele entra como Administrador.
4. **Grupo de visualização** (opcional): quem estiver nele entra só para ver o painel. Se ficar vazio, qualquer usuário
   do domínio pode entrar para visualizar.
5. Clique em **Testar conexão** com um usuário e senha do AD. Se der certo, **Ativar** e **Salvar**.

Depois disso a pessoa entra no Ativos TI com `EMPRESA\joao` (ou `joao@empresa.local`) e a **mesma senha do Windows**.
O perfil é conferido pelos grupos do AD a cada login. O servidor do Ativos TI precisa alcançar o controlador de
domínio na porta 389 (ou 636).

## Adicionar equipamentos pelo IP ou procurando na rede

- **Adicionar por IP** (no topo de **Equipamentos**): escolha a loja, digite o IP e deixe o tipo em
  **Detectar automaticamente**. O agente testa o IP e sugere o tipo e o nome; confirme e pronto.
- **Procurar na rede**: escolha a loja e a faixa (ex.: `10.2.1.0/24`, até `/22`). O agente varre a faixa, testa ping e
  algumas portas (impressão 9100, telefone 5060, câmera 554, área remota 3389…) e lista o que encontrou com o tipo
  sugerido. Marque os que quer acompanhar e clique em **Adicionar**. Os que já estão cadastrados aparecem desmarcados.
  A varredura é feita pelo agente, então ele precisa estar online e alcançar essa rede.
- Na lista de **Equipamentos**, a chave **Monitorar** liga/desliga a verificação de cada equipamento.

## O que monitorar

Menu **Configurações** → **O que monitorar**. Marque os tipos de equipamento que a empresa quer acompanhar:
Links, Firewalls / Roteadores, Switches, Antenas / Wi-Fi, Impressoras, Telefones IP, Câmeras IP, Desktops,
Servidores, TVs, Balanças, Leitores de código de barras e Outros.

- **Desmarcado**: os equipamentos desse tipo **não são verificados** pelo agente e **não aparecem** na TV.
  Eles continuam cadastrados; é só marcar de novo para voltar.
- **Grupos da empresa**: em **Novo grupo**, crie um grupo próprio (ex.: "Catracas", "Relógios de ponto"),
  escolha um ícone e depois, no cadastro do equipamento, selecione o grupo em **Grupo da empresa**.
  O grupo aparece como uma subcategoria na TV e também pode ser ligado/desligado.

## Renomear uma loja

No **Painel**, passe o mouse no nome da loja e clique no **lápis**. Digite o novo nome (até 40 caracteres)
e aperte **Enter** (ou **Esc** para cancelar). Aparece **Desfazer** por alguns segundos, caso tenha sido engano.
O novo nome vale na hora para a TV, os avisos por e-mail/Teams e o histórico. Não é permitido repetir o nome
de outra loja. Também dá para renomear em **Lojas** → editar.

## Entendendo as cores

| Cor | Equipamento / subcategoria | Loja na TV |
|---|---|---|
| Verde | Respondendo | Bloco verde "operando normalmente" |
| Laranja | Com alerta (impressora sem papel, link lento ou com perda, porta TCP fechada) | Cartão em "Precisam de atenção" |
| Vermelho | Fora (3 falhas seguidas) | **LINK FORA** em destaque (faixa vermelha) |
| Tracejado / cinza | Sem acesso (o link da loja caiu) ou sem dados | Bloco branco tracejado |

Faixa vermelha **"Monitoramento parado"** no topo = o agente parou de mandar sinal.
Veja [Solução de problemas](07-solucao-de-problemas.md#agente-parado--monitoramento-parado).

## Link da TV

Menu **Configurações** → **Link da TV** → **Copiar**. Esse link abre o painel **sem senha**
(somente leitura). Se ele vazar, clique em **Gerar novo link**: o antigo para de funcionar.
Como usar na TV: [passo 6](06-tv-modo-painel.md).

## Histórico

Menu **Histórico**: lista as quedas com início, fim e duração, e a **disponibilidade (%)**
do link de cada unidade no período.
