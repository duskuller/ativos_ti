# 11 · Coletor de atualizações (SO e atualizações pendentes dos PCs)

O **coletor** é um pequeno script instalado em cada computador Windows. Uma vez por dia ele olha a própria máquina e
manda para o Ativos TI:

- a **versão do Windows** (ex.: *Windows 11 Pro 23H2*, build) — coluna **SO** em **Equipamentos**;
- as **atualizações pendentes** do Windows Update: segurança, críticas, **drivers**, **Office** e outras — coluna **Atualizações**;
- os **programas desatualizados** (Chrome, 7-Zip, Adobe Reader...), quando o Windows tem o **winget**;
- se o computador está **esperando reiniciar** para terminar uma atualização.

Clicando no número de pendentes, abre a página com a lista completa daquele computador (dá para exportar em Excel/CSV).

> O coletor **não instala nada** no computador do usuário e não atualiza nada: ele só **lê** e envia. Roda com prioridade
> baixa, entre 12h e 14h (cada PC num horário diferente) e 15 minutos depois de ligar.

## 1. Gerar a chave do coletor

No Ativos TI: **Configurações → Coletor de atualizações → Gerar chave**. Copie a chave (começa com `atc_`) — ela aparece
**uma vez só**. É uma chave diferente da chave do agente e só serve para enviar SO e atualizações.

Se trocar a chave depois, os PCs com a chave antiga param de enviar até você reinstalar o coletor neles.

## 2. Instalar em um computador

1. Copie a pasta **coletor** que vem dentro do **AtivosTI-Agente.zip** para o computador.
2. Abra o **PowerShell como administrador** dentro dessa pasta e rode (troque o endereço e a chave):

```powershell
powershell -ExecutionPolicy Bypass -File .\install-coletor.ps1 -ServerUrl http://ativosti.suaempresa.local -Key atc_SUA_CHAVE -ColetarAgora
```

`-ColetarAgora` já faz a primeira coleta (leva de 1 a 5 minutos). Depois disso o computador aparece em **Equipamentos**
(colunas SO e Atualizações) ou, se ainda não estiver cadastrado, em **Configurações → Coletor de atualizações →
Computadores sem cadastro** (botão **Cadastrar** já preenche nome e IP).

O instalador copia os arquivos para `C:\ProgramData\AtivosTI\Coletor` e cria a tarefa agendada **Ativos TI - Coletor**
(pasta *AtivosTI* do Agendador de Tarefas). Rodar de novo **atualiza** e mantém o endereço e a chave.

## 3. Instalar em todos de uma vez (GPO do domínio)

1. Copie a pasta **coletor** para um compartilhamento que os computadores consigam ler — por exemplo
   `\\servidor\AtivosTI\coletor`. Dê permissão de **leitura** para **Computadores do domínio** (*Domain Computers*).
2. Abra o **Gerenciamento de Política de Grupo**, crie uma GPO e ligue-a à OU dos computadores.
3. Edite a GPO: **Configuração do Computador → Políticas → Configurações do Windows → Scripts (Inicialização/Desligamento)
   → Inicialização → aba Scripts → Adicionar**:
   - **Nome do script:** `powershell.exe`
   - **Parâmetros:**
     `-NoProfile -ExecutionPolicy Bypass -File \\servidor\AtivosTI\coletor\install-coletor.ps1 -ServerUrl http://ativosti.suaempresa.local -Key atc_SUA_CHAVE`
4. Na próxima vez que cada computador **ligar**, o coletor é instalado (ou atualizado) e a máquina aparece no Ativos TI em
   cerca de 15 minutos.

> Não guarde a chave em lugares públicos. Ela só permite **enviar** dados de atualizações para a sua empresa no Ativos TI;
> se vazar, gere outra em **Trocar chave** e atualize a GPO.

## Rede

Os computadores precisam abrir o endereço do Ativos TI (o mesmo do navegador). Para listar as atualizações, cada PC também
precisa falar com o **Windows Update** da Microsoft na internet. O instalador liga o **Microsoft Update** no Windows (opção
"Receber atualizações de outros produtos Microsoft"), para que as atualizações do Office também apareçam.

## Office e programas

- **Office 365 / Microsoft 365 ("Clique para Executar")** se atualiza sozinho e normalmente **não** aparece no Windows Update.
  A página do computador mostra a versão e o canal instalados, para você comparar.
- **Programas** dependem do **winget** (vem com o Windows 10 recente e o Windows 11, como *Instalador de Aplicativo*).
  Sem ele, a seção mostra "Não verificado" — o resto funciona normalmente.

## Como ler a coluna Atualizações

| Mostra | Significa |
|---|---|
| **Em dia** (verde) | Coleta recente e nada pendente. |
| **Em dia · reiniciar** (amarelo) | Nada pendente, mas falta reiniciar para concluir uma atualização. |
| **N pendentes** (amarelo) | Há atualizações ou programas para atualizar. |
| **N pendentes** (vermelho) | Pelo menos uma é de **segurança**. |
| **Verificar** (amarelo) | Parte da coleta falhou (veja os avisos na página do computador). |
| **(antigo)** / **Sem dados recentes** (cinza) | O computador não envia há mais de 3 dias (desligado, sem rede ou coletor removido). |
| **—** | O computador nunca enviou (coletor não instalado). |

As **definições do antivírus** (Defender) aparecem na página, mas não entram na contagem: o Windows instala sozinho.

## Problemas comuns

- **O computador não aparece:** veja o arquivo `C:\ProgramData\AtivosTI\Coletor\coletor.log` nele. Mensagens comuns:
  - *FALHA: ... (401) ...* → chave errada ou trocada; reinstale com a chave nova.
  - *FALHA: ...* com erro de conexão → o PC não abre o endereço do Ativos TI (firewall, DNS, endereço errado).
  - *ERRO Windows Update: ...* → o PC não conseguiu falar com o Windows Update; o resto da coleta é enviado assim mesmo.
- **Para coletar agora:** no Agendador de Tarefas, pasta *AtivosTI*, botão direito em **Ativos TI - Coletor → Executar**.
- **Aparece em "Computadores sem cadastro" mas o equipamento existe:** o IP ou o nome cadastrado não bate com o do
  computador. Ajuste o cadastro (o nome do equipamento igual ao nome do computador resolve, mesmo com DHCP).

## Remover

PowerShell como administrador na pasta do coletor:

```powershell
powershell -ExecutionPolicy Bypass -File .\uninstall-coletor.ps1
```

(Na GPO, retire o script de inicialização antes, senão ele reinstala.)
