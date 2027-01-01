using System;
using System.Collections.Generic;
using Lumen.Configuration;
using Color = Lumen.Compat.Color;

namespace Lumen.Role;

public enum RoleCategory
{
    Crewmate,
    Impostor,
    Neutral,
}

public readonly record struct RoleTeam(string Key);

public static class LightRoleTeams
{
    public static readonly RoleTeam Crewmate = new("crewmate");
    public static readonly RoleTeam Impostor = new("impostor");
}

public sealed class RoleMetaData
{
    public RoleMetaData(
        string key,
        Color color,
        RoleCategory category,
        RoleTeam team,
        IEnumerable<IConfiguration>? configuration = null)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("Role key cannot be empty.", nameof(key));
        if (string.IsNullOrWhiteSpace(team.Key))
            throw new ArgumentException("Role team key cannot be empty.", nameof(team));

        Key = key;
        Color = color;
        Category = category;
        Team = team;

        var copied = new List<IConfiguration>();
        var localKeys = new HashSet<string>(StringComparer.Ordinal);

        if (configuration is not null)
        {
            foreach (IConfiguration item in configuration)
            {
                if (item is null)
                    throw new ArgumentException("Configuration cannot contain null.", nameof(configuration));
                if (!localKeys.Add(item.LocalKey))
                    throw new ArgumentException($"Duplicate configuration key '{item.LocalKey}'.", nameof(configuration));
                copied.Add(item);
            }
        }

        foreach (IConfiguration item in copied)
        {
            if (item is not IConfigurationBinding binding)
                throw new ArgumentException($"Configuration type '{item.GetType().FullName}' does not support role binding.", nameof(configuration));
            binding.Bind(key);
        }

        Configurations = copied.AsReadOnly();
    }

    public string Key { get; }
    public Color Color { get; }
    public RoleCategory Category { get; }
    public RoleTeam Team { get; }
    public IReadOnlyList<IConfiguration> Configurations { get; }
}
