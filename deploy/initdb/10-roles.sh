#!/bin/sh
# Runs once, when the PostgreSQL container creates an empty database (D26). The superuser (postgres) is for
# setup and maintenance only; the app uses two limited roles:
#   budget_owner  owns the database and its schema; only the migrate/admin tool connects as it
#   budget_app    reads and writes rows; the API connects as it and can't change the schema
# Passwords come from /etc/budget/db.env. They're passed to psql as variables, never pasted into SQL text.
set -eu

psql --set ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" \
  --set owner_password="$BUDGET_OWNER_PASSWORD" --set app_password="$BUDGET_APP_PASSWORD" <<'SQL'
CREATE ROLE budget_owner LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD :'owner_password';
CREATE ROLE budget_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD :'app_password';

ALTER DATABASE budget OWNER TO budget_owner;
ALTER SCHEMA public OWNER TO budget_owner;
REVOKE ALL ON DATABASE budget FROM PUBLIC;
GRANT CONNECT ON DATABASE budget TO budget_app;
GRANT USAGE ON SCHEMA public TO budget_app;

-- Every table and sequence the owner creates (through migrations) is readable and writable by the app.
ALTER DEFAULT PRIVILEGES FOR ROLE budget_owner IN SCHEMA public
  GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO budget_app;
ALTER DEFAULT PRIVILEGES FOR ROLE budget_owner IN SCHEMA public
  GRANT USAGE, SELECT ON SEQUENCES TO budget_app;
SQL
