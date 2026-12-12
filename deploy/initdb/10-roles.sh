#!/bin/sh
# Runs once, when the PostgreSQL container creates an empty database (D26). The superuser (postgres) is for
# setup and maintenance only; the app uses two limited roles:
#   budget_owner  owns the database and its schema; only the admin tool (migrations) connects as it
#   budget_app    reads and writes rows; the API connects as it and can't change the schema
# Passwords come from /etc/budget/db.env: psql reads them from the environment (\getenv), so they never
# appear on a command line or in the SQL text. If this fails, the database is left without the roles and a
# restart won't run it again: see docs/deployment.md, Troubleshooting.
set -eu
: "${BUDGET_OWNER_PASSWORD:?missing or empty in /etc/budget/db.env}"
: "${BUDGET_APP_PASSWORD:?missing or empty in /etc/budget/db.env}"

psql --set ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<'SQL'
\getenv owner_password BUDGET_OWNER_PASSWORD
\getenv app_password BUDGET_APP_PASSWORD
CREATE ROLE budget_owner LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD :'owner_password';
CREATE ROLE budget_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD :'app_password';

ALTER DATABASE budget OWNER TO budget_owner;
ALTER SCHEMA public OWNER TO budget_owner;
REVOKE ALL ON DATABASE budget FROM PUBLIC;
REVOKE CONNECT, TEMPORARY ON DATABASE postgres, template1 FROM PUBLIC;
GRANT CONNECT ON DATABASE budget TO budget_app;
GRANT USAGE ON SCHEMA public TO budget_app;

-- Every table and sequence the owner creates (through migrations) is readable and writable by the app.
ALTER DEFAULT PRIVILEGES FOR ROLE budget_owner IN SCHEMA public
  GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO budget_app;
ALTER DEFAULT PRIVILEGES FOR ROLE budget_owner IN SCHEMA public
  GRANT USAGE, SELECT ON SEQUENCES TO budget_app;
SQL
