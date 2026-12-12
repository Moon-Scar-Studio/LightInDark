using Light.Patches;
using LightInDark.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Light.Config;

internal class LightOptionsRegistry
{
    static bool _reg;
    static LightOptionButton? _unlockAll;
    static LightOptionButton? _dontShow;
    static LightOptionButton? _reloadConfig;
    static LightOptionButton? _showTaskPanelInMeeting;
    static LightOptionButton? _cursorIdx;
    /// <summary>地图颜色选择器（0 职业 / 1 玩家 / 2 原版 ✓，存 `LightSettings.MapColor` ✓）</summary>
    static LightOptionButton? _mapColor;
    static LightOptionButton? _autoCheckUpdate;
    static LightOptionButton? _hudCompact;
    static LightOptionButton? _hudArrangement;
    static LightOptionButton? _handshakeEnabled;
    static LightOptionButton? _handshakeMode;
    static LightOptionButton? _handshakeTimeout;

    // 握手超时可选值 1~60（秒），索引 0 对应 1 秒
    static readonly string[] HandshakeTimeoutOptions = Enumerable.Range(1, 60).Select(v => v.ToString()).ToArray();

    /// <summary>把超时秒数换算成选择器索引（1 秒 = 索引 0）。</summary>
    static int TimeoutToIndex(float seconds)
    {
        int i = (int)Math.Round(seconds) - 1;
        if (i < 0) i = 0;
        if (i > HandshakeTimeoutOptions.Length - 1) i = HandshakeTimeoutOptions.Length - 1;
        return i;
    }

    public static void Register()
    {
        if (_reg) return;
        _reg = true;

        var s = LightPlugin.LightSettingsData ??= new LightSettings.LightSettingsData();
        LightPlugin.Step("OptionsReg: settings ok");

        _unlockAll = SettingsTabPatch.AddToggleButton(
            "解锁所有装扮", s.UnlockAllCosmic, on =>
            {
                var cur = LightPlugin.LightSettingsData ??= new LightSettings.LightSettingsData();
                cur.UnlockAllCosmic = on;
                LightSettings.Save(cur);
                LightSettings.ReloadConfig();
            }
            );

        _dontShow = SettingsTabPatch.AddToggleButton(
            "装扮简洁模式", s.DontShowCosmic, on =>
            {
                var cur = LightPlugin.LightSettingsData ??= new LightSettings.LightSettingsData();
                cur.DontShowCosmic = on;
                LightSettings.Save(cur);
                LightSettings.ReloadConfig();
            }, "不显示任何人的装扮"
            );
        _reloadConfig = SettingsTabPatch.AddActionButton("重载配置",()=>{ LightSettings.ReloadConfig(); },"手动重载配置");
        LightPlugin.Step("OptionsReg: after reloadConfig");

        // ⚠️ 2026-11-03 用户："把 options 里面的那个主界面样式删掉" ✓
        //   → 样式入口**只保留主菜单 LightScreen 里那一个** ✓（这里不再有 ✓）

        _showTaskPanelInMeeting = SettingsTabPatch.AddToggleButton("在会议中显示任务面板",s.ShowTaskPanelInMeeting, 
            on => 
            { 
                var cur = LightPlugin.LightSettingsData ??= new LightSettings.LightSettingsData();
                cur.ShowTaskPanelInMeeting = on;
                LightSettings.Save(cur);
                LightSettings.ReloadConfig();
            });
        LightPlugin.Step("OptionsReg: after taskPanel");
        LightPlugin.Step("OptionsReg: before cursor add");
        _cursorIdx = SettingsTabPatch.AddSelectorButton("鼠标样式", ["不使用MOD光标", "全家福", "全家福2"], Cursor.Index,
         idx => 
         {
             var result = Cursor.ChangeCursorFromIndex(idx);
             if (result == true) return;

             LightLogger.LogWarning($"[LightOptions] 切换鼠标样式失败（idx={idx}，结果={(result == null ? "null：贴图未加载" : "false：索引非法")}），把显示回滚成实际值");
             SyncFromSettings();
         });
        LightPlugin.Step("OptionsReg: after cursor");

        _autoCheckUpdate = SettingsTabPatch.AddToggleButton(
            "自动检查更新", s.AutoCheckUpdate, on =>
            {
                var cur = LightPlugin.LightSettingsData ??= new LightSettings.LightSettingsData();
                cur.AutoCheckUpdate = on;
                LightSettings.Save(cur);
                LightSettings.ReloadConfig();
            }, "启动时自动比对云端版本");

        // ★ 地图颜色（用户 2026-10-16 要求 ✓："让玩家在 option 改 职业/玩家/原版，默认职业" ✓）
        //   存取走 `LightSettings.MapColor` ✓（和"鼠标样式 / 会议任务面板"同一条路 ✓，只有这一个真相来源 ✓）
        //   生效在 `Light\Patches\MapColorPatch.cs` ✓（挂 `MapBehaviour.Show` ✓）
        _mapColor = SettingsTabPatch.AddSelectorButton(
            "地图颜色", ["职业颜色", "玩家颜色", "原版"],
            s.MapColor, idx =>
            {
                var cur = LightPlugin.LightSettingsData ??= new LightSettings.LightSettingsData();
                cur.MapColor = idx;
                LightSettings.Save(cur);
                LightSettings.ReloadConfig();
            },
            "开地图时给地图染色：职业颜色（默认）= 自己职业的颜色；玩家颜色 = 自己选的颜色；" +
            "原版 = 不染色。管理员桌（人数视图）与破坏视图不受影响——它们的颜色本身是信息");

        // HUD 布局（原在模组设置的 lid.hud 块，已迁到本页签）
        _hudCompact = SettingsTabPatch.AddToggleButton(
            "HUD 紧凑化", s.HudCompact, on =>
            {
                var cur = LightPlugin.LightSettingsData ??= new LightSettings.LightSettingsData();
                cur.HudCompact = on;
                LightSettings.Save(cur);
                LightSettings.ReloadConfig();
            }, "把游戏内按钮阵整体缩到 0.72 倍并调整边距，小分辨率下按钮不挤/不飘出屏幕");

        _hudArrangement = SettingsTabPatch.AddSelectorButton(
            "按钮排列", ["默认", "仅左侧抬高", "全部抬高"], s.HudButtonArrangement, idx =>
            {
                var cur = LightPlugin.LightSettingsData ??= new LightSettings.LightSettingsData();
                cur.HudButtonArrangement = idx;
                LightSettings.Save(cur);
                LightSettings.ReloadConfig();
            }, "按钮多时把按钮抬高，避免和原版按钮叠在一起");

        // 握手验证（设置块 lid.handshake）
        SettingsTabPatch.AddEmptyButton("握手验证");
        _handshakeEnabled = SettingsTabPatch.AddToggleButton(
            "启用握手验证", s.EnableHandshake, on =>
            {
                var cur = LightPlugin.LightSettingsData ??= new LightSettings.LightSettingsData();
                cur.EnableHandshake = on;
                LightSettings.Save(cur);
                LightSettings.ReloadConfig();
            }, "默认关闭；开启后房主按「验证服务器地址」核验玩家（地址取自 VerifyServerUrl）");

        _handshakeMode = SettingsTabPatch.AddSelectorButton(
            "验证失败处理", ["仅提示", "踢出"], s.HandshakeMode, idx =>
            {
                var cur = LightPlugin.LightSettingsData ??= new LightSettings.LightSettingsData();
                cur.HandshakeMode = idx;
                LightSettings.Save(cur);
                LightSettings.ReloadConfig();
            }, "验证失败时：仅提示=右下角警告；踢出=移出该玩家（仅房主配置生效）");

        _handshakeTimeout = SettingsTabPatch.AddSelectorButton(
            "握手超时(秒)", HandshakeTimeoutOptions, TimeoutToIndex(s.HandshakeTimeoutSeconds), idx =>
            {
                var cur = LightPlugin.LightSettingsData ??= new LightSettings.LightSettingsData();
                cur.HandshakeTimeoutSeconds = idx + 1;
                LightSettings.Save(cur);
                LightSettings.ReloadConfig();
            }, "等待玩家握手完成的最长时间，1~60 秒；超时按验证失败处理");
        LightPlugin.Step("OptionsReg: after handshakeTimeout");

        // ⚠️ MCI 注册**不做成设置项**（用户决定：之后自研 MCI 时另行实现）。
        //    在自研方案落地前，LightPlugin.Load 里那一行保持注释状态 ——
        //    一旦注册 GUID，开房会切到 Tags.HostModdedGame(25)，而只有官方服务器
        //    和匹配器实现了它，私服和本地游戏会直接「创建游戏连线区失败」
        LightPlugin.Step("OptionsReg: before LightTabOpened");
        SettingsTabPatch.LightTabOpened += SyncFromSettings;

        LightPlugin.Step("OptionsReg: before ApplyHudLayout");
        ApplyHudLayout(s);
        LightPlugin.Step("OptionsReg: done");
    }

    /// <summary>把 HUD 布局设置写到运行时（HudGrid 每帧排版读取）。</summary>
    static void ApplyHudLayout(LightSettings.LightSettingsData? s)
    {
        try
        {
            LightInDark.UI.Ability.HudLayoutSettings.Compact = s?.HudCompact ?? false;
            LightInDark.UI.Ability.HudLayoutSettings.Arrangement = s?.HudButtonArrangement ?? 0;
        }
        catch (Exception ex)
        {
            LightLogger.LogWarning($"[LightOptions] 应用 HUD 布局失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 配置被重新加载（<see cref="LightSettings.ReloadConfig"/>）之后，
    /// 把 Light 设置页签上显示的值同步成最新配置（不通过行点击改的值也能同步）。
    /// </summary>
    public static void SyncFromSettings()
    {
        var s = LightPlugin.LightSettingsData;
        if (s == null) return;

        SyncToggle(_unlockAll, s.UnlockAllCosmic);
        SyncToggle(_dontShow, s.DontShowCosmic);
        SyncToggle(_showTaskPanelInMeeting, s.ShowTaskPanelInMeeting);
        SyncToggle(_autoCheckUpdate, s.AutoCheckUpdate);
        SyncToggle(_handshakeEnabled, s.EnableHandshake);
        SyncToggle(_hudCompact, s.HudCompact);

        SyncSelector(_cursorIdx, Cursor.Index);
        SyncSelector(_handshakeMode, s.HandshakeMode);
        SyncSelector(_handshakeTimeout, TimeoutToIndex(s.HandshakeTimeoutSeconds));
        SyncSelector(_mapColor, s.MapColor);
        SyncSelector(_hudArrangement, s.HudButtonArrangement);

        ApplyHudLayout(s);

        SettingsTabPatch.Refresh();
    }

    private static void SyncToggle(LightOptionButton? btn, bool value)
    {
        if (btn == null) return;
        btn.IsOn = value;
        btn.ValueText = value ? "启用" : "禁用";
    }

    /// <summary>把选择器显示同步成实际索引（同时修正 SelectorIndex，避免下次点击循环时错位）。</summary>
    private static void SyncSelector(LightOptionButton? btn, int index)
    {
        if (btn == null) return;

        var options = btn.SelectorOptions;
        if (options == null || options.Length == 0) return;

        if (index < 0 || index >= options.Length) index = 0;

        btn.SelectorIndex = index;
        btn.ValueText = options[index];
    }
}

