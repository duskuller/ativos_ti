## Ativos TI — nova versão

**Sua empresa e todas as filiais em uma tela.** Monitoramento em tempo real de links, servidores e equipamentos,
com painel para a TV da TI e avisos por e-mail, Microsoft Teams e Telegram.

### Destaques
- Painel da TV com visões Destaques, Completa e Mapa.
- Checagem a cada 5 segundos, com confirmação (sem alarme falso) e "um aviso só" quando o link da filial cai.
- 23 tipos de equipamento, incluindo nobreaks (na bateria, carga, autonomia) e sensores de temperatura.
- Servidores: serviços por porta e uso de CPU, memória e disco.
- Avisos por nível (Crítico, Alto, Atenção) em e-mail, Teams e Telegram.
- Adicionar por IP, Procurar na rede e importação do Zabbix.
- Usuários, login pelo Active Directory, nome e logotipo da empresa.

### Downloads
| Arquivo | Para quê |
|---|---|
| `AtivosTI-Servidor.zip` | Servidor para Windows Server (IIS) + instalador `install-iis.ps1` |
| `AtivosTI-Agente.zip` | Agente para Windows (arquivo único) + `install-agent.ps1` |
| `AtivosTI-Agente-Linux.zip` | Agente para Linux x64 |
| `Ativos-TI-manual.pdf` | Manual de uso do sistema |
| `Ativos-TI-apresentacao.pdf` | Apresentação do sistema |

VPS Linux: use `deploy/vps/install-vps.sh` (veja o guia `docs/instalacao/02b-instalar-em-vps.md`).

Requisitos do servidor Windows: ASP.NET Core 10 Hosting Bundle e PostgreSQL 16+. Licença: AGPL-3.0.
