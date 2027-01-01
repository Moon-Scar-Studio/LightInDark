using System;
using System.Collections.Generic;
using Lumen.Component;
using Lumen.Events;
using Lumen.Game;
using Lumen.Role;

namespace Lumen.Runtime;

/// <summary>
/// 一局游戏的所有者：保存玩家、职业实例和本局事件总线。
/// 它本身也是 ILifespan：Dispose 后 IsDeadObject 为 true，
/// 可以拿它作为“整局存活”的订阅寿命。
/// </summary>
public sealed class GameSession : IDisposable, ILifespan
{
    readonly RoleCatalog _catalog;
    readonly Dictionary<byte, Player> _players = new();
    readonly Dictionary<byte, RoleInstance> _roles = new();
    readonly List<RoleInstance> _activationOrder = new(); // 按成功激活的顺序保存实例，结束时倒序释放。
    bool _started;
    bool _ended;

    /// <summary>本局编号。</summary>
    public long Id { get; }

    /// <summary>本局事件总线。适配层发布游戏事件，角色实例按生命周期订阅。</summary>
    public GameEventBus Events { get; } = new();

    /// <summary>本机是否为房主。像 [HostOnly] 这样的作用域会读它。</summary>
    public bool IsHost { get; }

    /// <summary>初始职业是否已全部激活挂载。</summary>
    public bool IsStarted => _started;

    /// <summary>本局是否已经结束。</summary>
    public bool IsEnded => _ended;

    /// <summary>给 ILifespan 使用：对局结束后所有以本局为所有者的订阅失效。</summary>
    public bool IsDeadObject => _ended;
    public bool IsAliveObject => !_ended;

    /// <summary>本局的玩家表，只读查询。</summary>
    public IReadOnlyDictionary<byte, Player> Players => _players;

    GameSession(long id, RoleCatalog catalog, IEnumerable<Player> players, bool isHost)
    {
        Id = id;
        _catalog = catalog;
        IsHost = isHost;

        foreach (var player in players)
        {
            ArgumentNullException.ThrowIfNull(player);

            if (!_players.TryAdd(player.PlayerId, player))
                throw new ArgumentException($"玩家ID {player.PlayerId} 重复。", nameof(players));
        }

        if (_players.Count <= 0)
            throw new ArgumentException("游戏需要至少一名玩家。", nameof(players));
    }

    public static GameSession Create(
        long id,
        RoleCatalog catalog,
        IEnumerable<Player> players,
        bool isHost = true)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), "对局编号必须大于0");

        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(players);

        return new GameSession(id, catalog, players, isHost);
    }

    /// <summary>
    /// 查询某个玩家的主职业，没有分配、已释放时返回 null。
    /// </summary>
    public RoleInstance? GetRole(byte playerId)
    {
        return _roles.TryGetValue(playerId, out RoleInstance? role) ? role : null;
    }

    public void Start(IReadOnlyList<RoleAssignment> assignments)
    {
        if (_ended)
            throw new ObjectDisposedException(nameof(GameSession));

        if (_started)
            throw new InvalidOperationException("本局游戏已开始，不能再次提交初始职业。");

        ArgumentNullException.ThrowIfNull(assignments);

        var staged = new Dictionary<byte, RoleInstance>(assignments.Count);
        var created = new List<RoleInstance>(assignments.Count);

        // 第一阶段只创建，不激活。任何校验失败都会释放已经创建但还没激活的实例。
        try
        {
            foreach (var assignment in assignments)
            {
                if (assignment.Definition is null)
                    throw new ArgumentException("职业定义不可为空", nameof(assignments));

                if (!_players.TryGetValue(assignment.PlayerId, out Player? player))
                    throw new ArgumentException(
                        $"玩家ID {assignment.PlayerId} 不在本局名单内", nameof(assignments));

                if (staged.ContainsKey(assignment.PlayerId))
                    throw new ArgumentException($"玩家ID {assignment.PlayerId} 被分配了多次职业。",
                        nameof(assignments));

                // 把本局传进上下文，运行实例才能拿到 Events、Game 和生命周期。
                RoleInstance runtime = _catalog.CreateInstance(
                    assignment.Definition, player, this, assignment.Arguments);

                if (!ReferenceEquals(runtime.Player, player) ||
                    !ReferenceEquals(runtime.Definition, assignment.Definition))
                {
                    throw new InvalidOperationException("职业目录返回的实例与分配记录不一致。");
                }

                staged.Add(assignment.PlayerId, runtime);
                created.Add(runtime);
            }

            if (staged.Count != _players.Count)
                throw new InvalidOperationException("本局有玩家没有主职业!");
        }
        catch
        {
            ReleaseAll(created);
            throw;
        }

        // 把全部实例挂进对局，保证自动订阅和 OnActivated 中能查到所有人的主职业。
        foreach (KeyValuePair<byte, RoleInstance> pair in staged)
        {
            _roles.Add(pair.Key, pair.Value);
            pair.Value.Player.Role = pair.Value;
        }

        try
        {
            // 第二阶段统一激活。实例的自动事件订阅在这里登记。
            foreach (KeyValuePair<byte, RoleInstance> pair in staged)
                pair.Value.Activate();

            _activationOrder.AddRange(created);
            _started = true;
        }
        catch (Exception ex)
        {
            LumenLog.Error("职业激活过程中失败", ex);

            ReleaseAll(created);

            foreach (Player player in _players.Values)
                player.Role = null;

            _roles.Clear();

            // 激活失败的职业可能已用手动订阅把处理器挂在整局的生命周期上。
            // 本局没有成功开始，统一丢弃这些订阅。
            Events.Clear();

            throw;
        }
    }

    public void Dispose()
    {
        if (_ended) return;

        _ended = true;
        _started = false;

        // 先释放所有职业。各自寿命内跟踪的按钮、计时器、
        // 自动事件订阅和跟随自身的订阅会随之释放。
        ReleaseAll(_activationOrder);

        _roles.Clear();

        foreach (Player player in _players.Values)
            player.Role = null;

        // 再清掉可能以本局为寿命、或由其他外部所有者手动登记的事件订阅。
        Events.Clear();
    }

    static void ReleaseAll(IReadOnlyList<RoleInstance> roles)
    {
        for (int i = roles.Count - 1; i >= 0; i--)
        {
            try
            {
                roles[i].Release();
            }
            catch (Exception ex)
            {
                LumenLog.Error(
                    $"释放玩家 {roles[i].Player.PlayerId} 的职业 {roles[i].Definition.Key} 失败", ex);
            }
        }
    }
}
