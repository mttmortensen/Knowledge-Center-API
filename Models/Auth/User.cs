namespace Knowledge_Center_API.Models.Auth
{
    /// <summary>Someone who can sign in. How they sign in lives on <see cref="Passkey"/>.</summary>
    public class User
    {
        public int Id { get; set; }
        public string Username { get; set; } = "";

        /// <summary>The WebAuthn user handle: random, stable, and never shown to anyone.</summary>
        public byte[] UserHandle { get; set; } = [];
    }

    /// <summary>A device credential (Face ID, Windows Hello, fingerprint, a security key).</summary>
    public class Passkey
    {
        public int PasskeyId { get; set; }
        public int UserId { get; set; }
        public byte[] CredentialId { get; set; } = [];
        public byte[] PublicKey { get; set; } = [];
        public uint SignCount { get; set; }
        public string? Transports { get; set; }
        public string? Name { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? LastUsedAt { get; set; }
    }
}
