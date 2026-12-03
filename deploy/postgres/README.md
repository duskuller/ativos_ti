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

## Backup rápido

```bat
"C:\Program Files\PostgreSQL\17\bin\pg_dump.exe" -U ativosti -h localhost -Fc -f C:\Backup\ativosti.dump ativosti
```

Restaurar (num banco vazio):

```bat
"C:\Program Files\PostgreSQL\17\bin\pg_restore.exe" -U ativosti -h localhost -d ativosti --clean --if-exists C:\Backup\ativosti.dump
```

Dica: agende o backup no **Agendador de Tarefas** do Windows (diariamente).
