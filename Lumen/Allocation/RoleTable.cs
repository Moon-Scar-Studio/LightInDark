using System;
using System.Collections.Generic;
using Lumen.Role;
using Lumen.Runtime;

namespace Lumen.Allocation;

public sealed class RoleTable
{
    readonly List<RoleAssignment> _roles = new();

    public IReadOnlyList<RoleAssignment> Roles => _roles;

    public bool HasRole(byte playerId)
    {
        for (int i = 0; i < _roles.Count; i++)
        {
            if (_roles[i].PlayerId == playerId)
                return true;
        }

        return false;
    }

    public void SetRole(byte playerId, RoleDefinition role, IReadOnlyList<int>? arguments = null)
    {
        ArgumentNullException.ThrowIfNull(role);

        if (HasRole(playerId))
            throw new InvalidOperationException($"Player {playerId} already has a role.");

        _roles.Add(new RoleAssignment(playerId, role, arguments));
    }

    public void EditRole(
        byte playerId,
        Func<(RoleDefinition Role, IReadOnlyList<int>? Arguments), (RoleDefinition Role, IReadOnlyList<int>? Arguments)> editor)
    {
        ArgumentNullException.ThrowIfNull(editor);

        for (int i = 0; i < _roles.Count; i++)
        {
            RoleAssignment current = _roles[i];
            if (current.PlayerId != playerId)
                continue;

            var next = editor((current.Definition, current.Arguments));
            ArgumentNullException.ThrowIfNull(next.Role);
            _roles[i] = new RoleAssignment(playerId, next.Role, next.Arguments);
            return;
        }
    }

    public RoleAssignment[] ToAssignments() => _roles.ToArray();
}
