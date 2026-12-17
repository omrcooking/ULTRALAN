using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace ULTRALAN
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.ultralan.multiplayer";
        public const string PluginName = "ULTRALAN";
        public const string PluginVersion = "1.1.0";

        internal static ManualLogSource Log;
        private static Harmony _harmony;

        private void Awake()
        {
            Log = Logger;
            Log.LogInfo($"{PluginName} v{PluginVersion} initializing...");

            _harmony = new Harmony(PluginGuid);
            _harmony.PatchAll();

            var hostObj = new GameObject("ULTRALAN_Manager");
            DontDestroyOnLoad(hostObj);
            hostObj.hideFlags = HideFlags.HideAndDontSave;
            hostObj.AddComponent<Game.LanManager>();
            hostObj.AddComponent<UI.LanMenuUI>();

            Log.LogInfo($"{PluginName} loaded! Press PLAY LAN in Main Menu or F9 anytime.");
        }
    }
}