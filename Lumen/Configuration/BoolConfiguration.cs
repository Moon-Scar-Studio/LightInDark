namespace Lumen.Configuration;

public sealed class BoolConfiguration : Configuration<bool>
{
    public BoolConfiguration(string key, bool defaultValue = false)
        : base(key, defaultValue)
    {
    }

    protected override bool Normalize(bool value) => value;
}
