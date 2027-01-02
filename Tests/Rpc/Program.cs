using Hazel;
using LightInDark.RPCs;
using GameStates = InnerNet.InnerNetClient.GameStates;

int checks = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception("FAIL: " + name);
    checks++;
    Console.WriteLine("PASS: " + name);
}

bool Deliver(Packet packet, PlayerControl sender)
    => PlayerControlRpcPatch.Prefix(sender, packet.CallId, new MessageReader(packet.Bytes));

bool SenderCleared() => CustomRPC.Sender == null && CustomRPC.CurrentSender == byte.MaxValue;

var harmony = new HarmonyLib.Harmony();
LidRpcRegistry.ScanAndPatch(harmony, typeof(string).Assembly);
LidRpcRegistry.ScanAndPatch(harmony);
int registered = harmony.PatchCount;
LidRpcRegistry.ScanAndPatch(harmony, typeof(TestRpc).Assembly);
Check(registered > 0 && harmony.PatchCount == registered, "独立扫描多个程序集且重复扫描不重复打补丁");
var client = AmongUsClient.Instance;
var wire = client.Wire;
var host = PlayerControl.AllPlayerControls[0];
var guest = PlayerControl.AllPlayerControls[1];
client.SwitchTo(host);
client.GameState = GameStates.NotJoined;
TestRpc.Result("wolf", [1, 2]);
Check(wire.Count == 0 && TestRpc.Executions == 0, "未连接不发包也不本地执行");

client.GameState = GameStates.Joined;
TestRpc.ChangeRole("Caller");
Check(wire.Count == 0 && TestRpc.RoleChanges == 0, "大厅不发送或执行局内换职");
TestRpc.Result("wolf", [1, 2]);
Check(TestRpc.Executions == 1 && TestRpc.ResultSender == host && SenderCleared() && wire.Count == 1,
    "房主在大厅发送并以本地身份执行一次");
var result = wire[0];
Check(result.NetId == host.NetId && result.CallId == 200 && result.TargetId == -1 && result.Option == SendOption.Reliable,
    "默认通过本地玩家的 200 号消息可靠广播");
Check(!Deliver(result, host) && TestRpc.Executions == 1, "忽略自身回包");

client.SwitchTo(guest);
Check(Deliver(result with { CallId = 199 }, host) && TestRpc.Executions == 1, "非 200 消息透传");
TestRpc.Winners = [];
TestRpc.Team = null;
Check(!Deliver(result, host) && TestRpc.Executions == 2 && wire.Count == 1 && TestRpc.Team == "wolf"
    && TestRpc.Winners.SequenceEqual(new byte[] { 1, 2 }), "客户端应用房主结果且不回发");
Deliver(result, new PlayerControl { PlayerId = host.PlayerId, OwnerId = guest.OwnerId });
Check(TestRpc.Executions == 2, "拒绝与房主 PlayerId 相同但 OwnerId 不同的发送者");
Deliver(result, new PlayerControl { PlayerId = host.PlayerId, OwnerId = host.OwnerId });
Check(TestRpc.Executions == 2, "拒绝不属于房主连接的玩家对象");
Deliver(result, null);
Deliver(result, new PlayerControl { PlayerId = byte.MaxValue });
Check(TestRpc.Executions == 2, "未知发送者不能执行房主消息");
TestRpc.Result("forged", [7]);
Check(TestRpc.Executions == 2 && wire.Count == 1, "客户端不能发送房主消息");

Deliver(result with { Bytes = result.Bytes[..2] }, host);
Deliver(result with { Bytes = result.Bytes[..^1] }, host);
Check(TestRpc.Executions == 2 && SenderCleared(), "截断消息头或参数不执行且恢复发送者");

client.GameState = GameStates.Started;
TestRpc.RequestRole("Caller");
Check(TestRpc.RoleRequests == 1 && wire.Count == 2 && wire[1].NetId == guest.NetId,
    "游戏开始后客户端请求本地执行并发包一次");
client.SwitchTo(host);
Deliver(result, guest);
Check(TestRpc.Executions == 2, "房主拒绝客户端伪造的结果");
Deliver(wire[1], guest);
Check(TestRpc.RoleRequests == 2 && wire.Count == 3 && TestRpc.RoleChanges == 1,
    "房主处理请求并广播嵌套角色变更");
Check(TestRpc.RequestSender == guest.PlayerId && TestRpc.ChangeSender == host.PlayerId
    && TestRpc.RestoredSender == guest.PlayerId && SenderCleared(), "嵌套调用切换到本地身份并恢复外层发送者");
client.SwitchTo(guest);
client.GameState = GameStates.Joined;
Deliver(wire[2], host);
Check(TestRpc.RoleChanges == 1, "返回大厅后丢弃上一局迟到的职业包");
client.GameState = GameStates.Started;
Deliver(wire[2], host);
Check(TestRpc.RoleChanges == 2 && TestRpc.Role == "Caller" && wire.Count == 3,
    "客户端应用嵌套角色变更且不回发");

wire.Clear();
TestRpc.RemoteOnly();
Check(wire.Count == 1 && wire[0].Option == SendOption.None && TestRpc.RemoteCalls == 0,
    "LocalExecute=false 仅发包并遵守非可靠设置");
client.SwitchTo(host);
Deliver(wire[0], guest);
Check(TestRpc.RemoteCalls == 1 && wire.Count == 1, "远端仍正常执行一次");

wire.Clear();
TestRpc.Result("wolf", new byte[1025]);
Check(wire.Count == 0 && TestRpc.Executions == 2 && SenderCleared(), "序列化失败不发送也不执行");
TestRpc.Throwing();
Check(TestRpc.Throws == 1 && wire.Count == 1 && SenderCleared(), "本地处理异常后恢复发送者");
client.SwitchTo(guest);
Deliver(wire[0], host);
TestRpc.Throwing();
Check(TestRpc.Throws == 2 && wire.Count == 1 && SenderCleared(), "远端处理异常后不残留放行状态");

wire.Clear();
CustomRPC.SendTo(null, "invalid", null);
CustomRPC.SendTo(new PlayerControl { OwnerId = guest.OwnerId }, "stale", null);
CustomRPC.SendTo(new PlayerControl { OwnerId = -1 }, "invalid", null);
CustomRPC.SendTo(new PlayerControl { OwnerId = host.OwnerId, isDummy = true }, "invalid", null);
Check(wire.Count == 0, "空目标、无效连接和假人不会触发定向发送或广播");

var received = new List<(int, PlayerControl)>();
var targeted = new RemoteProcess<int>("targeted", (value, sender) => received.Add((value, sender)));
targeted.InvokeTo(host, 42, reliable: false);
Check(wire.Count == 1 && wire[0].TargetId == host.OwnerId && wire[0].Option == SendOption.None && received.Count == 0,
    "定向使用 OwnerId 并保留非可靠设置");
var pings = new List<PlayerControl>();
var ping = new RemoteProcess("ping", sender => pings.Add(sender));
ping.Invoke();
Check(wire.Count == 2 && pings.Count == 0, "无参数消息不在本地执行");
var batch = new List<(int, int, PlayerControl)>();
var grouped = new DivisibleRemoteProcess<int, int>("batch", n => n * 2,
    (value, divided, sender) => batch.Add((value, divided, sender)));
grouped.Invoke(2);
grouped.Invoke(3);
Check(wire.Count == 2, "合并消息等待 Flush");
grouped.Flush();
grouped.Flush();
Check(wire.Count == 3 && batch.Count == 0, "合并只发一包且空队列不重复发送");
client.SwitchTo(host);
Deliver(wire[0], guest);
Deliver(wire[1], guest);
Deliver(wire[2], guest);
Check(received.SequenceEqual([(42, guest)]) && pings.SequenceEqual([guest]), "定向和无参数回调收到远端玩家对象");
Check(batch.SequenceEqual([(2, 4, guest), (3, 6, guest)]) && SenderCleared() && wire.Count == 3,
    "合并消息按序保留每项参数和远端身份且不回发");

wire.Clear();
client.SwitchTo(host);
TestRpc.HostRequest(5);
Check(wire.Count == 0 && TestRpc.LastRequest == (host.PlayerId, 5) && SenderCleared(), "房主自己的请求执行一次且不发包");
LidRpcRegistry.SendTo(guest, TestRpc.Probe, 77);
Check(wire.Count == 1 && wire[0].TargetId == guest.OwnerId && TestRpc.Probes == 0, "房主只向目标房客发就绪询问");
client.SwitchTo(guest);
LidRpcRegistry.SendTo(host, TestRpc.Probe, 77);
Check(wire.Count == 1, "定向调用也遵守房主发送限制");
Deliver(wire[0], host);
Check(wire.Count == 2 && wire[1].TargetId == host.OwnerId && TestRpc.Probes == 1 &&
    TestRpc.LastRequest == (host.PlayerId, 5), "房客只向房主应答并且不处理自己的请求");
client.SwitchTo(host);
Deliver(wire[1], guest);
Check(TestRpc.LastRequest == (guest.PlayerId, 77) && SenderCleared(), "房主按真实发送者处理收到的定向应答");
client.SwitchTo(guest);
client.HostId = -1;
TestRpc.HostRequest(8);
client.HostId = 999;
TestRpc.HostRequest(9);
Check(wire.Count == 2 && TestRpc.LastRequest == (guest.PlayerId, 77), "房主连接缺失时不退化为广播或本地执行");
client.HostId = host.OwnerId;
client.GameState = GameStates.Joined;
TestRpc.HostRequest(10);
LidRpcRegistry.SendTo(host, TestRpc.Probe, 78);
Check(wire.Count == 3 && wire[2].TargetId == host.OwnerId, "大厅只允许显式开放的定向请求");
Console.WriteLine($"RPC regression: {checks} checks passed.");

public static class TestRpc
{
    public static int Executions, RoleRequests, RoleChanges, RemoteCalls, Throws;
    public static string Team, Role;
    public static byte[] Winners;
    public static PlayerControl ResultSender;
    public static byte RequestSender, ChangeSender, RestoredSender;
    public static (byte, int) LastRequest;
    public static int Probes;

    [LidRPC(OnlyHost = true, LocalExecute = false)]
    public static void Probe(int ship)
    {
        if (!Enter(nameof(Probe), ship)) return;
        Probes++;
        HostRequest(ship);
    }

    [LidRPC(ToHost = true, AllowInLobby = true)]
    public static void HostRequest(int value)
    {
        if (Enter(nameof(HostRequest), value)) LastRequest = (CustomRPC.CurrentSender, value);
    }

    // 模拟 Harmony 在方法入口调用生产前缀。
    private static bool Enter(string method, params object[] args)
        => LidRpcRegistry.RpcPrefix(typeof(TestRpc).GetMethod(method), args);

    [LidRPC(OnlyHost = true, AllowInLobby = true)]
    public static void Result(string team, byte[] winners)
    {
        if (!Enter(nameof(Result), team, winners)) return;
        Executions++;
        ResultSender = CustomRPC.Sender;
        Team = team;
        Winners = winners;
    }

    [LidRPC]
    public static void RequestRole(string role)
    {
        if (!Enter(nameof(RequestRole), role)) return;
        RoleRequests++;
        RequestSender = CustomRPC.CurrentSender;
        if (AmongUsClient.Instance.AmHost) ChangeRole(role);
        RestoredSender = CustomRPC.CurrentSender;
    }

    [LidRPC(OnlyHost = true)]
    public static void ChangeRole(string role)
    {
        if (!Enter(nameof(ChangeRole), role)) return;
        RoleChanges++;
        ChangeSender = CustomRPC.CurrentSender;
        Role = role;
    }

    [LidRPC(LocalExecute = false, Reliable = false)]
    public static void RemoteOnly()
    {
        if (Enter(nameof(RemoteOnly))) RemoteCalls++;
    }

    [LidRPC(OnlyHost = true)]
    public static void Throwing()
    {
        if (!Enter(nameof(Throwing))) return;
        Throws++;
        throw new InvalidOperationException("预期的测试异常");
    }
}
