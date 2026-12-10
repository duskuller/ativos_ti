# Pendências combinadas com o dono

## Próxima versão (1.1.6) — subir "em breve", quando o dono pedir
Já está no branch `ativos-ti`, ainda **sem versão/zips** (última publicada: 1.1.5):
- Filiais: total de filiais no fim da lista (e9d4e54).
- Equipamentos: colunas **SO** e **Atualizações pendentes** + coletor de atualizações (`deploy/coletor`, guia 11) (291ba16).
- **Acesso remoto** (MeshCentral por trás, AES-256, GPO só em PCs cadastrados): coluna + botão Conectar em Equipamentos,
  Configurações → Acesso remoto, `deploy/remoto`, guia 12. Testado ponta a ponta no Linux (agente Linux); **falta testar
  em Windows real** (instalador do servidor e GPO num PC) antes de liberar.

Ao gerar: subir `<Version>` do Server e do Agent para 1.1.6, `deploy/publish.sh`, conferir que o zip do agente tem as
pastas `coletor/` e `remoto/` (e o do servidor a pasta `remoto/`), e lembrar o dono de testar o coletor em 1–2 PCs antes da GPO (ainda não testado em Windows real).
