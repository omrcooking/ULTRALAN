using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using ULTRALAN.Game;
using ULTRALAN.Net;
using UnityEngine;

namespace ULTRALAN.UI
{
    public class LanMenuUI : MonoBehaviour
    {
        public static LanMenuUI Instance { get; private set; }

        public bool IsOpen { get; private set; }

        private string _playerName = "V1_" + UnityEngine.Random.Range(10, 99);
        private string _connectIp = "127.0.0.1";
        private string _portStr = "7777";
        private string _feedbackMsg = "";
        private Vector2 _scrollDiscovered;
        private Vector2 _scrollPlayers;

        private GameState _menuGameState;
        private Texture2D _bgTex;
        private Texture2D _panelTex;
        private Texture2D _btnTex;
        private Texture2D _btnHoverTex;
        private bool _stylesReady;
        private GUIStyle _titleStyle;
        private GUIStyle _headerStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _btnStyle;
        private GUIStyle _redBtnStyle;
        private GUIStyle _inputStyle;
        private GUIStyle _boxStyle;

        private void Awake()
        {
            Instance = this;
        }

        public void Open()
        {
            if (IsOpen) return;
            IsOpen = true;
            LanManager.Instance?.Network.StartDiscoveryListener();

            if (GameStateManager.Instance != null)
            {
                _menuGameState = new GameState("ultralan_menu")
                {
                    cursorLock = LockMode.Unlock,
                    cameraInputLock = LockMode.Lock,
                    playerInputLock = LockMode.Lock
                };
                GameStateManager.Instance.RegisterState(_menuGameState);
            }
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            if (GameStateManager.Instance != null && _menuGameState != null)
            {
                GameStateManager.Instance.PopState("ultralan_menu");
                _menuGameState = null;
            }
        }

        public void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F9))
            {
                Toggle();
            }
            else if (IsOpen && Input.GetKeyDown(KeyCode.Escape))
            {
                Close();
            }
        }

        private void EnsureStyles()
        {
            if (_stylesReady) return;
            _stylesReady = true;

            _bgTex = MakeTex(new Color(0.04f, 0.04f, 0.05f, 0.94f));
            _panelTex = MakeTex(new Color(0.10f, 0.10f, 0.12f, 0.98f));
            _btnTex = MakeTex(new Color(0.18f, 0.18f, 0.22f, 1f));
            _btnHoverTex = MakeTex(new Color(0.75f, 0.10f, 0.10f, 1f));

            _titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 26,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft
            };
            _titleStyle.normal.textColor = new Color(1f, 0.22f, 0.22f);

            _headerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold
            };
            _headerStyle.normal.textColor = new Color(1f, 0.85f, 0.25f);

            _labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13
            };
            _labelStyle.normal.textColor = Color.white;

            _btnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                padding = new RectOffset(10, 10, 6, 6)
            };
            _btnStyle.normal.background = _btnTex;
            _btnStyle.hover.background = _btnHoverTex;
            _btnStyle.active.background = _btnHoverTex;
            _btnStyle.normal.textColor = Color.white;
            _btnStyle.hover.textColor = Color.white;

            _redBtnStyle = new GUIStyle(_btnStyle);
            _redBtnStyle.normal.background = MakeTex(new Color(0.65f, 0.08f, 0.08f, 1f));

            _inputStyle = new GUIStyle(GUI.skin.textField)
            {
                fontSize = 14,
                padding = new RectOffset(8, 8, 5, 5)
            };

            _boxStyle = new GUIStyle(GUI.skin.box);
            _boxStyle.normal.background = _panelTex;
        }

        private static Texture2D MakeTex(Color col)
        {
            var t = new Texture2D(1, 1);
            t.SetPixel(0, 0, col);
            t.Apply();
            return t;
        }

        private void OnGUI()
        {
            if (!IsOpen) return;
            EnsureStyles();

            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;

            float w = Mathf.Min(760f, Screen.width - 40f);
            float h = Mathf.Min(600f, Screen.height - 40f);
            Rect winRect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);

            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), MakeOverlayDim());
            GUI.DrawTexture(winRect, _bgTex);

            GUILayout.BeginArea(new Rect(winRect.x + 20, winRect.y + 16, winRect.width - 40, winRect.height - 32));

            // Top bar
            GUILayout.BeginHorizontal();
            GUILayout.Label("ULTRALAN // P2P MULTIPLAYER", _titleStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("X  CLOSE (ESC)", _btnStyle, GUILayout.Width(130), GUILayout.Height(32)))
            {
                Close();
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(8);

            var mgr = LanManager.Instance;
            var net = mgr.Network;

            // Player name & status
            GUILayout.BeginHorizontal(_boxStyle);
            GUILayout.Label("PLAYER NAME:", _labelStyle, GUILayout.Width(110));
            GUI.enabled = !net.IsRunning;
            _playerName = GUILayout.TextField(_playerName, 20, _inputStyle, GUILayout.Width(180));
            GUI.enabled = true;
            GUILayout.Space(16);
            GUILayout.Label($"STATUS: {net.StatusText}", _labelStyle);
            GUILayout.EndHorizontal();

            GUILayout.Space(10);

            if (!net.IsRunning)
            {
                if (_feedbackMsg == "Connecting..." && net.StatusText.StartsWith("No response"))
                    _feedbackMsg = net.StatusText;
                DrawDisconnectedView(mgr, net);
            }
            else
            {
                DrawConnectedLobby(mgr, net);
            }

            if (!string.IsNullOrEmpty(_feedbackMsg))
            {
                GUILayout.Space(6);
                GUILayout.Label(_feedbackMsg, _headerStyle);
            }

            GUILayout.EndArea();
        }

        private Texture2D _dimTex;
        private Texture2D MakeOverlayDim()
        {
            if (_dimTex == null) _dimTex = MakeTex(new Color(0f, 0f, 0f, 0.65f));
            return _dimTex;
        }

        private void DrawDisconnectedView(LanManager mgr, P2PNetwork net)
        {
            GUILayout.BeginHorizontal();

            // Left column: JOIN BY IP
            GUILayout.BeginVertical(_boxStyle, GUILayout.Width(350), GUILayout.ExpandHeight(true));
            GUILayout.Label("JOIN BY IP (P2P / MOCHI / HAMACHI)", _headerStyle);
            GUILayout.Space(4);

            GUILayout.Label("Host IP (or 127.0.0.1 if using Mochi):", _labelStyle);
            GUILayout.BeginHorizontal();
            _connectIp = GUILayout.TextField(_connectIp, 64, _inputStyle);
            if (GUILayout.Button("MOCHI", _btnStyle, GUILayout.Width(68)))
            {
                _connectIp = "127.0.0.1";
                _feedbackMsg = "Set IP to 127.0.0.1 for Mochi tunnel!";
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(6);

            GUILayout.BeginHorizontal();
            GUILayout.Label("Port:", _labelStyle, GUILayout.Width(38));
            _portStr = GUILayout.TextField(_portStr, 6, _inputStyle, GUILayout.Width(72));
            if (GUILayout.Button("7777", _btnStyle, GUILayout.Width(54))) _portStr = "7777";
            if (GUILayout.Button("24642 (Mochi)", _btnStyle, GUILayout.Width(116))) _portStr = "24642";
            GUILayout.EndHorizontal();
            GUILayout.Space(8);

            if (GUILayout.Button("CONNECT TO IP", _redBtnStyle, GUILayout.Height(34)))
            {
                if (int.TryParse(_portStr, out int port) && port > 0 && port <= 65535)
                {
                    mgr.LocalPlayerName = string.IsNullOrWhiteSpace(_playerName) ? "V1" : _playerName.Trim();
                    bool ok = mgr.ConnectToHost(_connectIp, port);
                    _feedbackMsg = ok ? "Connecting..." : net.StatusText;
                }
                else
                {
                    _feedbackMsg = "Invalid port number.";
                }
            }

            GUILayout.Space(10);
            GUILayout.Label("AUTO-DISCOVERED LAN HOSTS:", _headerStyle);
            _scrollDiscovered = GUILayout.BeginScrollView(_scrollDiscovered, GUILayout.Height(140));
            float now = Environment.TickCount / 1000f;
            var hosts = net.DiscoveredHosts.Values.Where(x => (now - x.LastSeenTime) < 6f).ToList();
            if (hosts.Count == 0)
            {
                GUILayout.Label("Searching local network (UDP 7778)...", _labelStyle);
            }
            else
            {
                foreach (var h in hosts)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label($"{h.HostName} ({h.IpAddress}:{h.Port}) [{h.PlayerCount}p]", _labelStyle);
                    if (GUILayout.Button("JOIN", _redBtnStyle, GUILayout.Width(65)))
                    {
                        _connectIp = h.IpAddress;
                        _portStr = h.Port.ToString();
                        mgr.LocalPlayerName = string.IsNullOrWhiteSpace(_playerName) ? "V1" : _playerName.Trim();
                        mgr.ConnectToHost(h.IpAddress, h.Port);
                    }
                    GUILayout.EndHorizontal();
                }
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            GUILayout.Space(12);

            // Right column: HOST GAME
            GUILayout.BeginVertical(_boxStyle, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            GUILayout.Label("HOST P2P GAME (UDP - MOCHI READY)", _headerStyle);
            GUILayout.Space(4);

            GUILayout.BeginHorizontal();
            GUILayout.Label("Port:", _labelStyle, GUILayout.Width(38));
            _portStr = GUILayout.TextField(_portStr, 6, _inputStyle, GUILayout.Width(72));
            if (GUILayout.Button("7777", _btnStyle, GUILayout.Width(54))) _portStr = "7777";
            if (GUILayout.Button("24642 (Mochi)", _btnStyle, GUILayout.Width(116))) _portStr = "24642";
            GUILayout.EndHorizontal();
            GUILayout.Space(6);

            mgr.FriendlyFire = GUILayout.Toggle(mgr.FriendlyFire, " Enable PvP / Friendly Fire");
            mgr.SyncScenes = GUILayout.Toggle(mgr.SyncScenes, " Sync Level Transitions to Clients");
            GUILayout.Space(8);

            if (GUILayout.Button("START HOST", _redBtnStyle, GUILayout.Height(34)))
            {
                if (int.TryParse(_portStr, out int port) && port > 0 && port <= 65535)
                {
                    mgr.LocalPlayerName = string.IsNullOrWhiteSpace(_playerName) ? "Host" : _playerName.Trim();
                    bool ok = mgr.StartHost(port);
                    _feedbackMsg = ok ? $"Hosting UDP on port {port}!" : net.StatusText;
                }
                else
                {
                    _feedbackMsg = "Invalid port number.";
                }
            }

            GUILayout.Space(10);
            GUILayout.Label("YOUR LAN / VPN IPs (Hamachi, Radmin, Wi-Fi):", _headerStyle);
            foreach (var ipLine in P2PNetwork.GetLocalIPv4Addresses().Take(3))
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(ipLine, _labelStyle);
                if (GUILayout.Button("COPY", _btnStyle, GUILayout.Width(60)))
                {
                    GUIUtility.systemCopyBuffer = ipLine.Split(' ')[0];
                    _feedbackMsg = $"Copied {GUIUtility.systemCopyBuffer} to clipboard!";
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(8);
            GUILayout.Label("RECOMMENDED TUNNEL: MOCHI (NO PORT FORWARD)", _headerStyle);
            GUILayout.Label("Use Mochi to play online P2P with an invite code (MOCHI1:...), then connect to 127.0.0.1!", _labelStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("OPEN MOCHI / WEBSITE", _btnStyle, GUILayout.Height(28)))
            {
                LaunchOrOpenMochi();
            }
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            GUILayout.EndHorizontal();
        }

        private static void LaunchOrOpenMochi()
        {
            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string[] candidates =
                {
                    Path.Combine(localAppData, "Programs", "Mochi", "Nochi.exe"),
                    Path.Combine(desktop, "Mochi.lnk"),
                    Path.Combine(desktop, "mochi", "target", "release", "Nochi.exe"),
                    Path.Combine(desktop, "mochi", "dist", "Nochi.exe")
                };

                foreach (var c in candidates)
                {
                    if (File.Exists(c))
                    {
                        Process.Start(new ProcessStartInfo(c) { UseShellExecute = true });
                        return;
                    }
                }

                Process.Start(new ProcessStartInfo("https://omrcooking.github.io/mochi/") { UseShellExecute = true });
            }
            catch { }
        }

        private void DrawConnectedLobby(LanManager mgr, P2PNetwork net)
        {
            GUILayout.BeginVertical(_boxStyle, GUILayout.ExpandHeight(true));
            GUILayout.Label(net.IsHost ? "HOSTING LOBBY" : "CONNECTED TO HOST", _headerStyle);
            GUILayout.Space(6);

            if (net.IsHost)
            {
                GUILayout.BeginHorizontal();
                bool ff = GUILayout.Toggle(mgr.FriendlyFire, " PvP / Friendly Fire");
                bool ss = GUILayout.Toggle(mgr.SyncScenes, " Sync Levels to Clients");
                if (ff != mgr.FriendlyFire || ss != mgr.SyncScenes)
                {
                    mgr.FriendlyFire = ff;
                    mgr.SyncScenes = ss;
                    mgr.BroadcastLobbySettings();
                }
                GUILayout.EndHorizontal();

                GUILayout.Space(6);
                GUILayout.Label("Your IPs: " + string.Join("  |  ", P2PNetwork.GetLocalIPv4Addresses().Take(3)), _labelStyle);
            }
            else
            {
                GUILayout.Label($"Settings: Friendly Fire = {(mgr.FriendlyFire ? "ON" : "OFF")} | Level Sync = {(mgr.SyncScenes ? "ON" : "OFF")}", _labelStyle);
            }

            GUILayout.Space(10);
            GUILayout.Label($"CONNECTED PLAYERS ({mgr.Players.Count}):", _headerStyle);
            _scrollPlayers = GUILayout.BeginScrollView(_scrollPlayers, GUILayout.Height(180));
            foreach (var p in mgr.Players.Values)
            {
                string tag = p.IsHost ? "[HOST]" : $"[#{p.Id}]";
                string you = p.Id == net.LocalPlayerId ? " (YOU)" : "";
                GUILayout.Label($"  {tag} {p.Name}{you}  —  Scene: {p.SceneName}", _labelStyle);
            }
            GUILayout.EndScrollView();

            GUILayout.FlexibleSpace();
            GUILayout.Label("Controls: [F9] Toggle LAN Menu  |  [T] Chat  |  [TAB] Player List", _labelStyle);
            GUILayout.Space(8);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("CLOSE MENU & PLAY", _btnStyle, GUILayout.Height(36)))
            {
                Close();
            }
            GUILayout.Space(10);
            if (GUILayout.Button(net.IsHost ? "STOP HOST" : "DISCONNECT", _redBtnStyle, GUILayout.Height(36), GUILayout.Width(160)))
            {
                mgr.Disconnect();
                _feedbackMsg = "Disconnected.";
            }
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
        }
    }
}