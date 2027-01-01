using Lumen.Component;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Lumen;

// 抄袭了NOS。
public interface ILifespan
{
    bool IsDeadObject { get; }
    bool IsAliveObject { get => !IsDeadObject; }
}
public interface IReleaseable { void  Release(); }

public class SimpleLifespan : ILifespan, IReleaseable
{
    bool isDead = false;
    public bool IsDeadObject => isDead;
    public void Release()
    {
        if (isDead) return;
        isDead = true;
        OnReleased();
    }
    virtual protected void OnReleased() { }
}

public sealed class LifetimeScope : SimpleLifespan
{
    readonly List<IReleaseable> _childs = new();
    public T Track<T>(T child) where T : IReleaseable
    {
        ArgumentNullException.ThrowIfNull(child);

        if (IsDeadObject)
        {
            child.Release();
            throw new ObjectDisposedException(nameof(LifetimeScope),"不能向已释放的生命周期内登记新对象。");
        }

        if (child is ILifespan lifespan && lifespan.IsDeadObject) return child;

        _childs.Add(child);
        return child;
    }
    private sealed class CleanupAction : IReleaseable
    {
        private Action? _cleanup;

        public CleanupAction(Action cleanup)
        {
            _cleanup = cleanup;
        }

        public void Release()
        { 
            Action? cleanup = _cleanup;
            _cleanup = null;
            cleanup?.Invoke();
        }
    }
    public IReleaseable TrackCleanup(Action cleanup)
    {
        ArgumentNullException.ThrowIfNull(cleanup);
        return Track(new CleanupAction(cleanup));
    }
    protected override void OnReleased()
    {
        for (int i = _childs.Count - 1; i >= 0; i--)
        {
            try
            {
                _childs[i].Release();
            }
            catch (Exception ex)
            {
                LumenLog.Error("释放生命周期子对象时出错", ex);
            }
        }

        _childs.Clear();
    }

}