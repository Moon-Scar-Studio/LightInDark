using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using LumenPlayer = Lumen.Game.Player;

namespace Lumen.Role;
/// <summary>
/// 已注册职业的目录。
/// </summary>
public sealed class RoleCatalog
{
    readonly Dictionary<string, RoleDefinition> _definitions = new(StringComparer.Ordinal);
    public void Register(RoleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        if (!_definitions.TryAdd(definition.Key, definition))
            throw new InvalidOperationException(
                $"Role key {definition.Key} is already registered.");

    }
    public RoleInstance CreateInstance(RoleDefinition definition,LumenPlayer player,
        IReadOnlyList<int>? args = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(player);

        if (!_definitions.TryGetValue(definition.Key, out RoleDefinition? registered) || !ReferenceEquals(registered, definition))
            throw new InvalidOperationException(
                $"Role '{definition.Key}' is not registered in this catalog.");

        var context = new RoleContext(player, definition, args);
        return definition.CreateInstance(context);
    }

}
