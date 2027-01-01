using System;
using System.Collections.Generic;
using System.Linq;
using Lumen.Allocation;
using Lumen.Game;
using Lumen.Role;
using Lumen.Runtime;
using Color = Lumen.Compat.Color;

namespace TestEnv;

internal static class AllocationTests
{
    private class TestRole : RoleBase<TestRole.Runtime>
    {
        private readonly bool _canSpawn;

        protected TestRole(string key, RoleCategory category, RoleTeam team, bool canSpawn = true)
            : base(new RoleMetaData(key, new Color(120, 120, 120), category, team))
        {
            _canSpawn = canSpawn;
        }

        public override bool RoleCanSpawn => _canSpawn;

        protected override Runtime CreateRuntime(RoleContext context) => new(context);

        public sealed class Runtime : RoleInstance
        {
            public Runtime(RoleContext context) : base(context) { }
            protected override void OnActivated() { }
        }
    }

    private sealed class TestCrewRole : TestRole
    {
        public TestCrewRole(string key = "test.crew") : base(key, RoleCategory.Crewmate, LightRoleTeams.Crewmate) { }
    }

    private sealed class TestImpostorRole : TestRole
    {
        public TestImpostorRole(string key = "test.impostor") : base(key, RoleCategory.Impostor, LightRoleTeams.Impostor) { }
    }

    private sealed class TestNeutralRole : TestRole
    {
        public TestNeutralRole(string key = "test.neutral") : base(key, RoleCategory.Neutral, new RoleTeam("test.neutral.team")) { }
    }

    private sealed class TestDisabledRole : TestRole
    {
        public TestDisabledRole(string key = "test.disabled") : base(key, RoleCategory.Crewmate, LightRoleTeams.Crewmate, canSpawn: false) { }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("Allocation test failed: " + message);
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

        throw new InvalidOperationException("Allocation test failed: " + message);
    }

    private static Player[] CreateRoster(int count)
    {
        var players = new Player[count];
        for (int i = 0; i < count; i++)
            players[i] = new Player((byte)i, isLocal: i == 0);
        return players;
    }

    private static int CountRole(IReadOnlyList<RoleAssignment> assignments, RoleDefinition role)
    {
        int count = 0;
        foreach (RoleAssignment assignment in assignments)
        {
            if (ReferenceEquals(assignment.Definition, role))
                count++;
        }
        return count;
    }

    private static string[] Signature(IReadOnlyList<RoleAssignment> assignments)
    {
        var result = new string[assignments.Count];
        for (int i = 0; i < result.Length; i++)
            result[i] = $"{assignments[i].PlayerId}:{assignments[i].Definition.Key}";
        Array.Sort(result, StringComparer.Ordinal);
        return result;
    }

    public static void Run()
    {
        TestBuiltins();
        TestEmptyQuotasUseBuiltins();
        TestCategoriesAndQuotas();
        TestSpawnFlagAndZeroQuota();
        TestDeterministicSeed();
        TestValidation();
        TestGameSessionIntegration();
        Console.WriteLine("[PASS] Allocation tests all passed");
    }

    private static void TestBuiltins()
    {
        var catalog = new RoleCatalog();

        Check(catalog.TryGet("crewmate", out RoleDefinition? crewmate) && ReferenceEquals(crewmate, Crewmate.Definition),
            "RoleCatalog contains Crewmate");
        Check(catalog.TryGet("impostor", out RoleDefinition? impostor) && ReferenceEquals(impostor, Impostor.Definition),
            "RoleCatalog contains Impostor");
        Check(crewmate is RoleBase { RoleCanSpawn: true }, "Crewmate is a spawnable normal role");
        Check(impostor is RoleBase { RoleCanSpawn: true }, "Impostor is a spawnable normal role");
        Check(!Crewmate.Definition.CanKill && !Crewmate.Definition.CanUseVent && Crewmate.Definition.HasTasks,
            "Crewmate uses crewmate defaults");
        Check(Impostor.Definition.CanKill && Impostor.Definition.CanUseVent && !Impostor.Definition.HasTasks,
            "Impostor uses impostor defaults");
    }

    private static void TestEmptyQuotasUseBuiltins()
    {
        Player[] roster = CreateRoster(5);
        var catalog = new RoleCatalog();
        var allocator = new RoleAllocator(catalog);
        var config = new AssignmentConfig(2, new Dictionary<string, RoleQuota>());

        IReadOnlyList<RoleAssignment> assignments = allocator.Assign(roster, config, seed: 42);

        Check(assignments.Count == 5, "every player gets an assignment");
        Check(assignments.Select(a => a.PlayerId).Distinct().Count() == 5, "every player id appears exactly once");
        Check(CountRole(assignments, Impostor.Definition) == 2, "remaining impostors use normal Impostor role");
        Check(CountRole(assignments, Crewmate.Definition) == 3, "remaining others use normal Crewmate role");
    }

    private static void TestCategoriesAndQuotas()
    {
        var catalog = new RoleCatalog();
        var crew = new TestCrewRole();
        var impostor = new TestImpostorRole();
        var neutral = new TestNeutralRole();
        catalog.Register(crew);
        catalog.Register(impostor);
        catalog.Register(neutral);

        Player[] roster = CreateRoster(8);
        var quotas = new Dictionary<string, RoleQuota>
        {
            [crew.Key] = new RoleQuota(2, 100),
            [impostor.Key] = new RoleQuota(1, 100),
            [neutral.Key] = new RoleQuota(2, 100),
            ["crewmate"] = new RoleQuota(1, 100),
        };

        var allocator = new RoleAllocator(catalog);
        IReadOnlyList<RoleAssignment> assignments = allocator.Assign(roster, new AssignmentConfig(2, quotas), seed: 7);

        Check(assignments.Count == 8, "all players assigned with custom quotas");
        Check(CountRole(assignments, impostor) == 1, "impostor pool quota is honored");
        Check(CountRole(assignments, Impostor.Definition) == 1, "remaining impostor gets Impostor");
        Check(CountRole(assignments, neutral) == 2, "neutral pool quota is honored");
        Check(CountRole(assignments, crew) == 2, "crewmate pool quota is honored");
        Check(CountRole(assignments, Crewmate.Definition) == 2, "remaining others get Crewmate including configured Crewmate slot");
    }

    private static void TestSpawnFlagAndZeroQuota()
    {
        var catalog = new RoleCatalog();
        var disabled = new TestDisabledRole();
        var zeroChance = new TestCrewRole("test.zero.chance");
        var zeroCount = new TestCrewRole("test.zero.count");
        catalog.Register(disabled);
        catalog.Register(zeroChance);
        catalog.Register(zeroCount);

        var quotas = new Dictionary<string, RoleQuota>
        {
            [disabled.Key] = new RoleQuota(5, 100),
            [zeroChance.Key] = new RoleQuota(5, 0),
            [zeroCount.Key] = new RoleQuota(0, 100),
        };

        Player[] roster = CreateRoster(5);
        IReadOnlyList<RoleAssignment> assignments =
            new RoleAllocator(catalog).Assign(roster, new AssignmentConfig(1, quotas), seed: 99);

        Check(CountRole(assignments, disabled) == 0, "RoleCanSpawn false role is never allocated");
        Check(CountRole(assignments, zeroChance) == 0, "Chance 0 role is never allocated");
        Check(CountRole(assignments, zeroCount) == 0, "MaxCount 0 role is never allocated");
        Check(CountRole(assignments, Impostor.Definition) == 1 && CountRole(assignments, Crewmate.Definition) == 4,
            "disabled candidates leave players on normal builtins");
    }

    private static void TestDeterministicSeed()
    {
        var catalog = new RoleCatalog();
        var crew = new TestCrewRole();
        var neutral = new TestNeutralRole();
        catalog.Register(crew);
        catalog.Register(neutral);

        Player[] roster = CreateRoster(9);
        var quotas = new Dictionary<string, RoleQuota>
        {
            [crew.Key] = new RoleQuota(2, 100),
            [neutral.Key] = new RoleQuota(2, 100),
        };
        var allocator = new RoleAllocator(catalog);
        var config = new AssignmentConfig(2, quotas);

        string[] first = Signature(allocator.Assign(roster, config, seed: 12345));
        string[] second = Signature(allocator.Assign(roster, config, seed: 12345));

        Check(first.SequenceEqual(second), "same seed produces identical assignment");
        Check(first.Length == 9 && first.Distinct().Count() == 9, "deterministic assignment covers every player once");
    }

    private static void TestValidation()
    {
        var catalog = new RoleCatalog();
        var allocator = new RoleAllocator(catalog);
        Player[] roster = CreateRoster(3);

        Throws<ArgumentOutOfRangeException>(
            () => new AssignmentConfig(-1, new Dictionary<string, RoleQuota>()),
            "negative impostor count is rejected");
        Throws<ArgumentOutOfRangeException>(
            () => new AssignmentConfig(1, new Dictionary<string, RoleQuota> { ["crewmate"] = new RoleQuota(-1, 50) }),
            "negative quota count is rejected");
        Throws<ArgumentOutOfRangeException>(
            () => new AssignmentConfig(1, new Dictionary<string, RoleQuota> { ["crewmate"] = new RoleQuota(1, 101) }),
            "chance above 100 is rejected");
        Throws<ArgumentOutOfRangeException>(
            () => allocator.Assign(roster, new AssignmentConfig(4, new Dictionary<string, RoleQuota>()), seed: 1),
            "impostor count larger than roster is rejected");
        Throws<ArgumentException>(
            () => allocator.Assign(roster, new AssignmentConfig(1, new Dictionary<string, RoleQuota> { ["missing"] = new RoleQuota(1, 100) }), seed: 1),
            "unknown role quota is rejected");
        Throws<ArgumentException>(
            () => allocator.Assign(new[] { new Player(1, true), new Player(1, false) }, new AssignmentConfig(1, new Dictionary<string, RoleQuota>()), seed: 1),
            "duplicate player id is rejected");

        var table = new RoleTable();
        table.SetRole(1, Crewmate.Definition);
        Throws<InvalidOperationException>(() => table.SetRole(1, Impostor.Definition), "RoleTable rejects duplicate role for a player");
        Check(table.Roles.Count == 1 && table.Roles[0].Definition == Crewmate.Definition, "RoleTable keeps first role");
    }

    private static void TestGameSessionIntegration()
    {
        var catalog = new RoleCatalog();
        var crew = new TestCrewRole();
        var neutral = new TestNeutralRole();
        catalog.Register(crew);
        catalog.Register(neutral);

        Player[] roster = CreateRoster(6);
        var quotas = new Dictionary<string, RoleQuota>
        {
            [crew.Key] = new RoleQuota(1, 100),
            [neutral.Key] = new RoleQuota(1, 100),
        };

        IReadOnlyList<RoleAssignment> assignments =
            new RoleAllocator(catalog).Assign(roster, new AssignmentConfig(1, quotas), seed: 2027);

        var session = GameSession.Create(1, catalog, roster);
        session.Start(assignments);

        Check(session.IsStarted, "allocated table starts a GameSession");
        foreach (RoleAssignment assignment in assignments)
        {
            RoleInstance? role = session.GetRole(assignment.PlayerId);
            Check(role is not null && role.IsActive && ReferenceEquals(role.Definition, assignment.Definition),
                $"player {assignment.PlayerId} runtime matches allocated role {assignment.Definition.Key}");
        }

        session.Dispose();
    }
}
