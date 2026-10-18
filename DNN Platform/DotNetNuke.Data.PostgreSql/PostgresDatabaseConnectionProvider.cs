// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information

namespace DotNetNuke.Data.PostgreSql
{
    using System;
    using System.Collections.Generic;
    using System.Data;
    using System.Globalization;
    using System.Linq;
    using System.Text;

    using Npgsql;

    /// <summary>A <see cref="DatabaseConnectionProvider"/> implementation for PostgreSQL via Npgsql.</summary>
    public class PostgresDatabaseConnectionProvider : DatabaseConnectionProvider
    {
        private static readonly char[] NameSeparators = { '.' };

        /// <inheritdoc />
        public override int ExecuteNonQuery(string connectionString, CommandType commandType, int commandTimeout, string query)
        {
            using (var connection = new NpgsqlConnection(connectionString))
            using (var command = CreateCommand(connection, commandType, commandTimeout, query))
            {
                connection.Open();
                return command.ExecuteNonQuery();
            }
        }

        /// <inheritdoc />
        public override void ExecuteNonQuery(string connectionString, CommandType commandType, int commandTimeout, string procedure, object[] commandParameters)
        {
            using (var connection = new NpgsqlConnection(connectionString))
            using (var command = CreateProcedureCommand(connection, commandType, commandTimeout, procedure, commandParameters, forReader: false))
            {
                connection.Open();
                command.ExecuteNonQuery();
            }
        }

        /// <inheritdoc />
        public override IDataReader ExecuteSql(string connectionString, CommandType commandType, int commandTimeout, string query)
        {
            var connection = new NpgsqlConnection(connectionString);
            var command = CreateCommand(connection, commandType, commandTimeout, query);
            connection.Open();
            return command.ExecuteReader(CommandBehavior.CloseConnection);
        }

        /// <inheritdoc />
        public override IDataReader ExecuteReader(string connectionString, CommandType commandType, int commandTimeout, string procedureName, params object[] commandParameters)
        {
            var connection = new NpgsqlConnection(connectionString);
            var command = CreateProcedureCommand(connection, commandType, commandTimeout, procedureName, commandParameters, forReader: true);
            connection.Open();
            return command.ExecuteReader(CommandBehavior.CloseConnection);
        }

        /// <inheritdoc />
        public override T ExecuteScalar<T>(string connectionString, CommandType commandType, int commandTimeout, string procedureName, params object[] commandParameters)
        {
            using (var connection = new NpgsqlConnection(connectionString))
            using (var command = CreateProcedureCommand(connection, commandType, commandTimeout, procedureName, commandParameters, forReader: true))
            {
                connection.Open();
                var result = command.ExecuteScalar();
                if (result == null || result == DBNull.Value)
                {
                    return default;
                }

                if (result is T typed)
                {
                    return typed;
                }

                return (T)Convert.ChangeType(result, typeof(T), CultureInfo.InvariantCulture);
            }
        }

        /// <inheritdoc />
        public override void BulkInsert(string connectionString, int commandTimeout, string procedureName, string tableParameterName, DataTable dataTable)
        {
            this.BulkInsert(connectionString, commandTimeout, procedureName, tableParameterName, dataTable, null);
        }

        /// <inheritdoc />
        public override void BulkInsert(string connectionString, int commandTimeout, string procedureName, string tableParameterName, DataTable dataTable, Dictionary<string, object> commandParameters)
        {
            if (dataTable == null || dataTable.Rows.Count == 0)
            {
                return;
            }

            var tempTable = "temp_bulk_" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
            using (var connection = new NpgsqlConnection(connectionString))
            {
                connection.Open();
                using (var createCmd = connection.CreateCommand())
                {
                    createCmd.CommandText = BuildCreateTempTableSql(tempTable, dataTable);
                    createCmd.ExecuteNonQuery();
                }

                using (var writer = connection.BeginBinaryImport($"COPY {tempTable} FROM STDIN (FORMAT BINARY)"))
                {
                    foreach (DataRow row in dataTable.Rows)
                    {
                        writer.StartRow();
                        for (int i = 0; i < dataTable.Columns.Count; i++)
                        {
                            var value = row[i];
                            if (value == null || value == DBNull.Value)
                            {
                                writer.WriteNull();
                            }
                            else
                            {
                                writer.Write(value);
                            }
                        }
                    }

                    writer.Complete();
                }

                using (var callCmd = connection.CreateCommand())
                {
                    if (commandTimeout > 0)
                    {
                        callCmd.CommandTimeout = commandTimeout;
                    }

                    var args = new List<string> { $"'{tempTable}'" };
                    if (commandParameters != null)
                    {
                        int index = 0;
                        foreach (var pair in commandParameters)
                        {
                            var name = "p" + index.ToString(CultureInfo.InvariantCulture);
                            callCmd.Parameters.AddWithValue(name, pair.Value ?? DBNull.Value);
                            args.Add("@" + name);
                            index++;
                        }
                    }

                    callCmd.CommandText = $"SELECT {QuoteQualifiedName(procedureName)}({string.Join(", ", args)})";
                    callCmd.ExecuteNonQuery();
                }

                using (var dropCmd = connection.CreateCommand())
                {
                    dropCmd.CommandText = $"DROP TABLE IF EXISTS {tempTable}";
                    dropCmd.ExecuteNonQuery();
                }
            }
        }

        private static NpgsqlCommand CreateCommand(NpgsqlConnection connection, CommandType commandType, int commandTimeout, string query)
        {
            var command = connection.CreateCommand();
            command.CommandType = CommandType.Text;
            command.CommandText = query;
            if (commandTimeout > 0)
            {
                command.CommandTimeout = commandTimeout;
            }

            return command;
        }

        private static NpgsqlCommand CreateProcedureCommand(NpgsqlConnection connection, CommandType commandType, int commandTimeout, string procedureName, object[] commandParameters, bool forReader)
        {
            var command = connection.CreateCommand();
            command.CommandType = CommandType.Text;
            if (commandTimeout > 0)
            {
                command.CommandTimeout = commandTimeout;
            }

            var qualified = QuoteQualifiedName(procedureName);
            var args = commandParameters ?? Array.Empty<object>();
            var sqlArgs = new string[args.Length];
            for (int i = 0; i < args.Length; i++)
            {
                var normalized = NormalizeParameter(args[i]);

                // Prepared-statement NULL is type "unknown" and breaks PG function resolution when
                // other args are typed. A literal NULL in the SQL coerces to any parameter type.
                if (normalized == null || normalized == DBNull.Value)
                {
                    sqlArgs[i] = "NULL";
                    continue;
                }

                var name = "p" + i.ToString(CultureInfo.InvariantCulture);
                sqlArgs[i] = "@" + name;
                AddTypedParameter(command, name, normalized);
            }

            var argList = string.Join(", ", sqlArgs);
            command.CommandText = forReader
                ? $"SELECT * FROM {qualified}({argList})"
                : $"SELECT {qualified}({argList})";

            return command;
        }

        private static object NormalizeParameter(object value)
        {
            if (value == null)
            {
                return DBNull.Value;
            }

            if (value is IDataParameter dataParameter)
            {
                return dataParameter.Value ?? DBNull.Value;
            }

            return value;
        }

        /// <summary>
        /// Maps CLR values to Npgsql types that match our PL/pgSQL signatures
        /// (timestamp without time zone, numeric) so function overload resolution succeeds.
        /// </summary>
        private static void AddTypedParameter(NpgsqlCommand command, string name, object value)
        {
            if (value is DateTime dateTime)
            {
                // Scripts use timestamp without time zone; default DateTime mapping is timestamptz.
                command.Parameters.Add(new NpgsqlParameter(name, NpgsqlTypes.NpgsqlDbType.Timestamp)
                {
                    Value = DateTime.SpecifyKind(dateTime, DateTimeKind.Unspecified),
                });
                return;
            }

            if (value is DateTimeOffset dateTimeOffset)
            {
                command.Parameters.Add(new NpgsqlParameter(name, NpgsqlTypes.NpgsqlDbType.Timestamp)
                {
                    Value = DateTime.SpecifyKind(dateTimeOffset.DateTime, DateTimeKind.Unspecified),
                });
                return;
            }

            if (value is Guid)
            {
                command.Parameters.Add(new NpgsqlParameter(name, NpgsqlTypes.NpgsqlDbType.Uuid) { Value = value });
                return;
            }

            // C# often passes double for SQL money/int (e.g. HostFee/HostSpace); numeric coerces to both.
            if (value is double || value is float)
            {
                command.Parameters.Add(new NpgsqlParameter(name, NpgsqlTypes.NpgsqlDbType.Numeric)
                {
                    Value = Convert.ToDecimal(value, CultureInfo.InvariantCulture),
                });
                return;
            }

            command.Parameters.AddWithValue(name, value);
        }

        private static string QuoteQualifiedName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return name;
            }

            // Names arrive as "dbo.GetDatabaseVersion" or "dbo.dnn_Get..." — quote each part.
            var parts = name.Split(NameSeparators, StringSplitOptions.RemoveEmptyEntries);
            var quoted = parts.Select(p =>
            {
                var trimmed = p.Trim().Trim('[', ']', '"');
                return "\"" + trimmed.Replace("\"", "\"\"") + "\"";
            });
            return string.Join(".", quoted);
        }

        private static string BuildCreateTempTableSql(string tableName, DataTable dataTable)
        {
            var sb = new StringBuilder();
            sb.Append("CREATE TEMP TABLE ").Append(tableName).Append(" (");
            for (int i = 0; i < dataTable.Columns.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }

                var column = dataTable.Columns[i];
                sb.Append('"').Append(column.ColumnName.Replace("\"", "\"\"")).Append("\" ")
                    .Append(MapClrTypeToPg(column.DataType));
            }

            sb.Append(')');
            return sb.ToString();
        }

        private static string MapClrTypeToPg(Type type)
        {
            if (type == typeof(int) || type == typeof(int?))
            {
                return "integer";
            }

            if (type == typeof(long) || type == typeof(long?))
            {
                return "bigint";
            }

            if (type == typeof(bool) || type == typeof(bool?))
            {
                return "boolean";
            }

            if (type == typeof(DateTime) || type == typeof(DateTime?))
            {
                return "timestamp";
            }

            if (type == typeof(Guid) || type == typeof(Guid?))
            {
                return "uuid";
            }

            if (type == typeof(decimal) || type == typeof(decimal?))
            {
                return "numeric";
            }

            if (type == typeof(double) || type == typeof(float) || type == typeof(double?) || type == typeof(float?))
            {
                return "double precision";
            }

            if (type == typeof(byte[]))
            {
                return "bytea";
            }

            return "text";
        }
    }
}
