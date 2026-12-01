namespace BatchPagos.Security;

/// <summary>PAN cifrado (AES-256-CBC) y hash HMAC-SHA256 con salt para búsquedas.</summary>
public sealed record EncryptedPan(
    byte[] Ciphertext,
    byte[] Iv,
    byte[] Salt,
    byte[] Hash,
    string KeyId);
