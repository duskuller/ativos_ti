# Segurança

## Como relatar uma falha

**Não abra uma issue pública.** Use o botão **"Report a vulnerability"** na aba
[Security](https://github.com/duskuller/ativos_ti/security/advisories/new) deste repositório (relato privado).

Inclua: o que é possível fazer, como reproduzir e a versão afetada. Respondemos assim que possível e
avisamos quando a correção for publicada.

## Versões com correção

Só a versão mais recente (veja [Releases](https://github.com/duskuller/ativos_ti/releases)) recebe correções de
segurança. Mantenha servidor e agentes atualizados.

## Boas práticas na instalação

- Use HTTPS entre o agente e o servidor.
- Troque a senha inicial do administrador (o sistema obriga no primeiro acesso).
- Use LDAPS (porta 636) no Active Directory e TLS no e-mail.
- Na VPS, deixe `ALLOW_PRIVATE_OUTBOUND=false` e guarde o certificado de proteção das chaves fora do servidor.
