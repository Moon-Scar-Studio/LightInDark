using Il2CppSystem.Reflection.Metadata.Ecma335;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Lumen.Role;

public abstract class RoleDefinition
{
    protected RoleDefinition(RoleMetaData metaData)
    {
        MetaData = metaData ?? throw new ArgumentException(nameof(metaData));
    }
    public RoleMetaData MetaData { get; }

    public string Key => MetaData.Key;
    internal abstract RoleInstance CreateInstance(RoleContext context);


}
/// <summary>
/// 职业所继承的基类。
/// </summary>
/// <typeparam name="T">该职业的运行实例类型</typeparam>
public abstract class RoleDefinition<T>:RoleDefinition where T : RoleInstance
{
    protected RoleDefinition(RoleMetaData metaData) : base(metaData) { }

    protected abstract T CreateRuntime(RoleContext context);
    internal sealed override RoleInstance CreateInstance(RoleContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        T runtime = CreateRuntime(context) ?? throw new InvalidOperationException(
            $"Role {Key} return a null runtime instance.");

        if (!ReferenceEquals(runtime.Player, context.Player))
            throw new InvalidOperationException(
                $"Role {Key} created a runtime for other player.");
        return runtime;
    }

}
