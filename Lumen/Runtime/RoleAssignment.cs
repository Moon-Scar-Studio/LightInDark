
using Lumen.Role;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Lumen.Runtime;

public readonly record struct RoleAssignment(byte PlayerId,RoleDefinition Definition,IReadOnlyList<int>? Arguments=null);
