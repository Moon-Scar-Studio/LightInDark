using Epic.OnlineServices.Achievements;
using Rewired;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using LumenPlayer = Lumen.Game.Player;

namespace Lumen.Role;


public sealed class RoleContext
{
    internal RoleContext(LumenPlayer player,RoleDefinition definition,IReadOnlyList<int>? arguments = null)
    {
        Player = player ?? throw new ArgumentNullException(nameof(player));
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));

        //分配表可能被其他地方编辑，复制一份防止实例被改动。
        int[] copy = arguments is null ? Array.Empty<int>() : new int[arguments.Count];
        for (int i = 0; i < copy.Length; i++)
            copy[i] = arguments![i];

        Arguments = Array.AsReadOnly(copy);
    }
    public LumenPlayer Player;
    public RoleDefinition Definition;
    /// <summary>
    /// 分配时的附加参数。无参数时为空数组。
    /// </summary>
    public IReadOnlyList<int>? Arguments;
}

public abstract class RoleInstance
{
    bool _activated;
    bool _released;

    public LumenPlayer Player { get; }
    public RoleDefinition Definition { get; }
    public IReadOnlyList<int> Arguments { get; }
    public bool IsActive => _activated;
    protected RoleInstance(RoleContext context) 
    {
        ArgumentNullException.ThrowIfNull(context);

        Player = context.Player;
        Definition = context.Definition;
        Arguments = context.Arguments!;

    }

    internal void Activate()
    {
        if (_released)
            throw new InvalidOperationException("已释放的职业不能再次被激活。");
        if (_activated)
            throw new InvalidOperationException("该职业已经激活了。");

        _activated = true;
        OnActivated();
    }
    /// <summary>
    /// 职业激活时所做的事，这里做按钮创建，事件订阅等，必须重写。
    /// </summary>
    protected abstract void OnActivated();
    internal void Release()
    {
        if (_released) return;
        _released = true;
        if (_activated)
        {
            _activated = false;
            OnReleased();
        }
    }
    /// <summary>
    /// 当职业被释放时的收尾方法。
    /// 按钮、订阅等内容由基类清理，
    /// 一些职业私有内容需要重写他来释放。
    /// </summary>
    protected virtual void OnReleased() { }
}
