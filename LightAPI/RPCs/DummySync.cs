using System.Collections.Generic;
using AmongUs.GameOptions;
using InnerNet;
using LightInDark.Core;
using LightInDark.Roles;
using UnityEngine;

namespace LightInDark.RPCs;

public static partial class RpcDefinitions
{
    private readonly record struct DummyBinding(uint Ship, uint Control, uint Info, Vector2 Position, float Deadline);
    private static readonly Dictionary<byte, DummyBinding> PendingDummies = new();

    // 原版生成消息和模组 RPC 可能不在同一帧到达，不能只凭玩家编号绑定。
    [LidRPC(OnlyHost = true)]
    public static void SyncDummy(int shipId, byte playerId, int controlId, int infoId, Vector2 position)
    {
        if (playerId == byte.MaxValue || ShipStatus.Instance == null || ShipStatus.Instance.NetId != (uint)shipId) return;
        if (PendingDummies.TryGetValue(playerId, out var pending) && pending.Ship == (uint)shipId &&
            pending.Control == (uint)controlId && pending.Info == (uint)infoId) return;
        var binding = new DummyBinding((uint)shipId, (uint)controlId, (uint)infoId, position, Time.realtimeSinceStartup + 15f);
        PendingDummies[playerId] = binding;
        TryBindDummy(playerId, binding);
    }

    private static void FlushPendingDummies()
    {
        if (PendingDummies.Count == 0) return;
        foreach (byte id in new List<byte>(PendingDummies.Keys))
            if (PendingDummies.TryGetValue(id, out var binding)) TryBindDummy(id, binding);
    }

    private static void TryBindDummy(byte id, DummyBinding binding)
    {
        var client = AmongUsClient.Instance;
        if (client == null || client.GameState != InnerNetClient.GameStates.Started ||
            ShipStatus.Instance == null || ShipStatus.Instance.NetId != binding.Ship)
        {
            PendingDummies.Remove(id);
            return;
        }
        if (Time.realtimeSinceStartup >= binding.Deadline)
        {
            PendingDummies.Remove(id);
            LightLogger.LogWarning($"[假人] 等待网络对象超时：玩家={id}，控制器={binding.Control}，数据={binding.Info}");
            return;
        }
        if (GameData.Instance == null) return;
        var info = GameData.Instance.GetPlayerById(id);
        var pc = client.FindObjectByNetId<PlayerControl>(binding.Control);
        if (info == null || info.NetId != binding.Info || pc == null || pc.PlayerId != id ||
            client.FindObjectByNetId<NetworkedPlayerInfo>(binding.Info) != info) return;
        if (pc == PlayerControl.LocalPlayer || info.Disconnected || info.IsDead ||
            (pc.SpawnFlags & SpawnFlags.IsClientCharacter) != 0)
        {
            PendingDummies.Remove(id);
            return;
        }
        foreach (var connection in client.allClients)
        {
            var character = connection?.Character;
            if (character == null || character.PlayerId != id) continue;
            PendingDummies.Remove(id);
            return;
        }

        // 旧控制器尚未移除时，不能覆盖同编号玩家的数据。
        if (info._object != null && info._object != pc) return;
        if (!client.AmHost && pc.NetTransform == null) return;
        var crew = RoleRegistry.GetByName("crewmate");
        if (crew == null || RoleManager.Instance == null) return;

        pc.isDummy = true;
        pc.CachedPlayerData = info;
        info._object = pc;
        if (!PlayerControl.AllPlayerControls.Contains(pc)) PlayerControl.AllPlayerControls.Add(pc);
        var player = Game.GameManager.Instance.GetPlayer(id);
        if (player == null || player.Control != pc) return;
        if (player.Role != null)
        {
            PendingDummies.Remove(id);
            return;
        }
        if (info.Role == null) RoleManager.Instance.SetRole(pc, RoleTypes.Crewmate);
        if (info.Role == null) return;
        if (!client.AmHost) pc.NetTransform.SnapTo(binding.Position);
        PendingDummies.Remove(id);
        ApplyRole(player, crew, crew.DefaultArguments);
        LightLogger.Log($"[假人] 入局：玩家={id}，控制器={pc.NetId}，房主={client.AmHost}");
    }
}
