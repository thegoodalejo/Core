using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace LeyendsServer;

public enum Status
{
    Offline = 0,
    Online,
    Away,
}

/// <summary>Documento de la colección Users. Los nombres son los de la base de datos existente.</summary>
[BsonIgnoreExtraElements]
public sealed class User
{
    [BsonId]
    public ObjectId _id { get; set; }

    public string user_name { get; set; } = "";

    /// <summary>Contraseña en texto plano de las cuentas antiguas. Se borra al migrar en el primer inicio de sesión.</summary>
    [BsonIgnoreIfNull]
    public string? user_pass { get; set; }

    /// <summary>Hash generado por <see cref="PasswordHasher"/>. Si existe, es lo único que vale.</summary>
    [BsonIgnoreIfNull]
    public string? user_pass_hash { get; set; }

    public int server_slot { get; set; }
    public string? user_legends_nick { get; set; }
    public bool acc_aviable { get; set; }
    public int acc_Status { get; set; }
    public List<ObjectId>? user_friends { get; set; }
}
