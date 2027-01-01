using System;
using System.Collections.Generic;
using System.Linq;
using Lumen.Allocation;
using Lumen.Configuration;
using Lumen.Game;
using Lumen.Role;
using Lumen.Runtime;
using Color = Lumen.Compat.Color;

namespace TestEnv;

internal static class ConfigurationTests
{
    private sealed class ConfigurableRole : RoleBase<ConfigurableRole.Runtime>
    {
        public ConfigurableRole(string key) : base(new RoleMetaData(
            key,
            new Color(80, 160, 220),
            RoleCategory.Crewmate,
            LightRoleTeams.Crewmate))
        {
        }

        protected override Runtime CreateRuntime(RoleContext context) => new(context);

        public sealed class Runtime : RoleInstance
        {
            public Runtime(RoleContext context) : base(context) { }
            protected override void OnActivated() { }
        }
    }

    private sealed class FixedRole : RoleBase<FixedRole.Runtime>
    {
        public FixedRole() : base(new RoleMetaData(
            "test.fixed",
            new Color(80, 160, 220),
            RoleCategory.Crewmate,
            LightRoleTeams.Crewmate))
        {
        }

        public override bool NeedMaxCount => false;
        public override bool NeedChance => false;

        protected override Runtime CreateRuntime(RoleContext context) => new(context);

        public sealed class Runtime : RoleInstance
        {
            public Runtime(RoleContext context) : base(context) { }
            protected override void OnActivated() { }
        }
    }

    private sealed class DisabledRole : RoleBase<DisabledRole.Runtime>
    {
        public DisabledRole() : base(new RoleMetaData(
            "test.config.disabled",
            new Color(80, 160, 220),
            RoleCategory.Crewmate,
            LightRoleTeams.Crewmate))
        {
        }

        public override bool RoleCanSpawn => false;

        protected override Runtime CreateRuntime(RoleContext context) => new(context);

        public sealed class Runtime : RoleInstance
        {
            public Runtime(RoleContext context) : base(context) { }
            protected override void OnActivated() { }
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("Configuration test failed: " + message);
        Console.WriteLine("[PASS] " + message);
    }

    private static void Throws<T>(Action action, string message) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            Console.WriteLine("[PASS] " + message);
            return;
        }

        throw new InvalidOperationException("Configuration test failed: " + message);
    }

    public static void Run()
    {
        TestIntConfiguration();
        TestFloatConfiguration();
        TestBoolConfiguration();
        TestRoleBindingAndAutoOptions();
        TestCreateAssignmentConfig();
        TestSnapshot();
        Console.WriteLine("[PASS] Configuration tests all passed");
    }

    private static void TestIntConfiguration()
    {
        var config = new IntConfiguration("maxuses", (1, 10, 1), 5);

        Check(config.LocalKey == "maxuses" && config.Key == "maxuses", "unbound configuration Key is local key");
        Check(config.MinValue == 1 && config.MaxValue == 10 && config.Step == 1, "int configuration exposes range");
        Check(config.GetValue() == 5 && config.DefaultValue == 5, "int configuration uses default value");
        Check((int)((IConfiguration)config).Value == 5, "non-generic IConfiguration Value reads current value");

        config.SetValue(7);
        Check(config.GetValue() == 7, "int SetValue within range works");
        config.Value = 0;
        Check(config.GetValue() == 1, "int below range is clamped to min");
        config.Value = 99;
        Check(config.GetValue() == 10, "int above range is clamped to max");
        config.ResetToDefault();
        Check(config.GetValue() == 5, "int ResetToDefault restores default");

        var stepConfig = new IntConfiguration("step", (1, 10, 2), 5);
        Check(stepConfig.GetValue() == 5, "int default aligned to step is accepted");
        stepConfig.SetValue(8);
        Check(stepConfig.GetValue() == 9, "int value is snapped to nearest step");
        stepConfig.SetValue(10);
        Check(stepConfig.GetValue() == 9, "int max snaps down to reachable step");

        var defaultStep = new IntConfiguration("defaultStep", (2, 8), 4);
        Check(defaultStep.Step == 1 && defaultStep.MinValue == 2 && defaultStep.MaxValue == 8,
            "int overload without step defaults step to one");

        Check(config.TrySetValue(6) && config.GetValue() == 6, "IConfiguration.TrySetValue accepts matching boxed type");
        Check(!config.TrySetValue("7") && !config.TrySetValue(null) && config.GetValue() == 6,
            "IConfiguration.TrySetValue rejects wrong type without changing value");

        Throws<ArgumentOutOfRangeException>(() => new IntConfiguration("bad", (10, 1, 1), 5), "int range min greater than max rejected");
        Throws<ArgumentOutOfRangeException>(() => new IntConfiguration("bad", (1, 10, 0), 5), "int zero step rejected");
        Throws<ArgumentOutOfRangeException>(() => new IntConfiguration("bad", (1, 10, 1), 11), "int default outside range rejected");
        Throws<ArgumentOutOfRangeException>(() => new IntConfiguration("bad", (1, 10, 2), 4), "int misaligned default rejected");
        Throws<ArgumentException>(() => new IntConfiguration(" ", (1, 10, 1), 5), "int empty key rejected");
    }

    private static void TestFloatConfiguration()
    {
        var config = new FloatConfiguration("cooldown", (5f, 60f, 2.5f), 20f, FloatDecorate.Second);

        Check(config.GetValue() == 20f && config.DefaultValue == 20f, "float configuration uses default value");
        Check(config.MinValue == 5f && config.MaxValue == 60f && config.Step == 2.5f && config.Decorate == FloatDecorate.Second,
            "float configuration exposes range, step and decoration");
        config.SetValue(21.3f);
        Check(config.GetValue() == 22.5f, "float value is snapped to nearest step");
        config.Value = -100f;
        Check(config.GetValue() == 5f, "float below range is clamped to min");
        config.Value = 1000f;
        Check(config.GetValue() == 60f, "float above range is clamped to max reachable");
        config.ResetToDefault();
        Check(config.GetValue() == 20f, "float ResetToDefault restores default");
        Check(config.TrySetValue(25f) && config.GetValue() == 25f, "IConfiguration.TrySetValue accepts float");
        Check(!config.TrySetValue(25) && !config.TrySetValue(double.NaN), "float TrySetValue rejects non-float types");
        Throws<ArgumentOutOfRangeException>(() => config.SetValue(float.NaN), "float NaN rejected");
        Throws<ArgumentOutOfRangeException>(() => config.SetValue(float.PositiveInfinity), "float infinity rejected");

        Throws<ArgumentOutOfRangeException>(() => new FloatConfiguration("bad", (10f, 1f, 1f), 5f), "float min greater than max rejected");
        Throws<ArgumentOutOfRangeException>(() => new FloatConfiguration("bad", (1f, 10f, 0f), 5f), "float zero step rejected");
        Throws<ArgumentOutOfRangeException>(() => new FloatConfiguration("bad", (1f, 10f, 1f), 11f), "float default outside range rejected");
        Throws<ArgumentOutOfRangeException>(() => new FloatConfiguration("bad", (5f, 60f, 2.5f), 21f), "float misaligned default rejected");
        Throws<ArgumentOutOfRangeException>(() => new FloatConfiguration("bad", (float.NaN, 10f, 1f), 5f), "float NaN range rejected");
    }

    private static void TestBoolConfiguration()
    {
        var config = new BoolConfiguration("enabled", defaultValue: true);
        Check(config.GetValue() && config.DefaultValue, "bool configuration uses default value");
        config.SetValue(false);
        Check(!config.GetValue(), "bool SetValue works");
        Check(config.TrySetValue(true) && config.GetValue(), "bool TrySetValue accepts boxed bool");
        Check(!config.TrySetValue(1) && config.GetValue(), "bool TrySetValue rejects non-bool");
        config.ResetToDefault();
        Check(config.GetValue(), "bool ResetToDefault restores default");

        var defaultFalse = new BoolConfiguration("flag");
        Check(!defaultFalse.GetValue(), "bool default parameter defaults to false");
    }

    private static void TestRoleBindingAndAutoOptions()
    {
        var uses = new IntConfiguration("maxuses", (1, 10, 1), 5);
        var cooldown = new FloatConfiguration("cooldown", (5f, 60f, 2.5f), 20f);
        var flag = new BoolConfiguration("flag", true);
        var metadata = new RoleMetaData(
            "test.role",
            new Color(1, 2, 3),
            RoleCategory.Crewmate,
            LightRoleTeams.Crewmate,
            new IConfiguration[] { uses, cooldown, flag });

        Check(metadata.Configurations.Count == 3, "RoleMetaData stores supplied configurations");
        Check(ReferenceEquals(metadata.Configurations[0], uses), "RoleMetaData keeps configuration instances");
        Check(uses.Key == "options.role.test.role.maxuses", "role configuration key gets role prefix");
        Check(cooldown.Key == "options.role.test.role.cooldown", "float configuration key gets role prefix");
        Check(flag.Key == "options.role.test.role.flag", "bool configuration key gets role prefix");

        var role = new ConfigurableRole("test.configurable");
        Check(role.AllConfigurations.Count() == 2, "default role adds common max count and chance options");
        Check(role.Allocation.MaxCount is not null && role.Allocation.Chance is not null, "default role exposes allocation options");
        Check(role.Allocation.MaxCount!.Key == "options.role.test.configurable.maxCount", "auto max count key is role-prefixed");
        Check(role.Allocation.MaxCount.GetValue() == 0 && role.Allocation.Chance!.GetValue() == 100,
            "auto max count defaults to zero and chance to 100");
        Check(role.Allocation.Chance.Key == "options.role.test.configurable.chance", "auto chance key is role-prefixed");

        var fixedRole = new FixedRole();
        Check(fixedRole.Allocation.MaxCount is null && fixedRole.Allocation.Chance is null,
            "NeedMaxCount and NeedChance false suppress auto allocation options");
        Check(!fixedRole.AllConfigurations.Any(), "fixed role without custom configs exposes no configs");

        Throws<ArgumentException>(() => new RoleMetaData(
            "test.duplicate",
            new Color(1, 2, 3),
            RoleCategory.Crewmate,
            LightRoleTeams.Crewmate,
            new IConfiguration[]
            {
                new IntConfiguration("same", (0, 1), 0),
                new IntConfiguration("same", (0, 1), 0),
            }), "duplicate local configuration key rejected");

        var shared = new IntConfiguration("shared", (0, 10), 5);
        _ = new RoleMetaData("test.first", new Color(1, 2, 3), RoleCategory.Crewmate, LightRoleTeams.Crewmate, new[] { shared });
        Throws<InvalidOperationException>(() => new RoleMetaData(
            "test.second",
            new Color(1, 2, 3),
            RoleCategory.Crewmate,
            LightRoleTeams.Crewmate,
            new[] { shared }), "one configuration instance cannot bind to two roles");
    }

    private static void TestCreateAssignmentConfig()
    {
        var catalog = new RoleCatalog();
        var configurable = new ConfigurableRole("test.configurable");
        var fixedRole = new FixedRole();
        var disabled = new DisabledRole();
        catalog.Register(configurable);
        catalog.Register(fixedRole);
        catalog.Register(disabled);

        var allocator = new RoleAllocator(catalog);
        AssignmentConfig defaults = allocator.CreateConfig(impostorCount: 1);

        Check(!defaults.Quotas.ContainsKey("crewmate") && !defaults.Quotas.ContainsKey("impostor"),
            "builtins do not enter explicit pool while max count is zero");
        Check(!defaults.Quotas.ContainsKey(configurable.Key), "zero-count role omitted from generated config");
        Check(defaults.Quotas[fixedRole.Key] == new RoleQuota(1, 100), "fixed role without options generates count 1 and chance 100");
        Check(!defaults.Quotas.ContainsKey(disabled.Key), "non-spawnable role omitted from generated config");

        configurable.Allocation.MaxCount!.Value = 2;
        configurable.Allocation.Chance!.Value = 50;
        AssignmentConfig configured = allocator.CreateConfig(impostorCount: 2);
        Check(configured.ImpostorCount == 2, "generated config keeps impostor count");
        Check(configured.Quotas[configurable.Key] == new RoleQuota(2, 50), "generated quota reflects role max count and chance");

        try
        {
            int oldCrewCount = Crewmate.Definition.Allocation.MaxCount!.GetValue();
            int oldCrewChance = Crewmate.Definition.Allocation.Chance!.GetValue();
            try
            {
                Crewmate.Definition.Allocation.MaxCount.Value = 1;
                Crewmate.Definition.Allocation.Chance.Value = 100;
                AssignmentConfig withBuiltin = allocator.CreateConfig(impostorCount: 1);
                Check(withBuiltin.Quotas["crewmate"] == new RoleQuota(1, 100),
                    "builtin Crewmate can be generated through its normal options");
            }
            finally
            {
                Crewmate.Definition.Allocation.MaxCount.Value = oldCrewCount;
                Crewmate.Definition.Allocation.Chance.Value = oldCrewChance;
            }
        }
        finally
        {
            configurable.Allocation.MaxCount.Value = 0;
            configurable.Allocation.Chance.Value = 100;
        }

        var catalog2 = new RoleCatalog();
        var generatedRole = new ConfigurableRole("test.generated");
        catalog2.Register(generatedRole);
        generatedRole.Allocation.MaxCount!.Value = 2;
        generatedRole.Allocation.Chance!.Value = 100;
        var allocator2 = new RoleAllocator(catalog2);
        AssignmentConfig generated = allocator2.CreateConfig(impostorCount: 1);
        var roster = new Player[6];
        for (int i = 0; i < roster.Length; i++)
            roster[i] = new Player((byte)i, i == 0);
        IReadOnlyList<RoleAssignment> assignments = allocator2.Assign(roster, generated, seed: 11);
        Check(assignments.Count(a => ReferenceEquals(a.Definition, generatedRole)) == 2,
            "generated AssignmentConfig directly drives RoleAllocator");
        Check(assignments.Count(a => ReferenceEquals(a.Definition, Impostor.Definition)) == 1, "generated config still fills Impostor");
        Check(assignments.Count == 6, "generated config assigns every player");
    }

    private static void TestSnapshot()
    {
        var intConfig = new IntConfiguration("int", (0, 10), 3);
        var floatConfig = new FloatConfiguration("float", (0f, 10f, 0.5f), 2.5f);
        var boolConfig = new BoolConfiguration("bool", false);
        _ = new RoleMetaData(
            "test.snapshot",
            new Color(1, 2, 3),
            RoleCategory.Crewmate,
            LightRoleTeams.Crewmate,
            new IConfiguration[] { intConfig, floatConfig, boolConfig });

        intConfig.Value = 8;
        floatConfig.Value = 6.5f;
        boolConfig.Value = true;

        ConfigurationSnapshot snapshot = ConfigurationSnapshot.Capture(new IConfiguration[] { intConfig, floatConfig, boolConfig });
        Check(snapshot.TryGetValue("options.role.test.snapshot.int", out object? boxedInt) && boxedInt is int value && value == 8,
            "snapshot captures values under full role-prefixed keys");
        Check(snapshot.Values.Count == 3, "snapshot holds all captured configs");

        intConfig.Value = 1;
        floatConfig.Value = 0f;
        boolConfig.Value = false;

        snapshot.ApplyTo(new IConfiguration[] { intConfig, floatConfig, boolConfig });
        Check(intConfig.GetValue() == 8 && floatConfig.GetValue() == 6.5f && boolConfig.GetValue(),
            "snapshot ApplyTo restores all typed values");

        var partial = new IntConfiguration("other", (0, 10), 2);
        _ = new RoleMetaData("test.snapshot", new Color(1, 2, 3), RoleCategory.Crewmate, LightRoleTeams.Crewmate, new[] { partial });
        partial.Value = 4;
        snapshot.ApplyTo(new IConfiguration[] { partial });
        Check(partial.GetValue() == 4, "snapshot leaves values with different keys untouched");

        var wrongType = new BoolConfiguration("int", false);
        _ = new RoleMetaData("test.snapshot", new Color(1, 2, 3), RoleCategory.Crewmate, LightRoleTeams.Crewmate, new[] { wrongType });
        Throws<InvalidOperationException>(() => snapshot.ApplyTo(new IConfiguration[] { wrongType }),
            "snapshot rejects incompatible value type for same key");
    }
}
