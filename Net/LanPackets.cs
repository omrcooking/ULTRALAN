using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ULTRALAN.Net
{
    public enum PacketType : byte
    {
        JoinRequest = 1,
        JoinAccept = 2,
        JoinReject = 3,
        PlayerLeft = 4,
        PlayerList = 5,
        PlayerState = 6,
        SceneChange = 7,
        WeaponFire = 8,
        PlayerDamage = 9,
        EnemyDamage = 10,
        ChatMessage = 11,
        LobbySettings = 12,
        Ping = 13,
        Pong = 14
    }

    public struct PlayerInfo
    {
        public byte Id;
        public string Name;
        public bool IsHost;
        public string SceneName;
    }

    public struct PlayerStateData
    {
        public byte PlayerId;
        public float PosX, PosY, PosZ;
        public float RotY;
        public float PitchX;
        public float VelX, VelY, VelZ;
        public int Hp;
        public byte Flags; // bit 0: sliding, bit 1: dashing, bit 2: dead, bit 3: grounded
        public byte WeaponSlot;
        public byte WeaponVar;
    }

    public struct WeaponFireData
    {
        public byte PlayerId;
        public float OriginX, OriginY, OriginZ;
        public float DirX, DirY, DirZ;
        public float HitX, HitY, HitZ;
        public bool HasHit;
        public byte Slot;
        public byte Variation;
    }

    public struct EnemyDamageData
    {
        public string EnemyName;
        public float PosX, PosY, PosZ;
        public float Damage;
        public bool IsKill;
    }

    public struct DiscoveredHost
    {
        public string IpAddress;
        public int Port;
        public string HostName;
        public int PlayerCount;
        public string SceneName;
        public float LastSeenTime;
    }

    public static class PacketCodec
    {
        public static byte[] Build(PacketType type, Action<BinaryWriter> writeBody)
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms, Encoding.UTF8);
            bw.Write((byte)type);
            writeBody?.Invoke(bw);
            return ms.ToArray();
        }

        public static byte[] WriteJoinRequest(string name, int udpPort) => Build(PacketType.JoinRequest, bw =>
        {
            bw.Write(name ?? "V1");
            bw.Write(udpPort);
        });

        public static byte[] WriteJoinAccept(byte assignedId, string sceneName, bool friendlyFire, bool syncScenes, List<PlayerInfo> players) =>
            Build(PacketType.JoinAccept, bw =>
            {
                bw.Write(assignedId);
                bw.Write(sceneName ?? "");
                bw.Write(friendlyFire);
                bw.Write(syncScenes);
                bw.Write((byte)players.Count);
                foreach (var p in players)
                {
                    bw.Write(p.Id);
                    bw.Write(p.Name ?? "Player");
                    bw.Write(p.IsHost);
                    bw.Write(p.SceneName ?? "");
                }
            });

        public static byte[] WriteJoinReject(string reason) => Build(PacketType.JoinReject, bw =>
        {
            bw.Write(reason ?? "Connection rejected");
        });

        public static byte[] WritePlayerLeft(byte playerId) => Build(PacketType.PlayerLeft, bw =>
        {
            bw.Write(playerId);
        });

        public static byte[] WritePlayerList(List<PlayerInfo> players) => Build(PacketType.PlayerList, bw =>
        {
            bw.Write((byte)players.Count);
            foreach (var p in players)
            {
                bw.Write(p.Id);
                bw.Write(p.Name ?? "Player");
                bw.Write(p.IsHost);
                bw.Write(p.SceneName ?? "");
            }
        });

        public static byte[] WritePlayerState(PlayerStateData s) => Build(PacketType.PlayerState, bw =>
        {
            bw.Write(s.PlayerId);
            bw.Write(s.PosX);
            bw.Write(s.PosY);
            bw.Write(s.PosZ);
            bw.Write(s.RotY);
            bw.Write(s.PitchX);
            bw.Write(s.VelX);
            bw.Write(s.VelY);
            bw.Write(s.VelZ);
            bw.Write(s.Hp);
            bw.Write(s.Flags);
            bw.Write(s.WeaponSlot);
            bw.Write(s.WeaponVar);
        });

        public static PlayerStateData ReadPlayerState(BinaryReader br) => new PlayerStateData
        {
            PlayerId = br.ReadByte(),
            PosX = br.ReadSingle(),
            PosY = br.ReadSingle(),
            PosZ = br.ReadSingle(),
            RotY = br.ReadSingle(),
            PitchX = br.ReadSingle(),
            VelX = br.ReadSingle(),
            VelY = br.ReadSingle(),
            VelZ = br.ReadSingle(),
            Hp = br.ReadInt32(),
            Flags = br.ReadByte(),
            WeaponSlot = br.ReadByte(),
            WeaponVar = br.ReadByte()
        };

        public static byte[] WriteSceneChange(string sceneName) => Build(PacketType.SceneChange, bw =>
        {
            bw.Write(sceneName ?? "");
        });

        public static byte[] WriteWeaponFire(WeaponFireData d) => Build(PacketType.WeaponFire, bw =>
        {
            bw.Write(d.PlayerId);
            bw.Write(d.OriginX);
            bw.Write(d.OriginY);
            bw.Write(d.OriginZ);
            bw.Write(d.DirX);
            bw.Write(d.DirY);
            bw.Write(d.DirZ);
            bw.Write(d.HasHit);
            bw.Write(d.HitX);
            bw.Write(d.HitY);
            bw.Write(d.HitZ);
            bw.Write(d.Slot);
            bw.Write(d.Variation);
        });

        public static WeaponFireData ReadWeaponFire(BinaryReader br) => new WeaponFireData
        {
            PlayerId = br.ReadByte(),
            OriginX = br.ReadSingle(),
            OriginY = br.ReadSingle(),
            OriginZ = br.ReadSingle(),
            DirX = br.ReadSingle(),
            DirY = br.ReadSingle(),
            DirZ = br.ReadSingle(),
            HasHit = br.ReadBoolean(),
            HitX = br.ReadSingle(),
            HitY = br.ReadSingle(),
            HitZ = br.ReadSingle(),
            Slot = br.ReadByte(),
            Variation = br.ReadByte()
        };

        public static byte[] WritePlayerDamage(byte targetId, byte attackerId, int damage) => Build(PacketType.PlayerDamage, bw =>
        {
            bw.Write(targetId);
            bw.Write(attackerId);
            bw.Write(damage);
        });

        public static byte[] WriteEnemyDamage(EnemyDamageData d) => Build(PacketType.EnemyDamage, bw =>
        {
            bw.Write(d.EnemyName ?? "");
            bw.Write(d.PosX);
            bw.Write(d.PosY);
            bw.Write(d.PosZ);
            bw.Write(d.Damage);
            bw.Write(d.IsKill);
        });

        public static EnemyDamageData ReadEnemyDamage(BinaryReader br) => new EnemyDamageData
        {
            EnemyName = br.ReadString(),
            PosX = br.ReadSingle(),
            PosY = br.ReadSingle(),
            PosZ = br.ReadSingle(),
            Damage = br.ReadSingle(),
            IsKill = br.ReadBoolean()
        };

        public static byte[] WriteChatMessage(byte senderId, string senderName, string text) => Build(PacketType.ChatMessage, bw =>
        {
            bw.Write(senderId);
            bw.Write(senderName ?? "Player");
            bw.Write(text ?? "");
        });

        public static byte[] WriteLobbySettings(bool friendlyFire, bool syncScenes) => Build(PacketType.LobbySettings, bw =>
        {
            bw.Write(friendlyFire);
            bw.Write(syncScenes);
        });
    }
}