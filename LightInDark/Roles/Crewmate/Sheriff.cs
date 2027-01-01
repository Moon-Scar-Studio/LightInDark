using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Lumen.Role;
using Color = Lumen.Compat.Color;

namespace LightInDark.Roles.Crewmate;

public class Sheriff : RoleDefinition<Sheriff.Instance>
{
    Sheriff():base(new RoleMetaData(
        "sheriff",new(240, 180, 80),RoleCategory.Crewmate,LightRoleTeams.Crewmate
        ))
    {

    }
    protected override Instance CreateRuntime(RoleContext context) => new(context);
    public static readonly Sheriff Definition = new();

    public class Instance : RoleInstance
    {
        public Instance(RoleContext context) : base(context) { } 

        protected override void OnActivated()
        {
            
        }
    }
}
