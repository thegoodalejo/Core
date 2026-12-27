using System.Collections.Concurrent;
using System.Net;

namespace LeyendsServer.Tests;

public sealed class TcpTransportTests : IDisposable
{
    private readonly TcpTransport transport = new(IPAddress.Loopback, 0, maxMessageBytes: 1000);
    private readonly BlockingCollection<(string Event, int Id, byte[]? Data)> events = [];

    public TcpTransportTests()
    {
        transport.Connected += id => events.Add(("conecta", id, null));
        transport.Received += (id, data) => events.Add(("recibe", id, data));
        transport.Disconnected += id => events.Add(("desconecta", id, null));
        transport.Start();
    }

    public void Dispose() => transport.Dispose();

    private (string Event, int Id, byte[]? Data) Next()
    {
        Assert.True(events.TryTake(out var e, 10_000), "No llegó el evento");
        return e;
    }

    private (Wire Wire, int Id) Connect()
    {
        var wire = Wire.Connect(transport.Port);
        var e = Next();
        Assert.Equal("conecta", e.Event);
        return (wire, e.Id);
    }

    [Fact]
    public void Recompone_mensajes_partidos_byte_a_byte()
    {
        // El original perdía la sincronía si un trozo terminaba dentro de la cabecera de 4 bytes.
        var (wire, _) = Connect();
        foreach (byte b in new byte[] { 3, 0, 0, 0, 10, 20, 30, 1, 0, 0, 0, 40 })
        {
            wire.SendRaw([b]);
            Thread.Sleep(2);
        }

        Assert.Equal([10, 20, 30], Next().Data);
        Assert.Equal([40], Next().Data);
    }

    [Fact]
    public void Separa_mensajes_que_llegan_juntos_y_en_orden()
    {
        var (wire, _) = Connect();
        wire.SendRaw(Enumerable.Range(1, 200).SelectMany(i => new byte[] { 1, 0, 0, 0, (byte)i }).ToArray());

        for (int i = 1; i <= 200; i++) Assert.Equal([(byte)i], Next().Data!);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1001)]
    [InlineData(int.MaxValue)]
    public void Una_longitud_imposible_corta_esa_conexion_y_no_las_demas(int length)
    {
        var (good, goodId) = Connect();
        var (bad, badId) = Connect();
        bad.SendRaw(BitConverter.GetBytes(length));

        Assert.Equal(("desconecta", badId, null), Next());
        Assert.Null(bad.Read());
        good.SendRaw([1, 0, 0, 0, 9]);
        Assert.Equal(goodId, Next().Id);
    }

    [Fact]
    public void Desconectar_entrega_antes_lo_pendiente_y_avisa_una_sola_vez()
    {
        var (wire, id) = Connect();
        for (int i = 0; i < 100; i++) transport.Send(id, new Packet(i).ToArray());
        transport.Disconnect(id);
        transport.Disconnect(id);
        transport.Send(id, [1]);

        for (int i = 0; i < 100; i++) Assert.Equal(i, wire.Read()!.ReadInt());
        Assert.Null(wire.Read());
        Assert.Equal("desconecta", Next().Event);
        Assert.False(events.TryTake(out _, 100, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Los_ids_no_se_reutilizan_y_un_id_desconocido_no_falla()
    {
        var (wire, first) = Connect();
        wire.Dispose();
        Assert.Equal("desconecta", Next().Event);
        var (_, second) = Connect();

        Assert.NotEqual(first, second);
        transport.Send(first, [1]);
        transport.Disconnect(first);
        transport.Send(999, [1]);
    }

    [Fact]
    public void Quien_no_lee_no_acumula_memoria_sin_fin()
    {
        var (_, id) = Connect();
        byte[] big = new byte[100_000];
        for (int i = 0; i < 5000 && events.Count == 0; i++) transport.Send(id, big);

        Assert.Equal(("desconecta", id, null), Next());
    }

    [Fact]
    public void Liberarlo_suelta_el_puerto()
    {
        int port = transport.Port;
        transport.Dispose();

        using var again = new TcpTransport(IPAddress.Loopback, port, 100);
        again.Start();
        Wire.Connect(port).Dispose();
    }
}
