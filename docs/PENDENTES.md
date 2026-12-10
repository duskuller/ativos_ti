# Pendências combinadas com o dono

## Próxima versão (1.1.6) — subir "em breve", quando o dono pedir
Já está no branch `ativos-ti`, ainda **sem versão/zips** (última publicada: 1.1.5):
- Filiais: total de filiais no fim da lista (e9d4e54).
- Equipamentos: colunas **SO** e **Atualizações pendentes** + coletor de atualizações (`deploy/coletor`, guia 11) (291ba16).

Ao gerar: subir `<Version>` do Server e do Agent para 1.1.6, `deploy/publish.sh`, conferir que o zip do agente tem a
pasta `coletor/`, e lembrar o dono de testar o coletor em 1–2 PCs antes da GPO (ainda não testado em Windows real).
