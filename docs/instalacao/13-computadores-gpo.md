# 13 · Computadores: SO, atualizações e acesso remoto num passo só

Duas coisas do Ativos TI precisam de um pedacinho instalado em **cada computador Windows**:

- o **coletor** (colunas **SO** e **Atualizações** de Equipamentos — guia 11);
- o **acesso remoto** (botão **Conectar** — guia 12).

Desde a versão **1.1.9** as duas vão juntas: **uma chave**, **um script** (`instalar-pc.ps1`) e **uma GPO**.
No total são 2 passos: ligar o acesso remoto no servidor e criar a GPO.

## Passo 1 · No servidor: ligar o acesso remoto (uma vez)

Rode o instalador de sempre do Ativos TI (guia 02) com a opção **`-AcessoRemoto`**, como administrador, dentro da pasta
onde você extraiu o **AtivosTI-Servidor.zip** (precisa de internet nesse momento, para baixar o Node.js e o MeshCentral):

```powershell
powershell -ExecutionPolicy Bypass -File .\install-iis.ps1 -AcessoRemoto
```

- O nome que os computadores usam para chegar no acesso remoto é o **nome do site** (ex.: `ativosti.suaempresa.com.br`).
  Para usar outro: `-NomeAcessoRemoto srv-ti01.suaempresa.local`. **Precisa ter ponto** (nome completo) ou ser um IP.
- Libera a porta **4430** no firewall do servidor. Os computadores e os técnicos precisam alcançar essa porta.
- Nas próximas atualizações **não precisa** repetir `-AcessoRemoto`: o instalador percebe que o acesso remoto já está
  instalado e atualiza junto.
- Se só quiser SO e atualizações (sem acesso remoto), pule este passo.

As opções avançadas do acesso remoto (certificado, conectar sem ninguém logado, tempo de inatividade) estão no guia 12.

## Passo 2 · Gerar a chave dos computadores

No Ativos TI: **Configurações → Computadores (GPO) → Gerar chave**. Copie a chave (começa com `atp_`) — ela aparece
**uma vez só**. Ela só permite enviar SO/atualizações e instalar o acesso remoto em computador **cadastrado**; não dá
acesso a nenhuma tela.

> Gerar essa chave **substitui** as chaves antigas do coletor (`atc_`) e do acesso remoto (`atr_`). Computadores
> instalados com elas param de enviar até receberem a nova chave — a GPO nova resolve isso no próximo boot.

## Passo 3 · Testar num computador

1. Copie a pasta **computadores** do **AtivosTI-Agente.zip** para o computador.
2. PowerShell **como administrador**, dentro dessa pasta (troque endereço e chave — a tela **Computadores (GPO)** mostra o
   comando pronto, com o endereço certo, e o botão **Copiar comando**). Cole tudo **numa linha só**:

```powershell
Get-ChildItem | Unblock-File; powershell -ExecutionPolicy Bypass -File .\instalar-pc.ps1 -ServerUrl https://ativosti.suaempresa.com.br -Key atp_SUA_CHAVE -ColetarAgora
```

Em alguns minutos o computador mostra **SO** e **Atualizações** em Equipamentos e, se estiver cadastrado e o acesso remoto
estiver ligado, o botão **Conectar**. O que aconteceu fica no log `C:\ProgramData\AtivosTI\instalar-pc.log`.

## Passo 4 · Em todos de uma vez (uma GPO)

1. **Desbloqueie o zip antes de extrair**: botão direito no **AtivosTI-Agente.zip → Propriedades → marque Desbloquear →
   OK**. Sem isso, os arquivos ficam marcados como "baixados da internet" e, se a empresa tiver política de execução de
   scripts por GPO, o Windows não deixa rodar ("não está assinado digitalmente").
   Depois copie a pasta **computadores** para um compartilhamento que os computadores consigam ler — por exemplo
   `\\servidor\AtivosTI\computadores`. Permissão de **leitura** para **Computadores do domínio** (*Domain Computers*).
2. No **Gerenciamento de Política de Grupo**, crie uma GPO e ligue-a à OU dos computadores.
3. Edite: **Configuração do Computador → Políticas → Configurações do Windows → Scripts (Inicialização/Desligamento)
   → Inicialização → aba Scripts → Adicionar**:
   - **Nome do script:** `powershell.exe`
   - **Parâmetros** (copie da tela **Computadores (GPO)**, botão *Copiar parâmetros*):
     `-NoProfile -ExecutionPolicy Bypass -File \\servidor\AtivosTI\computadores\instalar-pc.ps1 -ServerUrl https://ativosti.suaempresa.com.br -Key atp_SUA_CHAVE`
4. Ao **ligar**, cada computador instala (ou atualiza) o coletor e, se estiver cadastrado em Equipamentos, o acesso remoto.
   O script **nunca trava a inicialização**: se algo falhar, ele anota no log e segue.

Se você já tinha as GPOs antigas (pastas `coletor` e `remoto`), pode **desligá-las** depois de criar esta.

Opções do `instalar-pc.ps1`: `-SemColetor` (só acesso remoto), `-SemAcessoRemoto` (só coletor), `-ColetarAgora`.

## Problemas comuns

- **"instalar-pc.ps1 não pode ser carregado... não está assinado digitalmente"**: os arquivos vieram de um zip baixado e a
  política da empresa só aceita script "local". Rode antes, na pasta: `Get-ChildItem | Unblock-File` (o comando da tela já
  faz isso) — ou desbloqueie o zip antes de extrair. Se continuar, rode `Get-ExecutionPolicy -List`: com **AllSigned** a
  empresa só aceita scripts assinados.
- **"-ColetarAgora não é reconhecido"**: o comando foi colado em duas linhas. Use o botão **Copiar comando** e cole numa
  linha só.

## Remover de um computador

PowerShell como administrador, na pasta **computadores**: `desinstalar-pc.ps1` (tira o coletor e o acesso remoto).
