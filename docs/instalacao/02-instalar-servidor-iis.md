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
       -DbPassword 'SENHA_DO_BANCO' `
       -AdminEmail 'ti@empresa.com.br' `
       -AdminPassword 'SenhaInicial!2026' `
       -TenantName 'Nome da Empresa'
   ```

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
| `Demo:Enabled` | `true` cria lojas de exemplo e simula quedas. **Só para demonstração — nunca em produção.** |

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

1. **Backup do banco** antes (veja o [guia do PostgreSQL](../../deploy/postgres/README.md#backup-rápido)).
2. Copie e extraia o novo `AtivosTI-Servidor.zip` (Passo 1).
3. No PowerShell como administrador:

   ```powershell
   cd C:\Temp\AtivosTI-Servidor-novo
   powershell -ExecutionPolicy Bypass -File .\install-iis.ps1
   ```

   O site mostra "em atualização" por alguns segundos, os arquivos são trocados, a configuração é mantida
   e as mudanças no banco são aplicadas automaticamente.

## HTTPS (opcional)

Na rede interna, HTTP funciona. Se a empresa tiver certificado (da CA interna ou comprado):

1. Importe o certificado (.pfx) em **Computador Local → Pessoal**: abra `certlm.msc` →
   **Pessoal** → **Certificados** → botão direito → **Todas as Tarefas** → **Importar...**.
2. Abra o certificado → aba **Detalhes** → **Impressão digital** → copie o valor.
3. Rode o script com `-CertificateThumbprint 'VALOR_COPIADO'` (junto com `-HostName`).
4. Se a configuração já existia, edite `App:PublicUrl` para `https://...` e recicle o pool.
5. Agentes: use `-ServerUrl 'https://...'` (certificado autoassinado: `-IgnoreTlsErrors`).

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
