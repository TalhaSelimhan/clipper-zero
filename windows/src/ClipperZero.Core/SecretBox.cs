using System.Security.Cryptography;

namespace ClipperZero.Core;

/// <summary>Ties the master key to the signed-in user. The Windows app uses DPAPI.</summary>
public interface IKeyProtector
{
    byte[] Protect(byte[] data);
    byte[] Unprotect(byte[] data);
}

/// <summary>AES-256-GCM. The layout is nonce, ciphertext, tag, the same as CryptoKit's combined form on macOS.</summary>
public sealed class SecretBox(string keyPath, IKeyProtector protector)
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private byte[]? _key;

    public byte[] Encrypt(byte[] data)
    {
        var sealedData = new byte[NonceSize + data.Length + TagSize];
        var nonce = sealedData.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(GetOrCreateKey(), TagSize);
        aes.Encrypt(nonce, data, sealedData.AsSpan(NonceSize, data.Length), sealedData.AsSpan(NonceSize + data.Length));
        return sealedData;
    }

    /// <exception cref="CryptographicException">The data was changed, or was sealed with another key.</exception>
    public byte[] Decrypt(byte[] sealedData)
    {
        if (sealedData.Length < NonceSize + TagSize) throw new CryptographicException("Sealed data is too short.");
        var data = new byte[sealedData.Length - NonceSize - TagSize];
        using var aes = new AesGcm(GetOrCreateKey(), TagSize);
        aes.Decrypt(
            sealedData.AsSpan(0, NonceSize),
            sealedData.AsSpan(NonceSize, data.Length),
            sealedData.AsSpan(NonceSize + data.Length),
            data);
        return data;
    }

    private byte[] GetOrCreateKey()
    {
        if (_key is not null) return _key;

        // A key file that cannot be unprotected throws here instead of being replaced.
        // Replacing it would make every existing secure item unreadable for good.
        if (File.Exists(keyPath)) return _key = protector.Unprotect(File.ReadAllBytes(keyPath));

        var key = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(keyPath, protector.Protect(key));
        return _key = key;
    }
}
