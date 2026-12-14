# 11 · Coletor de atualizações (SO e atualizações pendentes dos PCs)

O **coletor** é um pequeno script instalado em cada computador Windows. Uma vez por dia ele olha a própria máquina e
manda para o Ativos TI:

- a **versão do Windows** (ex.: *Windows 11 Pro 23H2*, build) — coluna **SO** em **Equipamentos**;
- as **atualizações pendentes** do Windows Update: segurança, críticas, **drivers**, **Office** e outras — coluna **Atualizações**;
- os **programas desatualizados** (Chrome, 7-Zip, Adobe Reader...), quando o Windows tem o **winget**;
- se o computador está **esperando reiniciar** para terminar uma atualização;
- o **último logon** (quem usou o computador por último);
- o **espaço dos discos** — com 90% ou mais usado, o Ativos TI manda um aviso **"Disco quase cheio"** (nível *Atenção*);
- a **proteção**: antivírus ligado e com vacinas em dia, firewall ligado e BitLocker;
- a **ficha de hardware**: fabricante, modelo, nº de série, processador, memória e data de instalação do Windows.

Disco, proteção e hardware vêm no coletor **1.2.0** (Ativos TI 1.1.13). Para os PCs receberem, copie os arquivos novos da
pasta `computadores` do zip do agente para a pasta compartilhada da GPO: cada PC se atualiza sozinho ao ligar.

Clicando no número de pendentes, abre a página com a lista completa daquele computador (dá para exportar em Excel/CSV).

> O coletor **não instala nada** no computador do usuário e não atualiza nada: ele só **lê** e envia. Roda com prioridade
> baixa, entre 12h e 14h (cada PC num horário diferente) e 15 minutos depois de ligar.

## Instalar nos computadores

Desde a versão **1.1.9** o coletor é instalado junto com o acesso remoto, com **uma chave** (`atp_`) e **uma GPO**:
siga o guia **13 · Computadores** (tela **Configurações → Computadores (GPO)**).

Depois da primeira coleta (até 15 minutos após ligar, ou na hora com `-ColetarAgora`) o computador aparece em
**Equipamentos** (colunas SO e Atualizações) ou, se ainda não estiver cadastrado, em **Configurações → Coletor de
atualizações → Computadores sem cadastro** (botão **Cadastrar** já preenche nome e IP).

O coletor fica em `C:\ProgramData\AtivosTI\Coletor`, com a tarefa agendada **Ativos TI - Coletor** (pasta *AtivosTI* do
Agendador de Tarefas). Instalações antigas com a pasta **coletor** e a chave `atc_` continuam funcionando até você gerar
a chave nova em Computadores (GPO).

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

## Disco, proteção e hardware

Aparecem na página do computador (clique no número de pendentes) e em **Relatórios → Computadores**, que tem os filtros
**Disco quase cheio** e **Proteção com problema**.

- **Disco quase cheio**: o aviso sai uma vez quando o disco passa de 90% e outra quando volta para menos de 85%
  ("Disco normalizado"). Para receber, marque o nível **Atenção** no canal em **Avisos**.
- **Proteção com problema**: antivírus desligado, proteção em tempo real desligada, vacinas com mais de 3 dias ou
  firewall desligado. Com outro antivírus (não o Defender) o Windows informa o nome e se ele está ligado e atualizado.
- **BitLocker** aparece à parte (nem toda empresa usa). Em Windows Home ou servidores sem o recurso fica *Não informado*.

## Problemas comuns

- **O computador não aparece:** veja o arquivo `C:\ProgramData\AtivosTI\Coletor\coletor.log` nele. Mensagens comuns:
  - *FALHA: ... (401) ...* → chave errada ou trocada; rode o `instalar-pc.ps1` com a chave nova (ou espere a GPO).
  - O log geral da instalação fica em `C:\ProgramData\AtivosTI\instalar-pc.log`.
  - *FALHA: ...* com erro de conexão → o PC não abre o endereço do Ativos TI (firewall, DNS, endereço errado).
  - *ERRO Windows Update: ...* → o PC não conseguiu falar com o Windows Update; o resto da coleta é enviado assim mesmo.
- **Para coletar agora:** no Agendador de Tarefas, pasta *AtivosTI*, botão direito em **Ativos TI - Coletor → Executar**.
- **Aparece em "Computadores sem cadastro" mas o equipamento existe:** o IP ou o nome cadastrado não bate com o do
  computador. Ajuste o cadastro (o nome do equipamento igual ao nome do computador resolve, mesmo com DHCP).

## Remover

PowerShell como administrador na pasta **computadores**: `desinstalar-pc.ps1` (tira coletor e acesso remoto). Só o
coletor:

```powershell
powershell -ExecutionPolicy Bypass -File .\uninstall-coletor.ps1
```

(Na GPO, retire o script de inicialização antes, senão ele reinstala.)
