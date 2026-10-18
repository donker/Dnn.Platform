// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information

namespace DotNetNuke.Data.PostgreSql
{
    using System;
    using System.Collections.Specialized;
    using System.Configuration;
    using System.Configuration.Provider;
    using System.Data;
    using System.Globalization;
    using System.Security.Cryptography;
    using System.Text;
    using System.Web.Security;

    using Npgsql;

    /// <summary>
    /// ASP.NET <see cref="MembershipProvider"/> for PostgreSQL, compatible with DNN host login
    /// when wired as the default <c>system.web/membership</c> provider.
    /// </summary>
    public class PostgresMembershipProvider : MembershipProvider
    {
        private const string UserSelectSql = @"
SELECT u.""UserName"", m.""Email"", m.""PasswordQuestion"", m.""Comment"", m.""IsApproved"", m.""IsLockedOut"",
       u.""UserId"", m.""CreateDate"", m.""LastLoginDate"", u.""LastActivityDate"",
       m.""LastPasswordChangedDate"", m.""LastLockoutDate""
FROM dbo.aspnet_Users u
JOIN dbo.aspnet_Membership m ON u.""UserId"" = m.""UserId""";

        private string applicationName = "DotNetNuke";
        private string connectionString;
        private bool enablePasswordReset = true;
        private bool enablePasswordRetrieval;
        private int maxInvalidPasswordAttempts = 5;
        private int minRequiredNonAlphanumericCharacters;
        private int minRequiredPasswordLength = 7;
        private int passwordAttemptWindow = 10;
        private MembershipPasswordFormat passwordFormat = MembershipPasswordFormat.Hashed;
        private string passwordStrengthRegularExpression = string.Empty;
        private bool requiresQuestionAndAnswer;
        private bool requiresUniqueEmail;

        /// <inheritdoc />
        public override string ApplicationName
        {
            get => this.applicationName;
            set => this.applicationName = value;
        }

        /// <inheritdoc />
        public override bool EnablePasswordReset => this.enablePasswordReset;

        /// <inheritdoc />
        public override bool EnablePasswordRetrieval => this.enablePasswordRetrieval;

        /// <inheritdoc />
        public override bool RequiresQuestionAndAnswer => this.requiresQuestionAndAnswer;

        /// <inheritdoc />
        public override bool RequiresUniqueEmail => this.requiresUniqueEmail;

        /// <inheritdoc />
        public override int MaxInvalidPasswordAttempts => this.maxInvalidPasswordAttempts;

        /// <inheritdoc />
        public override int PasswordAttemptWindow => this.passwordAttemptWindow;

        /// <inheritdoc />
        public override int MinRequiredNonAlphanumericCharacters => this.minRequiredNonAlphanumericCharacters;

        /// <inheritdoc />
        public override int MinRequiredPasswordLength => this.minRequiredPasswordLength;

        /// <inheritdoc />
        public override string PasswordStrengthRegularExpression => this.passwordStrengthRegularExpression;

        /// <inheritdoc />
        public override MembershipPasswordFormat PasswordFormat => this.passwordFormat;

        /// <inheritdoc />
        public override void Initialize(string name, NameValueCollection config)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            if (string.IsNullOrEmpty(name))
            {
                name = "PostgresMembershipProvider";
            }

            base.Initialize(name, config);

            this.applicationName = config["applicationName"] ?? "DotNetNuke";
            this.enablePasswordReset = GetBoolean(config, "enablePasswordReset", true);
            this.enablePasswordRetrieval = GetBoolean(config, "enablePasswordRetrieval", false);
            this.requiresQuestionAndAnswer = GetBoolean(config, "requiresQuestionAndAnswer", false);
            this.requiresUniqueEmail = GetBoolean(config, "requiresUniqueEmail", false);
            this.maxInvalidPasswordAttempts = GetInt(config, "maxInvalidPasswordAttempts", 5);
            this.passwordAttemptWindow = GetInt(config, "passwordAttemptWindow", 10);
            this.minRequiredNonAlphanumericCharacters = GetInt(config, "minRequiredNonalphanumericCharacters", 0);
            this.minRequiredPasswordLength = GetInt(config, "minRequiredPasswordLength", 7);
            this.passwordStrengthRegularExpression = config["passwordStrengthRegularExpression"] ?? string.Empty;

            var format = config["passwordFormat"];
            if (!string.IsNullOrEmpty(format))
            {
                this.passwordFormat = (MembershipPasswordFormat)Enum.Parse(typeof(MembershipPasswordFormat), format, true);
            }

            var connectionStringName = config["connectionStringName"];
            if (string.IsNullOrEmpty(connectionStringName))
            {
                throw new ProviderException("connectionStringName attribute is required for PostgresMembershipProvider.");
            }

            var settings = ConfigurationManager.ConnectionStrings[connectionStringName];
            if (settings == null || string.IsNullOrEmpty(settings.ConnectionString))
            {
                throw new ProviderException($"Connection string '{connectionStringName}' was not found.");
            }

            this.connectionString = settings.ConnectionString;
        }

        /// <inheritdoc />
        public override MembershipUser CreateUser(
            string username,
            string password,
            string email,
            string passwordQuestion,
            string passwordAnswer,
            bool isApproved,
            object providerUserKey,
            out MembershipCreateStatus status)
        {
            if (password == null || !this.ValidatePasswordComplexity(password))
            {
                status = MembershipCreateStatus.InvalidPassword;
                return null;
            }

            if (this.requiresUniqueEmail && !string.IsNullOrEmpty(this.GetUserNameByEmail(email)))
            {
                status = MembershipCreateStatus.DuplicateEmail;
                return null;
            }

            if (this.GetUser(username, false) != null)
            {
                status = MembershipCreateStatus.DuplicateUserName;
                return null;
            }

            var userId = providerUserKey as Guid? ?? Guid.NewGuid();
            var salt = GenerateSalt();
            var encodedPassword = this.EncodePassword(password, salt);
            var now = DateTime.UtcNow;

            using (var connection = new NpgsqlConnection(this.connectionString))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    var applicationId = this.EnsureApplication(connection, transaction);

                    using (var cmd = connection.CreateCommand())
                    {
                        cmd.Transaction = transaction;
                        cmd.CommandText = @"
INSERT INTO dbo.aspnet_Users (""ApplicationId"", ""UserId"", ""UserName"", ""LoweredUserName"", ""IsAnonymous"", ""LastActivityDate"")
VALUES (@appId, @userId, @userName, @lowered, FALSE, @now);";
                        cmd.Parameters.AddWithValue("appId", applicationId);
                        cmd.Parameters.AddWithValue("userId", userId);
                        cmd.Parameters.AddWithValue("userName", username);
                        cmd.Parameters.AddWithValue("lowered", username.ToLowerInvariant());
                        cmd.Parameters.AddWithValue("now", now);
                        cmd.ExecuteNonQuery();
                    }

                    using (var cmd = connection.CreateCommand())
                    {
                        cmd.Transaction = transaction;
                        cmd.CommandText = @"
INSERT INTO dbo.aspnet_Membership (
    ""ApplicationId"", ""UserId"", ""Password"", ""PasswordFormat"", ""PasswordSalt"", ""Email"", ""LoweredEmail"",
    ""PasswordQuestion"", ""PasswordAnswer"", ""IsApproved"", ""IsLockedOut"", ""CreateDate"", ""LastLoginDate"",
    ""LastPasswordChangedDate"", ""LastLockoutDate"", ""FailedPasswordAttemptCount"",
    ""FailedPasswordAttemptWindowStart"", ""FailedPasswordAnswerAttemptCount"",
    ""FailedPasswordAnswerAttemptWindowStart"", ""Comment"")
VALUES (
    @appId, @userId, @password, @format, @salt, @email, @loweredEmail,
    @question, @answer, @approved, FALSE, @now, @now,
    @now, '1754-01-01', 0,
    '1754-01-01', 0,
    '1754-01-01', NULL);";
                        cmd.Parameters.AddWithValue("appId", applicationId);
                        cmd.Parameters.AddWithValue("userId", userId);
                        cmd.Parameters.AddWithValue("password", encodedPassword);
                        cmd.Parameters.AddWithValue("format", (int)this.passwordFormat);
                        cmd.Parameters.AddWithValue("salt", salt);
                        cmd.Parameters.AddWithValue("email", (object)email ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("loweredEmail", string.IsNullOrEmpty(email) ? (object)DBNull.Value : email.ToLowerInvariant());
                        cmd.Parameters.AddWithValue("question", (object)passwordQuestion ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("answer", (object)passwordAnswer ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("approved", isApproved);
                        cmd.Parameters.AddWithValue("now", now);
                        cmd.ExecuteNonQuery();
                    }

                    transaction.Commit();
                }
            }

            status = MembershipCreateStatus.Success;
            return this.GetUser(username, false);
        }

        /// <inheritdoc />
        public override bool ChangePassword(string username, string oldPassword, string newPassword)
        {
            if (!this.ValidateUser(username, oldPassword))
            {
                return false;
            }

            if (!this.ValidatePasswordComplexity(newPassword))
            {
                return false;
            }

            return this.SetPasswordInternal(username, newPassword);
        }

        /// <inheritdoc />
        public override bool ChangePasswordQuestionAndAnswer(string username, string password, string newPasswordQuestion, string newPasswordAnswer)
        {
            if (!this.ValidateUser(username, password))
            {
                return false;
            }

            using (var connection = new NpgsqlConnection(this.connectionString))
            using (var cmd = connection.CreateCommand())
            {
                connection.Open();
                cmd.CommandText = @"
UPDATE dbo.aspnet_Membership m
SET ""PasswordQuestion"" = @q, ""PasswordAnswer"" = @a
FROM dbo.aspnet_Users u
WHERE m.""UserId"" = u.""UserId"" AND lower(u.""UserName"") = lower(@username);";
                cmd.Parameters.AddWithValue("q", (object)newPasswordQuestion ?? DBNull.Value);
                cmd.Parameters.AddWithValue("a", (object)newPasswordAnswer ?? DBNull.Value);
                cmd.Parameters.AddWithValue("username", username);
                return cmd.ExecuteNonQuery() > 0;
            }
        }

        /// <inheritdoc />
        public override string GetPassword(string username, string answer)
        {
            if (!this.enablePasswordRetrieval)
            {
                throw new ProviderException("Password retrieval is not enabled.");
            }

            if (this.passwordFormat == MembershipPasswordFormat.Hashed)
            {
                throw new ProviderException("Cannot retrieve hashed passwords.");
            }

            using (var connection = new NpgsqlConnection(this.connectionString))
            using (var cmd = connection.CreateCommand())
            {
                connection.Open();
                cmd.CommandText = @"
SELECT m.""Password"", m.""PasswordSalt"", m.""PasswordFormat""
FROM dbo.aspnet_Membership m
JOIN dbo.aspnet_Users u ON m.""UserId"" = u.""UserId""
WHERE lower(u.""UserName"") = lower(@username);";
                cmd.Parameters.AddWithValue("username", username);
                using (var reader = cmd.ExecuteReader())
                {
                    if (!reader.Read())
                    {
                        return null;
                    }

                    return reader.GetString(0);
                }
            }
        }

        /// <inheritdoc />
        public override string ResetPassword(string username, string answer)
        {
            if (!this.enablePasswordReset)
            {
                throw new NotSupportedException("Password reset is not enabled.");
            }

            var newPassword = Membership.GeneratePassword(this.minRequiredPasswordLength, this.minRequiredNonAlphanumericCharacters);
            if (!this.SetPasswordInternal(username, newPassword))
            {
                throw new MembershipPasswordException("Unable to reset password.");
            }

            return newPassword;
        }

        /// <inheritdoc />
        public override void UpdateUser(MembershipUser user)
        {
            if (user == null)
            {
                throw new ArgumentNullException(nameof(user));
            }

            using (var connection = new NpgsqlConnection(this.connectionString))
            {
                connection.Open();
                using (var cmd = connection.CreateCommand())
                {
                    cmd.CommandText = @"
UPDATE dbo.aspnet_Membership m
SET ""Email"" = @email, ""LoweredEmail"" = @loweredEmail, ""Comment"" = @comment,
    ""IsApproved"" = @approved, ""LastLoginDate"" = @lastLogin
FROM dbo.aspnet_Users u
WHERE m.""UserId"" = u.""UserId"" AND lower(u.""UserName"") = lower(@username);";
                    cmd.Parameters.AddWithValue("email", (object)user.Email ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("loweredEmail", string.IsNullOrEmpty(user.Email) ? (object)DBNull.Value : user.Email.ToLowerInvariant());
                    cmd.Parameters.AddWithValue("comment", (object)user.Comment ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("approved", user.IsApproved);
                    cmd.Parameters.AddWithValue("lastLogin", user.LastLoginDate);
                    cmd.Parameters.AddWithValue("username", user.UserName);
                    cmd.ExecuteNonQuery();
                }

                using (var cmd = connection.CreateCommand())
                {
                    cmd.CommandText = @"
UPDATE dbo.aspnet_Users
SET ""LastActivityDate"" = @activity
WHERE lower(""UserName"") = lower(@username);";
                    cmd.Parameters.AddWithValue("activity", user.LastActivityDate);
                    cmd.Parameters.AddWithValue("username", user.UserName);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        /// <inheritdoc />
        public override bool ValidateUser(string username, string password)
        {
            using (var connection = new NpgsqlConnection(this.connectionString))
            using (var cmd = connection.CreateCommand())
            {
                connection.Open();
                cmd.CommandText = @"
SELECT m.""Password"", m.""PasswordSalt"", m.""PasswordFormat"", m.""IsApproved"", m.""IsLockedOut"",
       m.""FailedPasswordAttemptCount"", m.""FailedPasswordAttemptWindowStart"", m.""UserId""
FROM dbo.aspnet_Membership m
JOIN dbo.aspnet_Users u ON m.""UserId"" = u.""UserId""
WHERE lower(u.""UserName"") = lower(@username);";
                cmd.Parameters.AddWithValue("username", username);

                string storedPassword;
                string salt;
                int format;
                bool isApproved;
                bool isLockedOut;
                int failedCount;
                DateTime windowStart;
                Guid userId;

                using (var reader = cmd.ExecuteReader())
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    storedPassword = reader.GetString(0);
                    salt = reader.GetString(1);
                    format = reader.GetInt32(2);
                    isApproved = reader.GetBoolean(3);
                    isLockedOut = reader.GetBoolean(4);
                    failedCount = reader.GetInt32(5);
                    windowStart = reader.GetDateTime(6);
                    userId = reader.GetGuid(7);
                }

                if (isLockedOut || !isApproved)
                {
                    return false;
                }

                var encoded = this.EncodePassword(password, salt, (MembershipPasswordFormat)format);
                if (string.Equals(encoded, storedPassword, StringComparison.Ordinal))
                {
                    this.UpdateLoginSuccess(connection, userId);
                    return true;
                }

                this.UpdateLoginFailure(connection, userId, failedCount, windowStart);
                return false;
            }
        }

        /// <inheritdoc />
        public override bool UnlockUser(string userName)
        {
            using (var connection = new NpgsqlConnection(this.connectionString))
            using (var cmd = connection.CreateCommand())
            {
                connection.Open();
                cmd.CommandText = @"
UPDATE dbo.aspnet_Membership m
SET ""IsLockedOut"" = FALSE, ""FailedPasswordAttemptCount"" = 0,
    ""FailedPasswordAttemptWindowStart"" = '1754-01-01',
    ""FailedPasswordAnswerAttemptCount"" = 0,
    ""FailedPasswordAnswerAttemptWindowStart"" = '1754-01-01',
    ""LastLockoutDate"" = '1754-01-01'
FROM dbo.aspnet_Users u
WHERE m.""UserId"" = u.""UserId"" AND lower(u.""UserName"") = lower(@username);";
                cmd.Parameters.AddWithValue("username", userName);
                return cmd.ExecuteNonQuery() > 0;
            }
        }

        /// <inheritdoc />
        public override MembershipUser GetUser(object providerUserKey, bool userIsOnline)
        {
            if (providerUserKey == null)
            {
                return null;
            }

            using (var connection = new NpgsqlConnection(this.connectionString))
            using (var cmd = connection.CreateCommand())
            {
                connection.Open();
                cmd.CommandText = UserSelectSql + " WHERE u.\"UserId\" = @userId";
                cmd.Parameters.AddWithValue("userId", (Guid)providerUserKey);
                return this.ReadUser(cmd, userIsOnline);
            }
        }

        /// <inheritdoc />
        public override MembershipUser GetUser(string username, bool userIsOnline)
        {
            using (var connection = new NpgsqlConnection(this.connectionString))
            using (var cmd = connection.CreateCommand())
            {
                connection.Open();
                cmd.CommandText = UserSelectSql + " WHERE lower(u.\"UserName\") = lower(@username)";
                cmd.Parameters.AddWithValue("username", username);
                return this.ReadUser(cmd, userIsOnline);
            }
        }

        /// <inheritdoc />
        public override string GetUserNameByEmail(string email)
        {
            using (var connection = new NpgsqlConnection(this.connectionString))
            using (var cmd = connection.CreateCommand())
            {
                connection.Open();
                cmd.CommandText = @"
SELECT u.""UserName""
FROM dbo.aspnet_Users u
JOIN dbo.aspnet_Membership m ON u.""UserId"" = m.""UserId""
WHERE m.""LoweredEmail"" = lower(@email)
LIMIT 1;";
                cmd.Parameters.AddWithValue("email", email ?? string.Empty);
                return cmd.ExecuteScalar() as string;
            }
        }

        /// <inheritdoc />
        public override bool DeleteUser(string username, bool deleteAllRelatedData)
        {
            using (var connection = new NpgsqlConnection(this.connectionString))
            {
                connection.Open();
                Guid? userId = null;
                using (var cmd = connection.CreateCommand())
                {
                    cmd.CommandText = @"SELECT ""UserId"" FROM dbo.aspnet_Users WHERE lower(""UserName"") = lower(@username)";
                    cmd.Parameters.AddWithValue("username", username);
                    var result = cmd.ExecuteScalar();
                    if (result == null || result == DBNull.Value)
                    {
                        return false;
                    }

                    userId = (Guid)result;
                }

                using (var cmd = connection.CreateCommand())
                {
                    cmd.CommandText = @"DELETE FROM dbo.aspnet_Membership WHERE ""UserId"" = @userId";
                    cmd.Parameters.AddWithValue("userId", userId.Value);
                    cmd.ExecuteNonQuery();
                }

                using (var cmd = connection.CreateCommand())
                {
                    cmd.CommandText = @"DELETE FROM dbo.aspnet_Users WHERE ""UserId"" = @userId";
                    cmd.Parameters.AddWithValue("userId", userId.Value);
                    cmd.ExecuteNonQuery();
                }

                return true;
            }
        }

        /// <inheritdoc />
        public override MembershipUserCollection GetAllUsers(int pageIndex, int pageSize, out int totalRecords)
        {
            return this.FindUsersByName("%", pageIndex, pageSize, out totalRecords);
        }

        /// <inheritdoc />
        public override int GetNumberOfUsersOnline()
        {
            var window = TimeSpan.FromMinutes(Membership.UserIsOnlineTimeWindow);
            var since = DateTime.UtcNow.Subtract(window);
            using (var connection = new NpgsqlConnection(this.connectionString))
            using (var cmd = connection.CreateCommand())
            {
                connection.Open();
                cmd.CommandText = @"SELECT COUNT(*) FROM dbo.aspnet_Users WHERE ""LastActivityDate"" > @since";
                cmd.Parameters.AddWithValue("since", since);
                return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
        }

        /// <inheritdoc />
        public override MembershipUserCollection FindUsersByName(string usernameToMatch, int pageIndex, int pageSize, out int totalRecords)
        {
            return this.FindUsers(usernameToMatch, null, pageIndex, pageSize, out totalRecords);
        }

        /// <inheritdoc />
        public override MembershipUserCollection FindUsersByEmail(string emailToMatch, int pageIndex, int pageSize, out int totalRecords)
        {
            return this.FindUsers(null, emailToMatch, pageIndex, pageSize, out totalRecords);
        }

        private static bool GetBoolean(NameValueCollection config, string key, bool defaultValue)
        {
            var value = config[key];
            return string.IsNullOrEmpty(value) ? defaultValue : bool.Parse(value);
        }

        private static int GetInt(NameValueCollection config, string key, int defaultValue)
        {
            var value = config[key];
            return string.IsNullOrEmpty(value) ? defaultValue : int.Parse(value, CultureInfo.InvariantCulture);
        }

        private static string GenerateSalt()
        {
            var buffer = new byte[16];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(buffer);
            }

            return Convert.ToBase64String(buffer);
        }

        private Guid EnsureApplication(NpgsqlConnection connection, NpgsqlTransaction transaction)
        {
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = @"SELECT ""ApplicationId"" FROM dbo.aspnet_Applications WHERE ""LoweredApplicationName"" = lower(@name)";
                cmd.Parameters.AddWithValue("name", this.applicationName);
                var existing = cmd.ExecuteScalar();
                if (existing != null && existing != DBNull.Value)
                {
                    return (Guid)existing;
                }
            }

            var applicationId = Guid.NewGuid();
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = @"
INSERT INTO dbo.aspnet_Applications (""ApplicationId"", ""ApplicationName"", ""LoweredApplicationName"", ""Description"")
VALUES (@id, @name, lower(@name), NULL);";
                cmd.Parameters.AddWithValue("id", applicationId);
                cmd.Parameters.AddWithValue("name", this.applicationName);
                cmd.ExecuteNonQuery();
            }

            return applicationId;
        }

        private string EncodePassword(string password, string salt)
        {
            return this.EncodePassword(password, salt, this.passwordFormat);
        }

        private string EncodePassword(string password, string salt, MembershipPasswordFormat format)
        {
            if (format == MembershipPasswordFormat.Clear)
            {
                return password;
            }

            var saltBytes = Convert.FromBase64String(salt);
            var passwordBytes = Encoding.Unicode.GetBytes(password);
            var buffer = new byte[saltBytes.Length + passwordBytes.Length];
            Buffer.BlockCopy(saltBytes, 0, buffer, 0, saltBytes.Length);
            Buffer.BlockCopy(passwordBytes, 0, buffer, saltBytes.Length, passwordBytes.Length);

            if (format == MembershipPasswordFormat.Encrypted)
            {
                return Convert.ToBase64String(this.EncryptPassword(buffer));
            }

            // Hashed — use configured hash algorithm (SHA256 when hashAlgorithmType is set on membership).
            HashAlgorithm hash = HashAlgorithm.Create(Membership.HashAlgorithmType) ?? SHA256.Create();
            try
            {
                return Convert.ToBase64String(hash.ComputeHash(buffer));
            }
            finally
            {
                hash.Dispose();
            }
        }

        private bool ValidatePasswordComplexity(string password)
        {
            if (string.IsNullOrEmpty(password) || password.Length < this.minRequiredPasswordLength)
            {
                return false;
            }

            int nonAlpha = 0;
            foreach (var c in password)
            {
                if (!char.IsLetterOrDigit(c))
                {
                    nonAlpha++;
                }
            }

            return nonAlpha >= this.minRequiredNonAlphanumericCharacters;
        }

        private bool SetPasswordInternal(string username, string newPassword)
        {
            var salt = GenerateSalt();
            var encoded = this.EncodePassword(newPassword, salt);
            using (var connection = new NpgsqlConnection(this.connectionString))
            using (var cmd = connection.CreateCommand())
            {
                connection.Open();
                cmd.CommandText = @"
UPDATE dbo.aspnet_Membership m
SET ""Password"" = @password, ""PasswordSalt"" = @salt, ""PasswordFormat"" = @format,
    ""LastPasswordChangedDate"" = @now
FROM dbo.aspnet_Users u
WHERE m.""UserId"" = u.""UserId"" AND lower(u.""UserName"") = lower(@username);";
                cmd.Parameters.AddWithValue("password", encoded);
                cmd.Parameters.AddWithValue("salt", salt);
                cmd.Parameters.AddWithValue("format", (int)this.passwordFormat);
                cmd.Parameters.AddWithValue("now", DateTime.UtcNow);
                cmd.Parameters.AddWithValue("username", username);
                return cmd.ExecuteNonQuery() > 0;
            }
        }

        private void UpdateLoginSuccess(NpgsqlConnection connection, Guid userId)
        {
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = @"
UPDATE dbo.aspnet_Membership
SET ""LastLoginDate"" = @now, ""FailedPasswordAttemptCount"" = 0,
    ""FailedPasswordAttemptWindowStart"" = '1754-01-01'
WHERE ""UserId"" = @userId;
UPDATE dbo.aspnet_Users SET ""LastActivityDate"" = @now WHERE ""UserId"" = @userId;";
                cmd.Parameters.AddWithValue("now", DateTime.UtcNow);
                cmd.Parameters.AddWithValue("userId", userId);
                cmd.ExecuteNonQuery();
            }
        }

        private void UpdateLoginFailure(NpgsqlConnection connection, Guid userId, int failedCount, DateTime windowStart)
        {
            var now = DateTime.UtcNow;
            var window = TimeSpan.FromMinutes(this.passwordAttemptWindow);
            if (now - windowStart > window)
            {
                failedCount = 1;
                windowStart = now;
            }
            else
            {
                failedCount++;
            }

            var lockOut = failedCount >= this.maxInvalidPasswordAttempts;
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = @"
UPDATE dbo.aspnet_Membership
SET ""FailedPasswordAttemptCount"" = @count,
    ""FailedPasswordAttemptWindowStart"" = @window,
    ""IsLockedOut"" = @locked,
    ""LastLockoutDate"" = CASE WHEN @locked THEN @now ELSE ""LastLockoutDate"" END
WHERE ""UserId"" = @userId;";
                cmd.Parameters.AddWithValue("count", failedCount);
                cmd.Parameters.AddWithValue("window", windowStart);
                cmd.Parameters.AddWithValue("locked", lockOut);
                cmd.Parameters.AddWithValue("now", now);
                cmd.Parameters.AddWithValue("userId", userId);
                cmd.ExecuteNonQuery();
            }
        }

        private MembershipUser ReadUser(NpgsqlCommand cmd, bool userIsOnline)
        {
            using (var reader = cmd.ExecuteReader())
            {
                if (!reader.Read())
                {
                    return null;
                }

                var user = new MembershipUser(
                    this.Name,
                    reader.GetString(0),
                    reader.GetGuid(6),
                    reader.IsDBNull(1) ? null : reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.GetBoolean(4),
                    reader.GetBoolean(5),
                    reader.GetDateTime(7),
                    reader.GetDateTime(8),
                    reader.GetDateTime(9),
                    reader.GetDateTime(10),
                    reader.GetDateTime(11));

                if (userIsOnline)
                {
                    // Last activity already loaded; optional bump omitted for read-only GetUser.
                }

                return user;
            }
        }

        private MembershipUserCollection FindUsers(string usernameToMatch, string emailToMatch, int pageIndex, int pageSize, out int totalRecords)
        {
            var users = new MembershipUserCollection();
            using (var connection = new NpgsqlConnection(this.connectionString))
            {
                connection.Open();
                using (var countCmd = connection.CreateCommand())
                {
                    countCmd.CommandText = @"
SELECT COUNT(*)
FROM dbo.aspnet_Users u
JOIN dbo.aspnet_Membership m ON u.""UserId"" = m.""UserId""
WHERE (@username IS NULL OR u.""LoweredUserName"" LIKE lower(@username))
  AND (@email IS NULL OR m.""LoweredEmail"" LIKE lower(@email));";
                    countCmd.Parameters.AddWithValue("username", (object)usernameToMatch ?? DBNull.Value);
                    countCmd.Parameters.AddWithValue("email", (object)emailToMatch ?? DBNull.Value);
                    totalRecords = Convert.ToInt32(countCmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                }

                using (var cmd = connection.CreateCommand())
                {
                    cmd.CommandText = UserSelectSql + @"
WHERE (@username IS NULL OR u.""LoweredUserName"" LIKE lower(@username))
  AND (@email IS NULL OR m.""LoweredEmail"" LIKE lower(@email))
ORDER BY u.""UserName""
OFFSET @offset LIMIT @limit;";
                    cmd.Parameters.AddWithValue("username", (object)usernameToMatch ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("email", (object)emailToMatch ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("offset", pageIndex * pageSize);
                    cmd.Parameters.AddWithValue("limit", pageSize);
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            users.Add(new MembershipUser(
                                this.Name,
                                reader.GetString(0),
                                reader.GetGuid(6),
                                reader.IsDBNull(1) ? null : reader.GetString(1),
                                reader.IsDBNull(2) ? null : reader.GetString(2),
                                reader.IsDBNull(3) ? null : reader.GetString(3),
                                reader.GetBoolean(4),
                                reader.GetBoolean(5),
                                reader.GetDateTime(7),
                                reader.GetDateTime(8),
                                reader.GetDateTime(9),
                                reader.GetDateTime(10),
                                reader.GetDateTime(11)));
                        }
                    }
                }
            }

            return users;
        }
    }
}
