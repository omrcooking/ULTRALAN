using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ULTRALAN.Net;
using ULTRALAN.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ULTRALAN.Game
{
    public class LanManager : MonoBehaviour
    {
        public static LanManager Instance { get; private set; }

        public readonly P2PNetwork Network = new P2PNetwork();
        public readonly Dictionary<byte, PlayerInfo> Players = new Dictionary<byte, PlayerInfo>();
        public readonly Dictionary<byte, RemotePlayerAvatar> Avatars = new Dictionary<byte, RemotePlayerAvatar>();

        public string LocalPlayerName = "V1";
        public bool FriendlyFire = false;
        public bool SyncScenes = true;

        public bool IsApplyingRemoteSceneChange { get; private set; }
        public bool IsApplyingRemoteEnemyDamage { get; private set; }

        private float _stateSendTimer;
        private int _stateSendCounter;
        private const float StateSendInterval = 1f / 30f; // 30 Hz

        private string _lastKnownScene = "";
        private string _targetHostScene = "";
        private float _nextSceneLoadRetryTime;

        // Chat
        private bool _chatOpen;
        private string _chatInput = "";
        private readonly List<(string text, float expireTime)> _chatLog = new List<(string, float)>();
        private GameState _chatGameState;

        private string _lastHostIp = "127.0.0.1";

        private void Awake()
        {
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            Network.Dispose();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == "Main Menu")
            {
                MainMenuPatch.TryInjectPlayLanButton();
            }

            if (Network.IsRunning)
            {
                string currentScene = GetCurrentSceneName();
                UpdateLocalPlayerScene(currentScene);
                if (Network.IsHost && SyncScenes && !IsApplyingRemoteSceneChange && currentScene != "Main Menu")
                {
                    Network.SendReliable(PacketCodec.WriteSceneChange(currentScene));
                }
                foreach (var av in Avatars.Values)
                {
                    if (av != null)
                    {
                        if (!av.HasRealModel)
                            av.TryAttachRealModel();
                        if (Players.TryGetValue(av.PlayerId, out var pinfo))
                            av.IsSameScene = string.IsNullOrEmpty(pinfo.SceneName) || pinfo.SceneName == currentScene;
                    }
                }
            }
        }

        public static string GetCurrentSceneName()
        {
            string s = SceneHelper.CurrentScene;
            if (string.IsNullOrEmpty(s))
                s = SceneManager.GetActiveScene().name;
            return s ?? "Main Menu";
        }

        public bool StartHost(int port)
        {
            Players.Clear();
            ClearAvatars();

            bool ok = Network.StartHost(
                port,
                LocalPlayerName,
                GetCurrentSceneName,
                () => Players.Count,
                () => Players.Values.ToList(),
                () => (FriendlyFire, SyncScenes)
            );

            if (ok)
            {
                Players[1] = new PlayerInfo
                {
                    Id = 1,
                    Name = LocalPlayerName,
                    IsHost = true,
                    SceneName = GetCurrentSceneName()
                };
                AddChatLine($"[SYSTEM] Hosting P2P on port {port}.");
            }
            return ok;
        }

        public bool ConnectToHost(string ip, int port)
        {
            Players.Clear();
            ClearAvatars();
            _lastHostIp = ip;
            return Network.ConnectToHost(ip, port, LocalPlayerName);
        }

        public void Disconnect()
        {
            Network.Stop();
            Players.Clear();
            ClearAvatars();
            AddChatLine("[SYSTEM] Disconnected.");
        }

        public void BroadcastLobbySettings()
        {
            if (!Network.IsRunning || !Network.IsHost) return;
            Network.SendReliable(PacketCodec.WriteLobbySettings(FriendlyFire, SyncScenes));
        }

        public void BroadcastSceneChange(string sceneName)
        {
            if (!Network.IsRunning || !Network.IsHost || !SyncScenes) return;
            if (string.IsNullOrEmpty(sceneName)) return;
            UpdateLocalPlayerScene(sceneName);
            Network.SendReliable(PacketCodec.WriteSceneChange(sceneName));
        }

        private void UpdateLocalPlayerScene(string sceneName)
        {
            if (Network.LocalPlayerId != 0 && Players.TryGetValue(Network.LocalPlayerId, out var info))
            {
                info.SceneName = sceneName;
                Players[Network.LocalPlayerId] = info;
                if (Network.IsHost)
                {
                    Network.SendReliable(PacketCodec.WritePlayerList(Players.Values.ToList()));
                }
            }
        }

        private void Update()
        {
            DrainNetworkInbox();

            if (!Network.IsRunning) return;

            CheckSceneSync();

            // Send local player state at 30 Hz
            _stateSendTimer += Time.unscaledDeltaTime;
            if (_stateSendTimer >= StateSendInterval)
            {
                _stateSendTimer = 0f;
                SendLocalPlayerState();
            }

            // Detect local weapon fire for visual tracer + PvP hit
            if (!_chatOpen && (LanMenuUI.Instance == null || !LanMenuUI.Instance.IsOpen))
            {
                HandleLocalWeaponFireCheck();
                HandleChatInputToggle();
            }
            else if (_chatOpen)
            {
                if (Input.GetKeyDown(KeyCode.Escape))
                    CloseChat();
            }
        }

        private void CheckSceneSync()
        {
            string cur = GetCurrentSceneName();
            if (cur != _lastKnownScene)
            {
                _lastKnownScene = cur;
                UpdateLocalPlayerScene(cur);
                if (Network.IsHost && SyncScenes && !IsApplyingRemoteSceneChange && cur != "Main Menu")
                {
                    BroadcastSceneChange(cur);
                }
                foreach (var av in Avatars.Values)
                {
                    if (av != null)
                    {
                        if (!av.HasRealModel)
                            av.TryAttachRealModel();
                        if (Players.TryGetValue(av.PlayerId, out var pinfo))
                            av.IsSameScene = string.IsNullOrEmpty(pinfo.SceneName) || pinfo.SceneName == cur;
                    }
                }
            }

            if (!Network.IsHost && SyncScenes && !IsApplyingRemoteSceneChange &&
                !string.IsNullOrEmpty(_targetHostScene) &&
                _targetHostScene != "Main Menu" &&
                _targetHostScene != cur &&
                string.IsNullOrEmpty(SceneHelper.PendingScene) &&
                Time.unscaledTime >= _nextSceneLoadRetryTime)
            {
                _nextSceneLoadRetryTime = Time.unscaledTime + 3.0f;
                LoadSceneFromHost(_targetHostScene);
            }
        }

        private void HandleChatInputToggle()
        {
            if (Input.GetKeyDown(KeyCode.T) && NewMovement.Instance != null && NewMovement.Instance.activated)
            {
                _chatOpen = true;
                _chatInput = "";
                if (GameStateManager.Instance != null)
                {
                    _chatGameState = new GameState("ultralan_chat")
                    {
                        cursorLock = LockMode.Unlock,
                        cameraInputLock = LockMode.Lock,
                        playerInputLock = LockMode.Lock
                    };
                    GameStateManager.Instance.RegisterState(_chatGameState);
                }
            }
        }

        private void CloseChat()
        {
            _chatOpen = false;
            if (GameStateManager.Instance != null && _chatGameState != null)
            {
                GameStateManager.Instance.PopState("ultralan_chat");
                _chatGameState = null;
            }
        }

        private void SendLocalPlayerState()
        {
            var nm = NewMovement.Instance;
            if (nm == null || Network.LocalPlayerId == 0) return;

            var cc = nm.cc != null ? nm.cc : CameraController.Instance;
            float rotY = cc != null ? cc.rotationY : nm.transform.eulerAngles.y;
            float pitchX = cc != null ? cc.rotationX : 0f;
            Vector3 vel = nm.rb != null ? nm.rb.velocity : Vector3.zero;
            Vector3 feetPos = nm.playerCollider != null
                ? new Vector3(nm.transform.position.x, nm.playerCollider.bounds.min.y, nm.transform.position.z)
                : nm.transform.position;

            byte flags = 0;
            if (nm.sliding) flags |= 1;
            if (nm.boost) flags |= 2;
            if (nm.dead) flags |= 4;
            if (nm.gc != null && nm.gc.onGround) flags |= 8;

            var gc = GunControl.Instance;
            byte slot = gc != null ? (byte)Mathf.Clamp(gc.currentSlotIndex, 0, 255) : (byte)0;
            byte varIdx = gc != null ? (byte)Mathf.Clamp(gc.currentVariationIndex, 0, 255) : (byte)0;

            var state = new PlayerStateData
            {
                PlayerId = Network.LocalPlayerId,
                PosX = feetPos.x,
                PosY = feetPos.y,
                PosZ = feetPos.z,
                RotY = rotY,
                PitchX = pitchX,
                VelX = vel.x,
                VelY = vel.y,
                VelZ = vel.z,
                Hp = nm.hp,
                Flags = flags,
                WeaponSlot = slot,
                WeaponVar = varIdx
            };

            byte[] stateBytes = PacketCodec.WritePlayerState(state);
            Network.SendUnreliable(stateBytes);

            // Reliable heartbeat every ~0.5s so position/visibility never stays stuck if unreliable UDP drops
            _stateSendCounter++;
            if (_stateSendCounter >= 15)
            {
                _stateSendCounter = 0;
                Network.SendReliable(stateBytes);
            }
        }

        private void HandleLocalWeaponFireCheck()
        {
            var nm = NewMovement.Instance;
            var gc = GunControl.Instance;
            if (nm == null || !nm.activated || nm.dead || gc == null || gc.noWeapons) return;

            if (Input.GetMouseButtonDown(0))
            {
                var cam = Camera.main;
                if (cam == null) return;

                Vector3 origin = cam.transform.position + cam.transform.forward * 0.6f + cam.transform.right * 0.15f - cam.transform.up * 0.1f;
                Vector3 dir = cam.transform.forward;
                Vector3 hitPoint = origin + dir * 80f;
                bool hasHit = false;

                if (Physics.Raycast(cam.transform.position, dir, out RaycastHit hit, 150f))
                {
                    hitPoint = hit.point;
                    hasHit = true;

                    if (FriendlyFire)
                    {
                        var hb = hit.collider.GetComponent<RemotePlayerHitbox>();
                        if (hb != null && hb.PlayerId != Network.LocalPlayerId)
                        {
                            Network.SendReliable(PacketCodec.WritePlayerDamage(hb.PlayerId, Network.LocalPlayerId, 20));
                        }
                    }
                }

                var fire = new WeaponFireData
                {
                    PlayerId = Network.LocalPlayerId,
                    OriginX = origin.x,
                    OriginY = origin.y,
                    OriginZ = origin.z,
                    DirX = dir.x,
                    DirY = dir.y,
                    DirZ = dir.z,
                    HasHit = hasHit,
                    HitX = hitPoint.x,
                    HitY = hitPoint.y,
                    HitZ = hitPoint.z,
                    Slot = (byte)Mathf.Clamp(gc.currentSlotIndex, 0, 255),
                    Variation = (byte)Mathf.Clamp(gc.currentVariationIndex, 0, 255)
                };
                Network.SendUnreliable(PacketCodec.WriteWeaponFire(fire));
            }
        }

        private void DrainNetworkInbox()
        {
            while (Network.Inbox.TryDequeue(out var pkt))
            {
                if (pkt.Data == null || pkt.Data.Length == 0) continue;
                try
                {
                    HandlePacket(pkt);
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning($"Packet parse error: {ex.Message}");
                }
            }
        }

        private void HandlePacket(in IncomingPacket pkt)
        {
            var type = (PacketType)pkt.Data[0];
            using var ms = new MemoryStream(pkt.Data, 1, pkt.Data.Length - 1);
            using var br = new BinaryReader(ms, Encoding.UTF8);

            switch (type)
            {
                case PacketType.JoinRequest:
                {
                    if (!Network.IsHost) break;
                    string name = br.ReadString();
                    var info = new PlayerInfo
                    {
                        Id = pkt.SenderId,
                        Name = name,
                        IsHost = false,
                        SceneName = GetCurrentSceneName()
                    };
                    Players[pkt.SenderId] = info;
                    EnsureAvatar(info);
                    Network.SendReliable(PacketCodec.WritePlayerList(Players.Values.ToList()));
                    AddChatLine($"[LAN] {name} joined the game.");
                    break;
                }

                case PacketType.JoinAccept:
                {
                    byte assignedId = br.ReadByte();
                    string hostScene = br.ReadString();
                    FriendlyFire = br.ReadBoolean();
                    SyncScenes = br.ReadBoolean();
                    byte count = br.ReadByte();

                    Network.SetAssignedLocalId(assignedId, _lastHostIp);
                    Players.Clear();
                    for (int i = 0; i < count; i++)
                    {
                        var p = new PlayerInfo
                        {
                            Id = br.ReadByte(),
                            Name = br.ReadString(),
                            IsHost = br.ReadBoolean(),
                            SceneName = br.ReadString()
                        };
                        Players[p.Id] = p;
                        if (p.Id != assignedId) EnsureAvatar(p);
                    }

                    AddChatLine($"[LAN] Connected as #{assignedId}!");

                    if (SyncScenes && !string.IsNullOrEmpty(hostScene) && hostScene != "Main Menu")
                    {
                        _targetHostScene = hostScene;
                        if (hostScene != GetCurrentSceneName())
                        {
                            _nextSceneLoadRetryTime = Time.unscaledTime + 3.0f;
                            LoadSceneFromHost(hostScene);
                        }
                    }
                    break;
                }

                case PacketType.PlayerLeft:
                {
                    byte id = br.ReadByte();
                    if (Players.TryGetValue(id, out var info))
                    {
                        AddChatLine($"[LAN] {info.Name} left.");
                        Players.Remove(id);
                    }
                    RemoveAvatar(id);
                    break;
                }

                case PacketType.PlayerList:
                {
                    byte count = br.ReadByte();
                    var seen = new HashSet<byte>();
                    string localScene = GetCurrentSceneName();
                    string hostSceneFromList = null;
                    for (int i = 0; i < count; i++)
                    {
                        var p = new PlayerInfo
                        {
                            Id = br.ReadByte(),
                            Name = br.ReadString(),
                            IsHost = br.ReadBoolean(),
                            SceneName = br.ReadString()
                        };
                        Players[p.Id] = p;
                        seen.Add(p.Id);
                        if (p.IsHost) hostSceneFromList = p.SceneName;
                        if (p.Id != Network.LocalPlayerId)
                        {
                            var av = EnsureAvatar(p);
                            av.IsSameScene = string.IsNullOrEmpty(p.SceneName) || p.SceneName == localScene;
                        }
                    }
                    foreach (var existingId in Avatars.Keys.ToList())
                    {
                        if (!seen.Contains(existingId)) RemoveAvatar(existingId);
                    }
                    if (!Network.IsHost && SyncScenes && !string.IsNullOrEmpty(hostSceneFromList) && hostSceneFromList != "Main Menu")
                    {
                        _targetHostScene = hostSceneFromList;
                    }
                    break;
                }

                case PacketType.PlayerState:
                {
                    var state = PacketCodec.ReadPlayerState(br);
                    if (state.PlayerId == Network.LocalPlayerId) break;
                    if (!Avatars.TryGetValue(state.PlayerId, out var avatar))
                    {
                        string pname = Players.TryGetValue(state.PlayerId, out var pi) ? pi.Name : $"Player {state.PlayerId}";
                        avatar = EnsureAvatar(new PlayerInfo { Id = state.PlayerId, Name = pname });
                    }
                    avatar.ApplyState(state);
                    break;
                }

                case PacketType.SceneChange:
                {
                    if (Network.IsHost) break;
                    string scene = br.ReadString();
                    if (SyncScenes && !string.IsNullOrEmpty(scene) && scene != "Main Menu")
                    {
                        _targetHostScene = scene;
                        if (scene != GetCurrentSceneName())
                        {
                            _nextSceneLoadRetryTime = Time.unscaledTime + 3.0f;
                            LoadSceneFromHost(scene);
                        }
                    }
                    break;
                }

                case PacketType.WeaponFire:
                {
                    var fire = PacketCodec.ReadWeaponFire(br);
                    if (fire.PlayerId == Network.LocalPlayerId) break;
                    SpawnTracer(new Vector3(fire.OriginX, fire.OriginY, fire.OriginZ),
                                new Vector3(fire.HitX, fire.HitY, fire.HitZ),
                                fire.Slot);
                    break;
                }

                case PacketType.PlayerDamage:
                {
                    byte targetId = br.ReadByte();
                    byte attackerId = br.ReadByte();
                    int dmg = br.ReadInt32();
                    if (targetId == Network.LocalPlayerId && FriendlyFire && NewMovement.Instance != null && !NewMovement.Instance.dead)
                    {
                        NewMovement.Instance.GetHurt(dmg, true, 1f, false, false, 0.35f, false);
                        if (Players.TryGetValue(attackerId, out var attacker))
                            AddChatLine($"[PVP] Hit by {attacker.Name} (-{dmg} HP)");
                    }
                    break;
                }

                case PacketType.EnemyDamage:
                {
                    var ed = PacketCodec.ReadEnemyDamage(br);
                    ApplyRemoteEnemyDamage(ed);
                    break;
                }

                case PacketType.ChatMessage:
                {
                    byte senderId = br.ReadByte();
                    string senderName = br.ReadString();
                    string text = br.ReadString();
                    if (senderId != Network.LocalPlayerId)
                        AddChatLine($"{senderName}: {text}");
                    break;
                }

                case PacketType.LobbySettings:
                {
                    FriendlyFire = br.ReadBoolean();
                    SyncScenes = br.ReadBoolean();
                    AddChatLine($"[LAN] Host updated settings: PvP={(FriendlyFire ? "ON" : "OFF")}, LevelSync={(SyncScenes ? "ON" : "OFF")}");
                    break;
                }
            }
        }

        private void LoadSceneFromHost(string sceneName)
        {
            IsApplyingRemoteSceneChange = true;
            try
            {
                AddChatLine($"[LAN] Loading level: {sceneName}");
                LanMenuUI.Instance?.Close();
                SceneHelper.LoadScene(sceneName, false);
            }
            finally
            {
                IsApplyingRemoteSceneChange = false;
            }
        }

        private void ApplyRemoteEnemyDamage(in EnemyDamageData ed)
        {
            var enemies = FindObjectsOfType<EnemyIdentifier>();
            EnemyIdentifier best = null;
            float bestDist = 4.5f;
            Vector3 targetPos = new Vector3(ed.PosX, ed.PosY, ed.PosZ);

            foreach (var eid in enemies)
            {
                if (eid == null || eid.dead) continue;
                if (!string.IsNullOrEmpty(ed.EnemyName) && eid.FullName != ed.EnemyName) continue;
                float d = Vector3.Distance(eid.transform.position, targetPos);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = eid;
                }
            }

            if (best == null) return;

            IsApplyingRemoteEnemyDamage = true;
            try
            {
                if (ed.IsKill)
                    best.InstaKill();
                else
                    best.SimpleDamage(ed.Damage);
            }
            finally
            {
                IsApplyingRemoteEnemyDamage = false;
            }
        }

        private RemotePlayerAvatar EnsureAvatar(PlayerInfo info)
        {
            if (Avatars.TryGetValue(info.Id, out var existing) && existing != null)
                return existing;
            var avatar = RemotePlayerAvatar.Create(info.Id, info.Name);
            Avatars[info.Id] = avatar;
            return avatar;
        }

        private void RemoveAvatar(byte id)
        {
            if (Avatars.TryGetValue(id, out var av))
            {
                if (av != null) Destroy(av.gameObject);
                Avatars.Remove(id);
            }
        }

        private void ClearAvatars()
        {
            foreach (var av in Avatars.Values)
            {
                if (av != null) Destroy(av.gameObject);
            }
            Avatars.Clear();
        }

        private void SpawnTracer(Vector3 start, Vector3 end, byte slot)
        {
            var go = new GameObject("ULTRALAN_Tracer");
            var lr = go.AddComponent<LineRenderer>();
            lr.positionCount = 2;
            lr.SetPosition(0, start);
            lr.SetPosition(1, end);
            lr.startWidth = 0.06f;
            lr.endWidth = 0.02f;
            var mat = new Material(Shader.Find("Sprites/Default"));
            Color c = slot switch
            {
                1 => new Color(0.3f, 0.8f, 1f),
                2 => new Color(1f, 0.6f, 0.2f),
                3 => new Color(1f, 0.9f, 0.2f),
                4 => new Color(0.3f, 1f, 0.4f),
                _ => Color.white
            };
            mat.color = c;
            lr.material = mat;
            Destroy(go, 0.16f);
        }

        public void AddChatLine(string text)
        {
            _chatLog.Add((text, Time.unscaledTime + 8f));
            if (_chatLog.Count > 12) _chatLog.RemoveAt(0);
        }

        private void OnGUI()
        {
            if (!Network.IsRunning) return;

            // Compact top-left status pill
            GUI.Box(new Rect(12, 12, 260, 26), $"ULTRALAN: {(Network.IsHost ? "HOST" : "CLIENT")} | {Players.Count}P | [F9] Menu");

            // TAB scoreboard
            if (Input.GetKey(KeyCode.Tab))
            {
                float h = 40 + Players.Count * 24;
                GUI.Box(new Rect(Screen.width * 0.5f - 180, 60, 360, h), "ULTRALAN PLAYERS");
                float y = 88;
                foreach (var p in Players.Values)
                {
                    string role = p.IsHost ? "[HOST]" : $"[#{p.Id}]";
                    string syncTag = p.Id == Network.LocalPlayerId
                        ? "[YOU]"
                        : (Avatars.TryGetValue(p.Id, out var av) && av != null && av.HasReceivedState ? $"[HP:{av.Hp}]" : "[WAIT]");
                    GUI.Label(new Rect(Screen.width * 0.5f - 165, y, 330, 22), $"{role} {p.Name} {syncTag} — {p.SceneName}");
                    y += 24;
                }
            }

            // Chat log
            float cy = Screen.height - 180;
            for (int i = 0; i < _chatLog.Count; i++)
            {
                if (_chatOpen || Time.unscaledTime < _chatLog[i].expireTime)
                {
                    GUI.Label(new Rect(16, cy, 520, 22), _chatLog[i].text);
                    cy += 20;
                }
            }

            // Chat input
            if (_chatOpen)
            {
                GUI.SetNextControlName("ULTRALAN_ChatInput");
                _chatInput = GUI.TextField(new Rect(16, Screen.height - 46, 360, 26), _chatInput, 120);
                GUI.FocusControl("ULTRALAN_ChatInput");

                if (Event.current.type == EventType.KeyDown && (Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter))
                {
                    if (!string.IsNullOrWhiteSpace(_chatInput))
                    {
                        string msg = _chatInput.Trim();
                        AddChatLine($"{LocalPlayerName}: {msg}");
                        Network.SendReliable(PacketCodec.WriteChatMessage(Network.LocalPlayerId, LocalPlayerName, msg));
                    }
                    CloseChat();
                    Event.current.Use();
                }
            }
        }
    }
}