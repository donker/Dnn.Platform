/************************************************************/
/*****   Postgres InstallCommon (ASP.NET application)  *****/
/************************************************************/

CREATE SCHEMA IF NOT EXISTS dbo;
GO

CREATE TABLE IF NOT EXISTS dbo.aspnet_Applications (
    "ApplicationId" uuid NOT NULL PRIMARY KEY,
    "ApplicationName" varchar(256) NOT NULL,
    "LoweredApplicationName" varchar(256) NOT NULL,
    "Description" varchar(256) NULL
);
GO

CREATE UNIQUE INDEX IF NOT EXISTS aspnet_Applications_Index ON dbo.aspnet_Applications ("LoweredApplicationName");
GO

CREATE TABLE IF NOT EXISTS dbo.aspnet_Users (
    "ApplicationId" uuid NOT NULL REFERENCES dbo.aspnet_Applications("ApplicationId"),
    "UserId" uuid NOT NULL PRIMARY KEY,
    "UserName" varchar(256) NOT NULL,
    "LoweredUserName" varchar(256) NOT NULL,
    "MobileAlias" varchar(16) NULL DEFAULT NULL,
    "IsAnonymous" boolean NOT NULL DEFAULT FALSE,
    "LastActivityDate" timestamp NOT NULL
);
GO

CREATE UNIQUE INDEX IF NOT EXISTS aspnet_Users_Index ON dbo.aspnet_Users ("ApplicationId", "LoweredUserName");
GO

CREATE TABLE IF NOT EXISTS dbo.aspnet_SchemaVersions (
    "Feature" varchar(128) NOT NULL,
    "CompatibleSchemaVersion" varchar(128) NOT NULL,
    "IsCurrentVersion" boolean NOT NULL,
    PRIMARY KEY ("Feature", "CompatibleSchemaVersion")
);
GO

CREATE OR REPLACE VIEW dbo.vw_aspnet_Applications AS
SELECT "ApplicationId", "ApplicationName", "LoweredApplicationName", "Description"
FROM dbo.aspnet_Applications;
GO

CREATE OR REPLACE VIEW dbo.vw_aspnet_Users AS
SELECT "ApplicationId", "UserId", "UserName", "LoweredUserName", "MobileAlias", "IsAnonymous", "LastActivityDate"
FROM dbo.aspnet_Users;
GO

INSERT INTO dbo.aspnet_SchemaVersions ("Feature", "CompatibleSchemaVersion", "IsCurrentVersion")
VALUES ('common', '1', TRUE)
ON CONFLICT DO NOTHING;
GO
