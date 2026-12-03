# 8. Migrar do IIS para uma VPS / vender como serviço (SaaS)

A instalação na VPS em si está no [guia 2b](02b-instalar-em-vps.md) (um comando: `install-vps.sh`).
Esta página trata de **levar uma instalação que já roda no IIS** para a VPS e do uso com **várias empresas**.

```
 Empresa A: agente (Windows/Linux) ──┐
 Empresa B: agente (Windows/Linux) ──┼── HTTPS 443 ──► VPS: Caddy (HTTPS) → Ativos TI → PostgreSQL
 TVs / navegadores ──────────────────┘
```

## Levar os dados do servidor IIS para a VPS

1. **Instale a VPS** seguindo o [guia 2b](02b-instalar-em-vps.md) (pode usar qualquer senha de administrador:
   os usuários antigos voltam com o backup).
2. No servidor Windows, gere o backup do banco:

   ```bat
   "C:\Program Files\PostgreSQL\17\bin\pg_dump.exe" -U ativosti -h localhost -Fc -f C:\Temp\ativosti.dump ativosti
   ```

3. Copie `ativosti.dump` para a VPS (ex.: **WinSCP**, pasta `/root/`).
4. Na VPS, restaure (substitui os dados da instalação nova):

   ```bash
   sudo bash /opt/ativosti/deploy/vps/restore.sh /root/ativosti.dump
   ```

5. Aponte os agentes para a VPS: em cada servidor de agente,
   `.\install-agent.ps1 -ServerUrl 'https://ativosti.suaempresa.com.br'` (a chave é mantida, porque os agentes
   vieram junto no backup).
6. A URL da TV mudou de endereço: copie o link novo em **Configurações → Link da TV** e atualize as TVs.
7. Revise o que depende da rede interna:
   - **Active Directory**: a VPS normalmente não alcança o AD → use usuários locais (ou uma VPN).
   - **Relay SMTP interno**: troque por Microsoft 365 / Gmail / provedor em **Configurações → E-mail**.
   - **Importar do Zabbix** interno: só com VPN e `ALLOW_PRIVATE_OUTBOUND=true` no `.env`.
   - **Login pelo AD** e **servidor de e-mail** internos (IP privado): idem — só com VPN e `ALLOW_PRIVATE_OUTBOUND=true`.
8. Desligue o site antigo no IIS (para não haver dois servidores ativos): **Gerenciador do IIS** → **Sites** →
   **AtivosTI** → **Parar**.

As senhas de SMTP/Telegram (criptografadas), o logotipo e as chaves de login ficam no banco e funcionam na VPS
depois da restauração.

## Multi-empresa (SaaS)

- O Ativos TI já separa os dados por empresa (**tenant**) em todas as tabelas: cada usuário e cada agente
  pertence a uma empresa e só enxerga os dados dela.
- Hoje a primeira empresa é criada automaticamente (`TENANT_NAME`). **Ainda não existe** tela de cadastro de
  novas empresas nem cobrança — é a próxima fase. Para vender, peça ao Claude:
  "criar cadastro de empresas e usuários por empresa (super admin)".
- Cada cliente instala o **próprio agente** na rede dele, com a chave da empresa dele.
- Cada empresa tem o **próprio link da TV**.
- Na VPS a proteção `Security:AllowPrivateOutbound=false` já vem ligada: o servidor não acessa redes privadas
  a pedido de um cliente (protege a VPS e os outros clientes).

## Segurança na internet

Veja o [checklist de segurança da VPS](02b-instalar-em-vps.md#segurança-checklist).
