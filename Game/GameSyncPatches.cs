using HarmonyLib;
using ULTRALAN.Net;
using UnityEngine;

namespace ULTRALAN.Game
{
    [HarmonyPatch(typeof(SceneHelper), nameof(SceneHelper.LoadScene))]
    public static class SceneLoadSyncPatch
    {
        private static void Prefix(string sceneName)
        {
            var mgr = LanManager.Instance;
            if (mgr == null || !mgr.Network.IsRunning) return;
            if (mgr.IsApplyingRemoteSceneChange) return;
            if (mgr.Network.IsHost && mgr.SyncScenes)
            {
                mgr.BroadcastSceneChange(sceneName);
            }
        }
    }

    [HarmonyPatch(typeof(SceneHelper), nameof(SceneHelper.LoadSceneAsync))]
    public static class SceneLoadAsyncSyncPatch
    {
        private static void Prefix(string sceneName)
        {
            var mgr = LanManager.Instance;
            if (mgr == null || !mgr.Network.IsRunning) return;
            if (mgr.IsApplyingRemoteSceneChange) return;
            if (mgr.Network.IsHost && mgr.SyncScenes)
            {
                mgr.BroadcastSceneChange(sceneName);
            }
        }
    }

    [HarmonyPatch(typeof(EnemyIdentifier), nameof(EnemyIdentifier.SimpleDamage))]
    public static class EnemySimpleDamagePatch
    {
        private static void Postfix(EnemyIdentifier __instance, float amount)
        {
            var mgr = LanManager.Instance;
            if (mgr == null || !mgr.Network.IsRunning || mgr.IsApplyingRemoteEnemyDamage) return;
            if (__instance == null || amount <= 0f) return;

            var pos = __instance.transform.position;
            mgr.Network.SendReliable(PacketCodec.WriteEnemyDamage(new EnemyDamageData
            {
                EnemyName = __instance.FullName ?? "",
                PosX = pos.x,
                PosY = pos.y,
                PosZ = pos.z,
                Damage = amount,
                IsKill = __instance.dead
            }));
        }
    }

    [HarmonyPatch(typeof(EnemyIdentifier), nameof(EnemyIdentifier.DeliverDamage))]
    public static class EnemyDeliverDamagePatch
    {
        private static float _healthBefore;

        private static void Prefix(EnemyIdentifier __instance)
        {
            _healthBefore = __instance != null ? __instance.health : 0f;
        }

        private static void Postfix(EnemyIdentifier __instance)
        {
            var mgr = LanManager.Instance;
            if (mgr == null || !mgr.Network.IsRunning || mgr.IsApplyingRemoteEnemyDamage) return;
            if (__instance == null) return;

            float dealt = _healthBefore - __instance.health;
            if (dealt <= 0f && !__instance.dead) return;

            var pos = __instance.transform.position;
            mgr.Network.SendReliable(PacketCodec.WriteEnemyDamage(new EnemyDamageData
            {
                EnemyName = __instance.FullName ?? "",
                PosX = pos.x,
                PosY = pos.y,
                PosZ = pos.z,
                Damage = Mathf.Max(0f, dealt),
                IsKill = __instance.dead
            }));
        }
    }
}