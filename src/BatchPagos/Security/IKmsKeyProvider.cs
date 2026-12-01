namespace BatchPagos.Security;

/// <summary>Proveedor abstracto de llaves gestionadas en un KMS/HSM corporativo.</summary>
public interface IKmsKeyProvider
{
    /// <summary>Identificador de la llave de cifrado vigente.</summary>
    string CurrentKeyId { get; }

    /// <summary>Llave AES-256 (32 bytes) para el identificador dado.</summary>
    byte[] GetEncryptionKey(string keyId);

    /// <summary>Llave para HMAC-SHA256 del identificador dado.</summary>
    byte[] GetHmacKey(string keyId);
}
