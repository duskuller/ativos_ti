# 2. Instalar o Ativos TI num servidor local (Windows Server + IIS)

Use este guia para instalar o Ativos TI **dentro da empresa**, num Windows Server, acessado pela rede interna
(ex.: `http://ativosti.empresa.local`). Prefere um endereço na internet com HTTPS automático?
Use o [guia da VPS](02b-instalar-em-vps.md).

Tempo estimado: 30 a 45 minutos.

## Requisitos

| Item | Detalhe |
|---|---|
| Sistema | Windows Server 2019, 2022 ou 2025 (64 bits), com usuário **Administrador** |
| Máquina | 2 vCPU, 4 GB de RAM, 10 GB livres (sobra para algumas centenas de equipamentos) |
| IIS | Com **Protocolo WebSocket** e **Inicialização de Aplicativos** (o script instala) |
| **ASP.NET Core 10 Hosting Bundle** | Download da Microsoft (Passo 3). Instale **depois** do IIS. |
| **PostgreSQL 16 ou mais novo** | No mesmo servidor (recomendado) — [guia](../../deploy/postgres/README.md) |
| Pacote | `AtivosTI-Servidor.zip` (gerado pelo `deploy\publish.ps1` — quem mantém o código entrega pronto) |
| Internet (saída) | Para e-mail (SMTP 587), Teams/Telegram (HTTPS 443), busca de endereço/CEP (HTTPS 443) |

### Portas

| De → Para | Porta | Para quê |
|---|---|---|
| Navegadores/TVs → este servidor | TCP **80** (HTTP) e/ou **443** (HTTPS) | Abrir o Ativos TI (inclui o WebSocket do tempo real). O script libera no Firewall do Windows. |
| Agente → este servidor | TCP 80/443 | Enviar os resultados (se o agente estiver no mesmo servidor, nada a liberar) |
| Este servidor → PostgreSQL | TCP 5432 | Local (`localhost`) — não precisa abrir |
| Este servidor → controlador de domínio | TCP **389** (LDAP) ou **636** (LDAPS) | Só se for usar login pelo Active Directory ([guia 9](09-usuarios-e-ad.md)) |
| Este servidor → internet | TCP 587 / 443 | Avisos por e-mail, Teams e Telegram; busca de endereço |
| Este servidor → Zabbix | TCP 80/443 | Só durante a importação |
| Computadores e técnicos → este servidor | TCP **4430** | Só se instalar o acesso remoto (`install-iis.ps1 -AcessoRemoto`, [guia 13](13-computadores-gpo.md)); o script libera no firewall e cria o serviço **Ativos TI - Acesso remoto (servidor)** |

## Antes de começar

- [ ] PostgreSQL instalado e banco `ativosti` criado ([guia](../../deploy/postgres/README.md)). O zip traz os
  scripts do banco na pasta **`banco\`**. Tenha a **senha do usuário `ativosti`** em mãos.
- [ ] Arquivo **`AtivosTI-Servidor.zip`**.
- [ ] Escolheu o **endereço** do Ativos TI (veja abaixo).

### Qual endereço usar?

**Opção recomendada — um nome**, por exemplo `ativosti.empresa.local`:

1. No **Gerenciador DNS** do controlador de domínio: *zona da empresa* → botão direito →
   **Novo Host (A ou AAAA)...** → Nome: `ativosti` → IP: o IP deste servidor.
2. Teste num computador: `ping ativosti.empresa.local` deve responder com o IP do servidor.

**Opção simples — sem nome**: use o nome do servidor e uma porta, por exemplo `http://SRV-TI01:8080`.

## Passo 1 — Copiar e desbloquear o pacote

1. Copie o `AtivosTI-Servidor.zip` para o servidor, por exemplo em `C:\Temp`.
2. Botão direito no arquivo → **Propriedades** → marque **Desbloquear** (se aparecer) → **OK**.
3. Botão direito → **Extrair Tudo...** → extraia para `C:\Temp\AtivosTI-Servidor`.

(Se ainda não criou o banco: `C:\Temp\AtivosTI-Servidor\banco\create-database.ps1` — veja o
[guia do PostgreSQL](../../deploy/postgres/README.md).)

## Passo 2 — Rodar o script pela primeira vez (instala o IIS)

1. Menu Iniciar → digite **PowerShell** → botão direito em **Windows PowerShell** → **Executar como administrador**.
2. Rode (troque os valores entre aspas):

   ```powershell
   cd C:\Temp\AtivosTI-Servidor
   powershell -ExecutionPolicy Bypass -File .\install-iis.ps1 `
       -HostName ativosti.empresa.local `
       -AdminEmail 'ti@empresa.com.br' `
       -TenantName 'Nome da Empresa'
   ```

   O script **pergunta** a senha do banco e a senha inicial do administrador (o que você digita não aparece).
   **Não passe senhas na linha de comando** (`-DbPassword`, `-AdminPassword`): elas ficam gravadas no histórico
   do PowerShell. Para instalar sem perguntas (automação), use variáveis de ambiente na mesma janela:
   `$env:ATIVOSTI_DB_PASSWORD = '...'; $env:ATIVOSTI_ADMIN_PASSWORD = '...'` e feche a janela no fim.

   - Sem nome DNS? Troque `-HostName ativosti.empresa.local` por `-Port 8080`.
   - Quer a porta 80 **sem** nome? Acrescente `-StopDefaultWebSite` (para o site padrão do IIS).
   - A senha do administrador é **inicial**: no primeiro login o Ativos TI pede para trocá-la.

3. Na primeira vez o script instala os recursos do IIS e, provavelmente, para com a mensagem
   **"Instale o Hosting Bundle do ASP.NET Core 10"**. É normal — siga o Passo 3.

## Passo 3 — Instalar o ASP.NET Core 10 Hosting Bundle

1. Abra <https://dotnet.microsoft.com/download/dotnet/10.0>.
2. Na coluna **ASP.NET Core Runtime**, na linha **Windows**, clique em **Hosting Bundle**.
3. Execute o instalador → **Instalar** → **Fechar**.

> Instale o Hosting Bundle **depois** do IIS. Se ele foi instalado antes, execute o instalador
> de novo e escolha **Reparar**.

## Passo 4 — Rodar o script de novo

Repita **exatamente o mesmo comando** do Passo 2. Agora ele vai:

- [ ] copiar os arquivos para `C:\AtivosTI\server`;
- [ ] criar o pool de aplicativos **AtivosTI** (Sem Código Gerenciado, sempre ligado, sem ociosidade);
- [ ] criar o site **AtivosTI** com o endereço escolhido;
- [ ] gravar a configuração em `C:\AtivosTI\server\appsettings.Production.json` (só Administradores e o pool leem);
- [ ] liberar a porta no Firewall do Windows;
- [ ] testar o endereço `/healthz`.

No final deve aparecer em verde **"Ativos TI instalado e respondendo!"**.

> O primeiro início demora um pouco mais: o Ativos TI cria as tabelas no banco sozinho.

## Passo 5 — Testar e entrar

1. Num computador da rede, abra `http://ativosti.empresa.local` (ou o endereço escolhido).
2. Entre com o e-mail e a senha inicial do administrador.
3. O sistema pede para **trocar a senha** (mínimo 10 caracteres). Depois, apague a senha inicial do arquivo
   de configuração (veja abaixo) — ela só serve para criar o primeiro administrador.

Deu erro? Veja [Solução de problemas](07-solucao-de-problemas.md).

## Passo 6 — Ligar o backup automático do banco

Na pasta `banco` do pacote (ex.: `C:\Temp\AtivosTI-Servidor\banco`), no PowerShell como administrador:

```powershell
powershell -ExecutionPolicy Bypass -File .\backup-database.ps1 -Schedule
```

Todo dia às 02:30 o banco é salvo em `C:\AtivosTI\backups` (guarda 14 dias). Copie essa pasta para fora do
servidor (NAS, backup da empresa). Detalhes e como restaurar: [guia do PostgreSQL](../../deploy/postgres/README.md#backup-automático-recomendado).

Próximos passos: [Instalar o agente](03-instalar-agente.md) → [Primeiro acesso e cadastros](04-primeiro-acesso.md).

---

## O arquivo de configuração

Fica em `C:\AtivosTI\server\appsettings.Production.json`. Exemplo do que o script grava:

```json
{
  "ConnectionStrings": {
    "Default": "Host=localhost;Port=5432;Database=ativosti;Username=ativosti;Password=SENHA_DO_BANCO"
  },
  "Admin": {
    "Email": "ti@empresa.com.br",
    "Password": "SenhaInicial!2026",
    "TenantName": "Nome da Empresa",
    "RequirePasswordChange": true
  },
  "App": { "PublicUrl": "http://ativosti.empresa.local" },
  "Security": {
    "AllowPrivateOutbound": true,
    "TeamsAllowedHosts": "logic.azure.com,logic.azure.us,powerplatform.com",
    "TrustedProxies": "",
    "Hsts": true
  },
  "Demo": { "Enabled": false }
}
```

| Item | Para que serve |
|---|---|
| `ConnectionStrings:Default` | Como chegar ao banco PostgreSQL. |
| `Admin` | Primeiro administrador e nome da empresa. **Só é usado se o banco ainda não tiver usuários** (primeiro início). Mudar aqui depois não altera a senha de ninguém. `RequirePasswordChange: true` obriga a trocar a senha no primeiro login. |
| `App:PublicUrl` | Endereço que as pessoas digitam. Usado no link da TV e nos links dos avisos. |
| `Security:AllowPrivateOutbound` | `true` na empresa: o servidor pode acessar endereços internos (ex.: Zabbix em `10.x`). |
| `Security:TeamsAllowedHosts` | Endereços aceitos para o webhook do Teams (Workflows). Não mude sem motivo. |
| `Demo:Enabled` | `true` cria filiais de exemplo e simula quedas. **Só para demonstração — nunca em produção.** |

Não estão no arquivo porque agora se configuram **na tela**: servidor de e-mail (**Configurações → E-mail**),
canais de aviso (**Avisos**), usuários e Active Directory (**Configurações**). Se o arquivo tiver uma seção
`Smtp` (instalações antigas), ela só é usada enquanto a tela de e-mail estiver vazia.

Os valores de monitoramento (`Monitoring:*`: checagem a cada 5 s, 3 falhas = fora, 2 sucessos = voltou...) e
`Notifications:GroupingSeconds` (20 s) já vêm com o padrão no `appsettings.json` do pacote. Para mudar, copie
a seção para o `appsettings.Production.json`.

**Depois de editar o arquivo** (Bloco de Notas **como Administrador**), recicle o site:
**Gerenciador do IIS** → **Pools de Aplicativos** → **AtivosTI** → **Reciclar...** (painel da direita).

O script **não sobrescreve** esse arquivo quando você roda de novo.

## Atualizar para uma versão nova

1. **Backup do banco** antes: na pasta `C:\AtivosTI\scripts` (ou `banco` do pacote), rode
   `powershell -ExecutionPolicy Bypass -File .\backup-database.ps1` (veja o [guia do PostgreSQL](../../deploy/postgres/README.md#backup-automático-recomendado)).
2. Copie e extraia o novo `AtivosTI-Servidor.zip` (Passo 1).
3. No PowerShell como administrador:

   ```powershell
   cd C:\Temp\AtivosTI-Servidor-novo
   powershell -ExecutionPolicy Bypass -File .\install-iis.ps1
   ```

   O site mostra "em atualização" por alguns segundos, os arquivos são trocados, a configuração é mantida
   e as mudanças no banco são aplicadas automaticamente.
4. No fim, o script mostra **"Versão instalada: X.Y.Z"**. Confira se é a versão nova. Se aparecer em vermelho
   **"NENHUM ARQUIVO FOI ATUALIZADO"**, você rodou o script da pasta errada (por exemplo, de dentro de
   `C:\AtivosTI\server`): extraia o zip novo numa pasta nova e rode de lá.
5. Abra o Ativos TI e aperte **Ctrl+F5** uma vez. A versão aparece no menu, embaixo do nome da empresa.

> **Acesso remoto:** para instalar o acesso remoto junto (botão **Conectar** em Equipamentos), acrescente
> `-AcessoRemoto` uma vez (`-NomeAcessoRemoto nome.com.ponto` se o nome do site não servir). Depois disso, cada
> atualização atualiza o acesso remoto também. Detalhes no [guia 13](13-computadores-gpo.md).

> **Importante:** não rode o `install-iis.ps1` que fica dentro de `C:\AtivosTI\server` para atualizar — essa é a
> cópia já instalada. Use sempre o da pasta onde você extraiu o zip **novo**.

## Ativar HTTPS no IIS (recomendado)

Com HTTP, as senhas de login e a **chave dos agentes** passam abertas pela rede interna. Com HTTPS, tudo vai
criptografado.

### 1. Escolher o nome do servidor

Use um nome fixo, por exemplo `ativosti.empresa.local`. Peça à equipe de rede/AD um registro **DNS** (tipo A)
apontando esse nome para o IP do servidor. Teste em outro computador: `ping ativosti.empresa.local`.

### 2. Conseguir o certificado para esse nome

Escolha **uma** das opções:

- **CA interna da empresa (AD CS) — melhor opção**: peça à equipe do AD/Windows um certificado do modelo
  **"Servidor Web"** para o nome do passo 1. Os computadores do domínio já confiam nele: sem aviso no navegador
  e sem `-IgnoreTlsErrors` nos agentes. Se você mesmo tiver acesso: no servidor, abra `certlm.msc` →
  **Pessoal** → botão direito → **Todas as Tarefas** → **Solicitar Novo Certificado...** → modelo
  **Servidor Web** → em *Nome comum* e *DNS* coloque o nome do passo 1.
- **Certificado comprado** (ex.: de uma autoridade pública, para um nome de um domínio que a empresa tem, como
  `ativosti.suaempresa.com.br`): a empresa que vende entrega um arquivo **.pfx** (com senha). Funciona em todos os
  computadores, inclusive fora do domínio.
- **Autoassinado (só provisório)**: no PowerShell como administrador:
  `New-SelfSignedCertificate -DnsName ativosti.empresa.local -CertStoreLocation Cert:\LocalMachine\My -NotAfter (Get-Date).AddYears(3)`
  (o comando mostra a impressão digital). Navegadores mostram aviso e os agentes precisam de `-IgnoreTlsErrors`
  — use só até conseguir um dos certificados acima.

### 3. Instalar o certificado e ativar no Ativos TI

1. Certificado em .pfx? Importe em **Computador Local → Pessoal**: abra `certlm.msc` →
   **Pessoal** → **Certificados** → botão direito → **Todas as Tarefas** → **Importar...** (digite a senha do .pfx).
2. Abra o certificado → aba **Detalhes** → **Impressão digital** → copie o valor.
3. Na pasta do pacote do servidor, rode (PowerShell como administrador):

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install-iis.ps1 -HostName ativosti.empresa.local -CertificateThumbprint 'VALOR_COPIADO'
   ```

   O script cria a ligação HTTPS (porta 443; outra com `-HttpsPort`), libera a porta no firewall e, se o Ativos TI
   já estava instalado, troca o **endereço público** (`App:PublicUrl`, usado no link da TV e nos avisos) para
   `https://ativosti.empresa.local`. A configuração restante é mantida.
4. Abra `https://ativosti.empresa.local` no navegador: deve aparecer o cadeado, sem aviso.
5. **Agentes**: em cada agente, rode de novo o instalador com o endereço novo (a chave é mantida):

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install-agent.ps1 -ServerUrl 'https://ativosti.empresa.local'
   ```

   Só com certificado autoassinado, acrescente `-IgnoreTlsErrors`, de forma **temporária**. Veja o
   [guia do agente](03-instalar-agente.md#usar-https). No menu **Agentes**, confira que todos ficam **online**.
6. **TV**: copie o link de novo (**Configurações → Link da TV**) — o link novo já vem com `https://`.

O HTTP continua respondendo (para não derrubar quem ainda usa o endereço antigo). Depois de entrar uma vez pelo
`https://`, o navegador passa a usar sempre HTTPS (HSTS, já ligado por padrão em `Security:Hsts`).

**Renovação**: certificados vencem (os da CA interna normalmente em 1 ou 2 anos). Antes de vencer, instale o novo
e rode o passo 3 de novo com a impressão digital nova.

## Proteger os segredos guardados no banco (recomendado)

A senha do servidor de e-mail e os tokens do Telegram ficam **criptografados** no banco, mas a chave que os abre
também fica no banco. Ou seja: **quem tiver um backup do banco consegue ler esses segredos**. Para evitar isso,
use um certificado que protege essas chaves:

1. Tenha um certificado com chave privada em **Computador Local → Pessoal** (pode ser o mesmo do HTTPS, ou um
   autoassinado só para isso: `New-SelfSignedCertificate -Subject 'CN=AtivosTI chaves' -CertStoreLocation Cert:\LocalMachine\My -KeyExportPolicy Exportable -NotAfter (Get-Date).AddYears(10)`).
2. Rode o script com `-KeyCertificateThumbprint 'IMPRESSAO_DIGITAL'`. Ele grava
   `Security:KeyProtectionCertificateThumbprint` no `appsettings.Production.json` e dá ao pool do IIS permissão de
   leitura na chave privada.
3. **Exporte o certificado com a chave privada (.pfx, com senha) e guarde fora do servidor.** Se o servidor for
   perdido, o backup do banco só abre os segredos com esse certificado (sem ele, basta digitar de novo a senha do
   e-mail e os tokens na tela).

As chaves criadas a partir daí ficam protegidas (as antigas são trocadas automaticamente em até 90 dias).
No log do servidor aparece "Chaves de criptografia protegidas pelo certificado ...".

**Backups**: mesmo com o certificado, trate os backups do banco como **confidenciais** (têm dados da empresa e os
segredos criptografados). Guarde em local com acesso restrito.

## Fazer manualmente (sem script)

Só se o script não puder ser usado. Use os mesmos nomes:

1. **Gerenciador do Servidor** → **Gerenciar** → **Adicionar Funções e Recursos** →
   **Servidor Web (IIS)** → em *Serviços de Função* marque **Desenvolvimento de Aplicativos →
   Protocolo WebSocket** e **Inicialização de Aplicativos**.
2. Instale o **Hosting Bundle** (Passo 3).
3. Copie os arquivos do zip para `C:\AtivosTI\server`.
4. **Gerenciador do IIS** → **Pools de Aplicativos** → **Adicionar Pool de Aplicativos...** →
   Nome `AtivosTI`, **Versão do .NET CLR: Sem Código Gerenciado** → OK.
   Depois **Configurações Avançadas...**: **Modo de Inicialização = AlwaysRunning**,
   **Tempo Limite de Ociosidade (minutos) = 0**, **Intervalo de Tempo Regular (minutos) = 0**.
5. **Sites** → **Adicionar Site...** → Nome `AtivosTI`, Pool `AtivosTI`, Caminho físico
   `C:\AtivosTI\server`, porta e nome do host. Em **Configurações Avançadas** do site: **Pré-carregamento habilitado = True**.
6. Na pasta `C:\AtivosTI\server` → **Propriedades** → **Segurança** → **Editar** → **Adicionar** →
   digite `IIS AppPool\AtivosTI` → permissão **Ler e executar**. Na subpasta `logs`, permissão **Modificar**.
7. Crie o `appsettings.Production.json` como no exemplo acima.
8. Libere a porta de entrada no Firewall do Windows.
