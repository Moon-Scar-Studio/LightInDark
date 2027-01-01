using System;
using System.Collections.Generic;
using Lumen.Configuration;
using Lumen.Game;
using Lumen.Role;
using Lumen.Runtime;
using Random = System.Random;

namespace Lumen.Allocation;

public sealed class RoleAllocator
{
    readonly RoleCatalog _catalog;
    readonly RoleDefinition _crewmate = Crewmate.Definition;
    readonly RoleDefinition _impostor = Impostor.Definition;

    sealed class PoolEntry
    {
        public PoolEntry(RoleDefinition role, int chance, int remaining)
        {
            Role = role;
            Chance = chance;
            Remaining = remaining;
        }

        public RoleDefinition Role { get; }
        public int Chance { get; }
        public int Remaining { get; set; }
    }

    public RoleAllocator(RoleCatalog catalog)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
    }

    public AssignmentConfig CreateConfig(int impostorCount)
    {
        var quotas = new Dictionary<string, RoleQuota>(StringComparer.Ordinal);

        foreach (RoleDefinition definition in _catalog.Definitions)
        {
            if (definition is not RoleBase role || !role.RoleCanSpawn)
                continue;

            RoleAllocationOptions options = role.Allocation;
            int maxCount = options.MaxCount?.GetValue() ?? 1;
            int chance = options.Chance?.GetValue() ?? 100;

            if (maxCount > 0 && chance > 0)
                quotas.Add(role.Key, new RoleQuota(maxCount, chance));
        }

        return new AssignmentConfig(impostorCount, quotas);
    }

    public IReadOnlyList<RoleAssignment> Assign(
        IReadOnlyList<Player> roster,
        AssignmentConfig config,
        int seed)
    {
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(config);

        if (roster.Count == 0)
            throw new ArgumentException("At least one player is required.", nameof(roster));

        var seenIds = new HashSet<byte>();
        foreach (Player player in roster)
        {
            ArgumentNullException.ThrowIfNull(player);
            if (!seenIds.Add(player.PlayerId))
                throw new ArgumentException($"Duplicate player id {player.PlayerId}.", nameof(roster));
        }

        if (config.ImpostorCount > roster.Count)
            throw new ArgumentOutOfRangeException(nameof(config), "Impostor count cannot exceed player count.");

        foreach (string roleKey in config.Quotas.Keys)
        {
            if (!_catalog.TryGet(roleKey, out _))
                throw new ArgumentException($"Role is not registered: {roleKey}", nameof(config));
        }

        var random = new Random(seed);
        var players = new Player[roster.Count];
        for (int i = 0; i < players.Length; i++)
            players[i] = roster[i];

        Shuffle(players, random);

        var remainingImpostors = new List<Player>(config.ImpostorCount);
        var others = new List<Player>(players.Length - config.ImpostorCount);
        var impostorIds = new HashSet<byte>();

        for (int i = 0; i < players.Length; i++)
        {
            if (i < config.ImpostorCount)
            {
                remainingImpostors.Add(players[i]);
                impostorIds.Add(players[i].PlayerId);
            }
            else
            {
                others.Add(players[i]);
            }
        }

        var table = new RoleTable();

        AssignCategory(RoleCategory.Impostor, remainingImpostors, config, random, table);
        AssignCategory(RoleCategory.Neutral, others, config, random, table);
        AssignCategory(RoleCategory.Crewmate, others, config, random, table);

        foreach (Player player in players)
        {
            if (table.HasRole(player.PlayerId))
                continue;

            table.SetRole(player.PlayerId, impostorIds.Contains(player.PlayerId) ? _impostor : _crewmate);
        }

        return table.ToAssignments();
    }

    void AssignCategory(
        RoleCategory category,
        List<Player> candidates,
        AssignmentConfig config,
        Random random,
        RoleTable table)
    {
        var pool = new List<PoolEntry>();

        foreach (RoleDefinition role in _catalog.Definitions)
        {
            if (role is not RoleBase roleBase || !roleBase.RoleCanSpawn)
                continue;

            if (role.MetaData.Category != category)
                continue;

            if (!config.Quotas.TryGetValue(role.Key, out RoleQuota quota))
                continue;

            if (quota.MaxCount == 0 || quota.Chance == 0)
                continue;

            pool.Add(new PoolEntry(role, quota.Chance, quota.MaxCount));
        }

        bool mandatoryPhase = true;

        while (candidates.Count > 0 && pool.Count > 0)
        {
            PoolEntry? selected = null;

            if (mandatoryPhase)
            {
                var mandatory = new List<PoolEntry>();
                for (int i = 0; i < pool.Count; i++)
                {
                    if (pool[i].Chance >= 100)
                        mandatory.Add(pool[i]);
                }

                if (mandatory.Count > 0)
                {
                    selected = mandatory[random.Next(mandatory.Count)];
                }
                else
                {
                    mandatoryPhase = false;
                }
            }

            if (selected is null)
            {
                int totalWeight = 0;
                for (int i = 0; i < pool.Count; i++)
                    totalWeight += pool[i].Chance;

                if (totalWeight <= 0)
                    break;

                int roll = random.Next(totalWeight);
                for (int i = 0; i < pool.Count; i++)
                {
                    roll -= pool[i].Chance;
                    if (roll < 0)
                    {
                        selected = pool[i];
                        break;
                    }
                }
            }

            if (selected is null)
                break;

            int playerIndex = random.Next(candidates.Count);
            Player player = candidates[playerIndex];
            candidates.RemoveAt(playerIndex);

            table.SetRole(player.PlayerId, selected.Role);

            selected.Remaining--;
            if (selected.Remaining == 0)
                pool.Remove(selected);
        }
    }

    static void Shuffle(Player[] players, Random random)
    {
        for (int i = players.Length - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (players[i], players[j]) = (players[j], players[i]);
        }
    }
}
