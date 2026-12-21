<div align="center">

# Ativos TI

**Sua empresa e todas as filiais em uma tela.**
Monitoramento em tempo real de links, servidores e equipamentos, com painel para a TV da TI, avisos por
e-mail, Microsoft Teams e Telegram, inventário dos computadores, relatórios e acesso remoto.

[![Versão](https://img.shields.io/github/v/release/duskuller/ativos_ti?label=vers%C3%A3o&color=0071e3)](https://github.com/duskuller/ativos_ti/releases)
[![Licença: AGPL v3](https://img.shields.io/badge/licen%C3%A7a-AGPLv3-248a3d)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10-512bd4)](https://dotnet.microsoft.com/)
[![React 18](https://img.shields.io/badge/React-18-61dafb)](https://react.dev/)
[![PostgreSQL](https://img.shields.io/badge/PostgreSQL-16-336791)](https://www.postgresql.org/)

[**Baixar**](https://github.com/duskuller/ativos_ti/releases/latest) ·
[Instalar](#instalação) ·
[Manual (PDF)](docs/manual/Ativos-TI-manual.pdf) ·
[Apresentação (PDF)](docs/apresentacao/Ativos-TI-apresentacao.pdf) ·
[Vídeo](docs/apresentacao/Ativos-TI-apresentacao.mp4) ·
[Sugestões e problemas](https://github.com/duskuller/ativos_ti/issues)

<img src="docs/img/tv-destaques.jpg" alt="Painel do Ativos TI na TV" width="100%">

</div>

## Por que o Ativos TI

Quando o link de uma filial cai, quem cuida da TI costuma descobrir pelo telefone. O Ativos TI mostra o problema
**antes do telefone tocar**: testa a matriz, as filiais e todos os equipamentos a cada 5 segundos, mostra numa
tela só o que está fora e avisa a equipe no canal certo.

- **Uma tela para tudo** — matriz e filiais, com o problema mais grave em destaque e as filiais OK em verde.
- **Link fora × equipamento fora** — se o roteador da filial cai, sai **um aviso só** (sem enxurrada).
- **Sem verde enganoso** — se o monitoramento para, a tela diz "Monitoramento parado".
- **Os computadores também** — atualizações pendentes, disco quase cheio, antivírus/firewall e acesso remoto pelo
  navegador, instalados em todos os PCs por uma única GPO.
- **Relatórios prontos** — o que está sem reiniciar, sem atualização, com firmware antigo ou caindo demais, com
  exportação para Excel e impressão.
- **Na empresa ou na nuvem** — Windows Server (IIS) ou VPS Linux (Docker, HTTPS automático).

## Telas

| Todas as filiais em uma tela | Cada filial no mapa |
|---|---|
| ![Visão completa](docs/img/tv-completa.jpg) | ![Mapa](docs/img/tv-mapa.jpg) |
| **Monitoria de servidores, sem bagunça** | **Serviços, CPU, memória e disco** |
| ![Servidores na TV](docs/img/tv-servidores.jpg) | ![Servidores](docs/img/servidores.jpg) |
| **Faltou energia? Nobreak na bateria** | **O data center esquentou? Aviso** |
| ![Nobreak](docs/img/filial-nobreak.jpg) | ![Sensor de temperatura](docs/img/sensor-temperatura.jpg) |
| **Digite o IP. Ele descobre o resto** | **Procurar na rede** |
| ![Equipamentos](docs/img/equipamentos.jpg) | ![Procurar na rede](docs/img/procurar-na-rede.jpg) |
| **E-mail, Teams e Telegram, por nível** | **Histórico e disponibilidade** |
| ![Avisos](docs/img/avisos.jpg) | ![Histórico](docs/img/historico.jpg) |
| **Antenas e switches sem reiniciar ou com firmware antigo** | **Ficha de cada computador** |
| ![Relatório de rede](docs/img/relatorio-rede.jpg) | ![Computador](docs/img/computador.jpg) |
| **Cadastre tudo de uma vez por planilha** | |
| ![Importar planilha](docs/img/importar-planilha.jpg) | |

## Recursos

| | |
|---|---|
| **Painel da TV** | Visões *Destaques*, *Completa*, *Mapa* e *Wi-Fi*; link próprio da TV, sem senha, revogável. |
| **Checagem a cada 5 s** | Ping ou porta TCP; cai após 3 falhas, volta após 2 sucessos (sem alarme falso). |
| **24 tipos de equipamento** | Links, firewalls, switches, Wi-Fi, rádios, nobreaks, PDVs, SAT/NFC-e, impressoras, telefones IP, PABX, câmeras, DVR/NVR, desktops, notebooks, servidores, storage/NAS, TVs, balanças, leitores, relógios de ponto, controle de acesso, sensores de temperatura + grupos próprios. |
| **SNMP** | Impressoras (sem papel, atolada, toner), qualidade dos links, diagnóstico pela porta do switch, CPU/memória/disco de servidores, nobreak (na bateria, carga, autonomia), temperatura. |
| **SLA de incidentes** | Cada queda vira um incidente com prazo (Crítico 4 h, Alto 8 h, Atenção 24 h), com a culpa separada entre TI e operadora do link; % no prazo, disponibilidade por filial, versão para imprimir, relatório mensal por e-mail e quadro opcional na TV. |
| **Servidores** | Serviços por porta (ERP, SQL, AD, web...), limites de uso e destaque próprio na TV. |
| **Avisos** | E-mail, Microsoft Teams (Workflows) e Telegram; cada canal escolhe os níveis (Crítico, Alto, Atenção) e se avisa a volta. Quedas simultâneas são agrupadas. |
| **Links e operadoras** | Link principal e backup por filial, cadastro das operadoras (suporte, contrato, prazo de reparo) e disponibilidade por operadora. |
| **Relatórios** | Computadores (último logon, reinicialização, atualizações, disco, proteção), **Rede** (modelo, firmware e tempo ligado de antenas, switches e firewalls por SNMP, comparados com a versão recomendada), Equipamentos, Links e Ocorrências; filtros, Excel/CSV e impressão. |
| **Computadores (GPO)** | Um script na GPO instala o **coletor** (Windows Update, Office, programas desatualizados, discos, antivírus, firewall, BitLocker, ficha de hardware) e o **acesso remoto**; aviso de "Disco quase cheio". |
| **Acesso remoto** | Conectar na tela dos computadores pelo navegador (MeshCentral por trás, AES-256), só em PCs cadastrados, com histórico de quem acessou. |
| **Velocidade dos links** | Download e upload de cada link em Mb/s (SNMP na porta do roteador/firewall), porcentagem da velocidade contratada, gráfico de 24 h e aviso "Link quase cheio" acima de 90% por 10 minutos. |
| **Antenas Wi-Fi** | Aparelhos por antena lidos do **ExtremeCloud IQ** a cada 5 min, **mapa de calor** na planta baixa de cada andar (imagem ou PDF, antenas arrastadas no lugar), visão Wi-Fi na TV com aviso de antena cheia e relatório de horário de pico. |
| **Manutenção programada** | Filial ou equipamento em manutenção: sem aviso e sem SLA durante o período, selo "Em manutenção" no painel e na TV; se continuar fora no fim, avisa e abre o incidente. |
| **Garantias e licenças** | Nº de série e garantia de cada equipamento, licenças e assinaturas com vencimento; aviso com 60, 30 e 7 dias. |
| **Cadastro rápido** | *Adicionar por IP* (detecta o tipo), *Procurar na rede* (varre uma faixa), **Importar planilha** (modelo Excel pronto, prévia com erro por linha) e importação do **Zabbix**. |
| **Acesso** | Usuários Administrador/Visualização, login pelo **Active Directory**, troca de senha no primeiro acesso. |
| **Sua marca** | Nome e logotipo da empresa no painel, na TV e no login. |
| **Multiempresa** | Cada empresa isolada (multi-tenant): pronto para oferecer como serviço. |

## Como funciona

```
 TV / navegador ──► Servidor Ativos TI (ASP.NET Core 10 + SignalR + React) ──► PostgreSQL
                          ▲          └──► e-mail / Teams / Telegram
                          │ HTTPS + chave do agente
 Agente Ativos TI (dentro da rede da empresa) ──► ping / TCP / SNMP nos equipamentos da matriz e filiais
 Computadores (GPO) ──► coletor (atualizações, disco, proteção) e acesso remoto ──► Servidor Ativos TI
```

- **Servidor** — site com API, tempo real, telas e avisos. Roda no **IIS** (Windows Server) ou numa **VPS Linux**.
- **Agente** — testa os equipamentos e envia só as mudanças. Fica **dentro da rede da empresa** (serviço do
  Windows `AtivosTIAgent` ou container Linux), separado do site para nunca parar.
- **PostgreSQL** — banco de dados.

## Download

Baixe a última versão em **[Releases](https://github.com/duskuller/ativos_ti/releases/latest)**:

| Arquivo | Para quê |
|---|---|
| `AtivosTI-Servidor.zip` | Servidor para Windows Server (IIS), com o instalador `install-iis.ps1` e o acesso remoto (`remoto/`). |
| `AtivosTI-Agente.zip` | Agente para Windows (arquivo único, não precisa instalar .NET), com `install-agent.ps1`, e os scripts dos computadores para a GPO (`computadores/`). |
| `SHA256SUMS.txt` | Códigos para conferir se os arquivos baixados estão íntegros. |
| Código-fonte (zip / tar.gz) | Tudo o que está neste repositório. |

Agente para Linux: `AGENT_RUNTIME=linux-x64 ./deploy/publish.sh` ou o container de `deploy/docker/docker-compose.agent.yml`.

Para a VPS Linux não é preciso baixar nada: o instalador `install-vps.sh` busca o código e sobe tudo com Docker.

## Instalação

| | Servidor local (Windows + IIS) | VPS na internet (Linux + Docker) |
|---|---|---|
| Guia | [Instalar no IIS](docs/instalacao/02-instalar-servidor-iis.md) | [Instalar na VPS](docs/instalacao/02b-instalar-em-vps.md) |
| Comando | `install-iis.ps1` | `install-vps.sh` (Docker, HTTPS e backup em um comando) |

Guias passo a passo, em português:

| # | Guia |
|---|---|
| 1 | [Visão geral, requisitos e portas](docs/instalacao/01-visao-geral.md) |
| — | [Instalar o PostgreSQL (Windows)](deploy/postgres/README.md) |
| 2 | [Instalar o servidor no IIS (Windows Server)](docs/instalacao/02-instalar-servidor-iis.md) |
| 2b | [Instalar numa VPS Linux com domínio e HTTPS](docs/instalacao/02b-instalar-em-vps.md) |
| 3 | [Instalar o agente (Windows ou Linux)](docs/instalacao/03-instalar-agente.md) |
| 4 | [Primeiro acesso, filiais, equipamentos, procurar na rede](docs/instalacao/04-primeiro-acesso.md) |
| 5 | [Avisos por e-mail, Teams e Telegram](docs/instalacao/05-avisos-email-teams-telegram.md) |
| 6 | [TV em modo painel](docs/instalacao/06-tv-modo-painel.md) |
| 7 | [Solução de problemas](docs/instalacao/07-solucao-de-problemas.md) |
| 8 | [Migrar do IIS para a VPS](docs/instalacao/08-migrar-para-vps-saas.md) |
| 9 | [Usuários e login pelo Active Directory](docs/instalacao/09-usuarios-e-ad.md) |
| 10 | [SLA de incidentes e relatório mensal](docs/instalacao/10-sla.md) |
| 11 | [Coletor de atualizações (SO e atualizações dos PCs)](docs/instalacao/11-coletor-atualizacoes.md) |
| 12 | [Acesso remoto (tela dos computadores, GPO, AES-256)](docs/instalacao/12-acesso-remoto.md) |
| 13 | [Computadores pela GPO (coletor + acesso remoto num script só)](docs/instalacao/13-computadores-gpo.md) |
| 14 | [Manutenções, garantias e licenças](docs/instalacao/14-manutencao-garantias.md) |
| 15 | [Antenas Wi-Fi (ExtremeCloud IQ) e mapa de calor](docs/instalacao/15-antenas-wifi.md) |

Para **atualizar**, rode de novo o instalador do pacote novo (de uma pasta nova, não da pasta instalada): a
configuração e os dados são mantidos. Detalhes em cada guia, na parte "Atualizar".

Resumo técnico dos dois caminhos: [deploy/README.md](deploy/README.md).

## Primeiros passos

1. **Entre** com o administrador criado na instalação (o sistema pede para trocar a senha).
2. **Filiais**: cadastre a matriz e as filiais (ou deixe a importação criá-las).
3. **Agentes**: gere a chave e instale o agente numa máquina **sempre ligada** dentro da rede.
4. **Equipamentos**: *Adicionar por IP*, *Procurar na rede* ou **Importar planilha**; marque o(s) **link(s) da
   filial** (principal e backup) e escolha a operadora em *Configurações → Operadoras* — é o link que define "LINK FORA".
5. **Configurações → O que monitorar**: deixe ligados só os tipos que interessam.
6. **Avisos**: crie os canais e escolha os níveis de cada um; configure o e-mail em *Configurações → E-mail*.
7. **TV**: copie o *link da TV* em *Configurações* e abra no navegador da TV em tela cheia.
8. **Computadores** (opcional): *Configurações → Computadores (GPO)* gera a chave e mostra o script para a GPO.

## Segurança

- Troca de senha obrigatória no primeiro acesso, limite de tentativas de login e sessões revogáveis.
- Login no AD por LDAPS, e-mail com TLS, proteção contra CSRF e SSRF, cabeçalhos de segurança.
- Chaves de agente guardadas com *hash*; senha do e-mail e tokens do Telegram/Teams cifrados no banco.
- **Nenhum segredo neste repositório**: os arquivos de configuração têm só valores de exemplo; as senhas reais
  ficam em `appsettings.Production.json` (servidor no IIS e agente) ou `deploy/docker/.env` (VPS), fora do Git.
- Nomes de filiais, IPs e equipamentos das imagens e do modo demonstração são **fictícios**.

Encontrou uma falha de segurança? Veja [SECURITY.md](SECURITY.md) — não abra uma *issue* pública.

## Sugestões e problemas

- **Problema (bug)?** Abra uma [issue](https://github.com/duskuller/ativos_ti/issues/new/choose) com o modelo
  "Relatar problema".
- **Ideia ou pergunta?** Use as [Discussions](https://github.com/duskuller/ativos_ti/discussions) ou o modelo
  "Sugerir melhoria".
- Quer contribuir com código? Veja [CONTRIBUTING.md](CONTRIBUTING.md).

## Para desenvolvedores

Requisitos: .NET 10 SDK, Node.js 22, PostgreSQL 16+. Os projetos de código usam o nome interno `NetMap.*`.

```bash
# 1. Banco (uma vez) — usuário/banco de desenvolvimento netmap/netmap
sudo -u postgres psql -c "CREATE USER netmap WITH PASSWORD 'netmap';" -c "CREATE DATABASE netmap OWNER netmap;"

# 2. Servidor (cria as tabelas sozinho; em Development liga o modo demonstração)
dotnet run --project src/NetMap.Server --urls http://localhost:5080

# 3. Frontend com recarga automática (outro terminal) -> http://localhost:5173
cd web && npm install && npm run dev

# 4. Testes
dotnet test
```

- Login de desenvolvimento: `admin@ativosti.local` / `admin123` (só em Development).
- **Modo demonstração** (`Demo:Enabled = true`): cria filiais de exemplo e simula quedas — nunca em produção.
- Gerar os pacotes: `./deploy/publish.sh` (Linux) ou `deploy\publish.ps1` (Windows) → `out/`.
- Documentos: [desenho do sistema](docs/superpowers/specs/2026-11-30-netmap-monitoramento-design.md) ·
  [contrato da API](docs/api-contract.md) · [CLAUDE.md](CLAUDE.md) (guia de manutenção).

## Licença

O Ativos TI é software livre, distribuído sob a **[GNU Affero General Public License v3.0](LICENSE)** (AGPL-3.0).

- Você pode usar, estudar, modificar e redistribuir, inclusive dentro da sua empresa, sem custo.
- Se distribuir uma versão modificada **ou oferecê-la a outras pessoas pela rede** (por exemplo, como serviço
  online/SaaS), precisa disponibilizar o código-fonte dessa versão sob a mesma licença. Por isso o sistema mostra
  o link "código-fonte" na tela de entrada e no menu.
- O software é fornecido sem garantia.
