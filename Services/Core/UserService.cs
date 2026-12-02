using System.Security.Cryptography;
using System.Text;
using Knowledge_Center_API.DataAccess;
using Knowledge_Center_API.Models.Auth;
using Npgsql;
using NpgsqlTypes;

namespace Knowledge_Center_API.Services.Core
{
    /// <summary>
    /// Users, their passkeys, and the one-time setup codes that enrol a passkey.
    /// The sign-in ceremonies themselves live in AuthController.
    /// </summary>
    public class UserService
    {
        public static readonly TimeSpan SetupCodeLifetime = TimeSpan.FromHours(48);

        // No 0/O, 1/I/L: these get read off one screen and typed on another.
        private const string SetupCodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

        private readonly Database _db;

        public UserService(Database db)
        {
            _db = db;
        }

        /* ===================== USERS ===================== */

        public User? GetUser(int id) =>
            _db.ExecuteQuery(UserQueries.GetUserById, [new("@Id", id)]).Select(ToUser).FirstOrDefault();

        public User? GetUserByUsername(string username) =>
            _db.ExecuteQuery(UserQueries.GetUserByUsername, [new("@Username", username)]).Select(ToUser).FirstOrDefault();

        public List<User> GetAllUsers() =>
            _db.ExecuteQuery(UserQueries.GetAllUsers, []).Select(ToUser).ToList();

        public User CreateUser(string username)
        {
            var handle = RandomNumberGenerator.GetBytes(16);
            int id = _db.ExecuteScalar<int>(UserQueries.InsertUser,
                [new("@Username", username.Trim()), Bytes("@UserHandle", handle)]);
            return new User { Id = id, Username = username.Trim(), UserHandle = handle };
        }

        /* ===================== PASSKEYS ===================== */

        public Passkey? GetPasskeyByCredentialId(byte[] credentialId) =>
            _db.ExecuteQuery(PasskeyQueries.GetByCredentialId, [Bytes("@CredentialId", credentialId)])
                .Select(ToPasskey).FirstOrDefault();

        public bool CredentialIdExists(byte[] credentialId) =>
            _db.ExecuteScalar<long>(PasskeyQueries.CredentialIdExists, [Bytes("@CredentialId", credentialId)]) > 0;

        public bool PasskeyExists(int passkeyId) =>
            _db.ExecuteScalar<long>(PasskeyQueries.Exists, [new("@PasskeyId", passkeyId)]) > 0;

        public List<Passkey> GetPasskeys(int userId) =>
            _db.ExecuteQuery(PasskeyQueries.GetByUser, [new("@UserId", userId)]).Select(ToPasskey).ToList();

        public int CountPasskeys(int userId) =>
            (int)_db.ExecuteScalar<long>(PasskeyQueries.CountByUser, [new("@UserId", userId)]);

        public int AddPasskey(Passkey passkey) =>
            _db.ExecuteScalar<int>(PasskeyQueries.Insert,
            [
                new("@UserId", passkey.UserId),
                Bytes("@CredentialId", passkey.CredentialId),
                Bytes("@PublicKey", passkey.PublicKey),
                new("@SignCount", (long)passkey.SignCount),
                new("@Transports", (object?)passkey.Transports ?? DBNull.Value),
                new("@Name", (object?)passkey.Name ?? DBNull.Value),
            ]);

        public void RecordPasskeyUse(int passkeyId, uint signCount) =>
            _db.ExecuteNonQuery(PasskeyQueries.RecordUse,
                [new("@PasskeyId", passkeyId), new("@SignCount", (long)signCount)]);

        public bool DeletePasskey(int userId, int passkeyId) =>
            _db.ExecuteNonQuery(PasskeyQueries.Delete,
                [new("@PasskeyId", passkeyId), new("@UserId", userId)]) > 0;

        /* ===================== SETUP CODES ===================== */

        /// <summary>Creates a code for the user and returns it in the form shown to people (ABCD-EFGH).</summary>
        public string IssueSetupCode(int userId)
        {
            var chars = new char[8];
            for (var i = 0; i < chars.Length; i++)
                chars[i] = SetupCodeAlphabet[RandomNumberGenerator.GetInt32(SetupCodeAlphabet.Length)];
            var code = new string(chars);

            _db.ExecuteNonQuery(SetupCodeQueries.Insert,
            [
                new("@UserId", userId),
                new("@CodeHash", HashSetupCode(code)),
                new("@Hours", (int)SetupCodeLifetime.TotalHours),
            ]);
            return $"{code[..4]}-{code[4..]}";
        }

        /// <summary>The unused, unexpired code matching what was typed: (code id, user id), or null.</summary>
        public (int SetupCodeId, int UserId)? FindValidSetupCode(string typed)
        {
            var row = _db.ExecuteQuery(SetupCodeQueries.FindValid,
                [new("@CodeHash", HashSetupCode(NormalizeSetupCode(typed)))]).FirstOrDefault();
            return row is null ? null : (Convert.ToInt32(row["SetupCodeId"]), Convert.ToInt32(row["UserId"]));
        }

        /// <summary>Marks the code used. False if it was spent (or expired) in the meantime.</summary>
        public bool SpendSetupCode(int setupCodeId) =>
            _db.ExecuteNonQuery(SetupCodeQueries.Spend, [new("@SetupCodeId", setupCodeId)]) > 0;

        private static string NormalizeSetupCode(string typed) =>
            new(typed.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());

        private static string HashSetupCode(string code) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));

        /* ===================== MAPPERS ===================== */

        private static NpgsqlParameter Bytes(string name, byte[] value) =>
            new(name, NpgsqlDbType.Bytea) { Value = value };

        private static User ToUser(Dictionary<string, object> row) => new()
        {
            Id = Convert.ToInt32(row["Id"]),
            Username = row["Username"].ToString() ?? "",
            UserHandle = (byte[])row["UserHandle"],
        };

        private static Passkey ToPasskey(Dictionary<string, object> row) => new()
        {
            PasskeyId = Convert.ToInt32(row["PasskeyId"]),
            UserId = Convert.ToInt32(row["UserId"]),
            CredentialId = (byte[])row["CredentialId"],
            PublicKey = (byte[])row["PublicKey"],
            SignCount = (uint)Convert.ToInt64(row["SignCount"]),
            Transports = row["Transports"] as string,
            Name = row["Name"] as string,
            CreatedAt = (DateTime)row["CreatedAt"],
            LastUsedAt = row["LastUsedAt"] as DateTime?,
        };
    }
}
