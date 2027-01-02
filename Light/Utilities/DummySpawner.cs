using System;
using System.Collections;
using AmongUs.GameOptions;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using InnerNet;
using LightInDark.Core;
using LightInDark.RPCs;
using UnityEngine;

namespace Light.Utilities;

/// <summary>由房主分配空闲编号，注册假人数据和控制器。</summary>
public static class DummySpawner
{
    public static IEnumerator CoSpawn(int count, Action<string> onMessage)
    {
        var message = Patches.FreePlayDummyPatch.Request(count);
        onMessage?.Invoke(message);
        yield break;
    }

    internal static int Count()
    {
        int count = 0;
        foreach (var info in GameData.Instance.AllPlayers)
            if (info != null && !info.Disconnected && info.Object != null && info.Object.isDummy) count++;
        return count;
    }

    internal static int AvailableSlots()
    {
        var data = GameData.Instance;
        var options = GameOptionsManager.Instance;
        var client = AmongUsClient.Instance;
        if (data == null || options == null || !options.HasOptions || client == null || !client.AmHost ||
            options.CurrentGameOptions == null || options.CurrentGameOptions.GameMode != GameModes.Normal) return 0;
        // 尚在加载的真人也要预留位置。
        int dummies = Count();
        int occupied = Math.Max(data.PlayerCount, client.allClients.Count + dummies);
        return Math.Max(0, Math.Min(14 - dummies, options.CurrentGameOptions.MaxPlayers - occupied));
    }

    public static int SpawnNow(int count)
    {
        var client = AmongUsClient.Instance;
        if (client == null || !client.AmHost || PlayerControl.LocalPlayer == null || count <= 0) return 0;
        bool inGame = client.GameState == InnerNetClient.GameStates.Started;
        if (inGame ? !Patches.FreePlayDummyPatch.CanSpawnInGame() :
            client.GameState != InnerNetClient.GameStates.Joined || !Patches.FreePlayDummyPatch.IsSolo()) return 0;
        int limit = Math.Min(count, AvailableSlots());
        int ok = 0;
        for (; ok < limit; ok++)
        {
            int id = GameData.Instance.GetAvailableId();
            if (id < 0 || IsIdInUse((byte)id))
            {
                LightLogger.LogWarning($"[假人] 玩家编号不可用：{id}");
                break;
            }
            try { SpawnOne(client, (byte)id, inGame); }
            catch (Exception ex)
            {
                LightLogger.LogError($"[假人] 注册失败：玩家={id}", ex);
                break;
            }
        }
        LightLogger.Log($"[假人] 生成 {ok}/{count}，可用位置={limit}，状态={client.GameState}");
        return ok;
    }

    private static bool IsIdInUse(byte id)
    {
        if (GameData.Instance.GetPlayerById(id) != null) return true;
        foreach (var pc in PlayerControl.AllPlayerControls)
            if (pc != null && pc.PlayerId == id) return true;
        return false;
    }

    private static void SpawnOne(AmongUsClient client, byte id, bool inGame)
    {
        var data = GameData.Instance;
        var color = GetUnusedColor();
        var pc = UnityEngine.Object.Instantiate(client.PlayerPrefab);
        try
        {
            pc.PlayerId = id;
            pc.isDummy = true;
            var info = data.AddDummy(pc);
            if (info == null || info.PlayerId != id || data.GetPlayerById(id) != info)
                throw new InvalidOperationException("假人未登记到玩家表");
            info._object = pc;
            pc.CachedPlayerData = info;
            if (!PlayerControl.AllPlayerControls.Contains(pc)) PlayerControl.AllPlayerControls.Add(pc);
            pc.transform.position = PlayerControl.LocalPlayer.transform.position;
            pc.GetComponent<DummyBehaviour>().enabled = true;
            pc.SetName(AccountManager.Instance.GetRandomName());
            pc.SetColor(color);
            pc.SetHat(CosmeticsLayer.EMPTY_HAT_ID, id);
            pc.SetVisor(CosmeticsLayer.EMPTY_VISOR_ID, id);
            pc.SetSkin(CosmeticsLayer.EMPTY_SKIN_ID, id);
            pc.SetPet(CosmeticsLayer.EMPTY_PET_ID, id);

            // 数据和角色是两个独立网络对象，不能把假人登记成真人连接。
            if (!Registered(client, info)) client.Spawn(info, -2, SpawnFlags.None);
            if (!Registered(client, pc)) client.Spawn(pc, -2, SpawnFlags.None);
            if (!Registered(client, info) || !Registered(client, pc))
                throw new InvalidOperationException("假人网络对象注册不完整");
            if (inGame)
            {
                var ship = ShipStatus.Instance;
                RoleManager.Instance.SetRole(pc, RoleTypes.Crewmate);
                ship.SpawnPlayer(pc, data.PlayerCount, true);
                pc.RpcSetRole(RoleTypes.Crewmate, false);
            }
            info.RpcSetTasks(new Il2CppStructArray<byte>(0));
            info.MarkDirty();
            if (inGame)
            {
                RpcDefinitions.SyncDummy((int)ShipStatus.Instance.NetId, id, (int)pc.NetId, (int)info.NetId, pc.transform.position);
                // 只有网络提交成功才会在房主端执行同步方法。
                if (!LightInDark.Game.GameManager.Instance.AllPlayers.Any(p => p.Control == pc && p.Role != null))
                    throw new InvalidOperationException("假人同步未提交或船员职业未绑定");
            }
        }
        catch
        {
            PlayerControl.AllPlayerControls.Remove(pc);
            var registeredInfo = data.GetPlayerById(id);
            if (registeredInfo != null && registeredInfo._object == pc)
            {
                data.RemovePlayer(id);
                if (registeredInfo != null && Registered(client, registeredInfo)) client.Despawn(registeredInfo);
            }
            if (Registered(client, pc)) client.Despawn(pc);
            if (pc != null) UnityEngine.Object.Destroy(pc.gameObject);
            throw;
        }
    }

    private static bool Registered(AmongUsClient client, InnerNetObject obj)
        => obj != null && client.FindObjectByNetId<InnerNetObject>(obj.NetId) == obj;

    /// <summary>取一个未被占用的颜色，全部占用时随机。</summary>
    private static byte GetUnusedColor()
    {
        int count = Palette.PlayerColors.Length;
        for (int c = 0; c < count; c++)
        {
            bool used = false;
            foreach (var p in PlayerControl.AllPlayerControls)
                if (p != null && p.cosmetics != null && p.cosmetics.ColorId == c) { used = true; break; }
            if (!used) return (byte)c;
        }
        return (byte)UnityEngine.Random.Range(0, count);
    }
}
