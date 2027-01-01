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