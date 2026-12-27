using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using UnityEngine;

public class ListenServer : MonoBehaviour
{
    public static ListenServer instance;
    public TCP tcp;
    public int maxPlayers;
    private bool isConnected = false;
    private bool launchedByLobby = false;
    private delegate void PacketHandler(Packet _packet);
    private static Dictionary<int, PacketHandler> packetHandlers;
    private void Awake()
    {
        if (instance == null)
        {
            instance = this;
        }
        else if (instance != this)
        {
            Debug.Log("GameToServer instance already exists, destroying object!");
            Destroy(this);
        }
        string[] args = System.Environment.GetCommandLineArgs();
        // int _port = 0; //Auto Mode
        // maxPlayers = 0; //Auto Mode
        int _port = 4501; //Manual mode
        maxPlayers = 4; //Manual mode
        for (int i = 0; i < args.Length; i++)
        {
            //Debug.Log("ARG " + i + ": " + args[i]);
            if (args[i] == "-port")
            {
                _port = Int32.Parse(args[i + 1]);
                launchedByLobby = true;
            }
            if (args[i] == "-maxPlayers")
            {
                maxPlayers = Int32.Parse(args[i + 1]);
            }
        }
        tcp = new TCP(_port);
        isConnected = true;
        InitializeClientData();
        tcp.Connect(); // Connect tcp, udp gets connected once tcp is done
        _port += 10000;
        HostClients.Start(maxPlayers, _port);
    }
    private void OnApplicationQuit()
    {
        Disconnect(); // Disconnect when the game is closed
    }
    private void Disconnect()
    {
        if (isConnected)
        {
            isConnected = false;
            tcp.socket.Close();
            if (launchedByLobby)
            {
                // Sin lobby esta sala no sirve, y el proceso dejaría su puerto ocupado
                ThreadManager.ExecuteOnMainThread(() => Application.Quit());
            }
        }
    }
    public class TCP
    {
        public TcpClient socket;
        private NetworkStream stream;
        private Packet receivedData;
        private byte[] receiveBuffer;
        private int dataBufferSize = 4096;
        private string ip = "127.0.0.1";
        public int port = 0;

        public TCP(int _port)
        {
            port = _port;
        }

        /// <summary>Attempts to connect to the server via TCP.</summary>
        public void Connect()
        {
            Debug.Log("Connect to server");
            socket = new TcpClient
            {
                ReceiveBufferSize = dataBufferSize,
                SendBufferSize = dataBufferSize
            };
            receiveBuffer = new byte[dataBufferSize];
            socket.BeginConnect(ip, port, ConnectCallback, socket);
            //socket.BeginConnect(IPAddress.Parse(ip), port, ConnectCallback, socket);
        }

        /// <summary>Initializes the newly connected client's TCP-related info.</summary>
        private void ConnectCallback(IAsyncResult _result)
        {
            try
            {
                socket.EndConnect(_result);
            }
            catch (Exception _ex)
            {
                Debug.LogError($"No hay lobby en {ip}:{port}. Arranca LeyendsServer antes que este servidor. {_ex.Message}");
                Disconnect();
                return;
            }
            stream = socket.GetStream();
            receivedData = new Packet();
            stream.BeginRead(receiveBuffer, 0, dataBufferSize, ReceiveCallback, null);
        }

        /// <summary>Sends data to the client via TCP.</summary>
        /// <param name="_packet">The packet to send.</param>
        public void SendData(Packet _packet)
        {
            try
            {
                if (socket != null)
                {
                    stream.BeginWrite(_packet.ToArray(), 0, _packet.Length(), null, null); // Send data to server
                }
            }
            catch (Exception _ex)
            {
                Debug.Log($"Error sending data to server via TCP: {_ex}");
            }
        }

        /// <summary>Reads incoming data from the stream.</summary>
        private void ReceiveCallback(IAsyncResult _result)
        {
            try
            {
                int _byteLength = stream.EndRead(_result);
                if (_byteLength <= 0)
                {
                    instance.Disconnect();
                    return;
                }

                byte[] _data = new byte[_byteLength];
                Array.Copy(receiveBuffer, _data, _byteLength);
                HandleData(_data);
                stream.BeginRead(receiveBuffer, 0, dataBufferSize, ReceiveCallback, null);
            }
            catch
            {
                Debug.Log("Disconnect from Main Server");
                Disconnect();
            }
        }

        /// <summary>Prepares received data to be used by the appropriate packet handler methods.</summary>
        /// <param name="_data">The recieved data.</param>
        private void HandleData(byte[] _data)
        {
            receivedData.SetBytes(_data);
            foreach (byte[] _packetBytes in receivedData.ReadFrames())
            {
                ThreadManager.ExecuteOnMainThread(() =>
                {
                    using (Packet _packet = new Packet(_packetBytes))
                    {
                        int _packetId = _packet.ReadInt();
                        Debug.Log($"ID incoming TCP Packet {_packetId}");
                        packetHandlers[_packetId](_packet); // Call appropriate method to handle the packet
                    }
                });
            }
        }

        /// <summary>Disconnects from the server and cleans up the TCP connection.</summary>
        private void Disconnect()
        {
            instance.Disconnect();

            stream = null;
            receivedData = null;
            receiveBuffer = null;
            socket = null;
        }
    }
    private void InitializeClientData()
    {
        packetHandlers = new Dictionary<int, PacketHandler>()
        {
            { (int)FromServerPackets.welcome, HandleServerMsg.Welcome },
            { (int)FromServerPackets.endPointGroup, HandleServerMsg.GetMap }
        };
    }
}

