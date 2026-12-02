namespace Knowledge_Center_API.DataAccess
{
    public static class UserQueries
    {
        public static readonly string GetUserById = @"
            SELECT ""Id"", ""Username"", ""UserHandle"" FROM ""Users""
            WHERE ""Id"" = @Id;
        ";

        public static readonly string GetUserByUsername = @"
            SELECT ""Id"", ""Username"", ""UserHandle"" FROM ""Users""
            WHERE ""Username"" = @Username;
        ";

        public static readonly string GetAllUsers = @"
            SELECT ""Id"", ""Username"", ""UserHandle"" FROM ""Users""
            ORDER BY ""Id"";
        ";

        public static readonly string InsertUser = @"
            INSERT INTO ""Users"" (""Username"", ""UserHandle"")
            VALUES (@Username, @UserHandle)
            RETURNING ""Id"";
        ";
    }

    public static class PasskeyQueries
    {
        public static readonly string GetByCredentialId = @"
            SELECT * FROM ""Passkeys""
            WHERE ""CredentialId"" = @CredentialId;
        ";

        public static readonly string CredentialIdExists = @"
            SELECT COUNT(*) FROM ""Passkeys""
            WHERE ""CredentialId"" = @CredentialId;
        ";

        public static readonly string Exists = @"
            SELECT COUNT(*) FROM ""Passkeys""
            WHERE ""PasskeyId"" = @PasskeyId;
        ";

        public static readonly string GetByUser = @"
            SELECT * FROM ""Passkeys""
            WHERE ""UserId"" = @UserId
            ORDER BY ""CreatedAt"";
        ";

        public static readonly string CountByUser = @"
            SELECT COUNT(*) FROM ""Passkeys""
            WHERE ""UserId"" = @UserId;
        ";

        public static readonly string Insert = @"
            INSERT INTO ""Passkeys"" (""UserId"", ""CredentialId"", ""PublicKey"", ""SignCount"", ""Transports"", ""Name"", ""LastUsedAt"")
            VALUES (@UserId, @CredentialId, @PublicKey, @SignCount, @Transports, @Name, now())
            RETURNING ""PasskeyId"";
        ";

        public static readonly string RecordUse = @"
            UPDATE ""Passkeys""
            SET ""SignCount"" = @SignCount, ""LastUsedAt"" = now()
            WHERE ""PasskeyId"" = @PasskeyId;
        ";

        public static readonly string Delete = @"
            DELETE FROM ""Passkeys""
            WHERE ""PasskeyId"" = @PasskeyId AND ""UserId"" = @UserId;
        ";
    }

    public static class SetupCodeQueries
    {
        public static readonly string Insert = @"
            INSERT INTO ""SetupCodes"" (""UserId"", ""CodeHash"", ""ExpiresAt"")
            VALUES (@UserId, @CodeHash, now() + make_interval(hours => @Hours));
        ";

        public static readonly string FindValid = @"
            SELECT ""SetupCodeId"", ""UserId"" FROM ""SetupCodes""
            WHERE ""CodeHash"" = @CodeHash AND ""UsedAt"" IS NULL AND ""ExpiresAt"" > now()
            LIMIT 1;
        ";

        // Spends the code; affects 0 rows if it was already used (or expired) meanwhile.
        public static readonly string Spend = @"
            UPDATE ""SetupCodes""
            SET ""UsedAt"" = now()
            WHERE ""SetupCodeId"" = @SetupCodeId AND ""UsedAt"" IS NULL AND ""ExpiresAt"" > now();
        ";
    }
}
