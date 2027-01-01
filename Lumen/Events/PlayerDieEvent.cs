using Lumen.Game;

namespace Lumen.Events;

/// <summary>
/// 某位玩家已经死亡后发布的通知事件。
/// 这是通知，不是取消死亡的前置检查；以后需要拦截死亡时应另设可取消事件。
/// </summary>
public sealed class PlayerDieEvent : PlayerGameEvent
{
    public PlayerDieEvent(Player victim, Player? killer = null)
        : base(victim)
    {
        Victim = victim;
        Killer = killer;
    }

    /// <summary>死亡玩家，也是继承自 PlayerGameEvent 的 Player。</summary>
    public Player Victim { get; }

    /// <summary>造成死亡的玩家。自杀时可以和 Victim 是同一个对象；无凶手时是 null。</summary>
    public Player? Killer { get; }
}
