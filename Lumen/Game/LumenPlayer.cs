using Lumen.Role;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Lumen.Game;

public sealed class Player
{
    public Player(byte playerId,bool isLocal)
    {
        PlayerId = playerId;
        IsLocal = isLocal;
    }
    /// <summary>
    /// 玩家ID
    /// </summary>
    public byte PlayerId { get; }

    /// <summary>
    /// 是否为本机正在操作的玩家，不是是否房主。
    /// </summary>
    public bool IsLocal { get; }

    /// <summary>
    /// 该玩家的职业实例。
    /// </summary>
    public RoleInstance? Role { get; internal set; }
}
