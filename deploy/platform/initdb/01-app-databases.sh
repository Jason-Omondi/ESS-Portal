#!/bin/sh
# Runs once, when the PostgreSQL volume is first initialised.
# One login role + one database per app; each app owns only its own database and can't see the other.
set -eu

create_app_db() {
  app="$1"
  pw="$(cat "/run/secrets/${app}_db_password")"
  psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname postgres --set=app="$app" --set=pw="$pw" <<'SQL'
CREATE ROLE :"app" LOGIN PASSWORD :'pw' CONNECTION LIMIT 25;
CREATE DATABASE :"app" OWNER :"app";
REVOKE ALL ON DATABASE :"app" FROM PUBLIC;
SQL
}

create_app_db ess
create_app_db shop
