using System;

namespace Lumen.Configuration;

public sealed class IntConfiguration : Configuration<int>
{
    public IntConfiguration(string key, (int min, int max, int step) range, int defaultValue)
        : base(key, defaultValue)
    {
        if (range.min > range.max)
            throw new ArgumentOutOfRangeException(nameof(range), "Minimum cannot exceed maximum.");
        if (range.step <= 0)
            throw new ArgumentOutOfRangeException(nameof(range), "Step must be positive.");

        MinValue = range.min;
        MaxValue = range.max;
        Step = range.step;

        if (defaultValue < MinValue || defaultValue > MaxValue)
            throw new ArgumentOutOfRangeException(nameof(defaultValue), "Default value is outside the configured range.");
        if (((long)defaultValue - MinValue) % Step != 0)
            throw new ArgumentOutOfRangeException(nameof(defaultValue), "Default value is not aligned to the configured step.");
    }

    public IntConfiguration(string key, (int min, int max) range, int defaultValue)
        : this(key, (range.min, range.max, 1), defaultValue)
    {
    }

    public int MinValue { get; }
    public int MaxValue { get; }
    public int Step { get; }

    protected override int Normalize(int value)
    {
        if (value <= MinValue)
            return MinValue;

        long maxSteps = ((long)MaxValue - MinValue) / Step;
        double rawSteps = ((long)value - MinValue) / (double)Step;
        long steps = (long)Math.Round(rawSteps, MidpointRounding.AwayFromZero);
        if (steps < 0)
            steps = 0;
        if (steps > maxSteps)
            steps = maxSteps;

        return (int)(MinValue + steps * Step);
    }
}
