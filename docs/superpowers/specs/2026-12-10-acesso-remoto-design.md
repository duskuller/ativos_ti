# Acesso remoto aos computadores (MeshCentral por trás) — desenho

Data: 2026-12-10 · Status: **aprovado (implementado)** — plano `docs/superpowers/plans/2026-12-10-acesso-remoto.md`
Layout aprovado pelo dono: 4 telas (Equipamentos com coluna "Acesso remoto", sessão no navegador, aviso na tela do
usuário, Configurações → Acesso remoto). Regras da tela 4 aprovadas ("estão sim").

## Por quê

O TI quer, a partir da lista de **Equipamentos**, clicar em **Conectar** e ver/controlar a tela de um computador da
empresa para dar suporte. Hoje precisa de outro programa e procurar o PC lá. O agente de acesso deve ir para **todos os
computadores cadastrados** via **GPO**, e a conexão deve usar **criptografia AES-256**.

## Metas

- Coluna **Acesso remoto** em Equipamentos: `Conectar` (online), `Offline há X`, `Em uso por <técnico>`,
  `Agente remoto não instalado`, `—` (não-computador).
- `Conectar` abre a sessão **numa nova aba do navegador**; nada instalado no PC do técnico.
- Instalação por **GPO** que **só instala em PCs cadastrados** no Ativos TI.
- Regras (Configurações → Acesso remoto): pedir permissão ao usuário logado; conectar direto se ninguém logado; **faixa
  vermelha sempre** durante o acesso; enviar/baixar arquivos **desligado por padrão**; encerrar sessão parada (15/30/60 min).
- **Histórico de acessos**: quando, técnico, computador, usuário do PC, duração, resultado (permitido/recusado/ativa).
- Transporte só com **TLS 1.2/1.3 e cifras AES-256-GCM** entre navegador ⇄ servidor de acesso ⇄ agente.

## Não-metas (agora)

- Construir nosso próprio motor de tela remota (opção B descartada: meses e risco de segurança).
- Mac/Linux nos PCs (o MeshCentral suporta; fica para depois).
- Perfil "Técnico" separado: **só Administradores** podem conectar (hoje só existem `Admin` e `Viewer`; o seletor
  "Quem pode conectar" do layout fica fixo em "Somente administradores" até existir esse perfil).
- Gravação em vídeo das sessões (o MeshCentral tem; pode virar opção depois).
- VPS/SaaS nesta fase: o desenho já prevê, mas a entrega é para o IIS (servidor Windows da empresa).

## Anti-metas (seria um fracasso mesmo "funcionando")

- Acesso escondido: a faixa vermelha não pode ser desligada.
- Técnico precisar abrir a tela do MeshCentral ou ter login lá.
- Agente instalado em PC que não está cadastrado.
- Prometer "AES-256 ponta a ponta": o servidor de acesso **decifra e recifra** (relay). A tela diz "Criptografado
  AES-256-GCM" (verdade em cada trecho) — não dizer "ponta a ponta".
- Monitoramento (ping) dentro do IIS: continua proibido; o MeshCentral é um serviço Windows separado.

## Abordagens consideradas

| | Como | Troca | Decisão |
|---|---|---|---|
| **A** | MeshCentral (Apache-2.0, v1.3.2) como serviço por trás; o Ativos TI faz toda a tela | Semanas; mais um serviço no servidor | **Escolhida pelo dono** |
| B | Agente próprio do zero (.NET) | Meses; risco alto de falha de segurança | Descartada |
| C | RDP do Windows (.rdp) | Rápido, mas só na rede/VPN, sem navegador, derruba o usuário | Descartada |

## Como funciona (decidido)

```
Navegador do técnico ──TLS AES-256-GCM──► MeshCentral (serviço Windows, porta 4430) ◄──TLS──  Agente "Ativos TI - Acesso remoto" (PC)
        │                                          ▲
        └── Ativos TI (IIS) ── API de controle ────┘  (cria usuários/grupos, gera login, lê estado e eventos)
```

### Servidor de acesso (MeshCentral)
- Instalado pelo nosso script `deploy/remoto/install-meshcentral.ps1` (novo): Node.js LTS (instalador oficial MSI,
  versão fixa), `npm install meshcentral@1.3.2` em `C:\AtivosTI\remoto`, `config.json` gerado, serviço Windows
  **"Ativos TI - Acesso remoto (servidor)"**, regra de firewall da porta (padrão **4430**). Nada do MeshCentral vai para
  o repositório (só baixado na instalação). Versão fixada; atualizar = rodar de novo com versão nova.
- `config.json` gerado (chaves confirmadas no pacote 1.3.2):
  - `settings.port` 4430, `settings.redirPort` 0, `settings.tlsCiphers` = só AES-256-GCM
    (`TLS_AES_256_GCM_SHA384:ECDHE-ECDSA-AES256-GCM-SHA384:ECDHE-RSA-AES256-GCM-SHA384`),
    `settings.allowLoginToken` true, `settings.loginCookieEncryptionKey` (80 bytes hex, gerado no install),
    `settings.allowFraming` false, `settings.webRTC` false (todo tráfego passa pelo relay TLS — garante AES-256).
  - `domains[""]`: `agentCustomization` (displayName "Ativos TI - Acesso remoto", companyName, serviceName
    `AtivosTIRemoto`), `userConsentFlags` conforme regras, `desktopPrivacyBarText` "Sua tela está sendo acessada por {0}",
    `userSessionIdleTimeout` conforme regra, `newAccounts` false, login local desabilitado para humanos (só token).
  - Certificado: o mesmo do site IIS (`-CertificateThumbprint`), exportado para a pasta de dados do MeshCentral; sem
    certificado, o MeshCentral gera um próprio (navegador mostra aviso — documentar).
- Cada **empresa (tenant)** = um **grupo de dispositivos** no MeshCentral; o vínculo fica salvo no Ativos TI.

### Integração no Ativos TI (servidor .NET)
- Config (novo, `appsettings`): `Remote:Enabled`, `Remote:MeshUrl` (ex.: `https://servidor:4430`),
  `Remote:LoginKeyHex` (o `loginCookieEncryptionKey`; segredo — protegido com o mesmo esquema dos segredos), escrito
  pelo install script. Sem `Remote:Enabled`, a coluna e o menu não aparecem.
- `MeshClient` (serviço): fala com o MeshCentral pelo WebSocket de controle (`/control.ashx`), autenticado com token
  de login gerado pelo próprio Ativos TI (AES-256-GCM com a chave, mesmo formato do `encodeCookie` do MeshCentral:
  iv 12 bytes + tag 16 + dados, base64 com `+→@` e `/→$`). Comandos usados: criar grupo, criar/atualizar usuário,
  dar direitos no grupo (sem direito de arquivos se a regra estiver desligada), listar nós e estado, ler eventos de sessão.
- **Usuário espelho**: cada admin do Ativos TI que clicar em Conectar ganha (na hora) um usuário no MeshCentral com o
  nome real dele — é esse nome que aparece no aviso e na faixa vermelha. Senha aleatória nunca usada.
- **Conectar**: `POST /api/remote/devices/{id}/session` → confere permissão e estado → registra no histórico → devolve
  URL `MeshUrl/?login=<token curto, 60 s>&gotonode=<nodeId>&viewmode=11&hide=...` → o navegador abre em nova aba.
  (Tela de sessão = a do MeshCentral com menus escondidos; barra superior do layout é a do próprio MeshCentral
  reduzida. Ajuste fino visual fica para o builder.)
- **Estado** (`RemoteStatusPoller`, serviço de fundo do servidor — só fala com o MeshCentral, não pinga PCs): a cada
  30 s lê nós/estado/usuário logado/sessões ativas e atualiza a tabela `RemoteNode`. Vínculo nó → equipamento: mesmo
  algoritmo do coletor (IP, depois hostname, depois nome) — reusar `InventoryService.Match`.
- **Histórico** (`RemoteSession`): criado no Conectar; completado pelos eventos do MeshCentral (aceito/recusado/fim).
- Entidades novas com `TenantId` + filtro global: `RemoteNode`, `RemoteSession`, `RemoteSettings` (as regras).

### Instalação nos PCs (GPO)
- `deploy/remoto/install-remoto.ps1` (no zip do agente, pasta `remoto/`), parâmetros `-ServerUrl` (Ativos TI) e `-Key`
  (chave `atr_`, gerada em Configurações → Acesso remoto, igual à do coletor).
- Passos: pergunta `POST /api/remote/enroll` (hostname, domínio, IPs) → o servidor responde **"não cadastrado"** (script
  sai sem instalar nada e grava log) ou devolve a URL de download do agente + `.msh` do grupo da empresa → baixa,
  confere assinatura/hash e roda `-fullinstall`. Já instalado e no grupo certo = não faz nada. Log em
  `C:\ProgramData\AtivosTI\Remoto\install.log`.
- GPO idêntica à do coletor (Scripts de Inicialização, `powershell.exe -ExecutionPolicy Bypass -File ...`).
- PC descadastrado depois: o agente fica, mas o Ativos TI não oferece Conectar (e mostra na lista "sem cadastro" para remover).

### Regras → MeshCentral
| Regra (tela) | Efeito |
|---|---|
| Pedir permissão ao usuário logado | `userConsentFlags.desktopprompt` + `consentTimeout` 30 s |
| Conectar direto se ninguém logado | `autoAcceptIfNoUser` |
| Faixa vermelha | `desktopprivacybar` sempre true (sem chave na tela para desligar) |
| Enviar/baixar arquivos | direito de arquivos no grupo do usuário espelho (padrão: sem) |
| Encerrar sessão parada | `userSessionIdleTimeout` |

Mudança de regra no Ativos TI reescreve o `config.json`/direitos e reinicia o MeshCentral quando necessário (builder
decide o que é por grupo via API e o que precisa de config).

## Segurança
- Chaves `atr_` com hash (como agente/coletor); token de login de 60 s, uso único na URL.
- Só Admin; `SameOriginGuard` vale para as novas rotas; tudo com filtro de tenant.
- Nada de segredo no repositório (`loginCookieEncryptionKey`, chaves).
- A trava de licença do IIS bloqueia também as rotas `/api/remote/*`.

## Fica a cargo de quem construir (decisões menores)
- Bits exatos de `hide`/`viewmode` e o visual da aba de sessão.
- Como ler os eventos (assinatura no WebSocket vs. consulta periódica).
- Formato da tabela `RemoteNode` e índices.
- Mensagens de erro em pt-BR (MeshCentral fora do ar, PC offline, recusado).

## Docs a atualizar na entrega
`docs/api-contract.md`, guia novo `docs/instalacao/12-acesso-remoto.md`, `02-instalar-servidor-iis.md` (porta 4430 e
serviço novo), `07-solucao-de-problemas.md`, `CLAUDE.md`, `deploy/README.md`, `docs/PENDENTES.md`.
