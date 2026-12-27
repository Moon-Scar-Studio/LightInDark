using LightInDark.Configuration;
using LightInDark.Game;
using LightInDark.Roles;

namespace Light.Roles.Neutrals;

public class Jester : RoleTemplate
{
    public const string Code = "Jester";

    public static readonly Jester MyRole = new();

    public override string CodeName => Code;
    public override LightInDark.Color Color => LightInDark.Color.Magenta;
    public override RoleCategory RoleCategory => RoleCategory.Neutral;
    public override NeutralType NeutralType => NeutralType.Benign;
    public override NeutralWinCondition NeutralVictory => NeutralWinCondition.Manual;
    public override string TeamCode => Code;
    public override bool CanKill => false;
    public override bool CanBeAssigned => true;
    public override AllocationParameters Allocation => new() { MaxCount = 1, Chance = 30 };
    public override string From => null;

    static readonly RoleBoolConfig CanUseVentsCfg = RoleConfig.Bool("canVent", false);

    public override bool CanUseVents => CanUseVentsCfg.Value;
    public override RoleConfigBase[] RoleConfiguration => [CanUseVentsCfg];

    public override RuntimeRoleTemplate CreateRuntime(PlayerControl owner)
        => new RuntimeInstance(owner, this);

    public class RuntimeInstance : RuntimeRoleTemplate
    {
        public RuntimeInstance(PlayerControl owner, RoleTemplate template) : base(owner, template) { }

        public override bool CheckWin() => false;
    }
}
