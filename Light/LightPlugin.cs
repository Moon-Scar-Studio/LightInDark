global using HarmonyLib;
global using Light.Utilities;
global using System.Collections;
global using UnityEngine;
global using LightPlayer = LightInDark.Game.Player;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Light.ChatCommands;
using Light.Config;
using Light.News;
using Light.Patches;
using Light.Roles.Crewmates;
using Light.Roles.Impostors;
using LightInDark.Core;
using LightInDark.Events;
using LightInDark.Language;
using LightInDark.Roles;
using LightInDark.RPCs;
using LightInDark.Utilities;
using System;
using System.Text.Json;
using UnityEngine.SceneManagement;


namespace Light;

[BepInPlugin(Id, Name, Version)]
[BepInProcess("Among Us.exe")]
[BepInDependency("cn.moonscar.lightapi",BepInDependency.DependencyFlags.HardDependency)]
[BepInIncompatibility("jp.dreamingpig.amongus.nebula.loader")]
[BepInIncompatibility("com.qin-qwq.townofnextedited")]
[BepInIncompatibility("jp.ykundesu.supernewroles")]
[BepInIncompatibility("com.ten.betteramongus")]
[BepInIncompatibility("com.gurge44.endlesshostroles")]
[BepInIncompatibility("com.emptybottle.townofhost")]
[BepInIncompatibility("cn.havenglow.finalsuspect")]
public partial class LightPlugin : BasePlugin
{
    public const string Id = "cn.moonscar.lid";
    public const string Name = "LightInTheDark";
    public const string Version = "0.0.1-alpha.2";

    public const string VisualVersion = "v0.0.1-alpha.2";

    public const string RichVersion = "<color=#4FD1C5>ver</color> <color=#38B2AC>0.0.1-alpha.2</color>";
    public static string AUVersion;
#if ANDROID
    public static string CursurDataPath = string.Empty;
#else
    public static string CursurDataPath = Application.persistentDataPath;
#endif
    public static MainColor.ModColorData ColorData;
    public static LightSettings.LightSettingsData LightSettingsData;
    public Harmony Harmony { get; } = new(Id);
    public static string LightUserDataPath => Path.Combine(Application.persistentDataPath, "LightInDark");

    /// <summary>Android 上 BepInEx.Paths.GameRootPath 指向只读的 lib 目录，数据一律放可写目录。</summary>
    public static string DataRoot
    {
        get
        {
#if ANDROID
            try { return Path.Combine(Application.persistentDataPath, "Light_Data"); } catch { }
#endif
            return Path.Combine(BepInEx.Paths.GameRootPath, "Light_Data");
        }
    }
    public const string ModGuid = "1c3cba75-359d-4504-a4dc-b0916e3f3010"; // GUID，这辈子不能改。
    internal static ManualLogSource StaticLog { get; private set; } = null!;

    public override void Load()
    {
            try { System.IO.File.WriteAllText("/data/user/0/com.moonscar.auloader.debug/files/lid_enter.txt", DateTime.Now.ToString()); } catch { }
        try
        {
            Step("Load enter");
            StaticLog = Log; // BepInEx日志
#if !DEBUG
            
                ConsoleManager.DetachConsole();

#else
            ConsoleManager.CreateConsole();
            if (LightUtils.IsAprilDay()) ConsoleManager.SetConsoleColor(ConsoleColor.Red);
#endif
            try
            {
                RoleTemplate.RoleImageLoader = path => ResourceHelper.LoadSprite(path, RoleTemplate.RoleImagePPU);
            }
            catch { }

            try
            {
                LightLogger.BepInExInfo = m => Log.LogInfo(m);
                LightLogger.BepInExWarning = m => Log.LogWarning(m);
                LightLogger.BepInExError = m => Log.LogError(m);
            }
            catch { }
            try { FirstChanceExceptionLogger.Initialize(); } catch { }
            try { Diagnostics.ExceptionStackLogger.Hook(); } catch { }
            Step("after exception hook");

            Step("before settings load");
            LightSettingsData = LightSettings.LoadSettingData();
            Step("after settings load");
            Log.LogInfo("[LID] step: settings loaded");

            Log.LogInfo("[LID] step: before PatchAll");
            PatchAllInstrumented(Harmony); // 鸿蒙
            //Harmony.PatchAll();
            Log.LogInfo("[LID] step: after PatchAll");

            Step("before version");
            // CurrentModRegistration.ModRegistrationGuidString = ModGuid;   // [禁用-MCI]
            Log.LogInfo($"[LID] step: before version: {CurrentModRegistration.ModRegistrationGuidString} / {CurrentModRegistration.TryGetModRegistrationGuid(out _)} / {Constants.GetBroadcastVersion()}");
            Step("version info ok");
            if (!VersionMaker.MakeVersion())
                Log.LogError($"VM json 加载失败。具体异常请查看Light.log。"); // 这将是重大问题。写版本号。
            Step("after version");
            Log.LogInfo("[LID] step: after version");
            LoadCommand(Harmony); // 加载指令。
            Step("after LoadCommand");
            try { LightOptionsRegistry.Register(); } // 注册设置Tab块。
            catch (Exception ex) { LightLogger.LogError("[LightPlugin.Load] 设置页签注册失败（Android 继续）", ex); }
            Step("after LightOptionsRegistry");
            RegisterAllConfigHead();        // 注册配置块
            Step("after RegisterAllConfigHead");
            EventSystem.RegisterAssembly(typeof(LightPlugin).Assembly); // 注册事件
            Step("after EventSystem");
            ExtractLanguageFiles(); // 解压语言文件
            Step("after ExtractLanguageFiles");
            Language.Load(); // 加载语言文件
            Step("after Language.Load");
            LightInDark.UI.Ability.HudLayoutSettings.IsModalOpen = () => Light.UI.UiModalGuard.AnyOpen;
            LidRpcRegistry.ScanAndPatch(Harmony);
            LidRpcRegistry.ScanAndPatch(Harmony, typeof(LightPlugin).Assembly);
            Step("after LidRpcRegistry");
            ColorData = MainColor.LoadChatColor(); // 存颜色
            Step("after MainColor");
            PaletteColorOverride.Apply(); // 我也不知道。
            Step("after PaletteColorOverride");
            Log.LogInfo("[LID] step: before LoadRole");
            LoadRole(); // 加载职业
            Log.LogInfo("[LID] step: after LoadRole");

            try { Cosmic.CosmicAddonLoader.Load(); }
            catch (Exception ex) { LightLogger.LogWarning($"[Load] 装扮插件加载失败：{ex.Message}"); }
            Step("before RoleConfigRegistrar");
#if ANDROID
            LightLogger.LogWarning("[Load] Android：跳过职业/分配配置块注册");
#else
            RoleConfigRegistrar.Register();   // 职业配置块 + 职业专属项
            Step("after RoleConfigRegistrar");
            Step("before GameModeConfigRegistrar");
            GameModeConfigRegistrar.Register();
            Step("after GameModeConfigRegistrar");
            Step("before AssignmentConfigRegistrar");
            AssignmentConfigRegistrar.Register();   // 分配设置（船员/内鬼/中立上限，审查 B7）
            Step("after AssignmentConfigRegistrar");
#endif

            try
            {
                Step("before ModifierRegistry");
                Modifiers.ModifierRegistry.Initialize();
                ModifierConfigRegistrar.Register();
                Step("after ModifierRegistry");
            }
            catch (Exception ex) { LightLogger.LogError("[Load] 修饰器系统初始化失败", ex); }

            Step("before RoleHealthCheck");
            Roles.Assignment.RoleHealthCheck.Run();
            Step("after RoleHealthCheck");

            Step("before PresetStore");
            try { LightInDark.Configuration.PresetStore.Initialize(); }
            catch (Exception ex) { LightLogger.LogError("[LightPlugin] PresetStore 初始化失败", ex); }

            Step("before Dispatcher.Initialize");
            Dispatcher.Initialize(); // 牛逼工具。
            Step("after Dispatcher.Initialize");
#if !DEBUG
            LightLogger.ClearLog();
#endif
            RpcDefinitions.OnFreeChatStateChanged += show => ShowChatPatch.NeedShowFreeChat = show; // 不知道喵呜写的。
            Log.LogInfo("[LID] step: before cursor");
            AddCursorComponent(); // 鼠标。
            Step("before RegisterShowModStamp");
            RegisterShowModStampOnMainMenu(); // MOD STAMPPPPPPPPPPPPPPPPPPPPPPPPPPPPPP
            Step("after RegisterShowModStamp");

            Step("before LightTicker");
            try { LightTicker.Ensure(); } catch { }
            Step("after LightTicker");

            Step("before PrepareBass");
#if ANDROID
            LightLogger.LogWarning("[Load] Android：跳过 BASS 音频初始化（先保证可玩）");
#else
            try { Audio.NativeLibraryLoader.PrepareBass(); } catch { }
            Step("after PrepareBass");

            Step("before BassMusicPlayer.Ensure");
            try { Audio.BassMusicPlayer.Ensure(); } catch { }
            Step("after BassMusicPlayer.Ensure");
#endif
            ChatHistoryLogUtils.Init();

            Step("before HandshakeManager.Initialize");
            Handshake.HandshakeManager.Initialize();
            Step("after HandshakeManager.Initialize");

            Log.LogInfo("[LID] step: before news");
#if ANDROID
            LightLogger.LogWarning("[Load] Android：跳过新闻与音乐播放器初始化（先保证可玩）");
#else
            NewsManager.LoadNews();
            InitializeMusicPlayer();
#endif
            Log.LogInfo($"模组 {Name} v{Version} 已加载！");
        }
        catch (Exception ex)
        {
            LightLogger.LogError("[LightPlugin.Load]", ex);
        }
    }
    private static void RegisterAllConfigHead()
    {
        DebugConfig.Register();
    }

    /// <summary>
    /// 音乐播放器
    /// </summary>
    private static void InitializeMusicPlayer()
    {
        try
        {
            UI.MusicPlayer.MusicPlayer.EnsureInitialized();

            var host = UI.MusicPlayer.MusicPlayer.Instance;
            UI.MusicPlayer.MusicPlayerWindow.TryCreate(host != null ? host.transform : null);

            StaticLog.LogInfo("[LightPlugin] 音乐播放器已就绪（按 F3 开关）");
        }
        catch (Exception ex)
        {
            LightLogger.LogError("[LightPlugin.InitializeMusicPlayer]", ex);
        }
    }
    private static void RegisterShowModStampOnMainMenu()
    {
        try
        {
            SceneManager.add_sceneLoaded((Action<Scene, LoadSceneMode>)((scene, mode) =>
            {
                try
                {
                    if (scene.name == "MainMenu")
                        ModManager.Instance.ShowModStamp();
                }
                catch (Exception ex)
                {
                    LightLogger.LogError("[LightPlugin.ShowModStampOnMainMenu]", ex);
                }
            }));
        }
        catch (Exception ex)
        {
            LightLogger.LogError("[LightPlugin.RegisterShowModStampOnMainMenu]", ex);
        }
    }

    private static void AddCursorComponent()
    {
        try
        {
            Light.Config.Cursor.Initialize();
        }
        catch (Exception ex)
        {
            LightLogger.LogError("[LightPlugin.AddCursorComponent]", ex);
        }
    }

    private static void ExtractLanguageFiles()
    {
        try
        {
            string folder =
#if ANDROID
                Path.Combine(DataRoot, "Language");
#else
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Language");
#endif
            Directory.CreateDirectory(folder);
            var asm = typeof(LightPlugin).Assembly;
            foreach (var res in new[] { "Light.Resources.Language.SChinese.json", "Light.Resources.Language.English.json" })
            {
                string fileName = res.Substring(res.LastIndexOf('.', res.LastIndexOf('.') - 1) + 1);
                string path = Path.Combine(folder, fileName);

                Dictionary<string, string> embedded;
                using (var stream = asm.GetManifestResourceStream(res))
                {
                    if (stream == null) continue;
                    using var reader = new StreamReader(stream);

                    embedded = JsonSerializer.Deserialize<Dictionary<string, string>>(reader.ReadToEnd());
                }
                if (embedded == null || embedded.Count == 0) continue;

                if (!File.Exists(path))
                {
                    File.WriteAllText(path, JsonSerializer.Serialize(embedded, new JsonSerializerOptions { WriteIndented = true }), System.Text.Encoding.UTF8);
                    continue;
                }

                // 已存在：合并缺失词条
                var disk = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path, System.Text.Encoding.UTF8));
                if (disk == null) { disk = new Dictionary<string, string>(); }
                int added = 0;
                foreach (var kv in embedded)
                {
                    if (!disk.ContainsKey(kv.Key)) { disk[kv.Key] = kv.Value; added++; }
                }
                if (added > 0)
                {
                    File.WriteAllText(path, JsonSerializer.Serialize(disk, new JsonSerializerOptions { WriteIndented = true }), System.Text.Encoding.UTF8);
                    StaticLog.LogInfo($"语言文件 {fileName} 合并了 {added} 条新词条");
                }
            }
        }
        catch (Exception ex)
        {
            StaticLog.LogWarning($"解压语言文件失败：{ex.Message}");
        }
    }



    /// <summary>Android：确保当前托管线程已 attach 到 il2cpp domain（后台线程调 Unity API 前必须）。</summary>
    public static void EnsureIl2CppThread()
    {
#if ANDROID
        try
        {
            Il2CppInterop.Runtime.IL2CPP.il2cpp_thread_attach(Il2CppInterop.Runtime.IL2CPP.il2cpp_domain_get());
        }
        catch (Exception ex)
        {
            try { LightLogger.LogWarning("[LightPlugin] EnsureIl2CppThread failed: " + ex.Message); } catch { }
        }
#endif
    }
    /// <summary>Android 调试：把步骤同时写到文件，避免 logcat 丢失。</summary>
    public static void Step(string name)
    {
#if ANDROID
        try { System.IO.File.AppendAllText("/data/user/0/com.moonscar.augame/files/lid_steps.txt", DateTime.Now.ToString("HH:mm:ss.fff") + "  " + name + "\n"); } catch { }
#endif
        try { StaticLog?.LogInfo("[LID] step: " + name); } catch { }
    }

    /// <summary>Android 调试：逐个 patch 打日志；UI 类补丁排到最后，避免补丁期间就有后台 worker 跑起来。</summary>
    private static void PatchAllInstrumented(Harmony harmony)
    {
        var asm = typeof(LightPlugin).Assembly;
        int n = 0, failed = 0;

        Type[] allTypes;
        try
        {
            allTypes = asm.GetTypes();
        }
        catch (System.Reflection.ReflectionTypeLoadException ex)
        {
            var loaded = new List<Type>();
            foreach (var t in ex.Types) if (t != null) loaded.Add(t);
            allTypes = loaded.ToArray();
            LightLogger.LogWarning($"[PatchAll] 部分类型加载失败，已跳过 {ex.Types.Length - allTypes.Length} 个：{ex.Message}");
        }

        var types = new List<Type>();
        foreach (var type in allTypes)
        {
            bool isPatch = type.GetCustomAttributes(typeof(HarmonyPatch), true).Length > 0;
            if (!isPatch)
            {
                foreach (var m in type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly))
                {
                    if (m.GetCustomAttributes(typeof(HarmonyPatch), true).Length > 0) { isPatch = true; break; }
                }
            }
            if (isPatch) types.Add(type);
        }
        types.Sort((a, b) => PatchOrder(a.FullName).CompareTo(PatchOrder(b.FullName)));

        var skip = ReadSkipList();

        foreach (var type in types)
        {
            try
            {
                string name = type.FullName ?? "";
#if ANDROID
                // Android：HarmonyFinalizer 在 il2cpp 上会 abort（Il2CppDetourMethodPatcher 不支持），整个类跳过
                bool hasFinalizer = false;
                foreach (var m in type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly))
                {
                    if (m.GetCustomAttributes(typeof(HarmonyFinalizer), true).Length > 0) { hasFinalizer = true; break; }
                }
                if (hasFinalizer)
                {
                    Step("patch SKIP(finalizer): " + name);
                    continue;
                }
#endif
#if ANDROID
                // Android：HudManager.Update 上的补丁在 HUD 未就绪时会每帧抛 NRE，最终在 detour 里 SIGILL；先全部跳过。
                string[] androidHudSkip = { "HudUpdateTrap", "BuffPatches", "FlashPatches", "ForceEndGamePatch", "HelpKeyPatch", "ExileDiag", "NeutralWinGatePatch", "HudManager_SetHudActive" };
                bool hudSkip = false;
                foreach (var s0 in androidHudSkip) { if (name.Contains(s0)) { hudSkip = true; break; } }
                if (hudSkip)
                {
                    Step("patch SKIP(hud): " + name);
                    continue;
                }
#endif
                if (skip.Exists(s => name.Contains(s)))
                {
                    Step("patch SKIP: " + name);
                    continue;
                }
                Step("patch: " + name);
                harmony.CreateClassProcessor(type).Patch();
                Step("patched: " + name);
                n++;
            }
            catch (Exception ex)
            {
                failed++;
                LightLogger.LogError("[PatchAll] 失败 " + type.FullName + " -> " + ex.Message);
            }
        }
        Step("PatchAll done ok=" + n + " failed=" + failed);
    }

    /// <summary>0 = 先打（纯逻辑），1 = 后打（UI/贴图，会启动后台 worker）。</summary>
    private static int PatchOrder(string? name)
    {
        if (string.IsNullOrEmpty(name)) return 0;
        string[] uiHints = { "MainMenu", "Button", "Sprite", "Background", "Hud", "Cosmic", "Palette", "Chat", "Skin", "Hat", "Visor" };
        foreach (var hint in uiHints)
            if (name.Contains(hint)) return 1;
        return 0;
    }

    /// <summary>files/skip_patches.txt 每行一个子串，匹配到的 patch 类跳过（Android 排查用）。</summary>
    private static List<string> ReadSkipList()
    {
        var result = new List<string>();
        try
        {
            string path = "/data/user/0/com.moonscar.augame/files/skip_patches.txt";
            if (File.Exists(path))
                foreach (var line in File.ReadAllLines(path))
                    if (!string.IsNullOrWhiteSpace(line)) result.Add(line.Trim());
        }
        catch { }
        return result;
    }
    private static void LoadCommand(Harmony harmony)
    {
        try
        {
            Step("LoadCommand: harmony ok");
            var orig = AccessTools.Method(typeof(ChatController), "SendChat");
            Step("LoadCommand: method=" + (orig != null));
            if (orig == null) return;
            var prefixMethod = AccessTools.Method(typeof(PatchManager), nameof(PatchManager.OnSendChat));
            Step("LoadCommand: prefix=" + (prefixMethod != null));
            if (prefixMethod == null) return;
            harmony.Patch(orig, new HarmonyMethod(prefixMethod));
            Step("LoadCommand: patched");
        }
        catch (Exception ex)
        {
            LightLogger.LogError("[LightPlugin.LoadCommand]", ex);
        }
    }
    private void LoadRole()
    {
        try
        {
            RoleRegistry.RegisterAssembly(typeof(LightPlugin).Assembly);
        }
        catch (Exception ex)
        {
            LightLogger.LogError("[LightPlugin.LoadRole]", ex);
        }
    }
    public static class FirstChanceExceptionLogger
    {
        static bool _init = false;
        static readonly object _lock = new();

        /// <summary>Android 上没有 D:\log，写到应用私有目录。</summary>
        static string ResolveDir()
        {
            try
            {
                const string androidRoot = "/data/user/0/com.moonscar.augame";
                if (Directory.Exists(androidRoot))
                    return Path.Combine(androidRoot, "files", "lid_exc");
            }
            catch { }
            return @"D:\log";
        }

        public static void Initialize()
        {
            if (_init) return;
            lock (_lock)
            {
                if (_init) return;
                AppDomain.CurrentDomain.FirstChanceException += (sender, e) =>
                {
                    try
                    {
                        string dir = ResolveDir();
                        if(!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                        string name = $"FIRST_CHANCE{DateTime.Now:yyyyMMdd_HHmmss_fff}.txt";
                        string pathF = Path.Combine(dir, name);
                        File.WriteAllText(pathF,e.Exception.ToString());
                    }
                    catch(Exception ex)
                    {
                        LightLogger.LogError($"FirstChance捕获失败",ex);
                    }
                };
                AppDomain.CurrentDomain.UnhandledException += (sender, e) =>
                {
                    try
                    {
                        string dir = ResolveDir();
                        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                        string name = $"UNHANDLED{DateTime.Now:yyyyMMdd_HHmmss_fff}.txt";
                        File.WriteAllText(Path.Combine(dir, name), e.ExceptionObject?.ToString() ?? "(null)");
                    }
                    catch { }
                };
                _init = true;
            }
        }
    }
}

/// <summary>
/// 当颜色配置无效时抛出。
/// </summary>
public class InvalidColorTypeException : Exception
{
    public InvalidColorTypeException(string message) : base(message) { }
    public InvalidColorTypeException(string message, Exception innerException) : base(message, innerException) { }
}
















