# PostgreSQL para o Ativos TI (Windows / instalação no IIS)

> Instalando numa **VPS** com o `install-vps.sh`? Pule esta página: o PostgreSQL já vem num container.

O Ativos TI guarda tudo (unidades, equipamentos, histórico) num banco **PostgreSQL 16 ou mais novo**.
Normalmente ele fica no **mesmo servidor** do IIS.

## 1. Instalar o PostgreSQL

1. Abra <https://www.postgresql.org/download/windows/> e clique em **Download the installer**
   (instalador da EDB).
2. Baixe a versão mais nova para **Windows x86-64** (16, 17 ou superior).
3. Execute o instalador e aceite o padrão em quase tudo:
   - **Componentes**: deixe marcados *PostgreSQL Server* e *Command Line Tools*
     (o *Stack Builder* e o *pgAdmin* são opcionais).
   - **Senha**: defina a senha do superusuário `postgres`. **Anote** num lugar seguro.
   - **Porta**: `5432`.
   - **Locale**: *Default locale*.
4. Ao final, desmarque "Launch Stack Builder" e clique em **Finish**.

O serviço do Windows `postgresql-x64-<versão>` já fica com início automático.

> Não é preciso abrir a porta 5432 no firewall: o Ativos TI acessa o banco pelo próprio servidor (`localhost`).

## 2. Criar o usuário e o banco do Ativos TI

### Opção A — script (recomendado)

Abra o **Windows PowerShell como Administrador**, entre na pasta **`banco`** do pacote extraído
(ex.: `C:\Temp\AtivosTI-Servidor\banco`; no código-fonte é `deploy\postgres`) e rode:

```powershell
powershell -ExecutionPolicy Bypass -File .\create-database.ps1
```

Ele pede a senha do `postgres` e uma senha **nova** para o usuário `ativosti`.
Evite aspas (`"` e `'`) na senha para não complicar.

### Opção B — manual com o psql

1. Abra o **Prompt de Comando** e rode (troque `17` pela versão instalada):

   ```bat
   "C:\Program Files\PostgreSQL\17\bin\psql.exe" -U postgres -h localhost
   ```

2. Digite a senha do `postgres` e execute (troque a senha):

   ```sql
   CREATE USER ativosti WITH PASSWORD 'TroqueEstaSenha!';
   CREATE DATABASE ativosti OWNER ativosti;
   \q
   ```

O mesmo conteúdo está em [`create-database.sql`](create-database.sql).

## 3. Pronto

Não é preciso criar tabelas: o Ativos TI cria e atualiza as tabelas sozinho quando inicia.
A *connection string* fica assim (o `install-iis.ps1` monta para você):

```
Host=localhost;Port=5432;Database=ativosti;Username=ativosti;Password=SUA_SENHA
```

## Backup automático (recomendado)

Na pasta **`banco`** do pacote extraído, no **PowerShell como Administrador**, rode **uma vez**:

```powershell
powershell -ExecutionPolicy Bypass -File .\backup-database.ps1 -Schedule
```

Pronto: todo dia às **02:30** o Windows faz um backup do banco em **`C:\AtivosTI\backups`**
(arquivos `ativosti-AAAAMMDD-HHMM.dump`) e apaga os com mais de **14 dias**. A senha do banco é lida do
`appsettings.Production.json` do servidor — não é preciso digitar nada. A tarefa aparece no **Agendador de
Tarefas** como **"AtivosTI - Backup do banco"** e os scripts ficam copiados em `C:\AtivosTI\scripts`.

- **Testar agora**: Agendador de Tarefas → **Biblioteca** → *AtivosTI - Backup do banco* → **Executar**, e veja o
  arquivo novo em `C:\AtivosTI\backups`. O resultado de cada backup fica em `C:\AtivosTI\backups\backup.log`.
- **Backup manual** (ex.: antes de atualizar): `powershell -ExecutionPolicy Bypass -File .\backup-database.ps1`
- **Outro horário, outra pasta ou mais dias**:
  `.\backup-database.ps1 -Schedule -At 23:00 -BackupPath D:\Backups\AtivosTI -KeepDays 30`
- **Remover o agendamento**: `.\backup-database.ps1 -Unschedule`

> **Importante:** um backup no mesmo disco não protege se o servidor for perdido. Copie a pasta de backups para
> outro lugar (outro servidor, NAS, backup da empresa). A pasta fica acessível só para **Administradores** — os
> backups têm os dados da empresa; trate-os como confidenciais.

## Restaurar um backup

> Substitui **todos** os dados atuais pelos do backup. Use só se precisar voltar no tempo ou num servidor novo.

No **PowerShell como Administrador**:

```powershell
cd C:\AtivosTI\scripts
powershell -ExecutionPolicy Bypass -File .\restore-database.ps1
```

Sem parâmetros ele usa o backup **mais novo**; para outro, acrescente
`-File C:\AtivosTI\backups\ativosti-20261201-0230.dump`. O script pede para digitar **RESTAURAR**, guarda uma
cópia do banco atual (`antes-de-restaurar-....dump`), para o site, restaura e liga o site de novo.

**Servidor novo**: instale o PostgreSQL e crie o banco (passos 1 e 2), rode o `install-iis.ps1` e depois o
`restore-database.ps1 -File ...` com o backup copiado. Se você usa o
[certificado que protege os segredos](../../docs/instalacao/02-instalar-servidor-iis.md#proteger-os-segredos-guardados-no-banco-recomendado),
importe-o (.pfx) no servidor novo antes.
