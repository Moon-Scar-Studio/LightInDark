using Color = Lumen.Compat.Color;

namespace Lumen.Role;

public sealed class Crewmate : RoleBase<Crewmate.Instance>
{
    public static readonly Crewmate Definition = new();

    private Crewmate() : base(new RoleMetaData(
        "crewmate",
        new Color(0, 150, 255),
        RoleCategory.Crewmate,
        LightRoleTeams.Crewmate))
    {
    }

    protected override Instance CreateRuntime(RoleContext context) => new(context);

    public sealed class Instance : RoleInstance
    {
        public Instance(RoleContext context) : base(context)
        {
        }

        protected override void OnActivated()
        {
        }
    }
}
