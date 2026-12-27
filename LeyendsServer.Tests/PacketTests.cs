namespace LeyendsServer.Tests;

public class PacketTests
{
    [Fact]
    public void Lee_lo_mismo_que_escribe()
    {
        var packet = new Packet(new Packet(7).Write(-5).Write("hola").Write(true).Write("").Write(false).ToArray());

        Assert.Equal(7, packet.ReadInt());
        Assert.Equal(-5, packet.ReadInt());
        Assert.Equal("hola", packet.ReadString());
        Assert.True(packet.ReadBool());
        Assert.Equal("", packet.ReadString());
        Assert.False(packet.ReadBool());
        Assert.Equal(0, packet.UnreadLength);
    }

    [Fact]
    public void El_formato_en_bytes_es_el_del_cliente_de_Unity()
    {
        byte[] bytes = new Packet(1).Write("ab").Write(258).Write(true).ToArray();

        Assert.Equal([1, 0, 0, 0, 2, 0, 0, 0, (byte)'a', (byte)'b', 2, 1, 0, 0, 1], bytes);
    }

    [Fact]
    public void Conserva_tildes_y_enies()
    {
        var packet = new Packet(new Packet(1).Write("Peñón").Write(9).ToArray());
        packet.ReadInt();

        Assert.Equal("Peñón", packet.ReadString());
        Assert.Equal(9, packet.ReadInt());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    [InlineData(5)]
    [InlineData(int.MaxValue)]
    public void Longitud_de_cadena_falsa_da_PacketException(int length)
    {
        var packet = new Packet(new Packet(length).Write(0).ToArray()); // 4 bytes de contenido

        Assert.Throws<PacketException>(() => packet.ReadString());
    }

    [Fact]
    public void Leer_de_mas_da_PacketException()
    {
        Assert.Throws<PacketException>(() => new Packet([1, 2, 3]).ReadInt());
        Assert.Throws<PacketException>(() => new Packet([]).ReadBool());
    }
}
