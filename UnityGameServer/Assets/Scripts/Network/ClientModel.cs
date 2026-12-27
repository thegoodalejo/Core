using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using UnityEngine;

public class ClientModel
{
    public static int dataBufferSize = 4096;
    public int id;
    public bool isBusy;
    public Player player;
    public TCP tcp;
    public UDP udp;

    public ClientModel(int _clientId)
    {
        id = _clientId;
        isBusy = false;
        tcp = new TCP(id);
        udp = new UDP(id);
    }

    public class TCP
    {
        public TcpClient socket;

        private readonly int id;
        private NetworkStream stream;
        private Packet receivedData;
        private byte[] receiveBuffer;

        public TCP(int _id)
        {
            id = _id;
        }

        /// <summary>Initializes the newly connected client's TCP-related info.</summary>
        /// <param name="_socket">The TcpClient instance of the newly connected client.</param>
        public void Connect(TcpClient _socket)
        {
            socket = _socket;
            socket.ReceiveBufferSize = dataBufferSize;
            socket.SendBufferSize = dataBufferSize;

            stream = socket.GetStream();

            receivedData = new Packet();
            receiveBuffer = new byte[dataBufferSize];

            stream.BeginRead(receiveBuffer, 0, dataBufferSize, ReceiveCallback, socket);

            SendToClient.Welcome(id, "Welcome to the game room, fool!");
        }

        /// <summary>Sends data to the client via TCP.</summary>
        /// <param name="_packet">The packet to send.</param>
        public void SendData(Packet _packet)
        {
            try
            {
                if (socket != null)
                {
                    stream.BeginWrite(_packet.ToArray(), 0, _packet.Length(), null, null); // Send data to appropriate client
                }
            }
            catch (Exception _ex)
            {
                Debug.Log($"Error sending data to player {id} via TCP: {_ex}");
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
                    HostClients.clients[id].Disconnect((TcpClient)_result.AsyncState);
                    return;
                }

                byte[] _data = new byte[_byteLength];
                Array.Copy(receiveBuffer, _data, _byteLength);

                HandleData(_data);
                stream.BeginRead(receiveBuffer, 0, dataBufferSize, ReceiveCallback, socket);
            }
            catch (Exception _ex)
            {
                Debug.Log($"Error receiving TCP data: {_ex}");
                HostClients.clients[id].Disconnect((TcpClient)_result.AsyncState);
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
                        HostClients.packetHandlers[_packetId](id, _packet); // Call appropriate method to handle the packet
                    }
                });
            }
        }

        /// <summary>Closes and cleans up the TCP connection.</summary>
        public void Disconnect()
        {
            socket.Close();
            stream = null;
            receivedData = null;
            receiveBuffer = null;
            socket = null;
        }
    }

    public class UDP
    {
        public IPEndPoint endPoint;
        /// <summary>El cliente ya envió un datagrama desde endPoint.</summary>
        public bool confirmed;

        private int id;

        public UDP(int _id)
        {
            id = _id;
        }

        /// <summary>Initializes the newly connected client's UDP-related info.</summary>
        /// <param name="_endPoint">The IPEndPoint instance of the newly connected client.</param>
        public void Connect(IPEndPoint _endPoint)
        {
            endPoint = _endPoint;
        }

        /// <summary>Sends data to the client via UDP.</summary>
        /// <param name="_packet">The packet to send.</param>
        public void SendData(Packet _packet)
        {
            HostClients.SendUDPData(endPoint, _packet);
        }

        /// <summary>Prepares received data to be used by the appropriate packet handler methods.</summary>
        /// <param name="_packetData">The packet containing the recieved data.</param>
        public void HandleData(Packet _packetData)
        {
            int _packetLength = _packetData.ReadInt();
            byte[] _packetBytes = _packetData.ReadBytes(_packetLength);

            ThreadManager.ExecuteOnMainThread(() =>
            {
                using (Packet _packet = new Packet(_packetBytes))
                {
                    int _packetId = _packet.ReadInt();
                    HostClients.packetHandlers[_packetId](id, _packet); // Call appropriate method to handle the packet
                }
            });
        }

        /// <summary>Cleans up the UDP connection.</summary>
        public void Disconnect()
        {
            endPoint = null;
            confirmed = false;
        }
    }

    /// <summary>Sends the client into the game and informs other clients of the new player.</summary>
    /// <param name="_playerName">The username of the new player.</param>
    public void SendIntoGame(string _playerName)
    {
        player = NetworkManager.instance.InstantiatePlayer();
        player.Initialize(id, _playerName);

        // Send all players to the new player
        foreach (ClientModel _client in HostClients.clients.Values)
        {
            if (_client.player != null)
            {
                if (_client.id != id)
                {
                    SendToClient.SpawnPlayer(id, _client.player);
                }
            }
        }

        // Send the new player to all players (including himself)
        foreach (ClientModel _client in HostClients.clients.Values)
        {
            if (_client.player != null)
            {
                SendToClient.SpawnPlayer(_client.id, player);
            }
        }
        /*
        foreach (ItemSpawner _itemSpawner in ItemSpawner.spawners.Values)
        {
            SendToClient.CreateItemSpawner(id, _itemSpawner.spawnerId, _itemSpawner.transform.position, _itemSpawner.hasItem);
        }

        foreach (Enemy _enemy in Enemy.enemies.Values)
        {
            SendToClient.SpawnEnemy(id, _enemy);
        }*/
    }

    /// <summary>Disconnects the client and stops all network traffic.</summary>
    /// <param name="_socket">La conexión que se cierra: si el hueco ya lo ocupa otra, no se toca.</param>
    public void Disconnect(TcpClient _socket)
    {
        lock (HostClients.clients)
        {
            if (_socket == null || tcp.socket != _socket)
            {
                return;
            }
            Debug.Log($"Player {id} has disconnected.");

            // Se encola antes de liberar el hueco, para no destruir al jugador que lo ocupe después
            ThreadManager.ExecuteOnMainThread(() =>
            {
                if (player != null)
                {
                    UnityEngine.Object.Destroy(player.gameObject);
                    player = null;
                    SendToClient.PlayerDisconnected(id);
                }
            });

            tcp.Disconnect();
            udp.Disconnect();
            isBusy = false;
        }
    }
}
