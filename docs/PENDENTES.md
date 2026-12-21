# Pendências combinadas com o dono

## Próxima versão (ainda não gerada) — 1.1.18
Feito (falta gerar a versão; dono decide quando):
- **Velocidade dos links** (etapa 1 das fases, leiaute aprovado 2026-12-21): agente lê por SNMP a cada 60 s os contadores da
  porta do roteador/firewall ligada à operadora; cadastro do link ganhou "Ler o tráfego em" + "Porta ligada à operadora"
  (lista de portas lida de hora em hora, rota nova `POST /api/agent/interfaces`); página da filial com barras e gráfico de
  24 h; aviso "Link quase cheio" (>90% por 10 min, normal <75%); TV "Link Vivo cheio · 94%". Migração `VelocidadeLinks`
  (idempotente). **Precisa atualizar servidor E agente** (agente 1.1.18 mede o tráfego).
- **Correção importante:** desde a 1.0 o servidor descartava parte do que o agente manda (serviços de servidores, CPU/memória/
  disco, nobreak, temperatura, modelo/firmware). Ex.: Relatórios → Rede e as barras de recursos podiam ficar vazias na instalação
  real. Corrigido em `AgentEndpoints.Sanitize`.

Próximas fases combinadas com o dono ("siga com essas"); leiaute aprovado em 2026-12-21 (artefato "leiaute", inclusive
o mapa de calor no visual de TV: fundo escuro, números grandes, faixa vermelha para antena cheia, rodízio de andares):
  2. **Antenas Extreme** — dono usa **ExtremeCloud IQ** (API com chave, leitura a cada 5 min): clientes por antena + mapa de
     calor na planta baixa (upload da planta por filial/andar, APs posicionados, verde até 20 / laranja 21–40 / vermelho
     40+, ajustável por antena), na página da filial e na TV, relatório de horário de pico.
  3. **Backup de configuração** — **Fortinet** (FortiGate, API REST com token só leitura) e **switches Extreme** (SSH com
     usuário só leitura, pelo agente): diário, guarda 90 dias, mostra o que mudou.

## Última versão gerada: 1.1.17 (2026-12-21)
Publicação no GitHub: automática (`.github/workflows/release.yml`) ao enviar um `<Version>` novo para o ramo `ativos-ti`; notas em `.github/release-notes/X.Y.Z.md`.
1.1.17 = 1.1.16 +
- **Janela de manutenção** (menu Manutenções): filial ou equipamento; sem aviso/SLA durante o período; selo "Em
  manutenção" no painel/TV; ao terminar, quem continuar fora avisa e abre incidente. Guia 14.
- **Garantias e licenças** (menu novo): nº de série + garantia no equipamento; cadastro de licenças; aviso 60/30/7/0 dias.
- Migração `ManutencaoGarantia` (idempotente). Sem mudança no agente.
- Atualizar o **servidor**; agente opcional. Manual/vídeo ainda mostram a 1.1.16 (refazer quando sair a próxima fase).

## 1.1.16 (2026-12-15)
Material: manual de uso `docs/manual/Ativos-TI-manual.pdf` (29 páginas) e vídeo/PDF de apresentação atualizados para a 1.1.16 (cena Importar planilha); vão como anexo a partir da próxima versão.
1.1.16 = 1.1.15 +
- Agente: endereço e chave agora ficam em `C:\AtivosTI\agent\appsettings.Production.json` (o zip nunca traz esse
  arquivo). Motivo: o dono extraía/copiava o zip por cima de `C:\AtivosTI\agent` e o `appsettings.json` do pacote (com o
  endereço de exemplo e chave vazia) apagava a configuração a cada atualização. install-agent migra sozinho; o
  `appsettings.json` do pacote não tem mais o endereço de exemplo; o agente registra erro claro no log se o endereço ou a
  chave estiverem vazios/de exemplo.
- Atualizar o **agente** (instalador da pasta do zip novo); servidor opcional.

## 1.1.15 (2026-12-15)
1.1.15 = 1.1.14 +
- `install-agent.ps1`: tira aspas/espaços da chave e do endereço digitados no prompt (o dono colou `'nmk_...'` com aspas e
  o agente parou); não aceita o endereço de exemplo `ativosti.empresa.local` (do appsettings padrão do pacote) como
  configuração existente — pergunta o endereço real; avisa se a chave não começa com `nmk_`.
- Atualizar: **agente** (o instalador novo vem no AtivosTI-Agente.zip) e, por consistência, o servidor. Lembrar o dono
  de rodar o install-agent.ps1 da pasta do zip novo, não de C:\AtivosTI\agent.

## 1.1.14 (2026-12-15)
1.1.14 = 1.1.13 +
- **Importar planilha** (pedido do dono: "importar servidores de uma vez através de uma lista"): menu e botão em
  Equipamentos; modelo .xlsx (abas Equipamentos/Exemplo/Tipos, listas Tipo e Sim/Não), aceita .xlsx e .csv, prévia
  com erro por linha, ignora mesmo IP na mesma filial, cria filiais pelo nome (opcional). Guia 04, Opção C.
- Agentes: o aviso "versão antiga" não aponta mais para o GitHub (as releases param na 1.1.3); manda usar o
  `AtivosTI-Agente.zip` do pacote do servidor, no computador do agente, com `-ExecutionPolicy Bypass`.
- Dono atualizou: agente novo **PC-TI-01** (1.1.13) online; "Agente Matriz" (1.1.0) parado em 2026-12-15 — apagar
  depois de conferir que nenhum equipamento ficou fora do alcance do agente novo.
- Atualizar: **servidor** (install-iis.ps1 do pacote novo). Agente/coletor não mudaram de comportamento nesta versão;
  atualizar o agente só tira a etiqueta "Atualizar" da tela de Agentes.

## 1.1.13 (2026-12-14)
1.1.13 = 1.1.12 +
- **Relatórios** (menu novo, admin): Computadores (último logon, reinicialização, atualizações, disco, proteção, última vez
  ligado), Equipamentos, Links (por operadora) e Ocorrências; filtros, Excel/CSV e impressão A4. Leiaute validado pelo dono.
- **Coletor 1.2.0**: último logon, discos (aviso "Disco quase cheio" 90%/85%), proteção (antivírus, firewall, BitLocker) e
  ficha de hardware; página do computador ganhou os painéis Hardware, Discos e Proteção.
- **Relatórios → Rede** (pedido do dono: "antenas e switches sem reiniciar e que precisam de atualização"): agente 1.1.13
  lê por SNMP, de hora em hora, modelo, firmware e tempo ligado; aba Rede com "sem reiniciar 90+ dias", "firmware
  desatualizado" e cadastro de **Versões recomendadas** por modelo. Precisa atualizar o agente também.
- PDF e vídeo de apresentação novos com todas as telas (pedido do dono).
- Atualizar **servidor e agente** (a aba Rede precisa do agente 1.1.13) e copiar a pasta `computadores` nova para o
  compartilhamento da GPO (coletor 1.2.0). Lembrar o dono de trocar a chave `atp_` (apareceu numa conversa).

1.1.12 = 1.1.11 + `instalar-pc.ps1` para logo no início com mensagem clara quando o PowerShell não está como
administrador (antes o coletor falhava com "#requires" e o acesso remoto dizia "serviço não apareceu"); erro de
gravação do log não aparece mais na tela. Testado pelo dono: coletor instalou no servidor SRV-QA-WEB-01.

1.1.11 = 1.1.10 + teste do dono num PC: política de execução da empresa (GPO) bloqueia scripts extraídos de zip baixado
("não está assinado digitalmente", mesmo com -ExecutionPolicy Bypass). Comando de teste da tela agora começa com
`Get-ChildItem | Unblock-File;` e tem botão Copiar comando; instalar-pc.ps1 e install-coletor.ps1 desbloqueiam os
scripts que usam/copiam; guia 13 manda desbloquear o zip antes de extrair.

1.1.10 = 1.1.9 + correções do primeiro uso no servidor do dono:
- `install-meshcentral.ps1`: Node.js 22.23.5 (MeshCentral 1.3.2 exige >= 22.21.1; o servidor tinha 22.12.0 e é
  atualizado por cima) e pasta do Node no PATH (erro "'node' não é reconhecido" ao criar o serviço).
- Menu lateral rola em telas baixas (os últimos itens de Configurações ficavam escondidos) e a página Configurações
  ganhou os atalhos Computadores (GPO), Coletor de atualizações e Acesso remoto.

1.1.9 = 1.1.8 + instalação simplificada pedida pelo dono ("uma forma mais simples e única"):
- Servidor: `install-iis.ps1 -AcessoRemoto` instala o MeshCentral junto (nome = site); depois atualiza sozinho a cada versão.
- PCs: uma chave `atp_` (Configurações → Computadores (GPO)), um script `computadores\instalar-pc.ps1` (coletor + acesso
  remoto) e uma GPO. Chaves antigas `atc_`/`atr_` valem até gerar a nova. Guia 13.

1.1.8 = 1.1.7 + correção do erro 500.30 ao atualizar (servidor do dono, 1.1.2 → 1.1.7): a coluna Tenants.MeshGroupId
já existia sem a migração registrada. As migrações ColetorAtualizacoes/AcessoRemoto agora são "IF NOT EXISTS"
(teste MigrationUpgradeTests) e o install-iis.ps1 mostra o erro do Windows quando o site não sobe.

1.1.7 = tudo da 1.1.6 + correção "atualizei e continua a tela antiga": o servidor manda o navegador sempre conferir a
página principal (index.html no-cache, /assets imutáveis) e o `install-iis.ps1` mostra a versão instalada e avisa em
vermelho quando não copiou nada (rodado de dentro de C:\AtivosTI\server ou sem o pacote). A 1.1.6 foi entregue ao dono
mas não chegou a subir no servidor dele.

Conteúdo acumulado desde a 1.1.5:
- Filiais: total de filiais no fim da lista.
- Equipamentos: colunas **SO** e **Atualizações pendentes** + coletor de atualizações (`deploy/coletor`, guia 11).
- **Acesso remoto** (MeshCentral por trás, AES-256, GPO só em PCs cadastrados): coluna + botão Conectar em Equipamentos,
  Configurações → Acesso remoto, `deploy/remoto`, guia 12.

## A conferir no ambiente do dono (ainda não testado em Windows real)
- Coletor de atualizações: testar em 1–2 PCs antes de ligar a GPO.
- Acesso remoto: `install-iis.ps1 -AcessoRemoto` no servidor Windows (Node.js + serviço) e `instalar-pc.ps1
  -ColetarAgora` em 1–2 PCs antes da GPO. Testado ponta a ponta só no Linux (servidor MeshCentral real + agente Linux).

## Ideias propostas ao dono (para depois)
- Resumo semanal por e-mail (PCs sem reiniciar, segurança pendente, quem mais caiu).
- Alerta de vencimentos (certificados HTTPS, garantia, contratos de link, licenças).
- Registro de alterações (quem mudou o quê).
