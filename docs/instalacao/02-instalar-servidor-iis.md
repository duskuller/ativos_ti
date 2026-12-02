# 2. Instalar o servidor Ativos TI no IIS

Tempo estimado: 20 a 30 minutos.

## Antes de começar

- [ ] PostgreSQL instalado e banco `ativosti` criado ([guia](../../deploy/postgres/README.md)). Tenha a **senha do usuário `ativosti`** em mãos.
- [ ] Arquivo **`AtivosTI-Servidor.zip`** (gerado pelo `deploy\publish.ps1`).
- [ ] Você está logado no servidor com um usuário **Administrador**.
- [ ] Escolheu o **endereço** do Ativos TI (veja abaixo).

### Qual endereço usar?

**Opção recomendada — um nome**, por exemplo `ativosti.empresa.local`:

1. Peça ao responsável pelo DNS (ou faça no **Gerenciador DNS** do controlador de domínio):
   *Zona da empresa* → botão direito → **Novo Host (A ou AAAA)...** → Nome: `ativosti` → IP: o IP deste servidor.
2. Teste num computador: `ping ativosti.empresa.local` deve responder com o IP do servidor.

**Opção simples — sem nome**: use o nome do servidor e uma porta, por exemplo
`http://SRV-TI01:8080`. Funciona igual, só é menos bonito.

## Passo 1 — Copiar e desbloquear o pacote

1. Copie o `AtivosTI-Servidor.zip` para o servidor, por exemplo em `C:\Temp`.
2. Clique com o botão direito no arquivo → **Propriedades** → marque **Desbloquear** (se aparecer) → **OK**.
3. Botão direito → **Extrair Tudo...** → extraia para `C:\Temp\AtivosTI-Servidor`.

## Passo 2 — Rodar o script pela primeira vez (instala o IIS)

1. Menu Iniciar → digite **PowerShell** → botão direito em **Windows PowerShell** → **Executar como administrador**.
2. Rode (troque os valores entre aspas):

   ```powershell
   cd C:\Temp\AtivosTI-Servidor
   powershell -ExecutionPolicy Bypass -File .\install-iis.ps1 `
       -HostName ativosti.empresa.local `
       -DbPassword 'SENHA_DO_BANCO' `
       -AdminEmail 'ti@empresa.com.br' `
       -AdminPassword 'UmaSenhaForte!2026' `
       -TenantName 'Nome da Empresa'
   ```

   - Sem nome DNS? Troque `-HostName ativosti.empresa.local` por `-Port 8080`.
   - Quer usar a porta 80 **sem** nome? Acrescente `-StopDefaultWebSite` (para o site padrão do IIS, que usa a porta 80).

3. Na primeira vez o script instala os recursos do IIS e, provavelmente, para com a mensagem
   **"Instale o Hosting Bundle do ASP.NET Core 10"**. É normal — siga o Passo 3.

## Passo 3 — Instalar o ASP.NET Core 10 Hosting Bundle

1. Abra <https://dotnet.microsoft.com/download/dotnet/10.0>.
2. Na coluna **ASP.NET Core Runtime**, na linha **Windows**, clique em **Hosting Bundle**.
3. Execute o instalador baixado → **Instalar** → **Fechar**.

> Instale o Hosting Bundle **depois** do IIS. Se ele foi instalado antes, execute o instalador
> de novo e escolha **Reparar**.

## Passo 4 — Rodar o script de novo

Repita **exatamente o mesmo comando** do Passo 2. Agora ele vai:

- [ ] copiar os arquivos para `C:\AtivosTI\server`;
- [ ] criar o pool de aplicativos **AtivosTI** (Sem Código Gerenciado, sempre ligado);
- [ ] criar o site **AtivosTI** com o endereço escolhido;
- [ ] gravar a configuração em `C:\AtivosTI\server\appsettings.Production.json`;
- [ ] liberar a porta no Firewall do Windows;
- [ ] testar o endereço `/healthz`.

No final deve aparecer em verde **"Ativos TI instalado e respondendo!"**.

> O primeiro início demora um pouco mais: o Ativos TI cria as tabelas no banco sozinho.

## Passo 5 — Testar

1. Num computador da rede, abra o navegador em `http://ativosti.empresa.local` (ou o endereço escolhido).
2. Entre com o e-mail e a senha de administrador que você colocou no comando.

Deu erro? Veja [Solução de problemas](07-solucao-de-problemas.md).

Próximo passo: [Instalar o agente](03-instalar-agente.md).

---

## O arquivo de configuração

Fica em `C:\AtivosTI\server\appsettings.Production.json`. Exemplo:

```json
{
  "ConnectionStrings": {
    "Default": "Host=localhost;Port=5432;Database=ativosti;Username=ativosti;Password=SENHA_DO_BANCO"
  },
  "Admin": { "Email": "ti@empresa.com.br", "Password": "UmaSenhaForte!2026", "TenantName": "Nome da Empresa" },
  "App": { "PublicUrl": "http://ativosti.empresa.local" },
  "Smtp": { "Host": "", "Port": 587, "User": "", "Password": "", "From": "", "UseStartTls": true },
  "Demo": { "Enabled": false }
}
```

| Item | Para que serve |
|---|---|
| `ConnectionStrings:Default` | Como chegar ao banco PostgreSQL. |
| `Admin` | Primeiro administrador e nome da empresa. **Só é usado se o banco ainda não tiver nenhum usuário** (primeiro início). Mudar aqui depois não altera a senha de quem já existe. |
| `App:PublicUrl` | Endereço que as pessoas digitam. É usado para montar o link da TV e os links dos avisos. |
| `Smtp` | Servidor de e-mail para os avisos ([guia](05-avisos-email-teams.md)). |
| `Demo:Enabled` | `true` cria filiais de exemplo do Nordeste e simula quedas. **Só para demonstração** — nunca em produção. |

**Depois de editar o arquivo** (use o Bloco de Notas como Administrador), reinicie o site:
**Gerenciador do IIS** → **Pools de Aplicativos** → **Ativos TI** → **Reciclar...** (painel da direita).

O script **não sobrescreve** esse arquivo quando você roda de novo.

## Atualizar para uma versão nova

1. Copie e extraia o novo `AtivosTI-Servidor.zip` (Passo 1).
2. No PowerShell como administrador:

   ```powershell
   cd C:\Temp\AtivosTI-Servidor-novo
   powershell -ExecutionPolicy Bypass -File .\install-iis.ps1
   ```

   O site mostra "em atualização" por alguns segundos, os arquivos são trocados, a configuração
   é mantida e as mudanças no banco são aplicadas automaticamente.

> Faça um backup do banco antes de atualizar (veja o [guia do PostgreSQL](../../deploy/postgres/README.md#backup-rápido)).

## HTTPS (opcional)

Na rede interna, HTTP funciona bem. Se a empresa tiver certificado (da CA interna ou comprado):

1. Importe o certificado (.pfx) em **Computador Local → Pessoal**: abra `certlm.msc` →
   **Pessoal** → **Certificados** → botão direito → **Todas as Tarefas** → **Importar...**.
2. Abra o certificado → aba **Detalhes** → **Impressão digital** → copie o valor.
3. Rode o script com `-CertificateThumbprint 'VALOR_COPIADO'` (junto com `-HostName`).
4. Se a configuração já existia, edite `App:PublicUrl` para `https://...` e recicle o pool.

## Fazer manualmente (sem script)

Só se o script não puder ser usado. Use os mesmos nomes:

1. **Gerenciador do Servidor** → **Gerenciar** → **Adicionar Funções e Recursos** →
   **Servidor Web (IIS)** → em *Serviços de Função* marque **Desenvolvimento de Aplicativos →
   Protocolo WebSocket** e **Inicialização de Aplicativos**.
2. Instale o **Hosting Bundle** (Passo 3).
3. Copie os arquivos do zip para `C:\AtivosTI\server`.
4. **Gerenciador do IIS** → **Pools de Aplicativos** → **Adicionar Pool de Aplicativos...** →
   Nome `Ativos TI`, **Versão do .NET CLR: Sem Código Gerenciado** → OK.
   Depois **Configurações Avançadas...**: **Modo de Inicialização = AlwaysRunning**,
   **Tempo Limite de Ociosidade (minutos) = 0**.
5. **Sites** → **Adicionar Site...** → Nome `Ativos TI`, Pool `Ativos TI`, Caminho físico
   `C:\AtivosTI\server`, porta e nome do host.
6. Na pasta `C:\AtivosTI\server` → **Propriedades** → **Segurança** → **Editar** → **Adicionar** →
   digite `IIS AppPool\Ativos TI` → permissão **Ler e executar**.
7. Crie o `appsettings.Production.json` como no exemplo acima.
