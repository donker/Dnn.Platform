// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information

namespace DotNetNuke.Data.PostgreSql
{
    using System;
    using System.Collections.Generic;
    using System.Data;
    using System.Data.Common;
    using System.Diagnostics.CodeAnalysis;
    using System.IO;
    using System.Linq;
    using System.Text.RegularExpressions;
    using System.Web.Hosting;

    using DotNetNuke.Abstractions.Application;
    using DotNetNuke.Common;
    using DotNetNuke.Common.Utilities;
    using DotNetNuke.ComponentModel;
    using Microsoft.Extensions.DependencyInjection;

    using Npgsql;

    /// <summary>A <see cref="DataProvider"/> implementation for PostgreSQL.</summary>
    public sealed class PostgresDataProvider : DataProvider
    {
        private const string ScriptDelimiter = @"(?<=(?:[^\w]+|^))GO(?=(?: |\t)*?(?:\r?\n|$))";
        private static DatabaseConnectionProvider dbConnectionProvider = DatabaseConnectionProvider.Instance() ?? new PostgresDatabaseConnectionProvider();

        /// <summary>Initializes a new instance of the <see cref="PostgresDataProvider"/> class.</summary>
        [Obsolete("Deprecated in DotNetNuke 10.2.2. Please use overload with IApplicationStatusInfo. Scheduled removal in v12.0.0.")]
        public PostgresDataProvider()
            : this(null)
        {
        }

        /// <summary>Initializes a new instance of the <see cref="PostgresDataProvider"/> class.</summary>
        /// <param name="appStatus">The application status.</param>
        public PostgresDataProvider(IApplicationStatusInfo appStatus)
            : base(appStatus ?? Globals.GetCurrentServiceProvider().GetRequiredService<IApplicationStatusInfo>())
        {
        }

        /// <inheritdoc />
        public override bool IsConnectionValid => this.CanConnect();

        /// <inheritdoc />
        /// <remarks>Object qualifier is not supported for Postgres; always empty.</remarks>
        public override string ObjectQualifier => string.Empty;

        /// <inheritdoc />
        public override Dictionary<string, string> Settings => ComponentFactory.GetComponentSettings<PostgresDataProvider>() as Dictionary<string, string>;

        /// <inheritdoc />
        /// <remarks>
        /// On a fresh database the Version table / function may not exist yet. SQL Server treats a
        /// missing SP as "not installed"; return an empty reader so Install.aspx Status becomes Install.
        /// </remarks>
        public override IDataReader GetDatabaseVersion()
        {
            try
            {
                return base.GetDatabaseVersion();
            }
            catch (PostgresException ex) when (ex.SqlState == "42883" || ex.SqlState == "42P01")
            {
                return EmptyReader("Major", "Minor", "Build");
            }
        }

        /// <inheritdoc />
        public override IDataReader GetDatabaseInstallVersion()
        {
            try
            {
                return base.GetDatabaseInstallVersion();
            }
            catch (PostgresException ex) when (ex.SqlState == "42883" || ex.SqlState == "42P01")
            {
                return EmptyReader("Major", "Minor", "Build");
            }
        }

        /// <inheritdoc />
        /// <remarks>
        /// SQL Server returns two result sets (page then TotalRecords). Postgres functions cannot,
        /// so this override runs a two-statement batch that Npgsql exposes via NextResult.
        /// </remarks>
        public override IDataReader GetAllUsers(int portalID, int pageIndex, int pageSize, bool includeDeleted, bool superUsersOnly)
        {
            var owner = this.DatabaseOwner ?? "dbo.";
            if (!owner.EndsWith(".", StringComparison.Ordinal))
            {
                owner += ".";
            }

            int pageLowerBound;
            int pageUpperBound;
            if (pageSize < int.MaxValue && pageIndex >= 0)
            {
                pageLowerBound = pageIndex * pageSize;
                pageUpperBound = ((pageIndex + 1) * pageSize) + 1;
            }
            else
            {
                pageLowerBound = 0;
                pageUpperBound = int.MaxValue;
            }

            var portalFilter = portalID == Null.NullInteger
                ? "TRUE"
                : $"\"PortalId\" = {portalID}";
            var deletedFilter = includeDeleted
                ? "TRUE"
                : "\"IsDeleted\" = false";
            var superFilter = superUsersOnly
                ? "\"IsSuperUser\" = true"
                : "TRUE";

            var sql = $@"
SELECT * FROM (
  SELECT u.*, row_number() OVER (ORDER BY u.""Username"") AS rowid
  FROM {owner}""vw_Users"" u
  WHERE {portalFilter} AND {deletedFilter} AND {superFilter}
) t
WHERE t.rowid > {pageLowerBound} AND t.rowid < {pageUpperBound}
ORDER BY t.rowid;

SELECT COUNT(*)::integer AS ""TotalRecords""
FROM {owner}""vw_Users"" u
WHERE {portalFilter} AND {deletedFilter} AND {superFilter};";

            return ExecuteSQLInternal(this.ConnectionString, sql);
        }

        /// <inheritdoc />
        /// <remarks>
        /// SQL Server returns three result sets. Postgres cannot, so this override runs a
        /// three-statement batch that Npgsql exposes via NextResult.
        /// </remarks>
        public override IDataReader GetExtensionUrlProviders(int portalId)
        {
            var owner = this.DatabaseOwner ?? "dbo.";
            if (!owner.EndsWith(".", StringComparison.Ordinal))
            {
                owner += ".";
            }

            var portalLiteral = portalId == Null.NullInteger ? "NULL" : portalId.ToString(System.Globalization.CultureInfo.InvariantCulture);

            var sql = $@"
SELECT
  ""p"".""ExtensionUrlProviderID"" AS ""ExtensionUrlProviderId"",
  ""pc"".""PortalId"",
  ""p"".""ProviderName"",
  ""p"".""ProviderType"",
  ""p"".""SettingsControlSrc"",
  ""p"".""IsActive"",
  ""p"".""RewriteAllUrls"",
  ""p"".""RedirectAllUrls"",
  ""p"".""ReplaceAllUrls"",
  ""p"".""DesktopModuleID"" AS ""DesktopModuleId""
FROM {owner}""ExtensionUrlProviderConfiguration"" ""pc""
RIGHT OUTER JOIN {owner}""ExtensionUrlProviders"" ""p""
  ON ""pc"".""ExtensionUrlProviderID"" = ""p"".""ExtensionUrlProviderID""
WHERE ""pc"".""PortalId"" = {portalLiteral} OR ""pc"".""PortalId"" IS NULL;

SELECT ""ExtensionUrlProviderID"", ""PortalId"", ""SettingName"", ""SettingValue""
FROM {owner}""ExtensionUrlProviderSetting""
WHERE ""PortalId"" = {portalLiteral};

SELECT DISTINCT ""P"".""ExtensionUrlProviderID"", ""TM"".""TabID""
FROM {owner}""DesktopModules"" ""DM""
INNER JOIN {owner}""ModuleDefinitions"" ""MD"" ON ""DM"".""DesktopModuleID"" = ""MD"".""DesktopModuleID""
INNER JOIN {owner}""Modules"" ""M"" ON ""MD"".""ModuleDefID"" = ""M"".""ModuleDefID""
INNER JOIN {owner}""TabModules"" ""TM"" ON ""M"".""ModuleID"" = ""TM"".""ModuleID""
INNER JOIN {owner}""vw_ExtensionUrlProviders"" ""P"" ON ""DM"".""DesktopModuleID"" = ""P"".""DesktopModuleID""
WHERE (""P"".""PortalId"" = {portalLiteral}) OR (""P"".""PortalId"" IS NULL)
UNION
SELECT ""P"".""ExtensionUrlProviderID"", ""PT"".""TabID""
FROM {owner}""ExtensionUrlProviderTab"" ""PT""
INNER JOIN {owner}""ExtensionUrlProviders"" ""P"" ON ""P"".""ExtensionUrlProviderID"" = ""PT"".""ExtensionUrlProviderID""
WHERE ""PT"".""IsActive"" = true;";

            return ExecuteSQLInternal(this.ConnectionString, sql);
        }

        /// <inheritdoc />
        /// <remarks>C# passes the token as string; PG function expects uuid.</remarks>
        public override IDataReader GetUserByPasswordResetToken(int portalId, string resetToken)
        {
            if (string.IsNullOrEmpty(resetToken) || !Guid.TryParse(resetToken, out var token))
            {
                return EmptyReader();
            }

            return this.ExecuteReader("GetUserByPasswordResetToken", this.GetNull(portalId), token);
        }

        /// <inheritdoc />
        public override void ExecuteNonQuery(string procedureName, params object[] commandParameters)
        {
            dbConnectionProvider.ExecuteNonQuery(this.ConnectionString, CommandType.StoredProcedure, 0, this.DatabaseOwner + procedureName, commandParameters);
        }

        /// <inheritdoc />
        public override void ExecuteNonQuery(int timeoutSec, string procedureName, params object[] commandParameters)
        {
            dbConnectionProvider.ExecuteNonQuery(this.ConnectionString, CommandType.StoredProcedure, timeoutSec, this.DatabaseOwner + procedureName, commandParameters);
        }

        /// <inheritdoc />
        public override void BulkInsert(string procedureName, string tableParameterName, DataTable dataTable)
        {
            dbConnectionProvider.BulkInsert(this.ConnectionString, 0, this.DatabaseOwner + procedureName, tableParameterName, dataTable);
        }

        /// <inheritdoc />
        public override void BulkInsert(string procedureName, string tableParameterName, DataTable dataTable, int timeoutSec)
        {
            dbConnectionProvider.BulkInsert(this.ConnectionString, timeoutSec, this.DatabaseOwner + procedureName, tableParameterName, dataTable);
        }

        /// <inheritdoc />
        public override void BulkInsert(string procedureName, string tableParameterName, DataTable dataTable, Dictionary<string, object> commandParameters)
        {
            dbConnectionProvider.BulkInsert(this.ConnectionString, 0, this.DatabaseOwner + procedureName, tableParameterName, dataTable, commandParameters);
        }

        /// <inheritdoc />
        public override void BulkInsert(string procedureName, string tableParameterName, DataTable dataTable, int timeoutSec, Dictionary<string, object> commandParameters)
        {
            dbConnectionProvider.BulkInsert(this.ConnectionString, timeoutSec, this.DatabaseOwner + procedureName, tableParameterName, dataTable, commandParameters);
        }

        /// <inheritdoc />
        /// <remarks>
        /// Base uses PetaPoco + T-SQL/sysobjects against SiteSqlServer; that rejects Npgsql
        /// connection strings ("Keyword not supported: 'host'"). Call PurgeEventLog directly.
        /// </remarks>
        public override void PurgeLog()
        {
            try
            {
                this.ExecuteNonQuery("PurgeEventLog");
            }
            catch (PostgresException ex) when (ex.SqlState == "42883" || ex.SqlState == "42P01")
            {
                // Not installed yet (Application_End during install) — ignore.
            }
        }

        /// <inheritdoc />
        public override IDataReader ExecuteReader(string procedureName, params object[] commandParameters)
        {
            return dbConnectionProvider.ExecuteReader(this.ConnectionString, CommandType.StoredProcedure, 0, this.DatabaseOwner + procedureName, commandParameters);
        }

        /// <inheritdoc />
        public override IDataReader ExecuteReader(int timeoutSec, string procedureName, params object[] commandParameters)
        {
            return dbConnectionProvider.ExecuteReader(this.ConnectionString, CommandType.StoredProcedure, timeoutSec, this.DatabaseOwner + procedureName, commandParameters);
        }

        /// <inheritdoc />
        public override T ExecuteScalar<T>(string procedureName, params object[] commandParameters)
        {
            return dbConnectionProvider.ExecuteScalar<T>(this.ConnectionString, CommandType.StoredProcedure, 0, this.DatabaseOwner + procedureName, commandParameters);
        }

        /// <inheritdoc />
        public override T ExecuteScalar<T>(int timeoutSec, string procedureName, params object[] commandParameters)
        {
            return dbConnectionProvider.ExecuteScalar<T>(this.ConnectionString, CommandType.StoredProcedure, timeoutSec, this.DatabaseOwner + procedureName, commandParameters);
        }

        /// <inheritdoc />
        public override string ExecuteScript(string script)
        {
            return this.ExecuteScript(script, 0);
        }

        /// <inheritdoc />
        public override string ExecuteScript(string script, int timeoutSec)
        {
            return ExecuteScriptInternal(this.UpgradeConnectionString, script, timeoutSec);
        }

        /// <inheritdoc />
        [SuppressMessage("Microsoft.Naming", "CA1725:ParameterNamesShouldMatchBaseDeclaration", Justification = "Breaking change")]
        public override string ExecuteScript(string connectionString, string script)
        {
            return ExecuteScriptInternal(connectionString, script);
        }

        /// <inheritdoc />
        [SuppressMessage("Microsoft.Naming", "CA1725:ParameterNamesShouldMatchBaseDeclaration", Justification = "Breaking change")]
        public override string ExecuteScript(string connectionString, string script, int timeoutSec)
        {
            return ExecuteScriptInternal(connectionString, script, timeoutSec);
        }

        /// <inheritdoc />
        public override IDataReader ExecuteSQL(string sql)
        {
            return ExecuteSQLInternal(this.ConnectionString, sql);
        }

        /// <inheritdoc />
        public override IDataReader ExecuteSQL(string sql, int timeoutSec)
        {
            return ExecuteSQLInternal(this.ConnectionString, sql, timeoutSec);
        }

        /// <inheritdoc />
        public override IDataReader ExecuteSQLTemp(string connectionString, string sql)
        {
            return this.ExecuteSQLTemp(connectionString, sql, out _);
        }

        /// <inheritdoc />
        public override IDataReader ExecuteSQLTemp(string connectionString, string sql, int timeoutSec)
        {
            return this.ExecuteSQLTemp(connectionString, sql, timeoutSec, out _);
        }

        /// <inheritdoc />
        public override IDataReader ExecuteSQLTemp(string connectionString, string sql, out string errorMessage)
        {
            return ExecuteSQLInternal(connectionString, sql, 0, out errorMessage);
        }

        /// <inheritdoc />
        public override IDataReader ExecuteSQLTemp(string connectionString, string sql, int timeoutSec, out string errorMessage)
        {
            return ExecuteSQLInternal(connectionString, sql, timeoutSec, out errorMessage);
        }

        /// <inheritdoc />
        public override DbTransaction GetTransaction()
        {
            var conn = new NpgsqlConnection(this.UpgradeConnectionString);
            conn.Open();
            return conn.BeginTransaction();
        }

        /// <inheritdoc />
        public override DbConnectionStringBuilder GetConnectionStringBuilder()
        {
            return new NpgsqlConnectionStringBuilder();
        }

        /// <inheritdoc />
        public override string GetProviderPath()
        {
            string path = this.ProviderPath;
            if (!string.IsNullOrEmpty(path))
            {
                path = HostingEnvironment.MapPath(path);
                if (Directory.Exists(path))
                {
                    if (!this.IsConnectionValid)
                    {
                        path = "ERROR: Could not connect to database specified in connectionString for PostgresDataProvider";
                    }
                }
                else
                {
                    path = "ERROR: providerPath folder " + path +
                           " specified for PostgresDataProvider does not exist on web server";
                }
            }
            else
            {
                path = "ERROR: providerPath folder value not specified in web.config for PostgresDataProvider";
            }

            return path;
        }

        /// <inheritdoc />
        public override string TestDatabaseConnection(DbConnectionStringBuilder builder, string owner, string qualifier)
        {
            var npgsqlBuilder = builder as NpgsqlConnectionStringBuilder;
            string connectionString = Null.NullString;
            if (npgsqlBuilder != null)
            {
                connectionString = npgsqlBuilder.ConnectionString;
                IDataReader dr = null;
                try
                {
                    // Qualifier ignored for Postgres.
                    var ownerPrefix = string.IsNullOrEmpty(owner) ? string.Empty : (owner.EndsWith(".", StringComparison.Ordinal) ? owner : owner + ".");
                    dr = dbConnectionProvider.ExecuteReader(connectionString, CommandType.StoredProcedure, 0, ownerPrefix + "GetDatabaseVersion");
                }
                catch (PostgresException ex) when (ex.SqlState == "42883" || ex.SqlState == "42P01")
                {
                    // Function/table does not exist yet — connection is still valid during install.
                }
                catch (Exception ex)
                {
                    return "ERROR:" + ex.Message;
                }
                finally
                {
                    CBO.CloseDataReader(dr, true);
                }
            }

            return connectionString;
        }

        private static string ReplaceTokens(string sql, string databaseOwner)
        {
            return sql.Replace("{databaseOwner}", databaseOwner ?? string.Empty)
                .Replace("{objectQualifier}", string.Empty);
        }

        private static string ExecuteScriptInternal(string connectionString, string script, int timeoutSec = 0)
        {
            string exceptions = string.Empty;
            var owner = DataProvider.Instance()?.DatabaseOwner ?? "dbo.";

            var sqlDelimiterRegex = RegexUtils.GetCachedRegex(ScriptDelimiter, RegexOptions.IgnoreCase | RegexOptions.Multiline);
            string[] sqlStatements = sqlDelimiterRegex.Split(script);
            foreach (string statement in sqlStatements)
            {
                var sql = statement.Trim();
                if (!string.IsNullOrEmpty(sql))
                {
                    sql = ReplaceTokens(sql, owner);

                    try
                    {
                        dbConnectionProvider.ExecuteNonQuery(connectionString, CommandType.Text, timeoutSec, sql);
                    }
                    catch (Exception objException)
                    {
                        exceptions += objException + Environment.NewLine + Environment.NewLine + sql + Environment.NewLine + Environment.NewLine;
                    }
                }
            }

            // Seed scripts insert explicit identity values; advance sequences so later
            // INSERTs (e.g. RegisterAssembly) do not collide with PK values.
            try
            {
                SyncIdentitySequences(connectionString, timeoutSec);
            }
            catch (Exception ex)
            {
                exceptions += ex + Environment.NewLine + Environment.NewLine;
            }

            return exceptions;
        }

        private static void SyncIdentitySequences(string connectionString, int timeoutSec)
        {
            const string sql = @"
DO $sync$
DECLARE
  r record;
  seq regclass;
  max_id bigint;
BEGIN
  FOR r IN
    SELECT n.nspname AS schema_name, c.relname AS table_name, a.attname AS column_name
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped
    WHERE c.relkind = 'r'
      AND n.nspname NOT IN ('pg_catalog', 'information_schema')
      AND a.attidentity IN ('a', 'd')
  LOOP
    seq := pg_get_serial_sequence(format('%I.%I', r.schema_name, r.table_name), r.column_name);
    IF seq IS NULL THEN
      CONTINUE;
    END IF;
    EXECUTE format('SELECT COALESCE(MAX(%I), 0) FROM %I.%I', r.column_name, r.schema_name, r.table_name)
      INTO max_id;
    IF max_id > 0 THEN
      PERFORM setval(seq, max_id, true);
    END IF;
  END LOOP;
END
$sync$;";
            dbConnectionProvider.ExecuteNonQuery(connectionString, CommandType.Text, timeoutSec, sql);
        }

        private static IDataReader ExecuteSQLInternal(string connectionString, string sql, int timeoutSec = 0)
        {
            return ExecuteSQLInternal(connectionString, sql, timeoutSec, out _);
        }

        private static IDataReader ExecuteSQLInternal(string connectionString, string sql, int timeoutSec, out string errorMessage)
        {
            try
            {
                var owner = DataProvider.Instance()?.DatabaseOwner ?? "dbo.";
                sql = ReplaceTokens(sql, owner);
                errorMessage = string.Empty;

                if (string.IsNullOrEmpty(connectionString))
                {
                    throw new ArgumentNullException(nameof(connectionString));
                }

                return dbConnectionProvider.ExecuteSql(connectionString, CommandType.Text, timeoutSec, sql);
            }
            catch (Exception ex)
            {
                errorMessage = ex.ToString();
            }

            errorMessage += Environment.NewLine + Environment.NewLine + sql + Environment.NewLine + Environment.NewLine;
            return null;
        }

        private bool CanConnect()
        {
            try
            {
                this.ExecuteNonQuery("GetDatabaseVersion");
                return true;
            }
            catch (PostgresException ex) when (ex.SqlState == "42883" || ex.SqlState == "42P01")
            {
                // Missing function during fresh install is acceptable.
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static DataTableReader EmptyReader(params string[] columns)
        {
            var table = new DataTable();
            foreach (var column in columns)
            {
                table.Columns.Add(column, typeof(int));
            }

            return table.CreateDataReader();
        }
    }
}
