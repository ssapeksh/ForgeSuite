#!/bin/sh
# Applies every module's migrations, one bundle per module, then exits (ADR-019). It stops at the first failure, and
# compose starts the API only after this exits 0, so the API never runs against a half-migrated database.
# Each bundle reads the connection string from the environment (not --connection: no password in the process list).
set -eu
: "${ConnectionStrings__ForgeSuite:?ConnectionStrings__ForgeSuite must be set}"

for module in core flowforge stockpilot incidenthub devgate; do
  echo "Migrating ${module}..."
  "./${module}"
done

echo "All migrations applied."
