global using HarmonyLib;
global using UnityEngine;
global using BepInEx;
global using BepInEx.Unity.IL2CPP;
global using BepInEx.Logging;

namespace Lumen;

[BepInPlugin(GUID,Name,Version)]
public class LumenApiMain : BasePlugin
{
    public const string GUID = "cn.moonscar.lumen";
    public const string Name = "LumenAPI";
    public const string Version = "1.0.0";
    public static ManualLogSource LumenBepLog = null!;
    public override void Load()
    {
        LumenBepLog = Log;
        LumenBepLog.LogInfo($"{Name} v{Version} loaded");
    }
}