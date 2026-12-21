# 4. Primeiro acesso e cadastros

## Entrar

1. Abra o Ativos TI no navegador (ex.: `http://ativosti.empresa.local`).
2. Entre com o **e-mail** e a **senha de administrador** usados na instalação.
3. No primeiro acesso o sistema pede para **trocar a senha** (tela **Minha senha**). A nova senha precisa ter pelo
   menos 10 caracteres, não pode conter o seu e-mail nem sequências fáceis (como `1234567890`).
4. Depois de trocar, apague a senha inicial do arquivo de configuração — ela só é usada para criar o primeiro
   administrador. No IIS: `C:\AtivosTI\server\appsettings.Production.json` (campo `Admin` → `Password`, deixe `""`).
   Na VPS não precisa: trocar a senha pelo sistema já basta.

Para trocar a senha depois, use **Minha senha**, no canto inferior esquerdo do menu. Ao trocar, os outros
computadores que estavam logados com a sua conta são desconectados.

O menu fica na lateral esquerda:
**Painel · Filiais · Equipamentos · Servidores · SLA · Histórico · Relatórios · Importar planilha · Importar do Zabbix · Avisos · Agentes · Configurações**
(dentro de Configurações: **Usuários**, **E-mail**, **Active Directory**, **SLA** e **Operadoras**) e, embaixo, **Minha senha** e **Sair**.
Quem tem perfil *Visualização* vê só o **Painel** e o **SLA**.

No **canto superior direito** de todas as telas (e no login) há o botão **☾ / ☀** para alternar entre **modo claro** e
**modo escuro**. A escolha vale para aquele navegador (cada pessoa escolhe o seu).

## Ordem recomendada

- [ ] 1. **Agentes** → criar a chave e instalar o agente ([passo 3](03-instalar-agente.md)).
- [ ] 2. **Configurações** → nome da empresa, logotipo e **O que monitorar** (abaixo).
- [ ] 3. **Filiais** → cadastrar (ou importar do Zabbix) a matriz e as filiais.
- [ ] 4. **Configurações → Operadoras** → cadastrar as operadoras dos links (Vivo, Claro…), com telefone do suporte e
  contrato ([abaixo](#operadoras-dos-links)).
- [ ] 5. **Equipamentos** → cadastrar, **Adicionar por IP**, **Procurar na rede** ou importar; marcar o(s)
  **link(s) da filial** (principal e, se tiver, backup) e escolher a operadora de cada um.
- [ ] 6. **Configurações → E-mail** e **Avisos** → e-mail, Teams e/ou Telegram ([passo 5](05-avisos-email-teams-telegram.md)).
- [ ] 7. **Configurações → Usuários / Active Directory** → acesso da equipe ([guia 9](09-usuarios-e-ad.md)).
- [ ] 8. **Configurações** → copiar o **Link da TV** ([passo 6](06-tv-modo-painel.md)).

Se tiver Zabbix, comece pela importação (abaixo) — ela cria filiais e equipamentos de uma vez. Se tiver os equipamentos
numa lista do Excel, use a [importação por planilha](#opção-c--importar-planilha-do-excel).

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
   - cada **grupo de hosts** vira uma **filial** (desmarque grupos que não são filiais, como "Templates" ou "Linux servers");
   - cada **host** vira um **equipamento**: confira a **categoria** sugerida e preencha o **setor** se quiser;
   - hosts com categoria **Link** já entram marcados como **link da filial** (principal, sem operadora);
   - hosts já importados aparecem como **JÁ IMPORTADO**.
5. Confirme. Aparece **Importação concluída** com o total criado.

Depois da importação, confira cada filial (próximas seções): **localização no mapa** e os
**links da filial** — marque o backup como **Backup** e escolha a **operadora** de cada link.

> O servidor do Ativos TI precisa alcançar o endereço do Zabbix.

---

## Opção B — Cadastrar à mão

### Filiais

Menu **Filiais** → **Nova filial**:

| Campo | Exemplo | Observação |
|---|---|---|
| Nome | `Filial Recife` | Como vai aparecer no painel. |
| CEP ou endereço | `50030-230` ou `Av. Boa Viagem, 1000, Recife` | Com o **CEP completo**, Cidade, UF e o ponto no mapa são preenchidos sozinhos. Com endereço, clique em **Localizar** (também preenche Cidade/UF). |
| Cidade / UF | `Recife` / `PE` | Preenchidas pelo CEP; dá para corrigir à mão. Digitando cidade e UF, o ponto vai para o centro da cidade. |
| Localização no mapa | — | Se a busca não achar, **clique no mapa** no lugar certo. |
| É a matriz | marcado só na matriz | As linhas do mapa saem da matriz para as filiais. |

Na parte de baixo do formulário, **Links da filial** mostra os links já marcados (ex.: *"Operadora X · Principal · 200 Mb ·
circ. ABC123"*). Os links são marcados no cadastro do **equipamento** (abaixo).

> A busca de endereço usa ViaCEP e OpenStreetMap, por isso o **servidor** precisa de internet.

### Equipamentos

Menu **Equipamentos** → **Novo equipamento** (ou, dentro de uma filial, **Gerenciar equipamentos**):

| Campo | O que colocar |
|---|---|
| Filial, Nome, Setor | Ex.: `Filial Recife`, `Impressora RH`, `RH` |
| IP | IP ou nome do equipamento |
| Categoria | Link, Firewall / Roteador, Switch, Antena / Wi-Fi, Impressora, Telefone IP, Câmera IP, Desktop, Notebook, Servidor, TV, Balança, Leitor de código de barras, Outro |
| Grupo da empresa | Opcional: um grupo criado em **O que monitorar** (ex.: "Catracas"). |
| **Link da filial (porta de entrada)** | Marque no equipamento de **cada link** de internet da filial (roteador/modem/firewall da operadora). Aparecem mais campos: **Operadora** (da lista de [Operadoras](#operadoras-dos-links), ou **+ Nova operadora**), **Papel** (**Principal** ou **Backup**), **Circuito** (designação na operadora, opcional) e **Velocidade (Mb)** (opcional). Se **todos** os links caírem, a filial fica **LINK FORA** e os demais equipamentos dela ficam cinza ("sem acesso"), gerando **um aviso só**. Se só o principal cair e o backup estiver no ar, ela fica em **Atenção** com *"Funcionando no backup (operadora)"*. |
| **Velocidade usada (tráfego)** | Só nos links. Em **Ler o tráfego em**, escolha o roteador/firewall da filial (ou "Este próprio link") e em **Porta ligada à operadora** a porta por onde entra esse link (ex.: `wan1`, `port2`, `ether1`). O equipamento escolhido precisa de **SNMP ligado** (community de leitura). A lista de portas aparece sozinha em até 1 hora depois de ligar o SNMP (agente 1.1.18 ou mais novo); se não aparecer, digite o nome. A página da filial passa a mostrar download/upload em Mb/s, a porcentagem da velocidade contratada e o gráfico das últimas 24 h. Acima de **90% por 10 minutos** chega o aviso **"Link quase cheio"** (nível Atenção) e a TV mostra *"Link Vivo cheio · 94%"*; abaixo de 75% chega **"Link normal de novo"**. Precisa da **Velocidade (Mb)** preenchida. |
| **Crítico (gera aviso)** | Marque nos equipamentos mais importantes (ex.: servidor, central telefônica): a queda deles vira aviso de nível **Crítico**. Os demais equipamentos fora geram nível **Alto** ([níveis](05-avisos-email-teams-telegram.md#níveis-de-aviso)). |
| **Pode ficar desligado** | Para **notebooks** e similares que são desligados ou levados para casa. Desligado aparece **cinza "Desligado"** na TV e nas telas, **não** gera aviso e **não** abre incidente de SLA. Já vem marcado quando a categoria é **Notebook**. Não aparece em links. |
| Ativo | Desmarque para pausar o monitoramento desse equipamento. |
| Método de checagem | **Automático** (ping; se falhar, porta TCP) · **Ping** · **Porta TCP** (para equipamentos que bloqueiam ping). |
| Porta TCP | Ex.: `80`, `443`, `9100` (impressoras), `22`. |
| SNMP + Community | Ligue para impressoras (papel, toner, tampa) e switches (diagnóstico de porta). Use a mesma community do Zabbix. A qualidade dos links (perda/latência) vem do ping e não precisa de SNMP. |
| Ligação no switch | Switch e porta onde o equipamento está ligado. Quando ele parar de responder, o Ativos TI olha a porta: **apagada** ⇒ "desligado ou cabo desconectado"; **acesa** ⇒ "travado ou IP alterado"; **desativada** ⇒ "porta em shutdown". Escreva a porta como o switch mostra (`Gi1/0/12`, `GE0/0/1`, `ether5`, `1/1/12`) ou só o número (`12`). |

Em até 30 segundos o equipamento novo começa a ser testado.

### Dica: toda filial precisa de pelo menos um link marcado

Sem ele, o Ativos TI não sabe diferenciar "o link caiu" de "vários equipamentos caíram"
e pode mandar vários avisos em vez de um. A lista de **Filiais** mostra **Marcar o link** nas filiais sem nenhum.

Filial com **dois links** (ex.: fibra da Operadora X + 4G da Operadora Y): cadastre os dois equipamentos, marque
**Link da filial** nos dois e escolha **Principal** num e **Backup** no outro. O papel é só cadastro: o Ativos TI não
sabe por qual link o tráfego está passando, ele só testa se cada um responde.

### Operadoras dos links

Menu **Configurações** → **Operadoras** → **Nova operadora**:

| Campo | Exemplo | Observação |
|---|---|---|
| Nome da operadora | `Operadora X` | Obrigatório, sem repetir. |
| Telefone do suporte | `(11) 0000-0000` | Aparece no relatório de SLA, para abrir chamado. |
| E-mail do suporte | `suporte@operadora.example.com` | Opcional. |
| Número do contrato | `CT-12345` | Opcional. |
| Prazo de reparo do contrato (horas) | `4` (ou `0,5`) | Opcional. Se preenchido, é esse prazo que decide se a operadora atrasou no [SLA](10-sla.md#operadoras). Vazio = vale o prazo do SLA. |

A coluna **Links** mostra quantos links usam a operadora. **Excluir** uma operadora não exclui os links: eles ficam
"sem operadora" (escolha outra no cadastro do equipamento).

---

## Opção C — Importar planilha do Excel

Para cadastrar muitos equipamentos (servidores, switches, impressoras…) de uma vez:

1. Menu **Importar planilha** (ou **Equipamentos → Importar planilha**) → **Baixar planilha modelo (.xlsx)**.
2. Preencha a aba **Equipamentos**, uma linha por equipamento:
   - obrigatórios: **Filial**, **Nome**, **IP ou endereço** e **Tipo** (a lista de tipos está na aba **Tipos**;
     aceita também o singular, ex.: "Servidor", "Switch", "Impressora");
   - opcionais: **Setor**, **Avisar quando cair**, **Porta TCP**, **SNMP**, **Comunidade SNMP**,
     **Monitorar CPU/memória/disco** (servidores com SNMP) e **Pode ficar desligado** — Sim/Não; em branco = Não;
   - a aba **Exemplo** mostra linhas preenchidas (ela não é importada).
3. Volte à tela, clique em **Escolher arquivo** e selecione a planilha (`.xlsx` ou `.csv` com as mesmas colunas).
4. Confira a prévia: **Novo**, **Novo + filial nova**, **Já existe** (mesmo IP na mesma filial: ignorado) ou **Erro**
   (com o motivo e a linha do Excel). Corrija os erros na planilha e escolha o arquivo de novo, ou importe só os válidos.
5. **Importar N equipamento(s)**.

Com **Criar filiais que não existem** marcado, filiais escritas na planilha que não estão cadastradas são criadas
(sem endereço — depois abra **Filiais** para colocá-las no mapa). Desmarcado, essas linhas ficam com erro.
Excel antigo (`.xls`) não é aceito: use **Salvar como → .xlsx**.

## Colunas SO e Atualizações (computadores Windows)

Na lista de **Equipamentos**, as colunas **SO** (versão do Windows) e **Atualizações** (quantas estão pendentes) são
preenchidas pelo **coletor de atualizações**, um pequeno script instalado em cada PC. Clique no número de pendentes para ver
a lista completa (Windows, Office, drivers e programas). Como instalar: [Coletor de atualizações](11-coletor-atualizacoes.md).
Sem o coletor, as colunas mostram "—".

---

## Exportar para Excel ou CSV

Nas telas **Filiais** e **Equipamentos** há o botão **Exportar** (canto superior direito):

- **Excel (.xlsx)** — planilha pronta, com cabeçalho e filtro em cada coluna.
- **CSV** — texto separado por `;`, que o Excel em português abre com dois cliques.

Em **Equipamentos** sai exatamente a lista que está na tela: use os filtros (filial, tipo, situação, busca) antes de
exportar. A comunidade SNMP **não** vai para o arquivo. Em **Filiais** saem todas as filiais com cidade, UF, endereço,
coordenadas, quantidade de equipamentos e os links (operadora, papel, circuito, velocidade).

---

## Nome e logotipo da empresa

**Configurações** → **Empresa**: altere o nome e envie o logotipo (PNG, JPG ou WebP, até 512 KB). Ele aparece no topo
do painel, na TV e na tela de login.

## Usuários e Active Directory

Cada pessoa deve ter o próprio acesso: **Configurações → Usuários** (usuários locais, perfis *Administrador* e
*Visualização*) ou login com o usuário da rede em **Configurações → Active Directory**.
Passo a passo: [Usuários e login pelo AD](09-usuarios-e-ad.md).

## Adicionar equipamentos pelo IP ou procurando na rede

- **Adicionar por IP** (no topo de **Equipamentos**): escolha a filial, digite o IP e deixe o tipo em
  **Detectar automaticamente**. O agente testa o IP e sugere o tipo e o nome; confirme e pronto.
- **Procurar na rede**: escolha a filial e a faixa (ex.: `10.2.1.0/24`, até `/22`). O agente varre a faixa, testa ping e
  algumas portas (impressão 9100, telefone 5060, câmera 554, área remota 3389…) e lista o que encontrou com o tipo
  sugerido. Marque os que quer acompanhar e clique em **Adicionar**. Os que já estão cadastrados aparecem desmarcados.
  A varredura é feita pelo agente, então ele precisa estar online e alcançar essa rede.
  Se a porta **5060 (telefone)** aparecer em quase todos os IPs, quem responde é o firewall/roteador (função
  **SIP ALG**), não os equipamentos: o Ativos TI avisa, ignora essa porta na sugestão do tipo e a esconde da lista.
  Com o agente 1.1.4 ou mais novo, os IPs **vazios** que só o firewall respondeu também somem da lista.
  Para dar o mesmo tipo a vários de uma vez, marque-os, escolha em **Tipo para os selecionados** e clique em **Aplicar**.
- **Mudar o tipo de vários equipamentos**: na lista de **Equipamentos**, marque as caixinhas (a do cabeçalho marca todos da
  lista filtrada), escolha em **Mudar tipo para…** e clique em **Mudar tipo**. Escolher um **grupo da empresa** coloca os
  equipamentos no grupo e mantém o tipo.
- Na lista de **Equipamentos**, a chave **Monitorar** liga/desliga a verificação de cada equipamento.

## O que monitorar

Menu **Configurações** → **O que monitorar**. Marque os tipos de equipamento que a empresa quer acompanhar:
Links, Firewalls / Roteadores, Switches, Antenas / Wi-Fi, Impressoras, Telefones IP, Câmeras IP, Desktops,
Notebooks, Servidores, TVs, Balanças, Leitores de código de barras e Outros.

- **Desmarcado**: os equipamentos desse tipo **não são verificados** pelo agente e **não aparecem** na TV.
  Eles continuam cadastrados; é só marcar de novo para voltar.
- **Renomear um tipo**: clique no **lápis** ao lado do tipo (ex.: "Impressoras" → "Impressoras térmicas") e
  **Salvar**. O nome novo vale nas telas, na TV e nos filtros. Para voltar ao nome original, use o botão de
  setas (ou salve o campo vazio). Não pode repetir o nome de outro tipo ou grupo.
- **Grupos da empresa**: em **Novo grupo**, crie um grupo próprio (ex.: "Catracas", "Relógios de ponto"),
  escolha um ícone e depois, no cadastro do equipamento, selecione o grupo em **Grupo da empresa**.
  O grupo aparece como uma subcategoria na TV e também pode ser ligado/desligado.

## Monitorar servidores (Windows e Linux)

Para acompanhar um servidor você **não precisa instalar nada nele**: o agente verifica o servidor **pela rede**, igual
aos outros equipamentos. O agente precisa estar **na mesma rede** (ou com VPN) para alcançar o servidor. São três níveis:

**1. No ar / fora do ar (básico)** — só cadastrar:
- **Equipamentos → Novo equipamento → Categoria: Servidores**, informe o **IP** e deixe o método em **Automático**.
- Se o servidor tiver o ping bloqueado, escolha **Porta TCP** e informe uma porta que ele responde (ex.: **22** no Linux/SSH, **3389** no Windows/Área de Trabalho Remota).

**2. Serviços (portas)** — avisa se um serviço cair mesmo com o servidor no ar:
- Abra a tela **Servidores** e, no servidor, escolha os serviços a vigiar: SSH (22), HTTP (80), HTTPS (443),
  SQL Server (1433), PostgreSQL (5432), MySQL (3306), arquivos/RDP etc.

**3. CPU, memória e disco** — por **SNMP** (leitura):
- No **cadastro do equipamento**, ligue **SNMP** e informe a **community** (a mesma configurada no servidor).
- **No servidor Linux** (Ubuntu/Debian), instale e libere o SNMP só para o IP do agente:
  ```bash
  sudo apt install snmpd
  ```
  No `/etc/snmp/snmpd.conf`, deixe estas linhas (troque a community e o IP do agente) e reinicie:
  ```
  rocommunity SUA_COMUNIDADE  IP_DO_AGENTE
  agentAddress udp:161
  ```
  ```bash
  sudo systemctl restart snmpd
  ```
  (Em Red Hat/Rocky/Alma: `sudo dnf install net-snmp` e o mesmo `snmpd.conf`.) O Ativos TI já entende o padrão do
  Linux, inclusive descontando buffer/cache da memória para não parecer sempre cheia.
- **No servidor Windows**: adicione o recurso **Serviço SNMP** (Recursos do Windows), e nas propriedades do serviço,
  aba **Segurança**, crie uma community **somente leitura** e libere o IP do agente.

Depois de ligar o SNMP, abra a tela **Servidores**, clique no servidor e **ligue o acompanhamento de CPU, memória e
disco**. Ali também dá para ajustar os **limites de alerta** de cada um (padrão 90%).

> Lembre: a categoria **Servidores** precisa estar marcada em **Configurações → O que monitorar**.

## Renomear uma filial

No **Painel**, passe o mouse no nome da filial e clique no **lápis**. Digite o novo nome (até 60 caracteres)
e aperte **Enter** (ou **Esc** para cancelar). Aparece **Desfazer** por alguns segundos, caso tenha sido engano.
O novo nome vale na hora para a TV, os avisos e o histórico. Não é permitido repetir o nome
de outra filial. Também dá para renomear em **Filiais** → editar.

## Entendendo as cores

| Cor | Equipamento / subcategoria | Filial na TV |
|---|---|---|
| Verde | Respondendo | Bloco verde "operando normalmente" |
| Laranja | Com alerta (impressora sem papel, link lento ou com perda, porta TCP fechada) | Cartão em "Precisam de atenção"; com o link principal fora e o backup no ar, aparece *"Funcionando no backup (operadora)"* em laranja |
| Vermelho | Fora (3 falhas seguidas) | **LINK FORA** em destaque (faixa vermelha) — só quando **todos** os links da filial caíram |
| Tracejado / cinza | Sem acesso (todos os links da filial caíram) ou sem dados | Bloco branco tracejado |

Faixa vermelha **"Monitoramento parado"** no topo = o agente parou de mandar sinal.
Veja [Solução de problemas](07-solucao-de-problemas.md#agente-parado--monitoramento-parado).

## Link da TV

Menu **Configurações** → **Link da TV** → **Copiar**. Esse link abre o painel **sem senha**
(somente leitura). Se ele vazar, clique em **Gerar novo link**: o antigo para de funcionar.
Como usar na TV: [passo 6](06-tv-modo-painel.md).

## Histórico

Menu **Histórico**: lista as quedas com início, fim e duração, e a **disponibilidade (%)**
do link de cada filial no período. Com principal e backup, a filial só conta como fora quando **todos** os links
monitorados estão fora ao mesmo tempo (links desativados não entram).
