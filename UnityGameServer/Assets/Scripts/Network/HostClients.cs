using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using UnityEngine;

public class HostClients
{
    public static int MaxPlayers { get; private set; }      
    public static int Port { get; private set; }
    public static Dictionary<int, ClientModel> clients = new Dictionary<int, ClientModel>();
    public delegate void PacketHandler(int _fromClient, Packet _packet);
    public static Dictionary<int, PacketHandler> packetHandlers;

    /// <summary>Token de la partida que envía el lobby; vacío si no lo envió y entonces no se comprueba.</summary>
    public static string roomToken = "";

    private static TcpListener tcpListener;
    private static UdpClient udpListener;

    /// <summary>Starts the server.</summary>
    /// <param name="_maxPlayers">The maximum players that can be connected simultaneously.</param>
    /// <param name="_port">The port to start the server on.</param>
    public static void Start(int _maxPlayers, int _port)
    {
        MaxPlayers = _maxPlayers;
        Port = _port;

        Debug.Log("Starting server...");
        InitializeServerData();

        tcpListener = new TcpListener(IPAddress.Any, Port);
        tcpListener.Start();
        tcpListener.BeginAcceptTcpClient(TCPConnectCallback, null);

        udpListener = new UdpClient(Port);
        BeginReceiveUDP();

        Debug.Log($"Hosting Players by port: {Port}.");
    }

    /// <summary>Handles new TCP connections.</summary>
    private static void TCPConnectCallback(IAsyncResult _result)
    {
        TcpClient _client = tcpListener.EndAcceptTcpClient(_result);
        tcpListener.BeginAcceptTcpClient(TCPConnectCallback, null);
        

        // Dos conexiones simultáneas llegan en hilos distintos: sin el lock podrían quedarse el mismo hueco
        lock (clients)
        {
            for (int i = 1; i <= MaxPlayers; i++)
            {
                if (clients[i].tcp.socket == null)
                {
                    Debug.Log($"Inc conn from {_client.Client.RemoteEndPoint} on clients[{i}]");
                    clients[i].tcp.Connect(_client);
                    return;
                }
            }
        }

        Debug.Log($"{_client.Client.RemoteEndPoint} failed to connect: Server full!");
        _client.Close();
    }

    private static void BeginReceiveUDP()
    {
        while (true)
        {
            try
            {
                udpListener.BeginReceive(UDPReceiveCallback, null);
                return;
            }
            catch (SocketException)
            {
                // En Windows, el aviso de que un cliente cerró su puerto llega como error de recepción
            }
            catch (ObjectDisposedException)
            {
                return; // Servidor parado
            }
        }
    }

    /// <summary>Receives incoming UDP data.</summary>
    private static void UDPReceiveCallback(IAsyncResult _result)
    {
        IPEndPoint _clientEndPoint = new IPEndPoint(IPAddress.Any, 0);
        byte[] _data;
        try
        {
            _data = udpListener.EndReceive(_result, ref _clientEndPoint);
        }
        catch (ObjectDisposedException)
        {
            return; // Servidor parado
        }
        catch (SocketException)
        {
            _data = new byte[0];
        }
        BeginReceiveUDP(); // Pase lo que pase se sigue recibiendo: si no, un error dejaba sin UDP a todos

        if (_data.Length < 4)
        {
            return;
        }
        try
        {
            using (Packet _packet = new Packet(_data))
            {
                int _clientId = _packet.ReadInt();
                lock (clients)
                {
                    if (!clients.TryGetValue(_clientId, out ClientModel _client) || _client.tcp.socket == null)
                    {
                        return;
                    }
                    if (_client.udp.endPoint == null)
                    {
                        AcceptUdpHello(_client, _clientEndPoint, _packet);
                    }
                    else if (_client.udp.endPoint.Equals(_clientEndPoint))
                    {
                        _client.udp.HandleData(_packet);
                    }
                }
            }
        }
        catch (Exception _ex)
        {
            Debug.Log($"Error receiving UDP data: {_ex}");
        }
    }

    /// <summary>
    /// Fija el destino UDP del jugador con el origen real del datagrama: detrás de un router no es el puerto de su TCP.
    /// Exige el token de la partida y la misma IP que su TCP, para que nadie reciba los datos de otro.
    /// </summary>
    private static void AcceptUdpHello(ClientModel _client, IPEndPoint _from, Packet _packet)
    {
        _packet.ReadInt(); // Longitud
        IPEndPoint _tcpEndPoint = (IPEndPoint)_client.tcp.socket.Client.RemoteEndPoint;
        if (_packet.ReadInt() == (int)FromClientPackets.udpHello && _packet.ReadString() == roomToken
            && _tcpEndPoint.Address.Equals(_from.Address))
        {
            _client.udp.Connect(_from);
        }
    }

    /// <summary>Sends a packet to the specified endpoint via UDP.</summary>
    /// <param name="_clientEndPoint">The endpoint to send the packet to.</param>
    /// <param name="_packet">The packet to send.</param>
    public static void SendUDPData(IPEndPoint _clientEndPoint, Packet _packet)
    {
        try
        {
            if (_clientEndPoint != null)
            {
                udpListener.BeginSend(_packet.ToArray(), _packet.Length(), _clientEndPoint, null, null);
            }
        }
        catch (Exception _ex)
        {
            Debug.Log($"Error sending data to {_clientEndPoint} via UDP: {_ex}");
        }
    }
    /// <summary>Initializes all server players slots.</summary>
    public static void InitializeServerPlayerSlots(List<String> _epGroup){
        // Empty
    }

    /// <summary>Cambia el aforo. Lo decide el lobby, que sabe de cuántos jugadores es la sala.</summary>
    public static void SetMaxPlayers(int _maxPlayers)
    {
        lock (clients)
        {
            for (int i = 1; i <= _maxPlayers; i++)
            {
                if (!clients.ContainsKey(i))
                {
                    clients.Add(i, new ClientModel(i));
                }
            }
            MaxPlayers = _maxPlayers;
        }
    }

    /// <summary>Initializes all necessary server data.</summary>
    private static void InitializeServerData()
    {
        SetMaxPlayers(MaxPlayers);
        packetHandlers = new Dictionary<int, PacketHandler>()
        {
            { (int)FromClientPackets.welcomeReceived, HandleClientMsg.WelcomeReceived },
            { (int)FromClientPackets.playerMovement, HandleClientMsg.PlayerMovement },
            { (int)FromClientPackets.playerShoot, HandleClientMsg.PlayerShoot },
            { (int)FromClientPackets.playerThrowItem, HandleClientMsg.PlayerThrowItem },
            { (int)FromClientPackets.udpHello, HandleClientMsg.UdpHello }
        };
        Debug.Log("Initialized packets.");
    }

    public static void Stop()
    {
        tcpListener.Stop();
        udpListener.Close();
    }
}
