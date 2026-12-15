# 7. Solução de problemas

Procure o sintoma abaixo. Em quase todos os casos a resposta está em um destes lugares:

- **Visualizador de Eventos** (tecla Windows → `eventvwr`) → **Logs do Windows** → **Aplicativo**.
  Procure erros com origem **IIS AspNetCore Module V2**, **.NET Runtime**, **Ativos TI** ou **Ativos TI - Agente**.
- O endereço de saúde do site: `http://SEU-ENDERECO/healthz` deve mostrar uma página com resposta 200 (OK).

Ao pedir ajuda ao Claude, copie a mensagem de erro do Visualizador de Eventos.

**Instalação na VPS (Linux/Docker)?** Os logs ficam no Docker:
`cd /opt/ativosti/deploy/docker && docker compose logs --tail=100 server` (e `caddy` para HTTPS).
Problemas típicos da VPS: [guia 2b → Problemas na VPS](02b-instalar-em-vps.md#problemas-na-vps).
As seções de IIS abaixo não se aplicam à VPS; as de agente, equipamentos, e-mail, Teams e Telegram, sim.

---

## Site: erro HTTP 500.19

O IIS não reconhece o Ativos TI. Quase sempre é o **Hosting Bundle** faltando ou instalado **antes** do IIS.

- [ ] Instale (ou execute de novo e escolha **Reparar**) o **ASP.NET Core 10 Hosting Bundle**:
  <https://dotnet.microsoft.com/download/dotnet/10.0> → *ASP.NET Core Runtime* → *Windows* → **Hosting Bundle**.
- [ ] No PowerShell como administrador: `iisreset`.

## Site: erro 502.5, 500.30, 500.31 ou "ANCM In-Process Start Failure"

O Ativos TI tentou iniciar e falhou. Causas comuns, nesta ordem:

1. **Hosting Bundle** errado ou faltando (500.31 / 502.5): instale o da versão **10** (acima) e rode `iisreset`.
2. **Banco de dados** (500.30): o PostgreSQL está parado ou a senha está errada.
   - `services.msc` → **postgresql-x64-...** → deve estar **Em Execução**.
   - Confira `ConnectionStrings:Default` em `C:\AtivosTI\server\appsettings.Production.json`
     (usuário, senha, nome do banco). Teste a senha com o `psql` ([guia](../../deploy/postgres/README.md)).
3. **Arquivo de configuração com erro de digitação** (vírgula ou aspas faltando). Cole o conteúdo em um
   validador de JSON, ou recrie com o `install-iis.ps1` (apague o arquivo antes).

### Ver a mensagem de erro detalhada

1. Abra `C:\AtivosTI\server\web.config` no Bloco de Notas (como Administrador).
2. Troque `stdoutLogEnabled="false"` por `stdoutLogEnabled="true"` e `stdoutLogFile` para `.\logs\stdout`.
3. Recicle o pool (**Gerenciador do IIS** → **Pools de Aplicativos** → **AtivosTI** → **Reciclar...**) e abra o site.
4. Leia o arquivo mais novo em `C:\AtivosTI\server\logs`.
5. **Volte para `false`** depois (o log cresce sem parar).

## Excluir ou salvar dá "Erro 405"

O **WebDAV** do IIS está instalado no servidor (outro sistema usa) e bloqueia as ações de salvar/excluir.
A partir da versão 1.1.1 o `web.config` do Ativos TI já desliga o WebDAV só neste site. Em versões
anteriores, atualize (rode o `install-iis.ps1` com o pacote novo) ou remova o WebDAV só do site:

```powershell
Import-Module WebAdministration; Remove-WebConfigurationProperty -PSPath 'IIS:\Sites\AtivosTI' -Filter system.webServer/modules -Name . -AtElement @{name='WebDAVModule'}
```

## Site: erro 503 "Service Unavailable"

O pool de aplicativos parou (o IIS para o pool se o site falhar várias vezes seguidas).

- [ ] **Gerenciador do IIS** → **Pools de Aplicativos** → **AtivosTI** → **Iniciar**.
- [ ] Se parar de novo, resolva a causa (seção 500.30 acima).

## Site: abre a página azul do IIS ou "404"

O endereço não está chegando no site Ativos TI.

- [ ] **Gerenciador do IIS** → **Sites** → **AtivosTI** → **Ligações...**: confira porta e **nome do host**.
- [ ] O nome (ex.: `ativosti.empresa.local`) aponta para o IP do servidor? Teste `ping ativosti.empresa.local`.
- [ ] O **Default Web Site** está usando a mesma porta sem nome? Pare-o ou rode o script com `-StopDefaultWebSite`.

## Atualização: o instalador diz "resposta 404" no teste do /healthz

Aconteceu na versão 1.1.1 ao rodar `install-iis.ps1` de novo **sem** `-HostName` num site instalado com nome
(ex.: `ativosti.empresa.local`): o teste ia para `localhost`, que cai no "Default Web Site" (404). O Ativos TI em si
foi atualizado normalmente. Confira abrindo `http://ativosti.empresa.local/healthz` (deve mostrar `{"status":"ok"}`).
A partir da 1.1.2 o instalador reaproveita o nome que o site já tem. Na 1.1.1, rode de novo com o nome:
`.\install-iis.ps1 -HostName ativosti.empresa.local`.

## Painel não atualiza sozinho (só atualiza com F5) ou fica "Reconectando"

O tempo real usa **WebSocket** (endereço `/hubs/status`).

- [ ] O recurso **Protocolo WebSocket** do IIS está instalado? Rode o `install-iis.ps1` de novo (ele instala)
  ou: **Gerenciador do Servidor** → **Adicionar Funções e Recursos** → **Servidor Web (IIS)** →
  **Desenvolvimento de Aplicativos** → **Protocolo WebSocket**. Depois `iisreset`.
- [ ] Há proxy/firewall entre a TV e o servidor? Ele precisa permitir WebSocket (conexões "Upgrade").
- [ ] Teste: no navegador aperte **F12** → aba **Rede** → recarregue → procure `status` / `hubs`.
  Deve aparecer uma linha com status **101**.

## Agente parado / Monitoramento parado

A faixa vermelha aparece quando o agente fica mais de 90 segundos sem mandar sinal.

1. **O serviço está rodando?** `services.msc` → **Ativos TI - Agente** → **Em Execução**? Se não, **Iniciar**.
   Se parar logo em seguida, veja o Visualizador de Eventos (Aplicativo).
2. **A chave está certa?** Se o agente foi apagado/recriado no Ativos TI, a chave antiga deixa de valer.
   Crie um novo (**Agentes** → **Novo agente**) e reinstale com `-Key`:
   `.\install-agent.ps1 -Key 'NOVA_CHAVE'`.
3. **O agente alcança o site?** No servidor do agente, abra no navegador o `ServerUrl` + `/healthz`
   (ex.: `http://ativosti.empresa.local/healthz`). Se não abrir: DNS, firewall, proxy, ou endereço errado
   em `C:\AtivosTI\agent\appsettings.Production.json` (versões até 1.1.15: `appsettings.json`).
4. **HTTPS autoassinado?** Use `IgnoreTlsErrors: true` no `appsettings.json` do agente.
5. **Relógio**: confira se a data/hora do servidor do agente e do servidor do site estão certas.

Depois de corrigir: `Restart-Service AtivosTIAgent`.

## Equipamento aparece vermelho, mas está funcionando

Leia o **motivo** que aparece no equipamento:

- *"Sem resposta ao ping"* / *"Sem resposta (ping e porta X)"*: o equipamento (ou o firewall da filial)
  **bloqueia ping**. Teste no servidor do agente: `ping IP`.
  Se não responder, deixe o método **Automático** e informe uma porta aberta
  (ex.: `80`, `443`, `9100` para impressoras, `22`), ou mude para **Porta TCP**.
  Teste a porta: `Test-NetConnection IP -Port 80` no PowerShell (deve dar `TcpTestSucceeded : True`).
- *"Destino inalcançável"*: a VPN funciona, mas o roteador da filial não acha o equipamento na rede
  (desligado, cabo, IP mudou).
- *"Sem rota até a rede do equipamento"*: falta rota para aquela rede no servidor/firewall da matriz, ou a VPN caiu.
- *"Nome ... não encontrado no DNS"*: cadastre o **IP** em vez do nome, ou corrija o DNS.
- *"Agente sem permissão para enviar ping"*: agente em Linux/Docker sem root/`CAP_NET_RAW`
  (veja [Agente em Linux / Docker](03-instalar-agente.md#agente-em-linux--docker-opcional)).

## Equipamento fica vermelho e volta sozinho ("pisca")

O agente já ignora um pacote perdido isolado (manda 2 pings) e só marca vermelho após ~15 s sem resposta.
Se ainda pisca:

- [ ] O link da filial está com **perda alta** (veja a porta de entrada/link: aparece amarelo com *"Perda de X%"*).
- [ ] Link de **4G/satélite**: aumente `PingTimeoutMs` para `3000` no `appsettings.json` do agente.
- [ ] Equipamentos que "dormem" (algumas impressoras e telefones) às vezes perdem as primeiras respostas
  ao acordar — normal se acontece raramente.

## Muitos equipamentos de várias filiais ficam vermelhos ao mesmo tempo

Se o servidor do agente e o servidor Ativos TI estão bem, quase sempre é uma **proteção anti-DoS/IPS** no
firewall da matriz ou das filiais bloqueando o IP do agente por "varredura de ping" (ex.: *DoS Policy* /
*icmp_sweep* do FortiGate). Crie uma exceção para o **IP do servidor do agente**
(veja [Rede e firewall](03-instalar-agente.md#rede-e-firewall-pré-requisitos--leia-antes-de-cadastrar)).

## Todos os equipamentos de uma filial aparecem cinza

Normal quando **todos os links** da filial estão fora (LINK FORA): os demais ficam "sem acesso".
Se a internet da filial está ok de verdade, confira se os equipamentos marcados como **Link da filial** são os certos
e se respondem ao ping. Com principal e backup, basta um deles responder para a filial não ficar cinza.

## Link ou porta de entrada amarelo ("Perda de X%" ou "Latência alta")

O link está respondendo, mas com qualidade ruim (perda ≥ 20 % ou latência ≥ 300 ms, valores ajustáveis no
servidor). Confira com a operadora. Links de **satélite** (600–900 ms) ficam sempre amarelos com o limite
padrão. *"variação X ms"* no motivo indica oscilação forte (prejudica telefonia e vídeo).

## SNMP sem dados (impressora sem detalhes, porta do switch sem diagnóstico)

- [ ] **SNMP** está ligado no cadastro do equipamento e a **Community** é a mesma do equipamento
  (maiúsculas/minúsculas e símbolos contam).
- [ ] Versão: o Ativos TI usa SNMP **v2c** (padrão). Equipamentos muito antigos: use **v1**. SNMP **v3** ainda não é suportado.
- [ ] A **ACL do SNMP** no equipamento permite o **IP do servidor do agente** — muitas vezes só o IP do
  **Zabbix** está liberado. Este é o motivo mais comum.
- [ ] O firewall da filial/VPN permite **UDP 161** do agente até o equipamento.
- [ ] Switches: o **diagnóstico pela porta** precisa do SNMP ligado **no switch** e do campo
  **Ligação no switch** (switch + porta) preenchido no equipamento.

Teste rápido a partir do servidor do agente (se o Zabbix estiver instalado ou o `snmpwalk` disponível):
`snmpwalk -v2c -c SUACOMMUNITY IP_DO_EQUIPAMENTO 1.3.6.1.2.1.1` deve listar o nome do equipamento.

## Diagnóstico diz "Porta X não encontrada no switch"

- [ ] Escreva a porta como o switch mostra: Cisco `Gi1/0/12`, Huawei `GE0/0/1`, MikroTik `ether5`,
  HP/Aruba `12` ou `1/1/12`. Só o número (`12`) funciona quando só existe uma porta 12.
- [ ] Switches empilhados: inclua o número do membro (`Gi2/0/12`, `2/12`).
- [ ] O switch reiniciou e renumerou as portas? O agente percebe e relê a lista sozinho.

## Diagnóstico diz "porta ... desativada na configuração do switch (shutdown)"

Alguém desligou a porta no switch (`shutdown`) ou ela foi desativada por segurança. Reative no switch
(Cisco: `interface Gi1/0/12` → `no shutdown`; se estiver *err-disabled*, `shutdown` e `no shutdown`).

## E-mail não chega

1. **Configurações → E-mail** → **Enviar teste**, e também **Avisos** → canal de e-mail → **Enviar teste**.
   Leia a mensagem de erro.
2. Erros comuns:
   - **Autenticação falhou / 535**: senha errada; no Microsoft 365, **SMTP autenticado** desligado na caixa
     (veja o [passo 5](05-avisos-email-teams-telegram.md#microsoft-365--precisa-de-smtp-autenticado)); no Gmail,
     precisa de **senha de app**.
   - **Tempo esgotado / não conecta**: o firewall bloqueia a saída na porta **587**. Teste no servidor Windows:
     `Test-NetConnection smtp.office365.com -Port 587` (na VPS: `nc -vz smtp.office365.com 587`).
   - **Remetente recusado**: o Remetente precisa ser o mesmo endereço do Usuário (ou ter permissão "Enviar como").
   - **"Servidor de e-mail não configurado"**: preencha **Configurações → E-mail**.
3. Olhe a pasta **Lixo eletrônico / Spam** do destinatário.
4. O teste chega, mas os avisos não? Confira os **níveis** marcados no canal
   ([níveis](05-avisos-email-teams-telegram.md#níveis-de-aviso)).

## Teams não recebe

- [ ] A URL colada é a do **Workflows** (começa com `https://` e é longa). URLs antigas de "Webhook de Entrada" não funcionam mais.
- [ ] O fluxo ainda existe e a conta de quem o criou está ativa? Veja em **Teams** → **Workflows** (ou
  <https://make.powerautomate.com>) → **Meus fluxos** → histórico de execução.
- [ ] O servidor tem saída para a internet (HTTPS 443)?

## Telegram não recebe

- [ ] **"Telegram recusou: Unauthorized"**: o token do bot está errado (copie de novo do @BotFather; ao editar o
  canal, cole o token novamente).
- [ ] **"chat not found"**: chat id errado, ou o bot não está no grupo. Adicione o bot ao grupo, mande
  `/start@NomeDoBot` no grupo e pegue o id de novo em `https://api.telegram.org/botTOKEN/getUpdates`
  (ids de grupo começam com `-`, ex.: `-1001234567890`).
- [ ] **"bot was kicked"** / **"not enough rights"**: o bot foi removido do grupo ou, num canal, não é administrador.
- [ ] O grupo virou "supergrupo" (acontece quando muda configurações): o id muda para `-100...`. Pegue o novo id.
- [ ] O servidor tem saída para `api.telegram.org` na porta 443?

## Login pelo Active Directory não funciona

Use **Configurações → Active Directory** → **Testar conexão** e leia a mensagem.

- [ ] **"Não foi possível conectar"** / AD fora do ar: o servidor do Ativos TI não alcança o controlador de domínio.
  Teste no servidor Windows: `Test-NetConnection dc01.empresa.local -Port 389` (ou 636). Numa **VPS** o AD
  normalmente **não** é alcançável (só com VPN até a empresa) — use usuários locais.
- [ ] **Usuário ou senha inválidos**: digite como `EMPRESA\joao`, `joao@empresa.local` ou só `joao`; confira o
  **Domínio** e o **Nome NetBIOS** na configuração.
- [ ] **"Sem permissão"** (403): a pessoa não está no **grupo dos administradores** nem no **grupo de visualização**.
  O teste mostra os grupos que o AD devolveu para o usuário — use o nome exatamente como aparece.
- [ ] **LDAPS (636)**: o certificado do controlador de domínio precisa ser confiável para o servidor do Ativos TI.
  Se der erro de certificado, dá para testar com 389 sem LDAPS — mas só para diagnóstico: sem LDAPS as senhas
  trafegam sem criptografia (a tela mostra um aviso). Volte para LDAPS assim que o certificado estiver resolvido.
- [ ] Usuário desativado no Ativos TI (**Configurações → Usuários**) não entra, mesmo com a senha certa no AD.

Detalhes: [Usuários e login pelo AD](09-usuarios-e-ad.md).

## Esqueci a senha do administrador

- Outro administrador pode redefinir: **Configurações → Usuários** → usuário → **Redefinir senha**.
- Se não houver outro administrador, peça ajuda ao Claude (é preciso redefinir direto no banco).
- O sistema sempre mantém pelo menos **um administrador local** (com senha do Ativos TI) ativo: com o AD fora do
  ar, é ele que entra.

## Backups e segredos

- Os backups do banco são **confidenciais**: levam os dados da empresa e, criptografados, a senha do servidor de
  e-mail e os tokens do Telegram. Sem o certificado de proteção das chaves, quem tem o backup consegue abrir esses
  segredos. Configure o certificado ([IIS](02-instalar-servidor-iis.md#proteger-os-segredos-guardados-no-banco-recomendado),
  [VPS](02b-instalar-em-vps.md#proteger-os-segredos-com-um-certificado-recomendado)) e guarde backups com acesso restrito.
- Restaurou o backup em outro servidor e o e-mail/Telegram parou com erro de senha/token? O certificado não foi
  levado junto: instale o mesmo certificado (.pfx) ou digite de novo a senha do e-mail e os tokens na tela.
- Servidor não inicia com erro "Security:KeyProtectionCertificate...": o certificado configurado não foi achado
  ou o pool/container não consegue ler a chave privada (veja os mesmos links).
- Backup automático (Windows) não gerou arquivo: veja `C:\AtivosTI\backups\backup.log`. *"password authentication
  failed"* = a senha do banco no `appsettings.Production.json` está errada; *"pg_dump.exe nao encontrado"* = reinstale o
  PostgreSQL com *Command Line Tools*. Mudou a pasta do servidor? Rode `backup-database.ps1 -Schedule -ConfigPath ...` de novo.
- Conferir se a tarefa existe: **Agendador de Tarefas** → **Biblioteca** → *AtivosTI - Backup do banco* (coluna
  *Resultado da Última Execução* = `0x0` quando deu certo).

## Mapa sem imagem de fundo (cinza/preto)

A TV ou o navegador está **sem internet**. As imagens do mapa vêm do OpenStreetMap (`tile.openstreetmap.org`) pela internet; se a empresa usa proxy ou filtro de sites, libere esse endereço.
O resto do painel funciona normalmente.

## Mapa com "API KEY REQUIRED" escrito por cima

Versões até a 1.1.0 usavam as imagens de mapa da CARTO, que passou a exigir chave. Atualize para a versão
1.1.1 ou mais nova (o mapa passa a vir do OpenStreetMap, sem chave). Depois de atualizar, recarregue a página
da TV (Ctrl+F5).

## Busca de endereço/CEP não encontra nada

A busca é feita **pelo servidor**: o CEP no **ViaCEP** (`viacep.com.br`) e a rua no **OpenStreetMap**
(`nominatim.openstreetmap.org`), por HTTPS 443. Se a empresa usa firewall/proxy, libere esses dois sites para o servidor.
Se o **servidor** não alcança esses sites, o **navegador** de quem está cadastrando tenta direto (normalmente funciona,
porque é de onde já vêm os quadros do mapa) e o ponto sai no endereço exato.

- **Cidade e UF preenchem, mas o ponto fica no "centro da cidade"**: o ViaCEP respondeu e o OpenStreetMap não achou a rua
  (ou o servidor não alcança `nominatim.openstreetmap.org`). O ponto no centro da cidade já basta para o mapa; se quiser
  mais exato, clique no mapa. No log do servidor aparece *"Falha ao consultar o OpenStreetMap"* quando é bloqueio.
- **Nem Cidade/UF preenchem**: o servidor não alcança o `viacep.com.br`. Digite a cidade e a UF à mão: ao sair do campo UF o
  ponto vai para o centro da cidade (tabela de municípios embutida, funciona sem internet).
- Sempre dá para **clicar no mapa** para marcar a localização.

## Importação do Zabbix falha

- [ ] A URL é a da tela do Zabbix (ex.: `http://zabbix.empresa.local/zabbix`), acessível **pelo servidor do Ativos TI**.
- [ ] O token não expirou e o usuário dele tem permissão de **leitura** nos grupos de hosts.

## Acesso remoto: botão Conectar não aparece ou não abre

- **Coluna "Acesso remoto" não aparece em Equipamentos**: o acesso remoto não foi instalado no servidor
  (`remoto\install-meshcentral.ps1`, [guia 12](12-acesso-remoto.md)) ou o seu usuário não é administrador.
- **"Acesso remoto indisponível: o serviço de acesso remoto do servidor não respondeu"**: no servidor, abra
  *services.msc* e inicie **Ativos TI - Acesso remoto (servidor)**. Se não subir, rode o `install-meshcentral.ps1` de novo.
- **Computador cadastrado aparece "Agente remoto não instalado"**: no PC, veja `C:\ProgramData\AtivosTI\Remoto\install.log`.
  "não cadastrado" = o nome/IP do PC não bate com o cadastro em Equipamentos.
- **PC "Offline" mas está ligado**: o PC precisa alcançar o servidor na porta **4430** (firewall entre filial e matriz).
- **A aba abre com aviso de certificado**: normal sem certificado; rode `install-meshcentral.ps1 -CertificateThumbprint ...`.

## Atualizei o servidor, mas continua a tela antiga

Sinais: não aparece **"Versão X.Y.Z"** no menu embaixo do nome da empresa, ou faltam botões/colunas que a versão nova
trouxe (ex.: **Exportar**, colunas **SO**/**Atualizações**, **Acesso remoto**).

1. **Confira a versão realmente instalada** no servidor (PowerShell):

   ```powershell
   (Get-Item C:\AtivosTI\server\AtivosTI.Server.dll).VersionInfo.ProductVersion
   ```

2. **Se mostrar a versão antiga**, a atualização não copiou os arquivos. O motivo mais comum é rodar o
   `install-iis.ps1` que já está em `C:\AtivosTI\server` (a cópia instalada) ou de uma pasta onde o zip novo não foi
   extraído. Extraia o **AtivosTI-Servidor.zip novo** numa pasta nova (ex.: `C:\Temp\AtivosTI-Servidor-novo`),
   clique com o botão direito no zip → Propriedades → **Desbloquear** antes de extrair, e rode o `install-iis.ps1`
   de dentro dela. No fim o script mostra a versão instalada.
3. **Se mostrar a versão nova**, é o navegador guardando a tela antiga: aperte **Ctrl+F5** na página do Ativos TI
   (nas TVs, recarregue a página). A partir da versão 1.1.7 o servidor avisa o navegador para sempre conferir se há
   tela nova, então isso não deve se repetir.

