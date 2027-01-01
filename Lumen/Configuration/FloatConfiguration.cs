using System;

namespace Lumen.Configuration;

public enum FloatDecorate
{
    None,
    Second,
}

public sealed class FloatConfiguration : Configuration<float>
{
    const double Tolerance = 1e-4;

    public FloatConfiguration(string key, (float min, float max, float step) range, float defaultValue, FloatDecorate decorate = FloatDecorate.None)
        : base(key, defaultValue)
    {
        if (!float.IsFinite(range.min) || !float.IsFinite(range.max) || !float.IsFinite(range.step))
            throw new ArgumentOutOfRangeException(nameof(range), "Range values must be finite.");
        if (range.min > range.max)
            throw new ArgumentOutOfRangeException(nameof(range), "Minimum cannot exceed maximum.");
        if (range.step <= 0f)
            throw new ArgumentOutOfRangeException(nameof(range), "Step must be positive.");
        if (!float.IsFinite(defaultValue) || defaultValue < range.min || defaultValue > range.max)
            throw new ArgumentOutOfRangeException(nameof(defaultValue), "Default value is outside the configured range.");

        double raw = ((double)defaultValue - range.min) / range.step;
        if (Math.Abs(raw - Math.Round(raw)) > Tolerance)
            throw new ArgumentOutOfRangeException(nameof(defaultValue), "Default value is not aligned to the configured step.");

        MinValue = range.min;
        MaxValue = range.max;
        Step = range.step;
        Decorate = decorate;
    }

    public float MinValue { get; }
    public float MaxValue { get; }
    public float Step { get; }
    public FloatDecorate Decorate { get; }

    protected override float Normalize(float value)
    {
        if (!float.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), "Value must be finite.");
        if (value <= MinValue)
            return MinValue;

        double maxSteps = Math.Floor((MaxValue - (double)MinValue) / Step + Tolerance);
        double rawSteps = (value - (double)MinValue) / Step;
        double steps = Math.Round(rawSteps, MidpointRounding.AwayFromZero);
        if (steps < 0)
            steps = 0;
        if (steps > maxSteps)
            steps = maxSteps;

        double result = MinValue + steps * Step;
        if (result > MaxValue)
            result = MinValue + maxSteps * Step;

        return (float)result;
    }
}
