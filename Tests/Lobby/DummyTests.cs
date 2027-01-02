using AmongUs.GameOptions;
using InnerNet;
using Light.Config;
using Light.Patches;
using Light.Utilities;
using LightInDark.Configuration;
using LightInDark.Game;
using LightInDark.Roles;
using LightInDark.RPCs;
using UnityEngine;
using ModGame = LightInDark.Game.GameManager;
using Batch = Light.Patches.FreePlayDummyPatch;

internal static class DummyTests
{
    private static AmongUsClient Lobby(int target, int humans = 1, bool freePlay = true)
    {
        ModGame.Instance.Release();
        GameModeManager.Reset();
        Batch.Reset();
        PlayerControl.AllPlayerControls.Clear();
        Time.realtimeSinceStartup = 1;
        CustomRPC.CurrentSender = byte.MaxValue;
        LidRpcRegistry.Targets.Clear();
        RpcDefinitions.Applications = 0;
        ShipStatus.Instance = new() { NetId = 77 };
        var client = AmongUsClient.Instance = new();
        client.allClients.Clear();
        GameOptionsManager.Instance = new();
        GameData.Instance = new() { PlayerCount = humans };
        for (byte id = 0; id < humans; id++)
        {
            var pc = new PlayerControl { PlayerId = id, NetId = 10u + id };
            pc.Data.PlayerId = id;
            pc.Data.NetId = 20u + id;
            pc.Data._object = pc;
            client.allClients.Add(new() { Character = pc });
            client.Objects.Add(pc.NetId, pc);
            client.Objects.Add(pc.Data.NetId, pc.Data);
            PlayerControl.AllPlayerControls.Add(pc);
            GameData.Instance.AllPlayers.Add(pc.Data);
        }
        PlayerControl.LocalPlayer = client.allClients[0].Character;
        ConfigRegistry.Get(GameModeConfigRegistrar.Key).SetValueSilently(freePlay ? 1 : 0);
        ConfigRegistry.Get(GameModeConfigRegistrar.DummyKey).SetValueSilently(target);
        DebugMode.Enabled = false;
        DebugMode.DummyCount = 0;
        return client;
    }

    private static void Start()
    {
        Batch.Prefix();
        AmongUsClient.Instance.GameState = InnerNetClient.GameStates.Started;
        GameModeConfigRegistrar.SelectForRound();
        GameModeManager.BeginRound();
        Batch.StartBatch();
    }

    private static void Confirm(byte sender, int ship = 77)
    {
        CustomRPC.CurrentSender = sender;
        try { Batch.ConfirmReady(ship); }
        finally { CustomRPC.CurrentSender = byte.MaxValue; }
    }

    private static void Tick(float seconds = 1.1f)
    {
        Time.realtimeSinceStartup += seconds;
        Batch.Tick();
    }

    public static void Run(Action<bool, string> check)
    {
        foreach (int target in new[] { 0, 1, 5, 14 })
        {
            var solo = Lobby(target);
            GameData.Instance.AutoRegister = target == 5;
            Batch.Prefix();
            Batch.Prefix();
            check(DummySpawner.Count() == target && solo.Objects.Count == (1 + target) * 2 &&
                GameData.Instance.PlayerCount == target + 1, $"单人目标 {target}，玩家和网络对象不重复登记");
            check(PlayerControl.AllPlayerControls.Where(p => p.isDummy).All(p => p.Data.Object == p &&
                p.Data.PlayerId == p.PlayerId && p.Behaviour.enabled && p.Data.Dirty && p.Data.TaskCount == 0),
                $"单人目标 {target}，控制器、任务和玩家数据关联完整");
        }

        Lobby(0, freePlay: false);
        DebugMode.Enabled = true;
        DebugMode.DummyCount = 3;
        var gsm = new GameStartManager();
        if (GameModeLobbyPatch.BeginGamePrefix(gsm)) gsm.BeginGame();
        check(!gsm.Warning && gsm.startState == GameStartManager.StartingStates.Countdown, "标准调试单人开局不弹人数警告");
        Batch.Prefix();
        check(DummySpawner.Count() == 3, "标准调试模式读取调试假人数量");
        Lobby(0);
        DebugMode.Enabled = true;
        DebugMode.DummyCount = 5;
        Batch.Prefix();
        check(DummySpawner.Count() == 0, "自由模式的零配置优先于调试配置");

        var client = Lobby(5);
        client.AmHost = false;
        Batch.Prefix();
        check(Batch.Request(10).Contains("房主") && DummySpawner.SpawnNow(1) == 0, "房客不能创建假人");
        client.AmHost = true;
        GameOptionsManager.Instance.CurrentGameOptions.GameMode = GameModes.HideNSeek;
        Batch.Prefix();
        check(DummySpawner.SpawnNow(1) == 0 && DummySpawner.Count() == 0, "隐藏者模式禁用假人");
        Lobby(14);
        GameOptionsManager.Instance.CurrentGameOptions.MaxPlayers = 4;
        Batch.Prefix();
        check(DummySpawner.Count() == 3 && DummySpawner.AvailableSlots() == 0, "房间容量限制优先于配置");

        client = Lobby(1);
        GameData.Instance.NextId = -1;
        check(DummySpawner.SpawnNow(1) == 0 && GameData.Instance.GetPlayerById(255) == null, "编号耗尽不创建 255 号玩家");
        GameData.Instance.NextId = 0;
        check(DummySpawner.SpawnNow(1) == 0 && GameData.Instance.GetPlayerById(0).Object == PlayerControl.LocalPlayer,
            "重复编号不会覆盖真人");
        GameData.Instance.NextId = null;
        client.RejectControl = true;
        bool rejected = false;
        try { DummySpawner.SpawnNow(1); }
        catch (Exception ex) when (ex.InnerException?.Message == "假人网络对象注册不完整") { rejected = true; }
        check(rejected && client.Objects.Count == 2 && GameData.Instance.PlayerCount == 1 &&
            PlayerControl.AllPlayerControls.Count == 1, "控制器注册失败时释放数据、网络对象与名额");

        client = Lobby(2, 3);
        Start();
        ModGame.Instance.LocalPlayer.Role = "jester";
        Tick();
        check(LidRpcRegistry.Targets.SequenceEqual(new byte[] { 1, 2 }), "就绪询问只发给远端真人");
        Confirm(1); Confirm(1); Confirm(2, 76); Confirm(9);
        Tick();
        Tick(1);
        check(LidRpcRegistry.Targets.SequenceEqual(new byte[] { 1, 2, 2 }), "只重试未响应的房客并延长轮询间隔");
        check(DummySpawner.Count() == 0, "所有真人分别确认前不补人，忽略旧地图和未知发送者");
        Confirm(2);
        MeetingHud.Instance = new();
        Tick();
        MeetingHud.Instance = null;
        ExileController.Instance = new();
        Tick();
        ExileController.Instance = null;
        check(DummySpawner.Count() == 0 && LidRpcRegistry.Targets.Count == 3, "会议与放逐期间暂停生成和询问");
        Tick(); Tick(0.02f);
        check(DummySpawner.Count() == 1, "就绪后分帧生成");
        Tick(); Tick();
        check(DummySpawner.Count() == 2 && client.allClients.Count == 3 && ModGame.Instance.LocalPlayer.Role == "jester",
            "多人只补到目标数量，不增加真人连接或重置真人职业");
        check(PlayerControl.AllPlayerControls.Where(p => p.isDummy).All(p => p.Data.Role == RoleTypes.Crewmate &&
            p.transform.position.Y == 1 && ModGame.Instance.GetPlayer(p.PlayerId).Role == "crewmate"),
            "局内假人已落位并获得原版和模组船员职业");

        client = Lobby(1, 2);
        Start(); Tick(31); Confirm(1); Tick();
        check(DummySpawner.Count() == 0 && GameModeManager.IsRoundActive, "等待超时仅取消假人批次");
        client = Lobby(1, 2);
        Start(); Confirm(1);
        client.allClients[1].Character.NetId++;
        Tick();
        check(DummySpawner.Count() == 0, "复用玩家编号的新控制器必须重新确认");
        client.allClients[1].Character.Data.Disconnected = true;
        Tick();
        check(DummySpawner.Count() == 1, "已断开的房客不会继续阻塞生成");
        Lobby(0, 2, false);
        DebugMode.Enabled = true;
        DebugMode.DummyCount = 2;
        Start(); Tick(); Confirm(1); Tick(); Tick();
        check(DummySpawner.Count() == 2, "双开标准调试按配置补齐");
        Lobby(1, 2);
        GameOptionsManager.Instance.CurrentGameOptions.MaxPlayers = 5;
        Batch.Request(10);
        Start(); Tick();
        check(DummySpawner.Count() == 0, "大厅手动请求也等待房客开场");
        Confirm(1); Tick(); Tick(); Tick();
        check(DummySpawner.Count() == 3 && Batch.Request(10).Contains("空位"), "手动和自动补人共享容量上限");
        Lobby(0, 2);
        Start(); Batch.Request(1); Tick(); Confirm(1); Tick();
        check(DummySpawner.Count() == 1, "支持开场后手动追加");
        Lobby(2, 2);
        Start(); Confirm(1); Batch.LeaveRoom(); Tick();
        check(DummySpawner.Count() == 0, "离开房间取消批次");
        TestGuest(check);
    }

    private static void TestGuest(Action<bool, string> check)
    {
        var client = Lobby(0, 2);
        client.AmHost = false;
        PlayerControl.LocalPlayer = client.allClients[1].Character;
        Start();
        RpcDefinitions.SyncDummy(77, 0, 10, 20, default);
        RpcDefinitions.SyncDummy(77, 1, 11, 21, default);
        check(PlayerControl.AllPlayerControls.All(p => !p.isDummy), "不能把真人连接或本地玩家标为假人");

        PlayerControl Receive(byte id)
        {
            var pc = new PlayerControl { PlayerId = id, NetId = 100u + id };
            var info = new NetworkedPlayerInfo { PlayerId = id, NetId = 200u + id };
            client.Objects.Add(pc.NetId, pc);
            client.Objects.Add(info.NetId, info);
            GameData.Instance.AllPlayers.Add(info);
            return pc;
        }
        var game = ModGame.Instance;
        RpcDefinitions.SyncDummy(77, 2, 102, 202, new(4, 7));
        game.Update();
        var remote = Receive(2);
        var networkData = client.Objects[202];
        client.Objects.Remove(202);
        game.Update();
        check(!remote.isDummy, "数据仅出现在玩家表时等待网络注册");
        client.Objects.Add(202, networkData);
        remote.NetTransform = null;
        game.Update();
        check(game.GetPlayer(2) == null, "位置组件未就绪不提前激活职业");
        remote.NetTransform = new();
        RoleRegistry.Ready = false;
        game.Update();
        RoleRegistry.Ready = true;
        game.Update();
        check(remote.isDummy && remote.Data.Object == remote && remote.NetTransform.Position == new Vector2(4, 7) &&
            remote.Data.Role == RoleTypes.Crewmate && game.GetPlayer(2)?.Role == "crewmate", "先收同步再收网络对象，组件就绪后补绑");
        RpcDefinitions.SyncDummy(77, 2, 102, 202, default);
        check(RpcDefinitions.Applications == 1 && remote.NetTransform.Position == new Vector2(4, 7), "重复同步不重置职业或位置");
        var wrong = Receive(3);
        RpcDefinitions.SyncDummy(76, 3, 103, 203, default);
        RpcDefinitions.SyncDummy(77, 3, 103, 204, default);
        game.Update();
        check(!wrong.isDummy, "地图或数据网络编号不匹配时拒绝绑定");
        RpcDefinitions.SyncDummy(77, 4, 104, 204, default);
        Time.realtimeSinceStartup += 10;
        RpcDefinitions.SyncDummy(77, 4, 104, 204, default);
        Time.realtimeSinceStartup += 6;
        var expired = Receive(4);
        game.Update();
        check(!expired.isDummy, "重复消息不延长 15 秒的绑定期限");
        RpcDefinitions.SyncDummy(77, 5, 105, 205, default);
        game.Release();
        var previous = Receive(5);
        ModGame.Instance.Update();
        check(!previous.isDummy, "上一局挂起的绑定不会在新局执行");
    }
}
