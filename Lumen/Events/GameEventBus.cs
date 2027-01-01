using System;
using System.Collections.Generic;
using Lumen.Component;

namespace Lumen.Events;

/// <summary>
/// 一次事件订阅的凭据。Release 会从所属总线移除对应处理器。
/// 它实现 IReleaseable，因此可以交给 LifetimeScope 自动管理。
/// </summary>
public sealed class EventSubscription : IReleaseable
{
    private Action? _unsubscribe;

    internal EventSubscription(Action unsubscribe)
    {
        _unsubscribe = unsubscribe ?? throw new ArgumentNullException(nameof(unsubscribe));
    }

    public void Release()
    {
        // 取走并清空回调，保证重复 Release 不会再次执行。
        Action? unsubscribe = _unsubscribe;
        _unsubscribe = null;
        unsubscribe?.Invoke();
    }
}

/// <summary>
/// 每局一份的事件总线。所有调用都应在 Unity 主线程发生，不加锁。
/// 订阅保存了所有者和委托，所以必须通过 EventSubscription.Release 或
/// 所有者寿命结束来回收，不能依赖 GC 自动清理。
/// </summary>
public sealed class GameEventBus
{
    private interface IHandler
    {
        Type EventType { get; }
        int Priority { get; }
        long Sequence { get; }
        bool IsAlive { get; }
        void Invoke(GameEvent ev);
    }

    private sealed class Handler<TEvent> : IHandler where TEvent : GameEvent
    {
        private readonly Action<TEvent> _callback;
        private readonly ILifespan _owner;

        public Handler(Action<TEvent> callback, ILifespan owner, int priority, long sequence)
        {
            _callback = callback;
            _owner = owner;
            Priority = priority;
            Sequence = sequence;
        }

        public Type EventType => typeof(TEvent);
        public int Priority { get; }
        public long Sequence { get; }
        public bool IsReleased { get; set; }

        // 双保险：即使某个长寿所有者死亡后还没遇到对应事件，也不会再调用它的处理器。
        public bool IsAlive => !IsReleased && !_owner.IsDeadObject;

        public void Invoke(GameEvent ev) => _callback((TEvent)ev);
    }

    // 全部仍然注册的处理器。数量通常是几十个，遍历比复杂索引更直观。
    private readonly List<IHandler> _handlers = new();
    private long _nextSequence;
    // 实际事件类型 → 已按继承关系收集并排序的处理器快照。
    private readonly Dictionary<Type, IHandler[]> _dispatchCache = new();

    /// <summary>
    /// 订阅事件。
    /// 订阅基类事件可以收到它的所有派生事件。
    /// </summary>
    /// <param name="callback">事件到达时执行的逻辑。</param>
    /// <param name="owner">这条订阅跟随谁的生命周期。</param>
    /// <param name="priority">数值越大越先执行；相同优先级按注册先后执行。</param>
    public EventSubscription Subscribe<TEvent>(
        Action<TEvent> callback,
        ILifespan owner,
        int priority = 0)
        where TEvent : GameEvent
    {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(owner);

        if (owner.IsDeadObject)
            throw new ObjectDisposedException(nameof(owner), "不能给已释放的对象订阅事件。");

        var handler = new Handler<TEvent>(callback, owner, priority, ++_nextSequence);

        EventSubscription subscription = new EventSubscription(() =>
        {
            if (handler.IsReleased)
                return;

            handler.IsReleased = true;
            _handlers.Remove(handler);

            // 处理器集合变了，重新生成派发快照。
            _dispatchCache.Clear();
        });

        _handlers.Add(handler);
        _dispatchCache.Clear();
        return subscription;
    }

    /// <summary>
    /// 发布事件并同步执行全部匹配的处理器。
    /// 返回值就是传入的事件，可取消事件的调用方应检查事件的 IsCanceled。
    /// </summary>
    public TEvent Publish<TEvent>(TEvent ev) where TEvent : GameEvent
    {
        ArgumentNullException.ThrowIfNull(ev);

        // 使用运行时类型。即使调用方用 GameEvent 基类引用传进来，也能匹配派生事件。
        Type eventType = ev.GetType();

        // 长寿所有者可能在没有显式 Release 的情况下死亡：在下一次派发前顺手清理。
        if (_handlers.RemoveAll(h => !h.IsAlive) > 0)
            _dispatchCache.Clear();

        if (!_dispatchCache.TryGetValue(eventType, out IHandler[]? snapshot))
        {
            var matched = new List<IHandler>();

            foreach (IHandler handler in _handlers)
            {
                // IsAssignableFrom 向上处理事件继承：订阅 GameEvent 可以收到 PlayerDieEvent。
                if (handler.EventType.IsAssignableFrom(eventType))
                    matched.Add(handler);
            }

            // List.Sort 不稳定；相同 Priority 时用注册序号保持确定性。
            matched.Sort((a, b) =>
            {
                int priority = b.Priority.CompareTo(a.Priority);
                return priority != 0 ? priority : a.Sequence.CompareTo(b.Sequence);
            });

            snapshot = matched.ToArray();
            _dispatchCache[eventType] = snapshot;
        }

        // 快照派发允许处理器在回调中新增或取消订阅，不会破坏本次遍历。
        foreach (IHandler handler in snapshot)
        {
            // 前面的处理器可能已经释放了后面的对象，调用前必须再次检查。
            if (!handler.IsAlive)
                continue;

            try
            {
                handler.Invoke(ev);
            }
            catch (Exception ex)
            {
                // 单个监听者出错不能让其他职业收不到事件，也不能打断原版流程。
                // 日志后端本身也可能未初始化（例如无 BepInEx 的测试环境），
                // 记录失败不能反过来破坏事件派发。
                try
                {
                    LumenLog.Error($"处理事件 {eventType.Name} 时出错", ex);
                }
                catch
                {
                }
            }
        }

        return ev;
    }

    /// <summary>清空全部订阅。由 GameSession.Dispose 调用，防止跨局残留。</summary>
    public void Clear()
    {
        _handlers.Clear();
        _dispatchCache.Clear();
    }
}
