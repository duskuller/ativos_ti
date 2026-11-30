-- Cria o usuario e o banco do NetMap.
-- Rode como o superusuario "postgres" (psql -U postgres -f create-database.sql)
-- TROQUE a senha abaixo antes de rodar (e use a mesma no install-iis.ps1).
CREATE USER netmap WITH PASSWORD 'TroqueEstaSenha!';
CREATE DATABASE netmap OWNER netmap ENCODING 'UTF8' TEMPLATE template0;
