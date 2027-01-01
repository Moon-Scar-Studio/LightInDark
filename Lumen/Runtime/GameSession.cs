using Lumen.Component;
using Lumen.Game;
using Lumen.Role;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Lumen.Runtime;

public sealed class GameSession : IDisposable
{
    readonly RoleCatalog _catalog;
    readonly Dictionary<byte, Player> _players = new();
    readonly Dictionary<byte, RoleInstance> _roles = new();
    readonly List<RoleInstance> _activationOrder = new(); // 按成功激活的顺序保存实例，结束时倒序释放。
    bool _started;
    bool _ended;

    /// <summary>
    /// 本局编号
    /// </summary>
    public long Id { get; }

    /// <summary>
    /// 最开始的职业是否已全部激活挂载
    /// </summary>
    public bool IsStarted => _started;

    /// <summary>
    /// 本局是否已结束
    /// </summary>
    public bool IsEnded => _ended;
    /// <summary>
    /// 本局的玩家表，只读查询。
    /// </summary>
    public IReadOnlyDictionary<byte, Player> Players => _players;
    GameSession(long id,RoleCatalog catalog,IEnumerable<Player> players)
    {
        Id = id;
        _catalog = catalog;

        foreach (var player in players)
        {
            ArgumentNullException.ThrowIfNull(player);

            if (!_players.TryAdd(player.PlayerId, player))
                throw new ArgumentException($"玩家ID {player.PlayerId} 重复。",nameof(players));
        }
        if (_players.Count <= 0)
            throw new ArgumentException($"游戏需要至少一名玩家。",nameof(players));
    }
    public static GameSession Create(long id,RoleCatalog catalog,IEnumerable<Player> players)
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id),"对局编号必须大于0");
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(players);

        return new GameSession(id, catalog, players);
    }
    /// <summary>
    /// 查询某个玩家的主职业，没有分配、已释放时返回null。
    /// </summary>
    /// <param name="playerId">要查询的玩家的玩家ID</param>
    /// <returns></returns>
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

        try
        {
            foreach (var assignment in assignments) 
            {
                if (assignment.Definition is null)
                    throw new ArgumentException("职业定义不可为空",nameof(assignments));

                if (!_players.TryGetValue(assignment.PlayerId, out Player? player))
                    throw new ArgumentException(
                        $"玩家ID {assignment.PlayerId} 不在本局名单内",nameof(assignments));

                if (staged.ContainsKey(assignment.PlayerId))
                    throw new ArgumentException($"玩家ID {assignment.PlayerId} 被分配了多次职业。",
                        nameof(assignments));

                RoleInstance runtime = _catalog.CreateInstance(assignment.Definition,player,assignment.Arguments);
                if (!ReferenceEquals(runtime.Player, player) || !ReferenceEquals(runtime.Definition, assignment.Definition))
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

        foreach(KeyValuePair<byte,RoleInstance> pair in staged)
        {
            _roles.Add(pair.Key,pair.Value);
            pair.Value.Player.Role = pair.Value;
        }

        try
        {
            foreach (KeyValuePair<byte, RoleInstance> pair in staged)
                pair.Value.Activate();

            // 开始
            _activationOrder.AddRange(created);
            _started = true;
        }
        catch(Exception ex)
        {
            LumenLog.Error("职业激活过程中失败",ex);
            // 激活失败，释放已激活的
            ReleaseAll(created);

            foreach (Player player in _players.Values)
                player.Role = null;

            _roles.Clear();
            throw;
        }
    }
    public void Dispose()
    {
        if (_ended) return;

        _ended = true;
        _started = false;

        ReleaseAll(_activationOrder);
        _roles.Clear();

        foreach (Player player in _players.Values)
            player.Role = null;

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
