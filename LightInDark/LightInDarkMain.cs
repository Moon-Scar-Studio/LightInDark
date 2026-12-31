using System;
using UnityEngine;
using HarmonyLib;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Lumen;
using Lumen.Component;

namespace LightInDark;


[BepInPlugin(GUID, Name, Version)]
[BepInDependency(LumenApiMain.GUID)]
public class LightInDarkMain:BasePlugin
{
    public const string GUID = "cn.moonscar.lightindark";
    public const string Name = "LightInDark";
    public const string Version = "1.0.0";
    public const string RichVersion = $"v{Version}";
    public static Harmony harmony = new("LightInDark.Harmony");
    
    public override void Load()
    {
        LightLog.Initialize();
        LightLog.Info($"{Name} v{Version} loaded");
    }
}
