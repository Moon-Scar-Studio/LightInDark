using System.Collections.Generic;
using Lumen.Configuration;

namespace Lumen.Role;

public abstract class RoleBase : RoleDefinition
{
    private RoleAllocationOptions? _allocation;

    protected RoleBase(RoleMetaData metaData) : base(metaData)
    {
    }

    public virtual bool NeedMaxCount => true;
    public virtual bool NeedChance => true;
    public virtual bool RoleCanSpawn => true;
    public virtual bool CanKill => MetaData.Category == RoleCategory.Impostor;
    public virtual bool CanUseVent => MetaData.Category == RoleCategory.Impostor;
    public virtual bool CanSabotage => MetaData.Category == RoleCategory.Impostor;
    public virtual bool CanReport => true;
    public virtual bool CanCallEmergencyMeeting => true;
    public virtual bool CanBeKilled => true;
    public virtual bool HasTasks => MetaData.Category == RoleCategory.Crewmate;
    public virtual int TaskCount => HasTasks ? -1 : 0;
    public virtual bool TasksCountTowardProgress => HasTasks;

    public RoleAllocationOptions Allocation => _allocation ??= new RoleAllocationOptions(this);

    public IEnumerable<IConfiguration> AllConfigurations
    {
        get
        {
            foreach (IConfiguration item in MetaData.Configurations)
                yield return item;

            if (Allocation.MaxCount is not null)
                yield return Allocation.MaxCount;

            if (Allocation.Chance is not null)
                yield return Allocation.Chance;
        }
    }
}

public abstract class RoleBase<TRuntime> : RoleDefinition<TRuntime>
    where TRuntime : RoleInstance
{
    protected RoleBase(RoleMetaData metaData) : base(metaData)
    {
    }
}
