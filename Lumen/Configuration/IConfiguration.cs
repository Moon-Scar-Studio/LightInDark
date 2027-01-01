namespace Lumen.Configuration;

public interface IConfiguration
{
    string Key { get; }
    string LocalKey { get; }
    object DefaultValue { get; }
    object Value { get; }
    bool TrySetValue(object? value);
    void ResetToDefault();
}

internal interface IConfigurationBinding
{
    void Bind(string roleKey);
}
