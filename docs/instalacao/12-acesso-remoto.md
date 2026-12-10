# 12 · Acesso remoto (conectar na tela dos computadores)

Com o acesso remoto, o técnico clica em **Conectar** na lista de **Equipamentos** e a tela do computador abre numa aba
nova do navegador — sem instalar nada no computador do técnico.

- **Criptografia AES-256** em toda a conexão (o servidor recusa qualquer cifra mais fraca).
- **Permissão do usuário**: se alguém estiver usando o PC, aparece o aviso *"Fulano quer acessar este computador para
  suporte. Permitir?"*. Sem resposta em 30 s, o acesso é **recusado**.
- **Faixa vermelha** no topo da tela do usuário durante todo o acesso (*"Sua tela está sendo acessada por Fulano"*),
  com botão para encerrar.
- Só **administradores** do Ativos TI veem a coluna e o botão. Cada acesso fica registrado (quem, qual PC, quando, se
  foi aceito ou recusado) em **Configurações → Acesso remoto → Histórico**.
- Só computadores **cadastrados em Equipamentos** recebem o agente — mesmo que a GPO rode em todos.

Por trás, o Ativos TI usa o **MeshCentral** (software livre), instalado no mesmo servidor. O técnico não precisa conhecer
o MeshCentral: tudo começa pelo botão **Conectar**.

## Como funciona

```
Navegador do técnico ──(AES-256, porta 4430)──► Servidor Ativos TI ◄──(AES-256, porta 4430)── PC (agente "Ativos TI - Acesso remoto")
```

O PC é quem **liga para o servidor** (não precisa abrir porta nos computadores). Funciona com o PC em qualquer filial,
desde que ele alcance o servidor na porta **4430**.

## 1. Instalar no servidor (uma vez)

No **mesmo servidor do Ativos TI** (IIS), com o PowerShell **como administrador**, na pasta `remoto` que vem dentro do
**AtivosTI-Servidor.zip**:

```powershell
powershell -ExecutionPolicy Bypass -File .\install-meshcentral.ps1 -NomeServidor ativosti.suaempresa.local
```

- `-NomeServidor`: o nome que os PCs e os técnicos usam para chegar no servidor. **Precisa ter ponto** (nome completo,
  como `srv-ti01.empresa.local`) ou ser o IP — só `SRV-TI01` não serve: os PCs de outras redes não conectariam.
  Sem o parâmetro, o script usa o nome completo do servidor no domínio.
- `-CertificateThumbprint 0123ABCD...` (recomendado): usa o certificado HTTPS do site (o mesmo do guia 02). Sem ele, o
  serviço usa um certificado próprio e o navegador do técnico mostra um **aviso de segurança** na primeira vez
  (clique em *Avançado → Continuar*). O certificado precisa ter a chave **exportável**.
- `-ConectarSemUsuario $false`: por padrão, com **ninguém logado** no PC, conecta sem pedir permissão (útil para PCs
  de balcão ligados à noite). Passe `$false` para nunca conectar sem alguém aceitar — aí PC sem ninguém fica sem acesso.
- `-MinutosInatividade 15`: fecha a sessão do técnico parada há mais de 15 minutos.
- `-Porta 4430`: troque só se essa porta já estiver em uso.

O script instala o Node.js e o MeshCentral em `C:\AtivosTI\remoto`, cria o serviço do Windows
**Ativos TI - Acesso remoto (servidor)**, libera a porta no firewall e liga o acesso remoto no Ativos TI (reinicia o site
sozinho). Rodar de novo = **atualizar** (mantém os computadores já instalados).

Essas duas regras (conectar sem ninguém logado e tempo de inatividade) **só mudam rodando o script de novo**; na tela do
Ativos TI elas aparecem como "definidas na instalação".

## 2. Gerar a chave

No Ativos TI: **Configurações → Acesso remoto → Gerar chave**. Copie a chave (começa com `atr_`) — ela aparece **uma vez
só**. Ela só serve para instalar o agente de acesso remoto; não dá acesso a nenhuma tela.

## 3. Instalar nos computadores

O instalador fica na pasta **remoto** do **AtivosTI-Agente.zip**. Ele **pergunta ao Ativos TI** se o computador está
cadastrado (pelo nome ou pelo IP). Se não estiver, **não instala nada** e só anota no log
`C:\ProgramData\AtivosTI\Remoto\install.log`. Cadastre o PC em Equipamentos e ele instala na próxima vez que ligar.

### Em todos de uma vez (GPO do domínio)

1. Copie a pasta **remoto** para um compartilhamento que os computadores consigam ler — por exemplo
   `\\servidor\AtivosTI\remoto`. Permissão de **leitura** para **Computadores do domínio** (*Domain Computers*).
2. No **Gerenciamento de Política de Grupo**, crie uma GPO e ligue-a à OU dos computadores.
3. Edite: **Configuração do Computador → Políticas → Configurações do Windows → Scripts (Inicialização/Desligamento)
   → Inicialização → aba Scripts → Adicionar**:
   - **Nome do script:** `powershell.exe`
   - **Parâmetros:**
     `-NoProfile -ExecutionPolicy Bypass -File \\servidor\AtivosTI\remoto\install-remoto.ps1 -ServerUrl http://ativosti.suaempresa.local -Key atr_SUA_CHAVE`
4. Ao **ligar**, cada computador cadastrado recebe o serviço **Ativos TI - Acesso remoto**. Em até 1 minuto ele aparece
   como **Online** na coluna **Acesso remoto** de Equipamentos.

A tela **Configurações → Acesso remoto** mostra o comando já com o endereço certo.

### Em um computador só

PowerShell **como administrador**, na pasta `remoto`:

```powershell
powershell -ExecutionPolicy Bypass -File .\install-remoto.ps1 -ServerUrl http://ativosti.suaempresa.local -Key atr_SUA_CHAVE
```

Para remover de um PC: `uninstall-remoto.ps1` (mesma pasta). Para tirar a GPO de uso, basta desligá-la — o agente
continua instalado até rodar o `uninstall-remoto.ps1`.

## 4. Usar

**Equipamentos** → coluna **Acesso remoto**:

| O que aparece | Quer dizer |
|---|---|
| **Conectar** + "Online · usuário" | Pronto. Clique para abrir a tela numa aba nova. |
| "Offline há 2 h" | O agente está instalado, mas o PC está desligado ou sem rede. |
| "Em uso por Fulano" | Outro técnico está conectado agora. |
| "Agente remoto não instalado" | Computador cadastrado, mas o agente ainda não foi instalado (GPO não rodou ou PC não ligou). |
| "—" | Não é computador (impressora, switch...). |
| "Acesso remoto indisponível" | O serviço de acesso remoto do **servidor** não está respondendo (veja Problemas comuns). |

O link do **Conectar** vale **uma vez só e por 1 minuto** — não adianta copiar e mandar para outra pessoa.

### Regras (Configurações → Acesso remoto)

- **Pedir permissão ao usuário logado** (ligado por padrão).
- **Permitir copiar arquivos** (desligado por padrão).
- Faixa vermelha: sempre ligada.

**Histórico**: "Recusado ou não iniciado" = o usuário clicou em Recusar, deixou o aviso passar dos 30 s ou o técnico
fechou a aba antes de conectar.

## Rede e portas

| De → Para | Porta | Para quê |
|---|---|---|
| Computadores → servidor Ativos TI | TCP **4430** | Agente de acesso remoto (o script libera no firewall do servidor) |
| Navegador dos técnicos → servidor | TCP **4430** | Tela remota |
| Computadores → servidor | 80/443 (o endereço do Ativos TI) | Só na instalação (pergunta se está cadastrado e baixa o agente) |

Se houver firewall entre as filiais e o servidor, libere a **4430** de entrada no servidor.

## Problemas comuns

- **Coluna "Acesso remoto" não aparece**: o serviço não foi instalado no servidor (passo 1) ou o usuário não é
  administrador.
- **"Acesso remoto indisponível: o serviço de acesso remoto do servidor não respondeu"**: no servidor, confira o serviço
  **Ativos TI - Acesso remoto (servidor)** em *services.msc* (Iniciar). Os registros do serviço ficam na pasta `daemon` dentro de `C:\AtivosTI\remoto\node_modules\meshcentral`.
- **PC cadastrado mas "Agente remoto não instalado"**: veja `C:\ProgramData\AtivosTI\Remoto\install.log` no PC. "não cadastrado" = o nome
  ou IP do PC não bate com nenhum equipamento; confira o cadastro.
- **Abre a aba mas dá aviso de certificado**: normal sem `-CertificateThumbprint`. Rode o passo 1 de novo com o
  certificado do site.
- **Usuário não vê o aviso de permissão**: o aviso aparece para quem está logado no console do PC. Em sessão de Área de
  Trabalho Remota (RDP) o comportamento pode variar.
