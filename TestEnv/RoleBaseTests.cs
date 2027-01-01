using System;
using Lumen.Role;
using Color = Lumen.Compat.Color;

namespace TestEnv;

/// <summary>只验证 RoleBase 默认值和虚属性覆盖，不进入正式职业目录。</summary>
internal static class RoleBaseTests
{
    private class TestRoleBase : RoleBase<TestRoleBase.Runtime>
    {
        protected TestRoleBase(RoleCategory category, RoleTeam team)
            : base(new RoleMetaData(
                "test." + category.ToString().ToLowerInvariant(),
                new Color(100, 150, 200),
                category,
                team))
        {
        }

        protected override Runtime CreateRuntime(RoleContext context) => new(context);

        public sealed class Runtime : RoleInstance
        {
            public Runtime(RoleContext context) : base(context) { }
            protected override void OnActivated() { }
        }
    }

    private sealed class CrewRole : TestRoleBase
    {
        public CrewRole() : base(RoleCategory.Crewmate, LightRoleTeams.Crewmate) { }
    }

    private sealed class ImpostorRole : TestRoleBase
    {
        public ImpostorRole() : base(RoleCategory.Impostor, LightRoleTeams.Impostor) { }
    }

    private sealed class NeutralRole : TestRoleBase
    {
        public NeutralRole() : base(RoleCategory.Neutral, new RoleTeam("neutral")) { }
    }

    private sealed class OverrideRole : TestRoleBase
    {
        public OverrideRole() : base(RoleCategory.Crewmate, LightRoleTeams.Crewmate) { }

        public override bool NeedMaxCount => false;
        public override bool NeedChance => false;
        public override bool RoleCanSpawn => false;
        public override bool CanKill => true;
        public override bool CanUseVent => true;
        public override bool CanSabotage => true;
        public override bool CanReport => false;
        public override bool CanCallEmergencyMeeting => false;
        public override bool CanBeKilled => false;
        public override bool HasTasks => false;
        public override int TaskCount => 4;
        public override bool TasksCountTowardProgress => true;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("RoleBase 测试失败: " + message);
        Console.WriteLine("[PASS] " + message);
    }

    public static void Run()
    {
        var crew = new CrewRole();
        Check(!crew.CanKill && !crew.CanUseVent && !crew.CanSabotage, "船员池默认不能击杀、钻管道、破坏");
        Check(crew.CanReport && crew.CanCallEmergencyMeeting && crew.CanBeKilled, "船员池默认可以报告、呼叫紧急会议、被击杀");
        Check(crew.HasTasks && crew.TaskCount == -1 && crew.TasksCountTowardProgress, "船员池默认有任务、沿用普通任务数量、计入进度");
        Check(crew.NeedMaxCount && crew.NeedChance && crew.RoleCanSpawn, "职业默认需要数量、概率并可生成");

        var impostor = new ImpostorRole();
        Check(impostor.CanKill && impostor.CanUseVent && impostor.CanSabotage, "内鬼池默认可以击杀、钻管道、破坏");
        Check(!impostor.HasTasks && impostor.TaskCount == 0 && !impostor.TasksCountTowardProgress, "内鬼池默认没有任务且不计入任务进度");
        Check(impostor.CanReport && impostor.CanCallEmergencyMeeting && impostor.CanBeKilled, "内鬼池其他基础权限默认允许");

        var neutral = new NeutralRole();
        Check(!neutral.CanKill && !neutral.CanUseVent && !neutral.CanSabotage, "中立池默认不能击杀、钻管道、破坏");
        Check(!neutral.HasTasks && neutral.TaskCount == 0 && !neutral.TasksCountTowardProgress, "中立池默认没有任务且不计入任务进度");
        Check(neutral.CanReport && neutral.CanCallEmergencyMeeting && neutral.CanBeKilled, "中立池其他基础权限默认允许");

        var custom = new OverrideRole();
        Check(!custom.NeedMaxCount && !custom.NeedChance && !custom.RoleCanSpawn, "分配相关属性可以被职业覆盖");
        Check(custom.CanKill && custom.CanUseVent && custom.CanSabotage, "战斗与移动权限可以被职业覆盖");
        Check(!custom.CanReport && !custom.CanCallEmergencyMeeting && !custom.CanBeKilled, "其他基础权限可以被职业覆盖");
        Check(!custom.HasTasks && custom.TaskCount == 4 && custom.TasksCountTowardProgress, "任务相关属性可以分别覆盖");

        Console.WriteLine("[PASS] RoleBase 默认值测试全部通过");
    }
}
