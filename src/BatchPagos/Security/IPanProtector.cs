namespace BatchPagos.Security;

public interface IPanProtector
{
    /// <summary>Muestra solo los primeros 6 y los últimos 4 dígitos.</summary>
    string Mask(string pan);

    /// <summary>AES-256 con llave del KMS + HMAC-SHA256 con salt.</summary>
    EncryptedPan Encrypt(string pan);
}
