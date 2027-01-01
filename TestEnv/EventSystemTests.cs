using System;
using System.Collections.Generic;
using Lumen;
using Lumen.Events;
using Lumen.Game;
using Lumen.Role;
using Lumen.Runtime;
using Color = Lumen.Compat.Color;

namespace TestEnv;

internal static class EventSystemTests
{
    public sealed class ProbeEvent : GameEvent
    {
        public ProbeEvent(string tag) => Tag = tag;
        public string Tag { get; }
    }

    public class BaseProbeEvent : GameEvent
    {
    }

    public sealed class DerivedProbeEvent : BaseProbeEvent
    {
    }

    public sealed class CancelProbeEvent : CancelableGameEvent
    {
    }

    public sealed class ThrowingProbeEvent : GameEvent
    {
    }

    /// <summary>仅用来验证事件订阅行为，不是正式职业。</summary>
    public sealed class ProbeRole : RoleDefinition<ProbeRole.Instance>
    {
        public static readonly ProbeRole Definition = new();
        public static readonly List<string> Log = new();

        private ProbeRole() : base(new RoleMetaData(
            "test.probe", new Color(120, 200, 180), RoleCategory.Crewmate, LightRoleTeams.Crewmate))
        {
        }

        protected override Instance CreateRuntime(RoleContext context) => new(context);

        public sealed class Instance : RoleInstance
        {
            public Instance(RoleContext context) : base(context)
            {
            }

            /// <summary>测试手动订阅跟随外部寿命的情况。</summary>
            public SimpleLifespan ExternalOwner { get; } = new();

            protected override void OnActivated()
            {
                // 手动订阅，不传 lifespan：跟随本职业实例，释放职业时应自动退订。
                Subscribe<ProbeEvent>(ev => Log.Add($"manual-self:{Player.PlayerId}:{ev.Tag}"));

                // 手动订阅，显式传外部寿命：不能因为职业释放而退订，只有外部寿命结束时失效。
                Subscribe<ProbeEvent>(ev => Log.Add($"manual-external:{Player.PlayerId}:{ev.Tag}"), ExternalOwner);

                // 只订阅基类，也应该收到派生事件。
                Subscribe<DerivedProbeEvent>(ev => Log.Add($"manual-base-receiver:{Player.PlayerId}"));
            }

            [EventPriority(20)]
            private void OnProbeHigh(ProbeEvent ev) => Log.Add($"high:{Player.PlayerId}:{ev.Tag}");

            [EventPriority(5)]
            private void OnProbeLow(ProbeEvent ev) => Log.Add($"low:{Player.PlayerId}:{ev.Tag}");

            [LocalOnly]
            private void OnProbeLocalOnly(ProbeEvent ev) => Log.Add($"local-only:{Player.PlayerId}:{ev.Tag}");

            [HostOnly]
            private void OnProbeHostOnly(ProbeEvent ev) => Log.Add($"host-only:{Player.PlayerId}:{ev.Tag}");

            private void OnBaseAuto(BaseProbeEvent ev) => Log.Add($"auto-base:{Player.PlayerId}");

            [EventPriority(10)]
            private void OnCancelFirst(CancelProbeEvent ev)
            {
                ev.IsCanceled = true;
                Log.Add($"cancel-first:{Player.PlayerId}");
            }

            [EventPriority(1)]
            private void OnCancelAfter(CancelProbeEvent ev) => Log.Add($"cancel-after:{Player.PlayerId}");

            [EventPriority(100)]
            private void OnThrowing(ThrowingProbeEvent ev)
            {
                throw new InvalidOperationException("测试用异常：一个事件处理器抛错不能阻断其他处理器");
            }

            [EventPriority(1)]
            private void OnAfterThrowing(ThrowingProbeEvent ev) => Log.Add($"after-throw:{Player.PlayerId}");
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("事件测试失败: " + message);
        Console.WriteLine("[PASS] " + message);
    }

    private static (RoleCatalog catalog, FlowSessionHolder holder) CreateSession(bool isHost, params Player[] players)
    {
        var catalog = new RoleCatalog();
        catalog.Register(ProbeRole.Definition);

        var session = GameSession.Create(id: 100, catalog: catalog, players: players, isHost: isHost);
        var assignments = new List<RoleAssignment>();
        foreach (Player player in players)
            assignments.Add(new RoleAssignment(player.PlayerId, ProbeRole.Definition));

        session.Start(assignments);
        return (catalog, new FlowSessionHolder(session));
    }

    /// <summary>测试里仅用于让 session 随 using 释放的包装。</summary>
    private sealed class FlowSessionHolder : IDisposable
    {
        public FlowSessionHolder(GameSession session) => Session = session;
        public GameSession Session { get; }
        public void Dispose() => Session.Dispose();
    }

    public static void Run()
    {
        RunMainDispatchTest();
        RunNonHostTest();
        RunBusDirectTests();
        Console.WriteLine("[PASS] 事件系统测试全部通过");
    }

    private static void RunMainDispatchTest()
    {
        ProbeRole.Log.Clear();

        var local = new Player(1, isLocal: true);
        var remote = new Player(2, isLocal: false);

        using var holder = CreateSession(isHost: true, local, remote).holder;
        GameSession session = holder.Session;

        var probe = (ProbeRole.Instance)session.GetRole(1)!;
        var probe2 = (ProbeRole.Instance)session.GetRole(2)!;
        var external = probe.ExternalOwner;
        var external2 = probe2.ExternalOwner;

        session.Events.Publish(new ProbeEvent("A"));

        // 自动方法：两个玩家的实例都存在，都收到普通事件。
        Check(ProbeRole.Log.Contains("high:1:A") && ProbeRole.Log.Contains("high:2:A"),
            "自动订阅的方法在激活后收到事件");
        Check(ProbeRole.Log.IndexOf("high:1:A") < ProbeRole.Log.IndexOf("low:1:A"),
            "同一玩家实例内，高优先级处理器先于低优先级处理器");

        // LocalOnly：只有本机玩家的实例注册了对应方法。
        Check(ProbeRole.Log.Contains("local-only:1:A") && !ProbeRole.Log.Contains("local-only:2:A"),
            "[LocalOnly] 只在属于本机玩家的实例上执行");

        // HostOnly：isHost=true 时两个实例都能执行（方法本身没有限定玩家，只限定端）。
        Check(ProbeRole.Log.Contains("host-only:1:A") && ProbeRole.Log.Contains("host-only:2:A"),
            "[HostOnly] 在房主端生效");

        // 两个玩家各自的角色实例都各自登记了跟随自己的手动订阅。
        Check(ProbeRole.Log.Contains("manual-self:1:A") && ProbeRole.Log.Contains("manual-self:2:A"),
            "手动订阅不传 lifespan 时跟随本职业实例");
        Check(ProbeRole.Log.Contains("manual-external:1:A") && ProbeRole.Log.Contains("manual-external:2:A"),
            "手动订阅传外部 lifespan 时注册成功");

        // 一个处理器抛异常后，后续优先级的处理器仍执行。
        session.Events.Publish(new ThrowingProbeEvent());
        Check(ProbeRole.Log.Contains("after-throw:1") && ProbeRole.Log.Contains("after-throw:2"),
            "单个处理器抛异常不阻断事件派发");

        ProbeRole.Log.Clear();

        // 派生事件：自动订阅基类事件的方法能收到；手动订阅基类的 lambda 也能收到。
        session.Events.Publish(new DerivedProbeEvent());
        Check(ProbeRole.Log.Contains("auto-base:1") && ProbeRole.Log.Contains("auto-base:2"),
            "自动订阅基类事件的方法能收到派生事件");
        Check(ProbeRole.Log.Contains("manual-base-receiver:1") && ProbeRole.Log.Contains("manual-base-receiver:2"),
            "手动订阅基类事件能收到派生事件");

        ProbeRole.Log.Clear();

        // 可取消事件：后面的处理器仍然执行，由调用方读 IsCanceled。
        CancelProbeEvent cancelEvent = session.Events.Publish(new CancelProbeEvent());
        Check(cancelEvent.IsCanceled, "处理器可以将 CancelableGameEvent 标记为已取消");
        Check(ProbeRole.Log.Contains("cancel-first:1") && ProbeRole.Log.Contains("cancel-after:1"),
            "可取消事件的取消是协作式的，后面的监听者仍被调用");

        ProbeRole.Log.Clear();

        // 外部寿命结束后，手动订阅立即失效；跟随职业实例的订阅和其他自动方法继续工作。
        external.Release();
        external2.Release();
        session.Events.Publish(new ProbeEvent("B"));
        Check(!ProbeRole.Log.Contains("manual-external:1:B") && !ProbeRole.Log.Contains("manual-external:2:B"),
            "外部 lifespan 释放后对应手动订阅不再执行");
        Check(ProbeRole.Log.Contains("manual-self:1:B") && ProbeRole.Log.Contains("high:1:B"),
            "外部订阅失效不影响其他订阅");

        ProbeRole.Log.Clear();
        session.Dispose();

        // 对局释放后，事件总线被清空，再发布同一事件没有任何旧订阅响应。
        session.Events.Publish(new ProbeEvent("C"));
        Check(ProbeRole.Log.Count == 0, "对局释放后所有职业订阅都失效");
    }

    private static void RunNonHostTest()
    {
        ProbeRole.Log.Clear();

        var local = new Player(1, isLocal: true);
        using var holder = CreateSession(isHost: false, local).holder;
        GameSession session = holder.Session;

        session.Events.Publish(new ProbeEvent("X"));

        Check(!ProbeRole.Log.Contains("host-only:1:X"), "[HostOnly] 在非房主端不注册、不执行");
        Check(ProbeRole.Log.Contains("high:1:X") && ProbeRole.Log.Contains("local-only:1:X"),
            "非房主端普通逻辑和 [LocalOnly] 仍然正常执行");
    }

    private static void RunBusDirectTests()
    {
        // 直接用独立总线验证：同一事件按优先级执行、同优先级按注册顺序稳定执行。
        var bus = new GameEventBus();
        var owner = new SimpleLifespan();
        var order = new List<string>();

        bus.Subscribe<ProbeEvent>(_ => order.Add("same-1"), owner, priority: 10);
        bus.Subscribe<ProbeEvent>(_ => order.Add("same-2"), owner, priority: 10);
        bus.Subscribe<ProbeEvent>(_ => order.Add("higher"), owner, priority: 20);
        bus.Subscribe<ProbeEvent>(_ => order.Add("lower"), owner, priority: 1);

        bus.Publish(new ProbeEvent("direct"));
        Check(string.Join(",", order) == "higher,same-1,same-2,lower",
            "事件总线按优先级降序、同优先级按注册顺序派发");

        // 手动订阅同理测试跟随外部寿命，所有者死亡后不再执行。
        order.Clear();
        owner.Release();
        bus.Publish(new ProbeEvent("after-owner-dead"));
        Check(order.Count == 0, "生命周期死亡的订阅不会再执行");

        // 已死亡所有者不允许新订阅。
        bool threw = false;
        try
        {
            bus.Subscribe<ProbeEvent>(_ => { }, owner);
        }
        catch (ObjectDisposedException)
        {
            threw = true;
        }
        Check(threw, "不能为已经释放的 lifespan 新订阅事件");
    }
}
