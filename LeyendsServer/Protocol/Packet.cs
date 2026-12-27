using System.Buffers.Binary;
using System.Text;

namespace LeyendsServer;

/// <summary>El paquete recibido no respeta el protocolo. Nunca debe tumbar el servidor.</summary>
public sealed class PacketException(string message) : Exception(message);

/// <summary>
/// Un mensaje del protocolo: id (int) seguido de sus campos, todo en little-endian.
/// La cabecera de longitud no es cosa suya: la pone y la quita el transporte.
/// Las cadenas van con su longitud en bytes delante, en UTF-8 (compatible con el ASCII que usaba antes).
/// </summary>
public sealed class Packet
{
    private readonly List<byte> buffer = [];
    private readonly byte[] readable = [];
    private int readPos;

    /// <summary>Paquete nuevo para enviar.</summary>
    public Packet(int id) => Write(id);

    /// <summary>Paquete recibido, listo para leer.</summary>
    public Packet(byte[] data) => readable = data;

    public byte[] ToArray() => buffer.ToArray();

    public int UnreadLength => readable.Length - readPos;

    public Packet Write(int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        buffer.AddRange(bytes);
        return this;
    }

    public Packet Write(bool value)
    {
        buffer.Add(value ? (byte)1 : (byte)0);
        return this;
    }

    public Packet Write(string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        Write(bytes.Length);
        buffer.AddRange(bytes);
        return this;
    }

    public int ReadInt() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

    public bool ReadBool() => Take(1)[0] != 0;

    public string ReadString() => Encoding.UTF8.GetString(Take(ReadInt()));

    private ReadOnlySpan<byte> Take(int count)
    {
        // La longitud puede venir del otro extremo: negativa o mayor que lo recibido es un paquete inválido.
        if (count < 0 || count > UnreadLength)
            throw new PacketException($"Se pidieron {count} bytes y quedan {UnreadLength}");
        var span = readable.AsSpan(readPos, count);
        readPos += count;
        return span;
    }
}
