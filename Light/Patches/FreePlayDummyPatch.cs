using AmongUs.GameOptions;
using HarmonyLib;
using InnerNet;
using Light.Config;
using Light.Utilities;
using LightInDark.Configuration;
using LightInDark.Core;
using LightInDark.Game;
using LightInDark.RPCs;
using UnityEngine;

namespace Light.Patches;

[HarmonyPatch]
public static class FreePlayDummyPatch
{
    private static readonly HashSet<uint> ReadyPlayers = new();
    private static int _target;
    private static uint _shipId;
    private static float _deadline;
    private static float _nextCheck;
    private static float _retryDelay;

    [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.Start))]
    [HarmonyPostfix]
    internal static void LeaveRoom() => Reset();

    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Start))]
    [HarmonyPostfix]
    public static void Reset()
    {
        ReadyPlayers.Clear();
        _target = 0;
        _shipId = 0;
        _deadline = _nextCheck = 0;
    }

    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.FinallyBegin))]
    [HarmonyPrefix]
    public static void Prefix()
    {
        var client = AmongUsClient.Instance;
        if (client == null || !client.AmHost || client.GameState != InnerNetClient.GameStates.Joined) return;
        var options = GameOptionsManager.Instance;
        if (options == null || !options.HasOptions || options.CurrentGameOptions == null ||
            options.CurrentGameOptions.GameMode != GameModes.Normal) return;

        int configured = GameModeConfigRegistrar.SelectedMode?.Id switch
        {
            GameModeRegistry.FreePlay => ConfigRegistry.GetInt(GameModeConfigRegistrar.DummyKey),
            GameModeRegistry.Standard when DebugMode.Enabled => DebugMode.DummyCount,
            _ => 0
        };
        _target = Math.Max(_target, configured);
        if (_target == 0 || GameData.Instance == null) return;
        if (IsSolo()) DummySpawner.SpawnNow(_target - DummySpawner.Count());
        else LightLogger.Log($"[假人] 多人开局，等待真人完成开场，目标={_target}");
    }

    internal static bool IsSolo()
    {
        var local = PlayerControl.LocalPlayer;
        var clients = AmongUsClient.Instance.allClients;
        if (local == null || local.Data == null || local.Data.Disconnected || clients.Count != 1 ||
            clients[0]?.Character != local) return false;
        foreach (var pc in PlayerControl.AllPlayerControls)
            if (pc != null && pc != local && !pc.isDummy && (pc.Data == null || !pc.Data.Disconnected)) return false;
        return true;
    }

    internal static string Request(int count)
    {
        var client = AmongUsClient.Instance;
        if (client == null || !client.AmHost) return "仅房主可以添加假人";
        int slots = DummySpawner.AvailableSlots();
        int add = Math.Min(count, slots);
        if (add <= 0) return "当前模式不可用或房间没有空位";
        if (client.GameState != InnerNetClient.GameStates.Joined &&
            (client.GameState != InnerNetClient.GameStates.Started || !GameModeManager.IsRoundActive))
            return "请在大厅或开场结束后添加假人";
        int existing = DummySpawner.Count();
        _target = Math.Min(existing + slots, Math.Max(existing, _target) + add);
        if (client.GameState == InnerNetClient.GameStates.Started) StartBatch();
        return $"已安排补至 {_target} 个假人，等待所有真人完成开场";
    }

    [HarmonyPatch(typeof(global::GameManager), nameof(global::GameManager.StartGame))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    internal static void StartBatch()
    {
        var client = AmongUsClient.Instance;
        if (client == null || !client.AmHost || _target == 0 || ShipStatus.Instance == null || GameData.Instance == null) return;
        if (DummySpawner.Count() >= _target) { _target = 0; return; }
        if (_deadline > 0 && _shipId == ShipStatus.Instance.NetId) return;
        ReadyPlayers.Clear();
        _shipId = ShipStatus.Instance.NetId;
        _deadline = Time.realtimeSinceStartup + 30f;
        _nextCheck = 0;
        _retryDelay = 1f;
    }

    [LidRPC(OnlyHost = true, LocalExecute = false)]
    internal static void CheckReady(int shipId)
    {
        if (GameModeManager.IsRoundActive && ShipStatus.Instance != null && ShipStatus.Instance.NetId == (uint)shipId)
            ConfirmReady(shipId);
    }

    [LidRPC(ToHost = true, LocalExecute = false)]
    internal static void ConfirmReady(int shipId)
    {
        var client = AmongUsClient.Instance;
        if (client == null || !client.AmHost || _target == 0 || _deadline == 0 || _shipId != (uint)shipId ||
            CustomRPC.CurrentSender == byte.MaxValue) return;
        foreach (var connection in client.allClients)
        {
            var pc = connection?.Character;
            if (pc == null || pc == PlayerControl.LocalPlayer || pc.isDummy || pc.Data == null ||
                pc.Data.Disconnected || pc.PlayerId != CustomRPC.CurrentSender) continue;
            if (ReadyPlayers.Add(pc.NetId) && CanSpawnInGame()) _nextCheck = 0;
            return;
        }
    }

    internal static bool CanSpawnInGame(bool askMissing = false)
    {
        if (!GameModeManager.IsRoundActive || GameData.Instance == null || ShipStatus.Instance == null || MeetingHud.Instance != null ||
            ExileController.Instance != null || PlayerControl.LocalPlayer == null) return false;
        var client = AmongUsClient.Instance;
        bool ready = true;
        foreach (var connection in client.allClients)
        {
            var pc = connection?.Character;
            if (pc == null || pc.Data == null) { ready = false; continue; }
            if (pc == PlayerControl.LocalPlayer || pc.isDummy || pc.Data.Disconnected || ReadyPlayers.Contains(pc.NetId)) continue;
            ready = false;
            if (askMissing) LidRpcRegistry.SendTo(pc, CheckReady, (int)_shipId);
        }
        return ready;
    }

    [HarmonyPatch(typeof(global::GameManager), nameof(global::GameManager.FixedUpdate))]
    [HarmonyPostfix]
    internal static void Tick()
    {
        if (_target == 0 || _deadline == 0 || Time.realtimeSinceStartup < _nextCheck) return;
        try { ProcessBatch(); }
        catch (Exception ex)
        {
            Reset();
            LightLogger.LogError("[假人] 本批次已取消", ex);
        }
    }

    private static void ProcessBatch()
    {
        var client = AmongUsClient.Instance;
        if (client == null || !client.AmHost || client.GameState != InnerNetClient.GameStates.Started ||
            ShipStatus.Instance == null || ShipStatus.Instance.NetId != _shipId) { Reset(); return; }
        if (Time.realtimeSinceStartup >= _deadline)
        {
            LightLogger.LogWarning("[假人] 等待房客就绪超时，取消剩余假人，不阻塞游戏");
            Reset();
            return;
        }
        if (MeetingHud.Instance != null || ExileController.Instance != null)
        {
            _nextCheck = Time.realtimeSinceStartup + 0.25f;
            return;
        }
        if (!CanSpawnInGame(askMissing: true))
        {
            _nextCheck = Time.realtimeSinceStartup + _retryDelay;
            _retryDelay = Math.Min(4f, _retryDelay * 2f);
            return;
        }

        // 分帧注册，避免一批网络对象和职业消息挤在同一帧。
        int missing = _target - DummySpawner.Count();
        if (missing <= 0 || DummySpawner.SpawnNow(1) == 0 || missing == 1) { Reset(); return; }
        _nextCheck = Time.realtimeSinceStartup + 0.1f;
    }
}
