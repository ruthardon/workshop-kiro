using System.Security.Cryptography;
using System.Text;

namespace BatchPagos.Security;

/// <summary>
/// Componente reutilizable (Requirement 13.3, 13.4). No está registrado en el flujo actual.
/// </summary>
public sealed class PanProtector : IPanProtector
{
    private const int SaltSize = 16;
    private readonly IKmsKeyProvider _keys;

    public PanProtector(IKmsKeyProvider keys) => _keys = keys ?? throw new ArgumentNullException(nameof(keys));

    public string Mask(string pan)
    {
        if (string.IsNullOrEmpty(pan)) return string.Empty;
        var sb = new StringBuilder(pan.Length);
        var digits = pan.Count(char.IsDigit);
        var seen = 0;
        foreach (var c in pan)
        {
            if (!char.IsDigit(c)) { sb.Append(c); continue; }
            seen++;
            sb.Append(seen <= 6 || seen > digits - 4 ? c : '*');
        }
        return sb.ToString();
    }

    public EncryptedPan Encrypt(string pan)
    {
        ArgumentException.ThrowIfNullOrEmpty(pan);
        var keyId = _keys.CurrentKeyId;
        var encKey = _keys.GetEncryptionKey(keyId);
        if (encKey.Length != 32) throw new CryptographicException("La llave AES debe ser de 256 bits.");
        var hmacKey = _keys.GetHmacKey(keyId);

        var plain = Encoding.UTF8.GetBytes(pan);
        using var aes = Aes.Create();
        aes.Key = encKey;
        aes.GenerateIV();
        var cipher = aes.EncryptCbc(plain, aes.IV, PaddingMode.PKCS7);

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var salted = new byte[salt.Length + plain.Length];
        salt.CopyTo(salted, 0);
        plain.CopyTo(salted, salt.Length);
        var hash = HMACSHA256.HashData(hmacKey, salted);

        CryptographicOperations.ZeroMemory(plain);
        CryptographicOperations.ZeroMemory(salted);
        return new EncryptedPan(cipher, aes.IV, salt, hash, keyId);
    }
}
