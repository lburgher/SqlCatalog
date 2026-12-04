// ============================================================
//  SecretBundle.cs  --  Passwords > Export / Import
//
//  Carries passwords from one machine to another in a file protected
//  by a passphrase instead of by Windows DPAPI (DPAPI values can only
//  be read on the machine that wrote them).
//
//  The same file format as SqlDance's Configure > Secrets > Export
//  (.sdsecrets), so a file exported from either app can be imported
//  into the other. SqlCatalog names its files .sqlsecrets.
//
//  File layout:
//    "SDSECRETS1"        10 bytes, ASCII
//    iterations          4 bytes, little-endian (PBKDF2 rounds)
//    salt                16 bytes, random
//    nonce               12 bytes, random
//    tag                 16 bytes (AES-GCM authentication tag)
//    ciphertext          the rest
//
//  Key  = PBKDF2-HMAC-SHA256(passphrase, salt, iterations), 32 bytes
//  Data = AES-256-GCM(key, nonce) of a UTF-8 JSON document with the
//         passwords' names, values and scopes. The header is
//         authenticated too, so a changed file or a wrong passphrase
//         is detected and nothing is returned.
//
//  2026-12-04  LDB/Claude - Original (from SqlDance.Core/Security/SecretBundle.cs)
// ============================================================

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SqlCatalog;

public sealed class BundledSecret
{
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";

    /// <summary>The scope it had on the machine it came from (a suggestion only).</summary>
    public SecretScope Scope { get; set; } = SecretScope.CurrentUser;
}

public sealed class SecretBundleContent
{
    public DateTime ExportedLocal { get; set; }
    public string Machine { get; set; } = "";
    public string User { get; set; } = "";
    public List<BundledSecret> Secrets { get; set; } = new();
}

public static class SecretBundle
{
    public const string Extension = ".sqlsecrets";
    public const string SqlDanceExtension = ".sdsecrets";
    public const int MinPassphraseLength = 10;
    public const int DefaultIterations = 600_000;          // OWASP 2023 guidance for PBKDF2-HMAC-SHA256

    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("SDSECRETS1");
    private const int SaltSize = 16, NonceSize = 12, TagSize = 16, KeySize = 32;
    private static int HeaderSize => Magic.Length + 4 + SaltSize;

    /// <summary>Encrypts the passwords with the passphrase; returns the file's bytes.</summary>
    public static byte[] Write(IEnumerable<BundledSecret> secrets, string passphrase, int iterations = DefaultIterations)
    {
        if (passphrase.Length < MinPassphraseLength)
            throw new ArgumentException($"The passphrase must be at least {MinPassphraseLength} characters.", nameof(passphrase));
        if (iterations < 1000) throw new ArgumentOutOfRangeException(nameof(iterations));

        var content = new SecretBundleContent
        {
            ExportedLocal = DateTime.Now,
            Machine = Environment.MachineName,
            User = $"{Environment.UserDomainName}\\{Environment.UserName}",
            Secrets = secrets.ToList()
        };
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(content);

        byte[] header = new byte[HeaderSize];
        Magic.CopyTo(header, 0);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(Magic.Length, 4), iterations);
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        salt.CopyTo(header, Magic.Length + 4);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);

        byte[] key = DeriveKey(passphrase, salt, iterations);
        byte[] cipher = new byte[plain.Length];
        byte[] tag = new byte[TagSize];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, plain, cipher, tag, associatedData: header);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plain);
        }

        using var ms = new MemoryStream();
        ms.Write(header);
        ms.Write(nonce);
        ms.Write(tag);
        ms.Write(cipher);
        return ms.ToArray();
    }

    /// <summary>
    /// Decrypts a file. Throws InvalidDataException for a file that is not a passwords file, and
    /// CryptographicException when the passphrase is wrong or the file was changed.
    /// </summary>
    public static SecretBundleContent Read(byte[] data, string passphrase)
    {
        if (data.Length < HeaderSize + NonceSize + TagSize || !data.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new InvalidDataException("This is not a passwords file exported from SqlCatalog or SqlDance.");
        int iterations = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(Magic.Length, 4));
        if (iterations < 1000 || iterations > 10_000_000)
            throw new InvalidDataException("This passwords file is damaged.");

        byte[] header = data.AsSpan(0, HeaderSize).ToArray();
        byte[] salt = data.AsSpan(Magic.Length + 4, SaltSize).ToArray();
        var nonce = data.AsSpan(HeaderSize, NonceSize);
        var tag = data.AsSpan(HeaderSize + NonceSize, TagSize);
        var cipher = data.AsSpan(HeaderSize + NonceSize + TagSize);

        byte[] key = DeriveKey(passphrase, salt, iterations);
        byte[] plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            try { aes.Decrypt(nonce, cipher, tag, plain, associatedData: header); }
            catch (AuthenticationTagMismatchException)
            {
                throw new CryptographicException("Wrong passphrase, or the file has been changed.");
            }
            return JsonSerializer.Deserialize<SecretBundleContent>(plain) ?? new SecretBundleContent();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    private static byte[] DeriveKey(string passphrase, byte[] salt, int iterations)
    {
        byte[] pass = Encoding.UTF8.GetBytes(passphrase);
        try { return Rfc2898DeriveBytes.Pbkdf2(pass, salt, iterations, HashAlgorithmName.SHA256, KeySize); }
        finally { CryptographicOperations.ZeroMemory(pass); }
    }
}
