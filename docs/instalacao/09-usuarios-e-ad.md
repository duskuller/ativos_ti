# 9. Usuários e login pelo Active Directory

Cada pessoa deve ter o **próprio acesso** ao Ativos TI. Há dois jeitos, que podem ser usados juntos:

- **Usuários locais**: e-mail e senha cadastrados no próprio Ativos TI.
- **Active Directory (AD)**: a pessoa entra com o **usuário e a senha da rede** (os mesmos do Windows).

## Perfis

| Perfil | O que pode fazer |
|---|---|
| **Administrador** | Tudo: filiais, equipamentos, avisos, agentes, configurações, usuários. |
| **Visualização** | Só vê o **Painel**. Bom para gerentes, NOC, recepção. |

A TV não precisa de usuário: ela usa o **Link da TV** ([guia 6](06-tv-modo-painel.md)).

## Usuários locais

**Configurações → Usuários** → **Novo usuário**:

1. **Nome**, **e-mail** (é o login) e **Perfil**.
2. **Senha inicial**: a pessoa é obrigada a trocá-la no primeiro acesso (mínimo 10 caracteres, sem o próprio
   e-mail e sem sequências fáceis como `1234567890`).
3. **Salvar** e passe o e-mail e a senha inicial para a pessoa.

No dia a dia:

- **Redefinir senha**: gera uma senha nova; a pessoa troca no próximo acesso.
- **Ativo** desmarcado: bloqueia a pessoa **na hora** (as sessões abertas caem).
- Sempre fica pelo menos **um administrador ativo** (o sistema não deixa remover o último) e pelo menos **um
  administrador local ativo** (com senha do Ativos TI, não do AD): se o AD sair do ar, é ele que consegue entrar.
  Administradores do AD não contam para essa regra.
- Cada pessoa troca a própria senha em **Minha senha** (canto inferior esquerdo). Ao trocar, os outros
  computadores logados com a mesma conta são desconectados.

## Login pelo Active Directory

### Requisito de rede

O **servidor do Ativos TI** precisa alcançar um **controlador de domínio** na porta:

- **636** (LDAPS, criptografado — padrão e recomendado), ou
- **389** (LDAP sem criptografia — a senha de quem entra passa aberta pela rede até o AD; a tela mostra um aviso).

Teste no servidor (PowerShell): `Test-NetConnection dc01.empresa.local -Port 636`
(deve dar `TcpTestSucceeded : True`).

> **Ativos TI numa VPS?** A VPS está na internet e **não** alcança o AD da empresa, a não ser que exista uma VPN
> entre a VPS e a empresa. Sem VPN, use usuários locais. (Nunca exponha o controlador de domínio na internet.)

### Configurar

**Configurações → Active Directory**:

| Campo | Exemplo | Observação |
|---|---|---|
| Ativar login pelo AD | marcado | Desligado: só usuários locais entram. |
| Servidor (controlador de domínio) | `dc01.empresa.local` | Nome ou IP. |
| Porta | `636` (LDAPS, padrão) | `389` só sem LDAPS. |
| Usar LDAPS | marcado (padrão) | O certificado do DC precisa ser confiável para o servidor do Ativos TI. Sem LDAPS aparece o aviso **"A senha dos usuários trafega sem criptografia até o AD. Use LDAPS (636)."** — use `389` só para diagnosticar e volte para LDAPS. |
| Domínio | `empresa.local` | |
| Nome NetBIOS | `EMPRESA` | O que vem antes da barra em `EMPRESA\joao`. |
| Base DN (opcional) | `OU=Usuarios,DC=empresa,DC=local` | Onde procurar os usuários. Vazio = o domínio inteiro. |
| Grupo dos administradores | `TI-Admins` | Quem está nele entra como **Administrador**. Nome do grupo ou o DN completo. |
| Grupo de visualização (opcional) | `Gerentes-Filiais` | Quem está nele entra como **Visualização**. **Vazio = qualquer usuário do domínio** entra para visualizar. |

Antes de salvar, use **Testar conexão**: informe um usuário do AD (`EMPRESA\joao`) e a senha dele. O teste usa os
valores preenchidos (mesmo sem salvar), confere a senha e mostra os **grupos** do usuário — útil para escrever o
nome do grupo certinho. A senha do teste não é guardada. Deu certo? **Salvar**.

> Dica: crie no AD um grupo só para isso (ex.: `AtivosTI-Admins`) em vez de usar "Domain Admins".

### Como a pessoa entra

Na tela de login, no campo de e-mail/usuário, digite `EMPRESA\joao`, `joao@empresa.local` ou só `joao`, e a
**senha da rede**.

- O perfil é conferido pelos **grupos do AD a cada login** (tirou do grupo → perde o acesso no próximo login).
- Depois do primeiro login a pessoa aparece em **Configurações → Usuários** com origem **AD**. Dá para desmarcar
  **Ativo** para bloquear alguém mesmo que o AD permita.
- Usuários do AD não usam **Minha senha**: a senha é a da rede (troca-se no Windows).
- Os usuários locais continuam funcionando com o AD ligado (mantenha pelo menos um administrador local para
  emergências, caso o AD fique fora do ar).

Problemas: [Solução de problemas → login pelo AD](07-solucao-de-problemas.md#login-pelo-active-directory-não-funciona).
