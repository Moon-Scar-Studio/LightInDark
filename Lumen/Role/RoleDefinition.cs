using System;

namespace Lumen.Role;

public abstract class RoleDefinition
{
    protected RoleDefinition(RoleMetaData metaData)
    {
        MetaData = metaData ?? throw new ArgumentNullException(nameof(metaData));
    }

    public RoleMetaData MetaData { get; }

    public string Key => MetaData.Key;

    internal abstract RoleInstance CreateInstance(RoleContext context);
}

public abstract class RoleDefinition<TRuntime> : RoleBase
    where TRuntime : RoleInstance
{
    protected RoleDefinition(RoleMetaData metaData) : base(metaData)
    {
    }

    protected abstract TRuntime CreateRuntime(RoleContext context);

    internal sealed override RoleInstance CreateInstance(RoleContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        TRuntime runtime = CreateRuntime(context)
            ?? throw new InvalidOperationException($"Role {Key} return a null runtime instance.");

        if (!ReferenceEquals(runtime.Player, context.Player))
            throw new InvalidOperationException($"Role {Key} created a runtime for other player.");

        return runtime;
    }
}
