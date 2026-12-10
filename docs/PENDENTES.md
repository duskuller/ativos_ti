# Pendências combinadas com o dono

## Última versão gerada: 1.1.6 (2026-12-10)
- Filiais: total de filiais no fim da lista.
- Equipamentos: colunas **SO** e **Atualizações pendentes** + coletor de atualizações (`deploy/coletor`, guia 11).
- **Acesso remoto** (MeshCentral por trás, AES-256, GPO só em PCs cadastrados): coluna + botão Conectar em Equipamentos,
  Configurações → Acesso remoto, `deploy/remoto`, guia 12.

## A conferir no ambiente do dono (ainda não testado em Windows real)
- Coletor de atualizações: testar em 1–2 PCs antes de ligar a GPO.
- Acesso remoto: `install-meshcentral.ps1` no servidor Windows (Node.js + serviço) e `install-remoto.ps1` em 1–2 PCs
  antes da GPO. Testado ponta a ponta só no Linux (servidor MeshCentral real + agente Linux).

## Próxima versão
(nada pendente)
