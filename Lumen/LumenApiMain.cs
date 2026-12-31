global using HarmonyLib;
global using UnityEngine;
global using BepInEx;
global using BepInEx.Unity.IL2CPP;
global using BepInEx.Logging;
using Il2CppInterop.Runtime.Injection;
using Lumen.Component;

namespace Lumen;

[BepInPlugin(GUID,Name,Version)]
public class LumenApiMain : BasePlugin
{
    public const string GUID = "cn.moonscar.lumen";
    public const string Name = "LumenAPI";
    public const string Version = "1.0.0";
    public static ManualLogSource LumenBepLog = null!;
    public static Harmony harmony = new("LumenAPI.Harmony");
    public override void Load()
    {
        LumenBepLog = Log;
        LumenLog.Initialize();
        SafePatchAll();
        SafeRegisterTypeInIl2Cpp();
        LumenLog.Info($"{Name} v{Version} loaded");
    }
    static void SafePatchAll()
    {
        // 我们现在有滚木个Harmony！
    }
    static void SafeRegisterTypeInIl2Cpp()
    {
        // 同上
    }
}
