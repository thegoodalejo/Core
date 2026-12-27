using System.Security.Cryptography;
using System.Text;

namespace LeyendsServer;

/// <summary>Comprueba credenciales y migra las contraseñas antiguas a hash la primera vez que se usan.</summary>
public sealed class Authenticator(IUserStore store, PasswordHasher hasher)
{
    // Cada comprobación cuesta CPU a propósito: sin tope, una avalancha de logins dejaría sin servidor a los demás.
    private readonly SemaphoreSlim slots = new(Environment.ProcessorCount);

    /// <returns>La cuenta, o null si las credenciales no valen.</returns>
    public async Task<User?> Authenticate(string userName, string password)
    {
        await slots.WaitAsync();
        try
        {
            User? user = await Check(userName, password);
            // acc_aviable = false es una cuenta deshabilitada.
            return user is { acc_aviable: true } ? user : null;
        }
        finally
        {
            slots.Release();
        }
    }

    private async Task<User?> Check(string userName, string password)
    {
        User? user = await store.FindByUserName(userName);

        if (user?.user_pass_hash != null)
            return PasswordHasher.Verify(password, user.user_pass_hash) ? user : null;

        // Sin usuario, o cuenta sin contraseña puesta: no hay nada contra qué comparar.
        if (string.IsNullOrEmpty(user?.user_pass))
        {
            hasher.WasteTime(password);
            return null;
        }

        // Calcular siempre el hash hace que acertar y fallar tarden parecido.
        string hash = hasher.Hash(password);
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(user.user_pass), Encoding.UTF8.GetBytes(password)))
            return null;

        try
        {
            await store.ReplacePlainPassword(user._id, user.user_pass, hash);
        }
        catch (Exception ex)
        {
            // La cuenta sigue intacta en texto plano: puede entrar y se reintentará la próxima vez.
            Log.Error("No se pudo migrar una contraseña a hash", ex);
        }
        return user;
    }
}
