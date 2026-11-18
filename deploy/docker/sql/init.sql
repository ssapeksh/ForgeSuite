-- Creates the ForgeSuite database and the API's own login (ADR-019). Run by db-init in compose.yml as sa, before the
-- migrator; safe to run on every start. The migrator (sa) then creates the module schemas; the API connects as
-- forgesuite_app, which can read and write data but not change or drop the schema.
-- $(APP_LOGIN_PASSWORD) comes from the container's environment (sqlcmd reads environment variables as scripting variables).
SET NOCOUNT ON;

IF DB_ID(N'ForgeSuite') IS NULL
    CREATE DATABASE ForgeSuite;
GO

IF SUSER_ID(N'forgesuite_app') IS NULL
    CREATE LOGIN forgesuite_app WITH PASSWORD = N'$(APP_LOGIN_PASSWORD)', DEFAULT_DATABASE = ForgeSuite, CHECK_POLICY = ON;
ELSE
    ALTER LOGIN forgesuite_app WITH PASSWORD = N'$(APP_LOGIN_PASSWORD)'; -- follows a changed .env
GO

USE ForgeSuite;

IF USER_ID(N'forgesuite_app') IS NULL
    CREATE USER forgesuite_app FOR LOGIN forgesuite_app;

ALTER ROLE db_datareader ADD MEMBER forgesuite_app; -- SELECT on every table, including schemas created later
ALTER ROLE db_datawriter ADD MEMBER forgesuite_app; -- INSERT, UPDATE, DELETE on every table
GO

PRINT 'Database ForgeSuite and login forgesuite_app are in place.';
