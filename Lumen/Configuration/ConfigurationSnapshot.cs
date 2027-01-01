using System;
using System.Collections.Generic;

namespace Lumen.Configuration;

public sealed class ConfigurationSnapshot
{
    readonly Dictionary<string, object> _values;

    ConfigurationSnapshot(Dictionary<string, object> values)
    {
        _values = values;
    }

    public IReadOnlyDictionary<string, object> Values => _values;

    public static ConfigurationSnapshot Capture(IEnumerable<IConfiguration> configurations)
    {
        ArgumentNullException.ThrowIfNull(configurations);

        var values = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (IConfiguration configuration in configurations)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            values[configuration.Key] = configuration.Value;
        }

        return new ConfigurationSnapshot(values);
    }

    public bool TryGetValue(string key, out object? value)
    {
        ArgumentNullException.ThrowIfNull(key);
        return _values.TryGetValue(key, out value);
    }

    public void ApplyTo(IEnumerable<IConfiguration> configurations)
    {
        ArgumentNullException.ThrowIfNull(configurations);

        foreach (IConfiguration configuration in configurations)
        {
            ArgumentNullException.ThrowIfNull(configuration);

            if (!_values.TryGetValue(configuration.Key, out object? value))
                continue;

            if (!configuration.TrySetValue(value))
            {
                throw new InvalidOperationException(
                    $"Configuration '{configuration.Key}' cannot accept snapshot value of type '{value?.GetType().FullName ?? "null"}'.");
            }
        }
    }
}
