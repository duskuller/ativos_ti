# 3. Instalar o agente (Ativos TI - Agente)

O agente é quem **testa** os links e equipamentos a cada 5 segundos e manda o resultado ao site.
Sem ele, o painel não sabe de nada (e mostra **"Nenhum agente instalado"** ou **"Monitoramento parado"**).

Tempo estimado: 10 minutos.

## Onde instalar

Num servidor da matriz que **enxerga as filiais** pela VPN/MPLS. Na instalação local, pode (e normalmente é) o
mesmo servidor do IIS.

> **Ativos TI numa VPS?** O agente continua **dentro da rede da empresa** (a VPS não alcança os IPs internos).
> Instale-o num Windows da empresa (este guia) ou num Linux com Docker ([abaixo](#agente-em-linux--docker-opcional)),
> com `-ServerUrl 'https://SEU_DOMINIO'`. Ele só precisa de **saída HTTPS (443)** para a internet.

Teste rápido nesse servidor, no Prompt de Comando:

```bat
ping 10.20.1.1
```

(troque pelo IP do roteador de uma filial). Se responder, é um bom lugar para o agente.

## Passo 1 — Criar a chave do agente no Ativos TI

1. Abra o Ativos TI no navegador e entre como administrador.
2. Vá em menu lateral **Agentes** → botão **Novo agente**.
3. Dê um nome (ex.: `Agente Matriz`) e confirme.
4. **Copie a chave que aparece.** Ela é mostrada **uma única vez**.
   Se perder, apague o agente e crie outro.

## Passo 2 — Copiar o pacote

1. Copie o `AtivosTI-Agente.zip` para o servidor (ex.: `C:\Temp`). Ele é gerado junto com o pacote do servidor
   (`deploy\publish.ps1` ou `deploy/publish.sh`) — quem mantém o código entrega pronto.
2. Botão direito → **Propriedades** → **Desbloquear** (se aparecer) → **OK**.
3. Botão direito → **Extrair Tudo...** → `C:\Temp\AtivosTI-Agente`.

## Passo 3 — Instalar o serviço

1. Abra o **Windows PowerShell como administrador**.
2. Rode (troque o endereço e a chave):

   ```powershell
   cd C:\Temp\AtivosTI-Agente
   powershell -ExecutionPolicy Bypass -File .\install-agent.ps1 `
       -ServerUrl 'http://ativosti.empresa.local' `
       -Key 'COLE_A_CHAVE_AQUI'
   ```

O script:

- [ ] copia o agente para `C:\AtivosTI\agent`;
- [ ] grava `C:\AtivosTI\agent\appsettings.Production.json` com o endereço e a chave (as atualizações não mexem nele);
- [ ] cria o serviço **Ativos TI - Agente** com **início automático**;
- [ ] configura para **reiniciar sozinho** se falhar;
- [ ] inicia o serviço e testa o acesso ao site.

### Sobre o endereço (`-ServerUrl`)

Use **o mesmo endereço que você abre no navegador** (ex.: `http://ativosti.empresa.local`, ou
`https://ativosti.suaempresa.com.br` se o Ativos TI estiver numa VPS).
Se o site foi instalado com nome (`-HostName`), `http://localhost` **não** funciona,
mesmo com o agente no mesmo servidor.

Se o Ativos TI usa HTTPS com certificado **autoassinado**, acrescente `-IgnoreTlsErrors`.

### Usar HTTPS

Com `http://` para outro computador, a **chave do agente** e os resultados passam **sem criptografia** pela rede:
quem capturar o tráfego pode se passar pelo agente. Por isso o script e o próprio agente (no log/Visualizador de
Eventos) mostram um **aviso** quando o endereço é `http://` (exceto `http://localhost`).

Para resolver, ative o HTTPS no servidor (veja [Ativar HTTPS no IIS](02-instalar-servidor-iis.md#ativar-https-no-iis-recomendado):
`install-iis.ps1 -CertificateThumbprint ...`) e rode de novo `install-agent.ps1 -ServerUrl 'https://...'`.

- Certificado da **CA interna** da empresa: funciona direto, sem opções extras (recomendado).
- Certificado **autoassinado**: acrescente `-IgnoreTlsErrors` — só como solução **temporária**, porque com essa
  opção o agente aceita qualquer certificado (inclusive de um impostor na rede). Troque pelo da CA interna assim
  que possível e rode o script de novo com `-IgnoreTlsErrors:$false`.

## Passo 4 — Conferir

1. No Ativos TI, no menu **Agentes**, o agente deve aparecer **online** em até 1 minuto.
2. Para ver o serviço: tecla **Windows + R** → `services.msc` → procure **Ativos TI - Agente** →
   *Status*: **Em Execução**, *Tipo de Inicialização*: **Automático**.

Pelo PowerShell:

```powershell
Get-Service AtivosTIAgent
Restart-Service AtivosTIAgent     # reiniciar
```

## Configurações do agente

Arquivo `C:\AtivosTI\agent\appsettings.Production.json`, seção `Agent` (a partir da versão 1.1.16; antes ficava no
`appsettings.json`, e o instalador move sozinho). O `appsettings.json` é o do pacote e é trocado a cada atualização: **não
coloque o endereço e a chave nele**. Normalmente só os quatro primeiros aparecem no arquivo; os outros já têm um padrão
bom e só precisam ser escritos se você quiser mudar. Depois de editar, rode `Restart-Service AtivosTIAgent`.

| Item | Padrão | Para que serve |
|---|---|---|
| `ServerUrl` | — | Endereço do Ativos TI. |
| `Key` | — | Chave criada no menu Agentes → Novo agente. |
| `MaxParallelChecks` | `128` | Quantos testes ao mesmo tempo. Regra prática: nº de equipamentos ÷ 10, no mínimo 64 (ex.: 2000 equipamentos → `200`). Se o log avisar *"testes não terminaram dentro do intervalo"*, aumente. Instalações antigas podem estar com `64`. |
| `IgnoreTlsErrors` | `false` | `true` só para certificado autoassinado. |
| `PingTimeoutMs` | `2000` | Quanto esperar cada resposta de ping (ms). 2 s cobre links de satélite/4G. |
| `PingAttempts` | `2` | Pings por teste. Com 2, **um pacote perdido sozinho não conta como falha** (evita "cai e volta" falso em VPN/4G). |
| `PingRetryAfterMs` | `1000` | Se o 1º ping não voltou nesse tempo, manda o 2º. |
| `TcpTimeoutMs` | `1500` | Quanto esperar a porta TCP responder (ms). |
| `TcpRefusedMeansUp` | `true` | Porta "recusada" prova que o equipamento está ligado (veja abaixo). |
| `SnmpTimeoutMs` | `2000` | Quanto esperar cada resposta SNMP (ms). |
| `SnmpRetries` | `1` | Quantas vezes repetir um pedido SNMP sem resposta. |
| `SnmpMaxRepetitions` | `10` | Quantas linhas pedir por vez ao ler tabelas SNMP (portas do switch). Diminua (ex.: `5`) se um switch antigo não responder. |

Depois de editar, reinicie o serviço (`Restart-Service AtivosTIAgent`).

> A lista de equipamentos **não** fica no agente: ele baixa do site a cada 30 segundos.
> Cadastrou um equipamento novo? Em até 30 segundos ele já está sendo testado.

### Como o agente decide "fora do ar" (para entender o painel)

- A cada 5 s cada equipamento recebe **até 2 pings** (o 2º só se o 1º não voltar em 1 s).
  Só conta como **falha** se os dois se perderem.
- **3 falhas seguidas** (≈ 15 s) → vermelho. **2 sucessos seguidos** → volta ao verde.
- Equipamento já vermelho recebe só 1 ping por vez (economiza tempo).
- **Método "Automático" com porta TCP**: se o ping falha, testa a porta. Se o equipamento só responde pela
  porta (ping bloqueado), o agente passa a testar **a porta primeiro**.
- **Porta "recusada"**: o equipamento respondeu "porta fechada" — então ele **está ligado**. No método
  Automático conta como no ar. No método **Porta TCP** fica **amarelo** com o motivo *"Porta X fechada"*
  (equipamento ligado, mas o serviço parou). Se algum firewall no caminho responde "recusado" no lugar dos
  equipamentos (raro), coloque `TcpRefusedMeansUp: false`.
- **Links / porta de entrada amarelos**: perda ≥ 20 % ou latência ≥ 300 ms nos últimos ~20 pings. A latência
  usada é a **mediana** (alguns picos isolados de 4G não pintam de amarelo). Para voltar ao verde precisa
  melhorar bem (perda abaixo de 10 % e latência abaixo de 240 ms) — assim não fica piscando.
  Links de **satélite** têm latência normal de 600–900 ms: eles vão ficar amarelos com o limite padrão de 300 ms.

## Rede e firewall (pré-requisitos) — leia antes de cadastrar

O agente testa tudo **a partir do servidor onde está instalado**. Para o equipamento, quem pergunta é o
**IP desse servidor**. Anote esse IP: ele vai ser liberado em vários lugares.

### O que precisa estar liberado

| De → Para | Protocolo / porta | Para quê |
|---|---|---|
| Servidor do agente → todos os equipamentos | **ICMP** (ping: *echo request* e a resposta *echo reply*) | Teste principal (está no ar?). |
| Servidor do agente → equipamentos com SNMP | **UDP 161** (ou a porta SNMP cadastrada) | Estado de impressoras, diagnóstico de porta do switch e, de hora em hora, modelo/firmware/última reinicialização (Relatórios → Rede). |
| Servidor do agente → equipamentos com porta cadastrada | **TCP** nas portas cadastradas (ex.: `9100` impressora, `5060` telefone IP, `22` switch, `443` firewall/AP, `554` câmera) | Alternativa quando o ping é bloqueado. |
| Servidor do agente → servidor Ativos TI | **TCP 443** (HTTPS) ou 80 | Enviar os resultados. Se for o mesmo servidor, nada a fazer. |

No **Firewall do Windows** do servidor do agente, saídas e respostas normalmente já são permitidas.

### Onde liberar (o que mais esquecem)

- [ ] **Firewall/roteador de cada filial** (FortiGate, MikroTik, pfSense...): regra permitindo **ping**, **UDP 161**
  e as portas TCP **vindo do IP do servidor do agente** pela VPN/MPLS.
- [ ] **ACL do SNMP nos switches e impressoras**: muitas vezes o SNMP só aceita o **IP do Zabbix**. Acrescente o
  **IP do servidor do agente** (senão a impressora fica sem detalhes e o diagnóstico de porta diz
  *"Não foi possível consultar o switch"*). Exemplos:
  - Cisco: `snmp-server community SUACOMMUNITY RO 99` + `access-list 99 permit IP_DO_AGENTE`
  - Huawei: `acl 2000` → `rule permit source IP_DO_AGENTE 0` e `snmp-agent community read SUACOMMUNITY acl 2000`
  - MikroTik: **IP → SNMP → Communities** → campo *Addresses*: inclua `IP_DO_AGENTE/32`
  - HP/Aruba: `snmp-server community SUACOMMUNITY operator` (e a lista de *authorized managers*, se usada)
  - Impressoras: página web da impressora → Rede/Segurança → SNMP → lista de IPs permitidos (quando existir).
- [ ] **Proteção anti-DoS / IPS** (ex.: *DoS Policy* do FortiGate, *ICMP sweep/flood*): o agente manda muitos pings
  por segundo para muitos IPs diferentes, o que parece uma "varredura". Crie uma **exceção para o IP do
  servidor do agente**. Sintoma quando falta: **muitos equipamentos de várias filiais ficam vermelhos ao mesmo
  tempo** e voltam sozinhos minutos depois.
- [ ] **SNMP**: use a mesma *community* do Zabbix (pode reaproveitar). Versão **v2c** é o padrão; equipamentos
  muito antigos podem precisar **v1**. SNMP **v3 ainda não é suportado** pelo Ativos TI.

### Firmware e última reinicialização (Relatórios → Rede)

Com o **SNMP ligado no cadastro** do equipamento (switch, antena, roteador, firewall, nobreak...) e liberado para o IP do
agente, o agente (versão 1.1.13 ou mais nova) lê **uma vez por hora** o modelo, a versão do firmware e há quanto tempo o
equipamento está ligado. Em **Relatórios → Rede** aparecem quem está **sem reiniciar há 90+ dias** e, depois de cadastrar em
**Versões recomendadas** qual versão cada modelo deve ter, quem está com **firmware desatualizado**. Para ler com outro
intervalo, use `Monitoring:SystemInfoIntervalSeconds` no servidor (padrão `3600`, mínimo `300`).

### Ping a cada 5 segundos sobrecarrega alguma coisa?

Não. São pacotes pequenos (~60 bytes): 500 equipamentos = cerca de 100 pings por segundo no total, menos de
0,1 Mbit/s. Os limites de ICMP de roteadores (Cisco, MikroTik, Linux) valem para as **mensagens de erro**
ICMP, não para responder ping. O único cuidado é a proteção anti-DoS citada acima.

### Dicas de cadastro

- Prefira cadastrar o **IP**. Nome (DNS) funciona, mas se o DNS falhar o agente usa a última resposta boa
  por até 10 minutos; depois disso o equipamento aparece com *"Nome ... não encontrado no DNS"*.
- **Impressoras**: deixe o método **Automático** com a porta `9100`. O agente só abre e fecha a conexão
  (não imprime nada). Se o ping da impressora funciona, a porta quase nunca é usada.
- **Porta do switch** (campo *Ligação no switch*): pode escrever como aparece no switch (`Gi1/0/12`,
  `GigabitEthernet1/0/12`, `GE0/0/1`, `ether5`, `1/1/12`, `A1`) ou só o número da porta (`12`). Se o número
  existir em mais de uma porta (switches empilhados: `1/0/12` e `2/0/12`), escreva o nome completo.

## Agente em Linux / Docker (opcional)

Alternativa ao serviço do Windows: rodar o agente em container num **Linux da empresa** (Ubuntu com Docker)
que alcance as filiais. Útil principalmente quando o Ativos TI está numa VPS.

1. Instale o Docker no Linux (`curl -fsSL https://get.docker.com | sh` ou o
   [guia oficial](https://docs.docker.com/engine/install/ubuntu/)) e o `git`.
2. Baixe o código e crie o arquivo com o endereço e a chave (menu **Agentes → Novo agente**):

   ```bash
   git clone -b ativos-ti https://github.com/duskuller/ativos_ti.git /opt/ativosti
   cd /opt/ativosti/deploy/docker
   cat > agent.env <<'FIM'
   AGENT_SERVER_URL=https://ativosti.suaempresa.com.br
   AGENT_KEY=COLE_A_CHAVE_AQUI
   FIM
   chmod 600 agent.env
   docker compose -f docker-compose.agent.yml --env-file agent.env up -d --build
   ```

   (Repositório privado: o `git clone` pede usuário e senha — use seu usuário do GitHub e um token de leitura
   como senha; veja [token do GitHub](02b-instalar-em-vps.md#repositório-privado-token-do-github).)
3. Log: `docker compose -f docker-compose.agent.yml --env-file agent.env logs -f`.
   Atualizar: `git pull` e o mesmo comando `up -d --build`.

Na VPS, se ela tiver VPN até as filiais, dá para subir o agente junto com o servidor:
`docker compose --profile agent up -d --build` (com `AGENT_KEY` no `.env`).

### Permissão para ping no Linux

No Linux, enviar ping exige permissão especial. O agente precisa rodar **como root** ou com a permissão
**`CAP_NET_RAW`**. O `deploy/docker/agent.Dockerfile` já roda como root e os arquivos compose já têm
`cap_add: [NET_RAW]` — não remova.

- Se o container rodar com outro usuário (não root) e sem `CAP_NET_RAW`, o .NET tenta usar o programa `ping`
  (um processo por teste — pesado com muitos equipamentos) e, se ele não existir, **todo equipamento testado
  por ping fica vermelho** com o motivo *"Agente sem permissão para enviar ping"*. O agente também escreve
  esse erro no log ao iniciar.
- Teste rápido: veja o log logo após iniciar — não deve haver a mensagem
  *"O agente não consegue enviar ping"*.
- O container precisa **alcançar as filiais** (rota para a VPN/MPLS).

## Atualizar o agente

Quando o servidor é atualizado, o menu **Agentes** mostra um aviso amarelo e a etiqueta **Atualizar** na coluna
**Versão** dos agentes mais antigos que o servidor. Use o `AtivosTI-Agente.zip` que veio junto com o pacote da mesma
versão do servidor e atualize cada agente marcado, **no computador onde aquele agente está instalado**.

Extraia o novo `AtivosTI-Agente.zip` e rode, no PowerShell **como administrador** e **sem parâmetros** (a configuração
atual é mantida):

```powershell
cd C:\Temp\AtivosTI-Agente-novo
Get-ChildItem -Recurse | Unblock-File
powershell -ExecutionPolicy Bypass -File .\install-agent.ps1
```

- Se o script **perguntar o endereço e a chave**, o agente **não está neste computador**: aperte **Ctrl+C** e procure a
  máquina certa (`Get-Service AtivosTIAgent` mostra se o serviço existe). Não instale com a mesma chave em outro
  computador.
- Se o script perguntar a chave, cole **sem aspas** (só `nmk_...`). Depois de instalar, confira com
  `Get-Content C:\AtivosTI\agent\appsettings.Production.json`: `ServerUrl` deve ser o endereço que você abre no navegador e `Key` deve
  começar com `nmk_`.
- Erro *"não está assinado digitalmente"*: use o comando acima com `-ExecutionPolicy Bypass` (não `.\install-agent.ps1`
  direto) e desbloqueie os arquivos com `Unblock-File`.

## Desinstalar

Rode de **fora** da pasta `C:\AtivosTI\agent` (por exemplo, da pasta onde extraiu o zip):

```powershell
cd C:\Temp\AtivosTI-Agente
powershell -ExecutionPolicy Bypass -File .\uninstall-agent.ps1 -RemoveFiles
```

Depois apague o agente no menu **Agentes** para invalidar a chave.

Próximo passo: [Primeiro acesso e cadastros](04-primeiro-acesso.md).
