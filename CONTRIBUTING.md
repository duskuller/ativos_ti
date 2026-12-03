# Como contribuir

Obrigado pelo interesse no Ativos TI!

- **Bugs**: abra uma [issue](https://github.com/duskuller/ativos_ti/issues/new/choose) com o modelo "Relatar problema".
- **Ideias e dúvidas**: use as [Discussions](https://github.com/duskuller/ativos_ti/discussions).
- **Código**: faça um *fork*, crie um branch a partir de `ativos-ti` e abra um *pull request*.

## Antes do pull request

```bash
dotnet build NetMap.slnx
dotnet test                      # todos os testes precisam passar
cd web && npm ci && npm run build
```

- Textos da tela em **português (pt-BR)**.
- Não quebre o protocolo do agente (`src/NetMap.Shared/Protocol.cs`, `/api/agent/*`): só campos opcionais novos.
- Toda entidade nova precisa de `TenantId` e filtro por empresa.
- Mudou um comportamento? Atualize `docs/api-contract.md`, o desenho em `docs/superpowers/specs/` e os guias em `docs/instalacao/`.
- **Nunca** envie senhas, chaves, `.env` ou `appsettings.Production.json`.

Ao contribuir, você concorda que sua contribuição será distribuída sob a [AGPL-3.0](LICENSE).
