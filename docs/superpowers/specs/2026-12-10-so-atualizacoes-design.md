# SO e atualizações pendentes dos computadores — desenho

Data: 2026-12-10 · Status: **proposto (aguardando aprovação do dono)**

## Por quê

O dono quer ver, na tela **Equipamentos**, a versão do sistema operacional de cada computador e quantas atualizações
estão pendentes, com um link para a lista completa (Windows, Office, drivers, programas). Isso mostra para a TI quais
máquinas estão desatualizadas sem precisar abrir cada uma.

## Objetivos

- Coluna **SO** em Equipamentos (ex.: "Windows 11 Pro 23H2", build na dica).
- Coluna **Atualizações** em Equipamentos: "12 pendentes" (link), "Em dia", ou "—" (sem coletor).
  Vermelho quando há atualização de **segurança/crítica**; aviso quando os dados têm mais de 3 dias.
- Página **Atualizações do equipamento** (`/cadastro/equipamentos/:id/atualizacoes`): SO, última coleta, "reinício
  pendente", lista agrupada por tipo (Segurança, Crítica, Drivers, Office/Microsoft, Recursos/versão, Definições,
  Outras) com título, KB, tamanho, data; seção **Programas** (winget) com versão atual → disponível.
- Exportar de Equipamentos passa a incluir as colunas SO e Atualizações pendentes.

## Não-objetivos (agora)

- Instalar atualizações à distância (só mostra).
- Histórico das coletas (guarda só a última).
- Alertas por e-mail/Teams sobre atualizações.
- Linux/macOS (o coletor é para Windows).

## Anti-objetivos (o que tornaria isto um fracasso)

- Mostrar "Em dia" quando na verdade a coleta falhou ou está velha (mesma regra do "verde enganoso").
- Coletor pesado que atrapalhe o usuário da máquina.
- A chave espalhada nos PCs permitir mexer no monitoramento.

## Abordagens consideradas

1. **Coletor em cada PC (escolhida pelo dono).** Script PowerShell que roda como tarefa agendada (SYSTEM) e envia SO +
   atualizações ao servidor. Instalação em massa por GPO. Confiável e completo.
2. Consulta remota pelo agente (WinRM + conta admin do domínio): nada nos PCs, mas o Windows bloqueia a busca de
   atualizações feita à distância (E_ACCESSDENIED) — lista incompleta. Descartada.
3. Ler do WSUS/Intune: a empresa não usa nenhum dos dois. Descartada.

## Como funciona

### Coletor (`deploy/coletor/`)

- `coletor-atualizacoes.ps1` (Windows PowerShell 5.1, sem módulos extras), roda como **SYSTEM**:
  - SO: `Win32_OperatingSystem` (Caption, Version, BuildNumber, OSArchitecture, LastBootUpTime) + `DisplayVersion`
    (23H2) do registro; nome da máquina, domínio e IPv4 das placas ativas.
  - Windows Update: `Microsoft.Update.Session` → busca `IsInstalled=0 and IsHidden=0` (inclui **drivers**). Categoria
    pelo `Categories`/`MsrcSeverity`/`Type`. Reinício pendente pelas chaves de registro conhecidas.
  - **Office**: o instalador do coletor registra o serviço **Microsoft Update** (escopo "outros produtos Microsoft"),
    assim atualizações do Office MSI aparecem na busca. Office 365 "Clique para Executar" se atualiza sozinho: o coletor
    informa versão e canal instalados (sem afirmar "pendente").
  - **Programas**: `winget upgrade` (resolvendo o `winget.exe` em WindowsApps, pois roda como SYSTEM). Se o winget não
    existir/falhar, a seção diz "não disponível nesta máquina" — nunca "nenhum programa desatualizado".
  - Envia `POST /api/inventory/report` com cabeçalho `X-Collector-Key`. Falhas parciais vão no campo `errors`.
- `install-coletor.ps1 -ServerUrl ... -Key ...`: copia para `C:\ProgramData\AtivosTI\Coletor`, grava a chave num
  arquivo com ACL só SYSTEM/Administradores, registra a tarefa **"Ativos TI - Coletor"**: diária em horário sorteado entre
  12h e 14h + 15 min depois de ligar; prioridade baixa; tempo máximo 30 min. Reexecutar = atualizar.
  `uninstall-coletor.ps1` remove.
- Guia de GPO (pt-BR) em `docs/instalacao/11-coletor-atualizacoes.md`.
- Vai no `AtivosTI-Agente.zip`, pasta `coletor/`.

### Servidor

- **Chave do coletor** por empresa (separada da chave do agente): `Tenant.CollectorKeyHash` (hash, como a do agente).
  Gerada/trocada em **Configurações → Coletor de atualizações** (mostrada uma vez). Só serve para
  `POST /api/inventory/report` — não envia status, não lê configuração.
- Entidade `MachineInventory` (com `TenantId` + filtro global): `DeviceId?`, `Hostname`, `Domain`, `Ips[]`,
  `OsCaption`, `OsVersion`, `OsBuild`, `OsDisplayVersion`, `OsArchitecture`, `LastBootAt`, `RebootPending`,
  `CollectedAt`, `CollectorVersion`, `UpdatesJson` (jsonb: lista de atualizações e programas), `Errors`, contagens
  prontas (`PendingCount`, `SecurityCount`). Uma linha por máquina (chave: tenant + hostname); cada envio substitui.
- **Vínculo com o equipamento**: a cada envio procura um equipamento da empresa cujo endereço seja um dos IPs enviados;
  senão, cujo nome/endereço seja o hostname (sem diferenciar maiúsculas, com ou sem o domínio). Não achou: fica
  "sem cadastro".
- Limites: corpo até 512 KB, até 2.000 itens; rate limit por chave. Textos cortados em tamanhos máximos.
- `GET /api/devices` ganha campos opcionais `os` e `updates` (resumo). `GET /api/devices/{id}/inventory` → detalhe.
  `GET /api/inventory/unlinked` → máquinas sem cadastro (lista em Configurações → Coletor, com botão "Cadastrar").
- Regras puras (resumo/categoria/"dados velhos" > 3 dias) em `NetMap.Shared`, com testes.

### Web

- Equipamentos: colunas **SO** e **Atualizações** (link para a página). Sem coletor: "—" com dica "coletor não
  instalado". Dados velhos: texto com "há N dias".
- Página de atualizações do equipamento (descrita nos objetivos).
- Configurações → **Coletor de atualizações**: gerar/trocar chave, endereço do servidor para o script, link para o guia,
  quantas máquinas enviaram nas últimas 24 h, lista "sem cadastro".

## Restrições

- Não muda o protocolo do agente (rota nova, chave nova).
- Multi-tenant: tudo por `TenantId`; testes de isolamento para a rota nova.
- Textos em pt-BR; JSON camelCase via `JsonDefaults`.
- Atualizar `docs/api-contract.md`, guia 04 (Equipamentos) e o novo guia 11.

## Escolhas que deixei a cargo de quem implementa

- Mapeamento exato de categorias do Windows Update para os grupos da tela.
- Formato de texto do `winget upgrade` (parse tolerante; testes com saídas reais de exemplo).
- Detalhes visuais da página (seguir o estilo das telas existentes).

## Minhas decisões (para o dono conferir)

- Registrar o **Microsoft Update** nos PCs (necessário para ver Office/outros produtos Microsoft).
- Coleta **1x por dia** (12h–14h) + ao ligar; dado com mais de **3 dias** aparece como velho.
- Chave do coletor **separada** da do agente.
- Máquina que envia dados sem estar cadastrada **não** vira equipamento sozinha: aparece numa lista para você cadastrar.
