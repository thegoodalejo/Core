namespace LeyendsServer;

/// <summary>
/// Lo único que LeyendsServer necesita de la red: mensajes completos, fiables y en orden por conexión.
/// Este es el punto de cambio para Mugen (ver docs/transporte.md).
///
/// Contrato:
///  - Los eventos pueden llegar desde cualquier hilo; quien escucha solo debe encolar.
///  - Por conexión: Connected, después cero o más Received en orden, y Disconnected una sola vez.
///  - Los ids de conexión no se reutilizan.
///  - Send y Disconnect no bloquean, y con un id desconocido no hacen nada.
/// </summary>
public interface ITransport : IDisposable
{
    event Action<int>? Connected;
    event Action<int, byte[]>? Received;
    event Action<int>? Disconnected;

    void Start();
    void Send(int connectionId, byte[] message);

    /// <summary>Cierra la conexión después de entregar lo que ya estaba encolado.</summary>
    void Disconnect(int connectionId);
}
