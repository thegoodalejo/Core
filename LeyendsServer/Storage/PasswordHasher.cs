using System.Security.Cryptography;

namespace LeyendsServer;

/// <summary>PBKDF2-HMAC-SHA256 de la plataforma. Formato guardado: pbkdf2-sha256$iteraciones$sal$hash (base64).</summary>
public sealed class PasswordHasher(int iterations = PasswordHasher.DefaultIterations)
{
    /// <summary>Recomendación de OWASP para PBKDF2-HMAC-SHA256.</summary>
    public const int DefaultIterations = 600_000;

    private const string Scheme = "pbkdf2-sha256";
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    // Se verifica contra esto cuando el usuario no existe, para que tarde lo mismo que si existiera.
    private readonly string decoy = Encode("", RandomNumberGenerator.GetBytes(SaltBytes), iterations);

    public string Hash(string password) => Encode(password, RandomNumberGenerator.GetBytes(SaltBytes), iterations);

    public static bool Verify(string password, string encoded)
    {
        string[] parts = encoded.Split('$');
        if (parts.Length != 4 || parts[0] != Scheme || !int.TryParse(parts[1], out int storedIterations) || storedIterations <= 0)
            return false;
        byte[] salt, expected;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expected = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return false;
        }
        return expected.Length == HashBytes &&
               CryptographicOperations.FixedTimeEquals(Derive(password, salt, storedIterations), expected);
    }

    public void WasteTime(string password) => Verify(password, decoy);

    private static string Encode(string password, byte[] salt, int iterations) =>
        $"{Scheme}${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(Derive(password, salt, iterations))}";

    private static byte[] Derive(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, HashBytes);
}
