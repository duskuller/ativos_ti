-- Cria o usuario e o banco do Ativos TI.
-- Rode como o superusuario "postgres" (psql -U postgres -f create-database.sql)
-- TROQUE a senha abaixo antes de rodar (e use a mesma no install-iis.ps1).
CREATE USER ativosti WITH PASSWORD 'TroqueEstaSenha!';
CREATE DATABASE ativosti OWNER ativosti ENCODING 'UTF8' TEMPLATE template0;
