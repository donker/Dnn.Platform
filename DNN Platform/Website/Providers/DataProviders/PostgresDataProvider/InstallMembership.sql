/************************************************************/
/*****  Postgres InstallMembership (ASP.NET membership) *****/
/************************************************************/

CREATE TABLE IF NOT EXISTS dbo.aspnet_Membership (
    "ApplicationId" uuid NOT NULL REFERENCES dbo.aspnet_Applications("ApplicationId"),
    "UserId" uuid NOT NULL PRIMARY KEY REFERENCES dbo.aspnet_Users("UserId"),
    "Password" varchar(128) NOT NULL,
    "PasswordFormat" integer NOT NULL DEFAULT 0,
    "PasswordSalt" varchar(128) NOT NULL,
    "MobilePIN" varchar(16) NULL,
    "Email" varchar(256) NULL,
    "LoweredEmail" varchar(256) NULL,
    "PasswordQuestion" varchar(256) NULL,
    "PasswordAnswer" varchar(128) NULL,
    "IsApproved" boolean NOT NULL,
    "IsLockedOut" boolean NOT NULL,
    "CreateDate" timestamp NOT NULL,
    "LastLoginDate" timestamp NOT NULL,
    "LastPasswordChangedDate" timestamp NOT NULL,
    "LastLockoutDate" timestamp NOT NULL,
    "FailedPasswordAttemptCount" integer NOT NULL,
    "FailedPasswordAttemptWindowStart" timestamp NOT NULL,
    "FailedPasswordAnswerAttemptCount" integer NOT NULL,
    "FailedPasswordAnswerAttemptWindowStart" timestamp NOT NULL,
    "Comment" text NULL
);
GO

CREATE INDEX IF NOT EXISTS aspnet_Membership_index ON dbo.aspnet_Membership ("ApplicationId", "LoweredEmail");
GO

CREATE OR REPLACE VIEW dbo.vw_aspnet_MembershipUsers AS
SELECT
    u."UserId", u."UserName", u."LoweredUserName", u."MobileAlias", u."IsAnonymous", u."LastActivityDate",
    m."Password", m."PasswordFormat", m."PasswordSalt", m."MobilePIN", m."Email", m."LoweredEmail",
    m."PasswordQuestion", m."PasswordAnswer", m."IsApproved", m."IsLockedOut", m."CreateDate",
    m."LastLoginDate", m."LastPasswordChangedDate", m."LastLockoutDate",
    m."FailedPasswordAttemptCount", m."FailedPasswordAttemptWindowStart",
    m."FailedPasswordAnswerAttemptCount", m."FailedPasswordAnswerAttemptWindowStart", m."Comment"
FROM dbo.aspnet_Membership m
INNER JOIN dbo.aspnet_Users u ON m."UserId" = u."UserId";
GO

INSERT INTO dbo.aspnet_SchemaVersions ("Feature", "CompatibleSchemaVersion", "IsCurrentVersion")
VALUES ('membership', '1', TRUE)
ON CONFLICT DO NOTHING;
GO
