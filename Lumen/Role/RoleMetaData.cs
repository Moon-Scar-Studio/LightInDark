using Lumen.Configuration;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Color = Lumen.Compat.Color;

namespace Lumen.Role;

/// <summary>
/// 决定职业进入的分配池，不直接等同于逻辑上的胜利。
/// </summary>
public enum RoleCategory
{
    Crewmate,
    Impostor,
    Neutral
}
public readonly record struct RoleTeam(string Key);

public static class LightRoleTeams
{
    public static readonly RoleTeam Crewmate = new("crewmate");
    public static readonly RoleTeam Impostor = new("impostor");
}
public sealed class RoleMetaData
{
    public RoleMetaData(string key,Color color,RoleCategory category,RoleTeam team, List<IConfiguration> configuration = null!)
    {
        // 判定参数是否合法
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("Role key 不可为空", nameof(key));


        if (string.IsNullOrWhiteSpace(team.Key))
            throw new ArgumentException("Role team key 不可为空", nameof(team));

        Key = key;
        Color = color;
        Category = category;
        Team = team;

        // TODO:配置项
    }
    /// <summary>
    /// 职业内部名
    /// </summary>
    public string Key { get; }

    /// <summary>
    /// 职业颜色
    /// </summary>
    public Color Color { get; }

    /// <summary>
    /// 职业阵营，分配池内用
    /// </summary>
    public RoleCategory Category { get; }

    /// <summary>
    /// 胜负判定 队友 关系等，是逻辑上的阵营。
    /// </summary>
    public RoleTeam Team { get; }
}
