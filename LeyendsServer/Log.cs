namespace LeyendsServer;

/// <summary>Registro por consola. No pasar aquí contraseñas ni cadenas de conexión.</summary>
internal static class Log
{
    public static void Info(string message) => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {message}");

    public static void Error(string message, Exception ex) =>
        Console.Error.WriteLine($"{DateTime.Now:HH:mm:ss} ERROR {message}: {ex.GetType().Name}: {ex.Message}");
}
