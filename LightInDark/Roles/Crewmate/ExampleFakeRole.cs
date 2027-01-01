using Lumen;
using Lumen.Compat;
using Lumen.Configuration;
using Lumen.Events;
using Lumen.Role;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using static LightInDark.Roles.Crewmate.Sheriff;
using LumenPlayer = Lumen.Game.Player;

namespace LightInDark.Roles.Crewmate;

public class ExampleFakeRole : RoleBase<ExampleFakeRole.Instance>  // 该基类包装了更多内容。
// 和Nebula的RoleTemplate比较像。
{

    ExampleFakeRole():base(new RoleMetaData(
        "ExampleFakeRole",Color.Green,RoleCategory.Crewmate,LightRoleTeams.Crewmate
        ,new List<IConfiguration> { MaxUses } 

        ))
    {

    }

    public static readonly ExampleFakeRole MyRole = new();

    static readonly IntConfiguration MaxUses = new("maxuses",(1,10,1),5);
    // 参数分析：
    // 1. Key，翻译键。会拼成options.role.{RoleKey}.{传入的参数}
    // 2.(min,max,步长) int里步长默认1。
    // 3.默认值
    static readonly FloatConfiguration CoolDown = new("cooldown",(5,60,2.5f),20);
    // fc的步长必选。

    // 注意，这里不定义职业最大数量和职业生成概率，那是每个职业都有的。
    // 但是防止有些职业就是不想要，那么可以设置不要。
    public override bool NeedMaxCount => false;
    public override bool NeedChance => false;

    // 当然，设置这两项时，该职业必须不可被生成。
    public override bool RoleCanSpawn => false;
    // 可能这些命名不咋规范，你可以改一下。

    protected override Instance CreateRuntime(RoleContext context) => new Instance(context);


    // 演示技能：自杀
    public class Instance : RoleInstance
    {
        public Instance(RoleContext context) : base(context)
        {
        }
        AblityButton suicideBtn;
        Image suicideImage;
        int leftUses;
        protected override void OnActivated()
        {
            if (!AmOwner) return;
            leftUses = MaxUses.GetValue(); // 存一下
            suicideImage = new(); // 这里应该用一个加载res的方法，我不想编了
            // 这里创建按钮即可
            suicideBtn = new(
                this,
                MyPlayer,
                "suicide",
                CoolDown.GetValue(),
                () => leftUses > 0, // 不用判断冷却，Lumen会干。
                () => MyPlayer.Alive, // 活着就能用
                suicideImage
                );
            suicideBtn.ShowButtonIcon(leftUses.ToString());
            suicideBtn.OnClick += btn =>
            {
                // 直接写逻辑
                PlayerControl.LocalPlayer.RpcMurderPlayer(PlayerControl.LocalPlayer,true);
                // 虽然这里死了，但按正常逻辑，我们需要用持有的lambda参数btn启动冷却，并且做收尾工作
                leftUses--;
                btn.UpdateButtonIcon(leftUses.ToString());
                // 最后开始冷却
                btn.StartCooldown();
            };
        }
        // 假设职业能力：有人死亡时屏幕闪光
        // 这里不需要订阅，直接写带参数的方法
        [LocalOnly] // 直接等价于方法第一句写if(!AmOwner) return;
        void OnPlayerDie(PlayerDieEvent ev)
        {
            // 调用一个屏幕闪光的util方法
        }
        // 当然，事件订阅也还在，但是这种简化写法可以方便所有使用的开发者。
        // 他的Lifespan自动跟随this，这个职业实例。
        // 手动订阅可以管lifespan，比如用CurrenGame，这样职业换了、角色死了事件也还在。
        // 但是大部分情况下本来也就是直接传this。
        // 所以，不需要写那么多样板代码。
    }
}
// 真正出来不长这样，我就防止一大片报错写个壳子
public class AblityButton
{
    public AblityButton(
        ILifespan lifespan,
        LumenPlayer player,
        string key, // 拼成 button.label.{key}
        float coolDown,
        Func<bool> availability,
        Func<bool> visibility,
        Image buttonImage,
        bool isLeftButton = false
        )
    {

    }
    public event Action<AblityButton> OnClick;
    public void StartCooldown(float customCooldown = -1f)
    {
        // 记录构造函数里传的cd然后开始冷却。
        // 如果customCooldown大于等于0那么直接用传来的参数。
    }
    public void ShowButtonIcon(string c) { }
    public void UpdateButtonIcon(string c) { }
}
public class IntConfiguration:IConfiguration
{
    public IntConfiguration(string key,(int min,int max,int step) range,int defaultValue)
    {
        
    }
    public IntConfiguration(string key, (int min, int max) range, int defaultValue)
    {
        // 没传step，默认给赋值了1，剩余逻辑都一样
    }
    public int GetValue() {  return 0; }

}
public class FloatConfiguration : IConfiguration
{
    public FloatConfiguration(
        string key,
        (float min,float max,float step) range,
        int defauleValue
        )
    {

    }
    public float GetValue()
    {
        return 0;
    }
}
enum FloatDecorate
{
    None,
    Second // xxxs
        // 后续还有x等内容。
}
public class Image { }
