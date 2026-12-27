using MongoDB.Bson;

namespace LeyendsServer;

/// <summary>Todo lo que el servidor guarda o consulta de las cuentas.</summary>
public interface IUserStore
{
    Task<User?> FindByUserName(string userName);
    Task<IReadOnlyList<User>> FindMany(IReadOnlyCollection<ObjectId> ids);

    /// <summary>Cambia la contraseña en texto plano por su hash, solo si nadie la cambió entretanto.</summary>
    Task ReplacePlainPassword(ObjectId id, string plainPassword, string passwordHash);

    Task SetStatus(ObjectId id, Status status, int slot);

    /// <summary>Marca a todos como desconectados; se usa al arrancar y al apagar.</summary>
    Task ResetAllStatus();

    /// <summary>Crea la amistad en los dos sentidos, sin duplicarla.</summary>
    Task AddFriendship(ObjectId a, ObjectId b);

    /// <summary>Devuelve false si ya existe ese usuario o ese nick.</summary>
    Task<bool> TryCreate(User user);
}
