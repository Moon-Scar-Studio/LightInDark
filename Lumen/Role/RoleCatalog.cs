using System;
using System.Collections.Generic;
using Lumen.Game;
using Lumen.Runtime;
using LumenPlayer = Lumen.Game.Player;

namespace Lumen.Role;

public sealed class RoleCatalog
{
    readonly Dictionary<string, RoleDefinition> _definitions = new(StringComparer.Ordinal);

    public RoleCatalog()
    {
        Register(Crewmate.Definition);
        Register(Impostor.Definition);
    }

    public IReadOnlyCollection<RoleDefinition> Definitions => _definitions.Values;

    public void Register(RoleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        if (!_definitions.TryAdd(definition.Key, definition))
            throw new InvalidOperationException($"Role key '{definition.Key}' is already registered.");
    }

    public bool TryGet(string key, out RoleDefinition? definition)
    {
        ArgumentNullException.ThrowIfNull(key);
        return _definitions.TryGetValue(key, out definition);
    }

    public RoleInstance CreateInstance(
        RoleDefinition definition,
        LumenPlayer player,
        GameSession game,
        IReadOnlyList<int>? args = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(game);

        if (!_definitions.TryGetValue(definition.Key, out RoleDefinition? registered) ||
            !ReferenceEquals(registered, definition))
        {
            throw new InvalidOperationException($"Role '{definition.Key}' is not registered in this catalog.");
        }

        var context = new RoleContext(player, definition, game, args);
        return definition.CreateInstance(context);
    }
}
