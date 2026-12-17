using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace ULTRALAN.Net
{
    public struct IncomingPacket
    {
        public byte SenderId;
        public byte[] Data;
        public bool IsUdp;
    }

    /// <summary>
    /// Pure UDP P2P network layer (works over LAN, Hamachi, Radmin VPN, ZeroTier, AND Mochi UDP tunnel).
    /// Wire format:
    ///   [0] = 0x00 (Unreliable) + payload
    ///   [0] = 0x01 (Reliable)   + uint32 seqId + payload
    ///   [0] = 0x02 (Ack)        + uint32 seqId
    /// </summary>
    public class P2PNetwork : IDisposable
    {
        public const int DiscoveryPort = 7778;
        private const string BeaconMagic = "ULTRALAN_BEACON_V1";

        private const byte ChanUnreliable = 0x00;
        private const byte ChanReliable = 0x01;
        private const byte ChanAck = 0x02;

        public bool IsRunning { get; private set; }
        public bool IsHost { get; private set; }
        public byte LocalPlayerId { get; private set; }
        public int Port { get; private set; } = 7777;
        public string StatusText { get; private set; } = "Disconnected";

        public readonly ConcurrentQueue<IncomingPacket> Inbox = new ConcurrentQueue<IncomingPacket>();
        public readonly ConcurrentDictionary<string, DiscoveredHost> DiscoveredHosts = new ConcurrentDictionary<string, DiscoveredHost>();

        private UdpClient _udp;
        private UdpClient _discoveryUdp;
        private CancellationTokenSource _cts;

        // Host state
        private readonly ConcurrentDictionary<byte, PeerState> _clients = new ConcurrentDictionary<byte, PeerState>();
        private readonly ConcurrentDictionary<string, byte> _endpointToClientId = new ConcurrentDictionary<string, byte>();
        private byte _nextPlayerId = 2;

        // Client state
        private IPEndPoint _hostEndPoint;
        private PeerState _hostPeer;
        private string _pendingHostIp;

        private uint _nextSeqId = 1;
        private readonly object _seqLock = new object();

        private string _hostName = "Host";
        private Func<string> _getSceneFunc;
        private Func<int> _getPlayerCountFunc;
        private Func<List<PlayerInfo>> _getPlayersFunc;
        private Func<(bool friendlyFire, bool syncScenes)> _getSettingsFunc;

        private class PendingReliable
        {
            public uint SeqId;
            public byte[] FramedPacket;
            public IPEndPoint Target;
            public long LastSentMs;
            public int Retries;
        }

        private class PeerState
        {
            public byte Id;
            public string Name;
            public IPEndPoint EndPoint;
            public long LastSeenMs;
            public readonly HashSet<uint> SeenSeqIds = new HashSet<uint>();
            public readonly ConcurrentDictionary<uint, PendingReliable> PendingAcks = new ConcurrentDictionary<uint, PendingReliable>();
        }

        public void StartDiscoveryListener()
        {
            if (_discoveryUdp != null) return;
            try
            {
                _discoveryUdp = new UdpClient();
                _discoveryUdp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _discoveryUdp.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
                _discoveryUdp.EnableBroadcast = true;

                new Thread(DiscoveryListenLoop) { IsBackground = true, Name = "ULTRALAN_Discovery" }.Start();
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"LAN discovery listener bind failed (port {DiscoveryPort}): {ex.Message}");
            }
        }

        private void DiscoveryListenLoop()
        {
            var ep = new IPEndPoint(IPAddress.Any, 0);
            while (_discoveryUdp != null)
            {
                try
                {
                    var bytes = _discoveryUdp.Receive(ref ep);
                    var msg = Encoding.UTF8.GetString(bytes);
                    var parts = msg.Split('|');
                    if (parts.Length >= 5 && parts[0] == BeaconMagic)
                    {
                        if (int.TryParse(parts[1], out int gamePort) && int.TryParse(parts[3], out int count))
                        {
                            string ip = ep.Address.ToString();
                            string key = $"{ip}:{gamePort}";
                            DiscoveredHosts[key] = new DiscoveredHost
                            {
                                IpAddress = ip,
                                Port = gamePort,
                                HostName = parts[2],
                                PlayerCount = count,
                                SceneName = parts[4],
                                LastSeenTime = Environment.TickCount / 1000f
                            };
                        }
                    }
                }
                catch
                {
                    Thread.Sleep(200);
                }
            }
        }

        public bool StartHost(
            int port,
            string hostName,
            Func<string> getScene,
            Func<int> getPlayerCount,
            Func<List<PlayerInfo>> getPlayers,
            Func<(bool friendlyFire, bool syncScenes)> getSettings)
        {
            Stop();
            try
            {
                Port = port;
                _hostName = hostName;
                _getSceneFunc = getScene;
                _getPlayerCountFunc = getPlayerCount;
                _getPlayersFunc = getPlayers;
                _getSettingsFunc = getSettings;

                _cts = new CancellationTokenSource();
                IsHost = true;
                LocalPlayerId = 1;
                _nextPlayerId = 2;

                _udp = new UdpClient();
                _udp.Client.ExclusiveAddressUse = true;
                _udp.Client.Bind(new IPEndPoint(IPAddress.Any, port));
                _udp.EnableBroadcast = true;
                DisableUdpConnReset(_udp);

                IsRunning = true;
                StatusText = $"Hosting UDP on port {port}";

                new Thread(UdpReceiveLoop) { IsBackground = true, Name = "ULTRALAN_UdpRecv" }.Start();
                new Thread(ReliableRetryLoop) { IsBackground = true, Name = "ULTRALAN_Retry" }.Start();
                new Thread(HostBeaconLoop) { IsBackground = true, Name = "ULTRALAN_Beacon" }.Start();

                return true;
            }
            catch (Exception ex)
            {
                StatusText = $"Host failed: {ex.Message}";
                Plugin.Log?.LogError(StatusText);
                Stop();
                return false;
            }
        }

        public bool ConnectToHost(string ip, int port, string playerName)
        {
            Stop();
            try
            {
                Port = port;
                _cts = new CancellationTokenSource();
                IsHost = false;
                LocalPlayerId = 0;

                string trimmed = ip.Trim();
                if (!IPAddress.TryParse(trimmed, out var addr))
                {
                    var addresses = Dns.GetHostAddresses(trimmed);
                    addr = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addresses.First();
                }

                _pendingHostIp = addr.ToString();
                _hostEndPoint = new IPEndPoint(addr, port);
                _hostPeer = new PeerState
                {
                    Id = 1,
                    Name = "Host",
                    EndPoint = _hostEndPoint,
                    LastSeenMs = Environment.TickCount
                };

                _udp = new UdpClient(0);
                DisableUdpConnReset(_udp);
                int localUdpPort = ((IPEndPoint)_udp.Client.LocalEndPoint).Port;

                IsRunning = true;
                StatusText = $"Connecting via UDP to {addr}:{port}...";

                new Thread(UdpReceiveLoop) { IsBackground = true, Name = "ULTRALAN_UdpRecv" }.Start();
                new Thread(ReliableRetryLoop) { IsBackground = true, Name = "ULTRALAN_Retry" }.Start();

                SendReliableToPeer(_hostPeer, PacketCodec.WriteJoinRequest(playerName, localUdpPort));
                return true;
            }
            catch (Exception ex)
            {
                StatusText = $"Connect failed: {ex.Message}";
                Plugin.Log?.LogError(StatusText);
                Stop();
                return false;
            }
        }

        public void SetAssignedLocalId(byte id, string hostIp)
        {
            LocalPlayerId = id;
            StatusText = $"Connected to {hostIp}:{Port} (ID #{id})";
        }

        public void Stop()
        {
            IsRunning = false;
            try { _cts?.Cancel(); } catch { }
            try { _udp?.Close(); } catch { }

            _clients.Clear();
            _endpointToClientId.Clear();
            _hostPeer = null;
            _hostEndPoint = null;
            _udp = null;
            LocalPlayerId = 0;
            IsHost = false;
            StatusText = "Disconnected";
        }

        public void Dispose()
        {
            Stop();
            try { _discoveryUdp?.Close(); } catch { }
            _discoveryUdp = null;
        }

        // --- Sending ---

        public void SendReliable(byte[] payload, byte targetPlayerId = 0)
        {
            if (!IsRunning || _udp == null || payload == null) return;
            if (IsHost)
            {
                foreach (var kv in _clients)
                {
                    if (targetPlayerId == 0 || kv.Key == targetPlayerId)
                        SendReliableToPeer(kv.Value, payload);
                }
            }
            else if (_hostPeer != null)
            {
                SendReliableToPeer(_hostPeer, payload);
            }
        }

        public void SendUnreliable(byte[] payload)
        {
            if (!IsRunning || _udp == null || payload == null) return;
            byte[] framed = new byte[payload.Length + 1];
            framed[0] = ChanUnreliable;
            Buffer.BlockCopy(payload, 0, framed, 1, payload.Length);

            try
            {
                if (IsHost)
                {
                    foreach (var c in _clients.Values)
                        _udp.Send(framed, framed.Length, c.EndPoint);
                }
                else if (_hostEndPoint != null)
                {
                    _udp.Send(framed, framed.Length, _hostEndPoint);
                }
            }
            catch { }
        }

        private void SendReliableToPeer(PeerState peer, byte[] payload)
        {
            if (peer == null || _udp == null) return;
            uint seq;
            lock (_seqLock) { seq = _nextSeqId++; }

            byte[] framed = new byte[5 + payload.Length];
            framed[0] = ChanReliable;
            Buffer.BlockCopy(BitConverter.GetBytes(seq), 0, framed, 1, 4);
            Buffer.BlockCopy(payload, 0, framed, 5, payload.Length);

            var pending = new PendingReliable
            {
                SeqId = seq,
                FramedPacket = framed,
                Target = peer.EndPoint,
                LastSentMs = Environment.TickCount,
                Retries = 0
            };
            peer.PendingAcks[seq] = pending;

            try { _udp.Send(framed, framed.Length, peer.EndPoint); } catch { }
        }

        private void SendAck(IPEndPoint target, uint seqId)
        {
            if (_udp == null) return;
            byte[] ack = new byte[5];
            ack[0] = ChanAck;
            Buffer.BlockCopy(BitConverter.GetBytes(seqId), 0, ack, 1, 4);
            try { _udp.Send(ack, ack.Length, target); } catch { }
        }

        private void ReliableRetryLoop()
        {
            while (IsRunning && !_cts.IsCancellationRequested)
            {
                long now = Environment.TickCount;
                if (IsHost)
                {
                    foreach (var peer in _clients.Values)
                        RetryPeerPending(peer, now);
                }
                else if (_hostPeer != null)
                {
                    RetryPeerPending(_hostPeer, now);
                }
                Thread.Sleep(120);
            }
        }

        private void RetryPeerPending(PeerState peer, long now)
        {
            foreach (var kv in peer.PendingAcks)
            {
                var p = kv.Value;
                if (unchecked(now - p.LastSentMs) >= 160)
                {
                    if (p.Retries >= 25)
                    {
                        peer.PendingAcks.TryRemove(kv.Key, out _);
                        if (!IsHost && LocalPlayerId == 0)
                        {
                            StatusText = $"No response from {_pendingHostIp}:{Port} (Host or Mochi not running on port {Port})";
                            IsRunning = false;
                        }
                        continue;
                    }
                    p.Retries++;
                    p.LastSentMs = now;
                    try { _udp?.Send(p.FramedPacket, p.FramedPacket.Length, p.Target); } catch { }
                }
            }
        }

        // --- Receiving ---

        private void UdpReceiveLoop()
        {
            var ep = new IPEndPoint(IPAddress.Any, 0);
            while (IsRunning && !_cts.IsCancellationRequested && _udp != null)
            {
                try
                {
                    byte[] raw = _udp.Receive(ref ep);
                    if (raw == null || raw.Length < 2) continue;

                    byte chan = raw[0];
                    if (chan == ChanAck)
                    {
                        if (raw.Length < 5) continue;
                        uint ackSeq = BitConverter.ToUInt32(raw, 1);
                        var peer = FindPeerForEndpoint(ep);
                        peer?.PendingAcks.TryRemove(ackSeq, out _);
                        continue;
                    }

                    byte[] payload;
                    bool isReliable = chan == ChanReliable;
                    if (isReliable)
                    {
                        if (raw.Length < 6) continue;
                        uint seq = BitConverter.ToUInt32(raw, 1);
                        SendAck(ep, seq);

                        payload = new byte[raw.Length - 5];
                        Buffer.BlockCopy(raw, 5, payload, 0, payload.Length);

                        var existingPeer = FindPeerForEndpoint(ep);
                        if (existingPeer != null)
                        {
                            lock (existingPeer.SeenSeqIds)
                            {
                                if (!existingPeer.SeenSeqIds.Add(seq))
                                    continue; // duplicate reliable packet
                                if (existingPeer.SeenSeqIds.Count > 2048)
                                    existingPeer.SeenSeqIds.Clear();
                            }
                        }
                    }
                    else
                    {
                        payload = new byte[raw.Length - 1];
                        Buffer.BlockCopy(raw, 1, payload, 0, payload.Length);
                    }

                    if (payload.Length == 0) continue;

                    if (IsHost)
                        HandleHostIncoming(ep, payload, isReliable);
                    else
                        Inbox.Enqueue(new IncomingPacket { SenderId = 1, Data = payload, IsUdp = !isReliable });
                }
                catch (SocketException sex)
                {
                    if (!IsRunning) break;
                    if (sex.SocketErrorCode != SocketError.ConnectionReset && sex.SocketErrorCode != SocketError.Interrupted)
                        Plugin.Log?.LogWarning($"UDP recv error ({sex.SocketErrorCode}): {sex.Message}");
                }
                catch (Exception ex)
                {
                    if (!IsRunning) break;
                    Plugin.Log?.LogWarning($"UDP recv exception: {ex.Message}");
                }
            }
        }

        private PeerState FindPeerForEndpoint(IPEndPoint ep)
        {
            if (!IsHost) return _hostPeer;
            if (_endpointToClientId.TryGetValue(ep.ToString(), out byte id) && _clients.TryGetValue(id, out var peer))
                return peer;
            return null;
        }

        private void HandleHostIncoming(IPEndPoint ep, byte[] payload, bool isReliable)
        {
            string epKey = ep.ToString();
            var pktType = (PacketType)payload[0];

            if (pktType == PacketType.JoinRequest)
            {
                byte assignedId;
                PeerState peer;
                if (_endpointToClientId.TryGetValue(epKey, out byte existingId) && _clients.TryGetValue(existingId, out var existingPeer))
                {
                    assignedId = existingId;
                    peer = existingPeer;
                }
                else
                {
                    using var ms = new MemoryStream(payload, 1, payload.Length - 1);
                    using var br = new BinaryReader(ms, Encoding.UTF8);
                    string playerName = br.ReadString();

                    assignedId = _nextPlayerId++;
                    peer = new PeerState
                    {
                        Id = assignedId,
                        Name = playerName,
                        EndPoint = new IPEndPoint(ep.Address, ep.Port),
                        LastSeenMs = Environment.TickCount
                    };
                    _clients[assignedId] = peer;
                    _endpointToClientId[epKey] = assignedId;
                    Inbox.Enqueue(new IncomingPacket { SenderId = assignedId, Data = payload, IsUdp = false });
                }

                var players = _getPlayersFunc?.Invoke() ?? new List<PlayerInfo>();
                if (!players.Any(p => p.Id == assignedId))
                {
                    players.Add(new PlayerInfo
                    {
                        Id = assignedId,
                        Name = peer.Name,
                        IsHost = false,
                        SceneName = _getSceneFunc?.Invoke() ?? ""
                    });
                }
                var settings = _getSettingsFunc?.Invoke() ?? (false, true);
                var accept = PacketCodec.WriteJoinAccept(assignedId, _getSceneFunc?.Invoke() ?? "", settings.friendlyFire, settings.syncScenes, players);
                SendReliableToPeer(peer, accept);
                return;
            }

            if (!_endpointToClientId.TryGetValue(epKey, out byte senderId) || !_clients.TryGetValue(senderId, out var senderPeer))
                return;

            senderPeer.LastSeenMs = Environment.TickCount;

            // Relay to other clients
            if (isReliable)
            {
                if (pktType == PacketType.WeaponFire || pktType == PacketType.PlayerDamage ||
                    pktType == PacketType.EnemyDamage || pktType == PacketType.ChatMessage ||
                    pktType == PacketType.PlayerState)
                {
                    foreach (var kv in _clients)
                    {
                        if (kv.Key != senderId)
                            SendReliableToPeer(kv.Value, payload);
                    }
                }
            }
            else
            {
                byte[] framed = new byte[payload.Length + 1];
                framed[0] = ChanUnreliable;
                Buffer.BlockCopy(payload, 0, framed, 1, payload.Length);
                foreach (var kv in _clients)
                {
                    if (kv.Key != senderId)
                    {
                        try { _udp?.Send(framed, framed.Length, kv.Value.EndPoint); } catch { }
                    }
                }
            }

            Inbox.Enqueue(new IncomingPacket { SenderId = senderId, Data = payload, IsUdp = !isReliable });
        }

        private void HostBeaconLoop()
        {
            using var sender = new UdpClient();
            sender.EnableBroadcast = true;
            var broadcastEp = new IPEndPoint(IPAddress.Broadcast, DiscoveryPort);
            while (IsRunning && IsHost && !_cts.IsCancellationRequested)
            {
                try
                {
                    string scene = _getSceneFunc?.Invoke() ?? "Main Menu";
                    int count = _getPlayerCountFunc?.Invoke() ?? 1;
                    string payload = $"{BeaconMagic}|{Port}|{_hostName}|{count}|{scene}";
                    byte[] bytes = Encoding.UTF8.GetBytes(payload);
                    sender.Send(bytes, bytes.Length, broadcastEp);
                }
                catch { }
                Thread.Sleep(1500);
            }
        }

        public static List<string> GetLocalIPv4Addresses()
        {
            var list = new List<string>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = ua.Address.ToString();
                        string tag = ClassifyAdapter(ip, ni.Name);
                        list.Add($"{ip} ({tag})");
                    }
                }
            }
            catch { }
            if (list.Count == 0) list.Add("127.0.0.1 (Loopback)");
            return list;
        }

        private static void DisableUdpConnReset(UdpClient client)
        {
            try
            {
                const int SIO_UDP_CONNRESET = -1744830452;
                client.Client.IOControl((IOControlCode)SIO_UDP_CONNRESET, new byte[] { 0, 0, 0, 0 }, null);
            }
            catch { }
        }

        private static string ClassifyAdapter(string ip, string name)
        {
            string lower = (name ?? "").ToLowerInvariant();
            if (lower.Contains("hamachi") || ip.StartsWith("25.")) return "Hamachi";
            if (lower.Contains("radmin") || ip.StartsWith("26.")) return "Radmin VPN";
            if (lower.Contains("zerotier")) return "ZeroTier";
            if (lower.Contains("tailscale") || ip.StartsWith("100.")) return "Tailscale";
            return name;
        }
    }
}