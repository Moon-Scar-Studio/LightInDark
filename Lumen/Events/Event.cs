using System;

namespace Lumen.Events;

/// <summary>
/// 所有 Lumen 对局事件的基类。
/// 事件只承载“刚刚发生了什么”的数据，本身不执行任何职业逻辑。
/// </summary>
public abstract class GameEvent
{
}

/// <summary>
/// 可协作取消的事件。
/// 一个监听者把 IsCanceled 设为 true 后，调用方应检查这个属性决定是否继续原版动作。
/// 事件总线不会因为被取消就跳过后续监听者，这一点和 main 分支的旧事件系统一致。
/// </summary>
public interface ICancelableEvent
{
    bool IsCanceled { get; set; }
}

/// <summary>可取消事件的默认实现。</summary>
public abstract class CancelableGameEvent : GameEvent, ICancelableEvent
{
    public bool IsCanceled { get; set; }
}

/// <summary>
/// 关联了某位玩家的事件基类。
/// 事件的 Player 表示“这段逻辑主要发生在哪个玩家身上”，具体含义由事件类型决定。
/// </summary>
public abstract class PlayerGameEvent : GameEvent
{
    protected PlayerGameEvent(Game.Player player)
    {
        Player = player ?? throw new ArgumentNullException(nameof(player));
    }

    public Game.Player Player { get; }
}

/// <summary>
/// 事件方法优先级。数值越大越先执行；相同优先级按注册先后执行。
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class EventPriorityAttribute : Attribute
{
    public EventPriorityAttribute(int priority = 0)
    {
        Priority = priority;
    }

    public int Priority { get; }
}

/// <summary>
/// 只在这个职业实例属于本机玩家时执行。
/// 等价于在事件方法开头写 if (!AmOwner) return;
/// 因为 AmOwner 在职业实例创建后不会变化，所以可以在注册阶段直接跳过。
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class LocalOnlyAttribute : Attribute
{
}

/// <summary>
/// 只在房主端执行。用于修改权威状态、判定击杀或触发只应由房主决定的事件。
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class HostOnlyAttribute : Attribute
{
}
