using Color = Lumen.Compat.Color;

namespace Lumen.Role;

public sealed class Impostor : RoleBase<Impostor.Instance>
{
    public static readonly Impostor Definition = new();

    private Impostor() : base(new RoleMetaData(
        "impostor",
        new Color(255, 50, 50),
        RoleCategory.Impostor,
        LightRoleTeams.Impostor))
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
