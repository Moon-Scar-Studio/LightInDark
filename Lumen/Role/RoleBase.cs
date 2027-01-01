namespace Lumen.Role;

public abstract class RoleBase : RoleDefinition
{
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
}

public abstract class RoleBase<TRuntime> : RoleDefinition<TRuntime>
    where TRuntime : RoleInstance
{
    protected RoleBase(RoleMetaData metaData) : base(metaData)
    {
    }
}
