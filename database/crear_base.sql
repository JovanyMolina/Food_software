-- NOTA: en la PC de desarrollo la base ya existe:
--   PostgreSQL 17 en Docker, contenedor "postgres-db", base "foot_software", usuario "admin".
-- Este script solo hace falta para montar un servidor nuevo (por ejemplo, en el restaurante)
-- con PostgreSQL instalado de forma normal. Ejecútalo como "postgres" y cambia la contraseña.

CREATE ROLE admin WITH LOGIN PASSWORD 'CAMBIAR_ESTA_CLAVE';
CREATE DATABASE foot_software OWNER admin ENCODING 'UTF8';

-- Las tablas las crea la aplicación al primer arranque (BaseDeDatos:AplicarMigraciones = true).
-- Si prefieres crearlas a mano, ejecuta esquema_inicial.sql conectado a "foot_software".
