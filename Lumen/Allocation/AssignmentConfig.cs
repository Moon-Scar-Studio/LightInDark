using System;
using System.Collections.Generic;

namespace Lumen.Allocation;

public readonly record struct RoleQuota(int MaxCount, int Chance);

public sealed class AssignmentConfig
{
    public AssignmentConfig(int impostorCount, IReadOnlyDictionary<string, RoleQuota> quotas)
    {
        if (impostorCount < 0)
            throw new ArgumentOutOfRangeException(nameof(impostorCount));

        ArgumentNullException.ThrowIfNull(quotas);

        ImpostorCount = impostorCount;

        var copy = new Dictionary<string, RoleQuota>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, RoleQuota> pair in quotas)
        {
            if (pair.Value.MaxCount < 0)
                throw new ArgumentOutOfRangeException(nameof(quotas), $"Role {pair.Key} MaxCount cannot be negative.");

            if (pair.Value.Chance < 0 || pair.Value.Chance > 100)
                throw new ArgumentOutOfRangeException(nameof(quotas), $"Role {pair.Key} Chance must be between 0 and 100.");

            copy.Add(pair.Key, pair.Value);
        }

        Quotas = copy;
    }

    public int ImpostorCount { get; }

    public IReadOnlyDictionary<string, RoleQuota> Quotas { get; }
}
