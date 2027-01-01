using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.CompilerServices;
using Lumen.Events;
using Lumen.Game;
using Lumen.Runtime;
using LumenPlayer = Lumen.Game.Player;

namespace Lumen.Role;

public sealed class RoleContext
{
    internal RoleContext(LumenPlayer player, RoleDefinition definition, GameSession game, IReadOnlyList<int>? arguments = null)
    {
        Player = player ?? throw new ArgumentNullException(nameof(player));
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        Game = game ?? throw new ArgumentNullException(nameof(game));

        // 分配表可能被其他地方编辑，复制一份防止实例被改动。
        int[] copy = arguments is null ? Array.Empty<int>() : new int[arguments.Count];
        for (int i = 0; i < copy.Length; i++)
            copy[i] = arguments![i];

        Arguments = Array.AsReadOnly(copy);
    }

    public LumenPlayer Player;
    public RoleDefinition Definition;

    /// <summary>本局对局。职业可通过它访问事件总线、判断房主等。</summary>
    public GameSession Game;

    /// <summary>
    /// 分配时的附加参数。无参数时为空数组。
    /// </summary>
    public IReadOnlyList<int>? Arguments;
}

public abstract class RoleInstance : ILifespan
{
    /// <summary>一个类型只扫描一次事件方法，所有同类型实例复用同一份绑定计划。</summary>
    private static readonly ConcurrentDictionary<Type, HandlerPlan[]> HandlerPlans = new();

    private sealed class HandlerPlan
    {
        public HandlerPlan(MethodInfo method, Type eventType, int priority, bool localOnly, bool hostOnly)
        {
            Method = method;
            EventType = eventType;
            Priority = priority;
            LocalOnly = localOnly;
            HostOnly = hostOnly;
            SubscribeMethod = typeof(GameEventBus)
                .GetMethod(nameof(GameEventBus.Subscribe))!
                .MakeGenericMethod(eventType);
        }

        public MethodInfo Method { get; }
        public Type EventType { get; }
        public int Priority { get; }
        public bool LocalOnly { get; }
        public bool HostOnly { get; }

        /// <summary>已经闭合到具体事件类型的 GameEventBus.Subscribe&lt;TEvent&gt;。</summary>
        public MethodInfo SubscribeMethod { get; }
    }

    private readonly LifetimeScope _lifetime = new();
    bool _activated;
    bool _released;

    public LumenPlayer Player { get; }
    public RoleDefinition Definition { get; }
    public IReadOnlyList<int> Arguments { get; }

    /// <summary>本局对局。职业内可用来查询玩家或访问事件总线。</summary>
    public GameSession Game { get; }

    /// <summary>当前实例所属玩家，给职业代码使用的简写。</summary>
    protected LumenPlayer MyPlayer => Player;

    /// <summary>当前实例是否属于本机操作的那名玩家。</summary>
    protected bool AmOwner => Player.IsLocal;

    /// <summary>本局事件总线。通过 RoleContext 注入，不用静态全局变量。</summary>
    protected GameEventBus Events { get; }

    /// <summary>
    /// 职业是否已经激活且还没有释放
    /// </summary>
    public bool IsActive => _activated;

    /// <summary>
    /// 职业是否已经释放
    /// </summary>
    public bool IsDeadObject => _released;

    public bool IsAliveObject => !_released;

    protected RoleInstance(RoleContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Player = context.Player;
        Definition = context.Definition;
        Arguments = context.Arguments!;
        Game = context.Game;
        Events = context.Game.Events;
    }

    protected T Track<T>(T res) where T : IReleaseable => _lifetime.Track(res);

    protected IReleaseable TeackCleanup(Action cleanup) => _lifetime.TrackCleanup(cleanup);

    /// <summary>
    /// 手动订阅事件。
    /// 不传 lifespan 时跟随本职业实例，职业释放会自动退订。
    /// 传 Game 或其他 ILifespan 时由那个对象决定寿命：
    /// 职业切换、实例释放都不会结束这条订阅；所有者死亡后总线不再派发它。
    /// </summary>
    protected EventSubscription Subscribe<TEvent>(
        Action<TEvent> callback,
        ILifespan? lifespan = null,
        int priority = 0)
        where TEvent : GameEvent
    {
        ILifespan owner = lifespan ?? this;
        EventSubscription subscription = Events.Subscribe(callback, owner, priority);

        // 只有跟随自己的订阅才放进自己的 LifetimeScope。
        // 跟随 Game 等外部所有者的订阅不能因为本职业释放而被退订。
        if (ReferenceEquals(owner, this))
            Track(subscription);

        return subscription;
    }

    internal void Activate()
    {
        if (_released)
            throw new InvalidOperationException("已释放的职业不能再次被激活。");
        if (_activated)
            throw new InvalidOperationException("该职业已经激活了。");

        _activated = true;

        // 先绑定自动事件方法，保证 OnActivated 中触发的事件也能收到。
        RegisterEventMethods();
        OnActivated();
    }

    /// <summary>
    /// 扫描本实例及其职业专用基类中声明的、单参数且参数为 GameEvent 的实例方法。
    /// 方法名不限；返回值必须为 void。排序和异常隔离由 GameEventBus 负责。
    /// </summary>
    private void RegisterEventMethods()
    {
        foreach (HandlerPlan plan in GetHandlerPlans(GetType()))
        {
            // [LocalOnly] 等价于 if (!AmOwner) return;，但可以在注册阶段直接跳过。
            if (plan.LocalOnly && !AmOwner)
                continue;

            // [HostOnly] 只在房主端注册。
            if (plan.HostOnly && !Game.IsHost)
                continue;

            Type delegateType = typeof(Action<>).MakeGenericType(plan.EventType);
            Delegate callback = plan.Method.CreateDelegate(delegateType, this);

            EventSubscription subscription;
            try
            {
                subscription = (EventSubscription)plan.SubscribeMethod.Invoke(
                    Events,
                    new object[] { callback, this, plan.Priority })!;
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                // 去掉反射包装，让真正的订阅异常直接暴露给调用方。
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }

            // 自动订阅跟随角色实例：职业释放会自动移除这些处理器。
            Track(subscription);
        }
    }

    private static HandlerPlan[] GetHandlerPlans(Type type)
    {
        return HandlerPlans.GetOrAdd(type, BuildHandlerPlans);
    }

    private static HandlerPlan[] BuildHandlerPlans(Type type)
    {
        var plans = new List<HandlerPlan>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        // 逐层向上扫描，包含中间自定义抽象基类里的处理器。
        // 在 RoleInstance 本身停止，避免扫描框架内部方法。
        for (Type? current = type;
             current != null && current != typeof(object) && current != typeof(RoleInstance);
             current = current.BaseType)
        {
            MethodInfo[] methods = current.GetMethods(
                BindingFlags.Instance | BindingFlags.Public |
                BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

            foreach (MethodInfo method in methods)
            {
                if (method.IsAbstract || method.IsSpecialName || method.ContainsGenericParameters)
                    continue;

                // 编译 lambda 时可能在本类型上生成 <OnActivated>b__0(SomeEvent ev) 这样的方法。
                // 这些委托是作者在方法体里显式 Subscribe 的，不是自动事件方法，
                // 必须排除，否则同一个 lambda 会在自动扫描和手动订阅里各登记一次。
                if (method.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
                    continue;

                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length != 1)
                    continue;

                Type eventType = parameters[0].ParameterType;
                if (!typeof(GameEvent).IsAssignableFrom(eventType))
                    continue;

                if (method.ReturnType != typeof(void))
                {
                    throw new InvalidOperationException(
                        $"事件方法 {current.FullName}.{method.Name} 必须返回 void。");
                }

                // 派生类覆写同名同事件的方法时只注册最具体的一份。
                if (!seen.Add(method.Name + "|" + eventType.FullName))
                    continue;

                int priority = method.GetCustomAttribute<EventPriorityAttribute>()?.Priority ?? 0;
                bool localOnly = method.GetCustomAttribute<LocalOnlyAttribute>() != null;
                bool hostOnly = method.GetCustomAttribute<HostOnlyAttribute>() != null;

                plans.Add(new HandlerPlan(method, eventType, priority, localOnly, hostOnly));
            }
        }

        return plans.ToArray();
    }

    /// <summary>
    /// 职业激活时所做的事，这里做按钮创建、事件订阅等，必须重写。
    /// </summary>
    protected abstract void OnActivated();

    internal void Release()
    {
        if (_released) return;

        _released = true;
        bool wasActive = _activated;
        _activated = false;

        try
        {
            if (wasActive) OnReleased();
        }
        finally
        {
            _lifetime.Release();
        }
    }

    /// <summary>
    /// 当职业被释放时的收尾方法。
    /// 按钮、自动订阅等内容由基类清理，一些职业私有内容需要重写它来释放。
    /// </summary>
    protected virtual void OnReleased() { }
}
