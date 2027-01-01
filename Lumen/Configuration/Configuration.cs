using System;

namespace Lumen.Configuration;

public abstract class Configuration<T> : IConfiguration, IConfigurationBinding
{
    private T _value;
    private string? _roleKey;

    protected Configuration(string localKey, T defaultValue)
    {
        if (string.IsNullOrWhiteSpace(localKey))
            throw new ArgumentException("Configuration key cannot be empty.", nameof(localKey));

        LocalKey = localKey;
        DefaultValue = defaultValue;
        _value = defaultValue;
    }

    public string LocalKey { get; }

    public string Key => _roleKey is null ? LocalKey : $"options.role.{_roleKey}.{LocalKey}";

    public T DefaultValue { get; }

    public T Value
    {
        get => _value;
        set => SetValue(value);
    }

    object IConfiguration.DefaultValue => DefaultValue!;

    object IConfiguration.Value => Value!;

    public T GetValue() => _value;

    public void SetValue(T value)
    {
        _value = Normalize(value);
    }

    public void ResetToDefault()
    {
        _value = DefaultValue;
    }

    public bool TrySetValue(object? value)
    {
        if (value is not T typed)
            return false;

        SetValue(typed);
        return true;
    }

    void IConfigurationBinding.Bind(string roleKey)
    {
        if (string.IsNullOrWhiteSpace(roleKey))
            throw new ArgumentException("Role key cannot be empty.", nameof(roleKey));

        if (_roleKey is not null)
        {
            if (!string.Equals(_roleKey, roleKey, StringComparison.Ordinal))
                throw new InvalidOperationException($"Configuration '{LocalKey}' is already bound to role '{_roleKey}'.");
            return;
        }

        _roleKey = roleKey;
    }

    protected abstract T Normalize(T value);
}
