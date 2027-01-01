using System;
using Lumen.Role;

namespace Lumen.Configuration;

public sealed class RoleAllocationOptions
{
    public RoleAllocationOptions(RoleBase role)
    {
        ArgumentNullException.ThrowIfNull(role);

        if (role.NeedMaxCount)
        {
            var maxCount = new IntConfiguration("maxCount", (0, 15, 1), 0);
            ((IConfigurationBinding)maxCount).Bind(role.Key);
            MaxCount = maxCount;
        }

        if (role.NeedChance)
        {
            var chance = new IntConfiguration("chance", (0, 100, 1), 100);
            ((IConfigurationBinding)chance).Bind(role.Key);
            Chance = chance;
        }
    }

    public IntConfiguration? MaxCount { get; }
    public IntConfiguration? Chance { get; }
}
