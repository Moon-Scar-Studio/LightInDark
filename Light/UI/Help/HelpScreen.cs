using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using LightInDark;
using LightInDark.Configuration;
using LightInDark.Core;
using LightInDark.Game;
using LightInDark.Language;
using LightInDark.Roles;
using LightInDark.UI.Window;
using Light.UI.HudUI;
using Light.UI.Window;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using Color = LightInDark.Color;
using LightGameManager = LightInDark.Game.GameManager;
using MetaScreen = Light.UI.HudUI.MetaScreen;      // 与 Light.UI.Window.MetaScreen 同名，必须显式指定

namespace Light.UI.Help;

/// <summary>
/// H 键帮助菜单。
///
/// ═══════════════════════════════════════════════════════════════════════
/// 【结构】
///   · **一个 <see cref="HudUIWindow"/> 窗口**（<see cref="HelpSize"/>）
///   · 顶部一排**页面按钮**：开窗时建一次，切页只改选中态
///   · 内容区：切页/翻页**原地换内容** —— 文字与按钮都从对象池里取，
///     只改文本、位置与点击回调，**不销毁重建**（旧版每次翻页都清空重铺，
///     既慢又会闪一帧）
///   · 底部分页栏：HudUI 窗口没有滚动，长列表一律分页
///   · 职业详情 = **第二个 HudUI 窗口**，窗口只建一次，左右切换只换文字与立绘
///
/// 【为什么网格要手工定位】
///   <c>HudUIWindow.AddText/AddButton</c> 是纵向流水，排不出"一行多个按钮"的网格。
///   所以网格用 <see cref="HudUIButton"/> 手工定位，文字用 <see cref="AcquireText"/> 定位到指定 y。
///
/// 【对外接口】<c>HelpKeyPatch</c> / <c>MeetingCloseHelpPatch</c> / <c>ExileCloseHelpPatch</c> 都在用：
///   <see cref="OpenedAnyHelpScreen"/>、<see cref="TryOpenHelpScreen"/>、
///   <see cref="TryCloseTopWindow"/>、<see cref="TryCloseHelpScreen"/>，另加 <see cref="OpenHelpScreen"/>。
/// </summary>
public static class HelpScreen
{
    /// <summary>帮助页签（位掩码）</summary>
    [Flags]
    public enum HelpTab
    {
        Search = 1, MyInfo = 2, Roles = 4, Overview = 8, Options = 16,
        Achievements = 64, Stamps = 128,
    }

    // =====================================================================
    // 可调常量
    // =====================================================================

    /// <summary>窗口尺寸（参考 Nebula 的 Help 菜单）。</summary>
    private static readonly Vector2 HelpSize = new(7.8f, 4.7f);

    /// <summary>顶部页签按钮。</summary>
    private const float TabBtnW = 1.02f;
    private const float TabBtnH = 0.34f;
    private const float TabGap = 0.05f;
    private const float TabRowY = 1.82f;
    private const float TabFontSize = 1.28f;

    /// <summary>页面标题（居中）。</summary>
    private const float HeaderY = 1.48f;
    private const float HeaderFontSize = 1.70f;

    /// <summary>分类标题（内鬼/中立/船员，居中）。</summary>
    private const float SectionFontSize = 1.55f;

    /// <summary>正文。</summary>
    private const float BodyFontSize = 1.22f;

    /// <summary>职业网格（每行按内容居中）。</summary>
    private const float RoleBtnW = 1.42f;
    private const float RoleBtnH = 0.38f;
    private const float RoleGapX = 0.09f;
    private const float RoleGapY = 0.08f;
    private const int RoleColumns = 4;
    private const int RowsPerPage = 6;               // 1 分类标题行 + 5 职业行
    private const float GridTopY = 0.98f;
    private const float RoleFontSize = 1.20f;

    /// <summary>底部翻页按钮。</summary>
    private const float PagerBtnW = 1.40f;
    private const float PagerBtnH = 0.34f;
    private const float PagerY = -1.98f;
    private const float PagerFontSize = 1.22f;

    /// <summary>纯文字页每页行数（设置/概览）与行距。</summary>
    private const int TextPageLines = 8;
    private const float LineStepY = 0.30f;
    private const float LineFontSize = 1.22f;

    /// <summary>详情窗口。</summary>
    private static readonly Vector2 DetailSize = new(6.4f, 5.0f);
    private const float DetailTitleFontSize = 1.80f;
    private const float DetailBodyFontSize = 1.20f;
    private const float PortraitSize = 0.50f;
    private const float PortraitY = 1.60f;
    private const float DetailCloseY = -2.15f;
    private const float DetailGapY = 0.08f;

    /// <summary>排序（HudUI 窗口默认会被 HUD 压住，建完内容后要抬到很大）。</summary>
    private const int BaseOrder = 30000;
    private const int DetailOrder = 31000;

    /// <summary>文字左右留白（窗口宽度减去它就是文字可用宽度）。</summary>
    private const float TextSideMargin = 0.6f;

    // =====================================================================
    // 状态
    // =====================================================================

    private static HudUIWindow? _mainWindow;
    private static HudUIWindow? _detailWindow;

    private static HelpTab _tab = HelpTab.Roles;
    private static string _searchKeyword = "";
    private static int _page;

    private static readonly List<(HelpTab Tab, HudUIButton Btn)> _tabButtons = new();

    // ---- 内容对象池（切页/翻页只复用，不销毁） ----

    private sealed class TextSlot
    {
        public GameObject Holder = null!;
        public TextMeshPro Tmp = null!;
    }

    private static readonly List<TextSlot> _textPool = new();
    private static int _textUsed;
    private static readonly List<HudUIButton> _btnPool = new();
    private static int _btnUsed;

    /// <summary>搜索输入框：整个窗口生命周期内只建一次，离开搜索页才隐藏。</summary>
    private static GUITextField? _searchField;

    // ---- 详情窗口（只建一次，切换职业只换内容） ----

    private static readonly List<TextSlot> _detailTexts = new();
    private static GameObject? _detailPortrait;
    private static SpriteRenderer? _detailPortraitIcon;
    private static bool _detailBuilt;

    /// <summary>详情窗口的左右箭头（悬浮样式由 <see cref="TickNavHover"/> 每帧驱动）。</summary>
    private sealed class NavButton
    {
        public SpriteRenderer Renderer = null!;
        public BoxCollider2D Collider = null!;
        public Sprite Normal = null!;
        public Sprite Hover = null!;
    }

    private static readonly List<NavButton> _detailNavs = new();

    private static List<RoleTemplate> _detailRoles = new();
    private static int _detailIndex;

    // ---- 数据缓存（开窗时失效一次，切页/翻页直接用） ----

    private static List<RoleTemplate>? _rolesCache;
    private static List<GridRow>? _rowsCache;
    private static Dictionary<RoleTemplate, string>? _allocCache;
    private static readonly Dictionary<Type, Dictionary<string, MemberInfo?>> _memberCache = new();

    // =====================================================================
    // 对外接口
    // =====================================================================

    /// <summary>帮助菜单是否已打开（窗口销毁后视为未打开）</summary>
    public static bool OpenedAnyHelpScreen
    {
        get
        {
            try { return _mainWindow != null && _mainWindow.Screen != null; }
            catch { return false; }
        }
    }

    /// <summary>打开帮助（对外名字，等价于 <see cref="TryOpenHelpScreen"/>）。</summary>
    public static void OpenHelpScreen() => TryOpenHelpScreen();

    /// <summary>打开帮助（回到上次看的那一页）</summary>
    public static void TryOpenHelpScreen()
    {
        try
        {
            if (OpenedAnyHelpScreen) return;
            OpenWindow(_tab);
        }
        catch (Exception ex)
        {
            LightLogger.LogError("HelpScreen.TryOpenHelpScreen", ex);
        }
    }

    /// <summary>
    /// 关闭最上层窗口：有职业详情二级窗口时优先关它，返回 true；否则返回 false（由调用方关整个 H 菜单）。
    /// </summary>
    public static bool TryCloseTopWindow()
    {
        try
        {
            if (OpenedDetail)
            {
                CloseDetail();
                return true;
            }
        }
        catch (Exception ex)
        {
            LightLogger.LogError("HelpScreen.TryCloseTopWindow", ex);
        }
        return false;
    }

    /// <summary>关闭帮助（二级窗口一并关闭）</summary>
    public static void TryCloseHelpScreen()
    {
        try
        {
            CloseDetail();
            CloseMain();
        }
        catch (Exception ex)
        {
            LightLogger.LogError("HelpScreen.TryCloseHelpScreen", ex);
        }
    }

    // =====================================================================
    // 窗口开关
    // =====================================================================

    private static bool OpenedDetail
    {
        get
        {
            try { return _detailWindow != null && _detailWindow.Screen != null; }
            catch { return false; }
        }
    }

    private static bool HasLocalRole
    {
        get
        {
            try { return LightGameManager.Instance?.LocalPlayer?.HasRole == true; }
            catch { return false; }
        }
    }

    /// <summary>帮助窗口父级：HUD → 主菜单 → 相机</summary>
    private static Transform? FindParent()
    {
        try
        {
            if (HudManager.Instance != null) return HudManager.Instance.transform;
            var mainMenu = GameObject.FindObjectOfType<MainMenuManager>();
            if (mainMenu != null) return mainMenu.transform;
            return Camera.main != null ? Camera.main.transform : null;
        }
        catch (Exception ex)
        {
            LightLogger.LogError("HelpScreen.FindParent", ex); return null;
        }
    }

    private static void OpenWindow(HelpTab tab)
    {
        try
        {
            CloseMain();

            _tab = IsTabValid(tab) ? tab : HelpTab.Roles;
            _page = 0;
            _searchKeyword = "";
            InvalidateCaches();

            var parent = FindParent();
            if (parent == null)
            {
                LightLogger.LogWarning("[HelpScreen] 找不到窗口父级，帮助菜单打不开");
                return;
            }

            // blockInputBehind：窗口自己会挂 UiModalGuard + 每帧 Sweep
            var win = HudUIWindow.Create("", HelpSize, parent, blockInputBehind: true, sortingGroupOrder: BaseOrder, z: -50f);
            if (win == null)
            {
                LightLogger.LogWarning("[HelpScreen] HudUI 窗口创建失败");
                return;
            }

            _mainWindow = win;
            BuildTabBar(win);
            BuildContent();
        }
        catch (Exception ex)
        {
            LightLogger.LogError("HelpScreen.OpenWindow", ex);
        }
    }

    private static void CloseMain()
    {
        try
        {
            _tabButtons.Clear();
            DestroyPools();

            if (_mainWindow != null)
            {
                _mainWindow.Close();       // 顺带还原被屏蔽的点击
                _mainWindow = null;
            }
        }
        catch (Exception ex)
        {
            LightLogger.LogWarning($"[HelpScreen.CloseMain] {ex.Message}");
            _mainWindow = null;
        }
    }

    /// <summary>只销毁详情窗口（**不动职业列表和索引** —— 换职业时要保留）。</summary>
    private static void DestroyDetailWindow()
    {
        try
        {
            foreach (var slot in _detailTexts)
            {
                try { if (slot.Holder != null) UnityEngine.Object.Destroy(slot.Holder); } catch { }
            }
            _detailTexts.Clear();
            _detailNavs.Clear();

            if (_detailPortrait != null)
            {
                try { UnityEngine.Object.Destroy(_detailPortrait); } catch { }
                _detailPortrait = null;
                _detailPortraitIcon = null;
            }

            if (_detailWindow != null)
            {
                _detailWindow.Close();
                _detailWindow = null;
            }
        }
        catch (Exception ex)
        {
            LightLogger.LogWarning($"[HelpScreen.DestroyDetailWindow] {ex.Message}");
            _detailWindow = null;
        }
        finally
        {
            _detailBuilt = false;
        }
    }

    /// <summary>彻底关闭详情（窗口 + 列表状态）。</summary>
    private static void CloseDetail()
    {
        DestroyDetailWindow();
        _detailRoles = new List<RoleTemplate>();
        _detailIndex = 0;
    }

    // =====================================================================
    // 顶部页签栏
    // =====================================================================

    /// <summary>页签显示顺序</summary>
    private static readonly HelpTab[] TabOrder =
    {
        HelpTab.Search, HelpTab.MyInfo, HelpTab.Roles,
        HelpTab.Achievements, HelpTab.Stamps,
    };

    private static bool IsTabValid(HelpTab tab) => tab != HelpTab.MyInfo || HasLocalRole;

    private static string GetTabName(HelpTab tab) => tab switch
    {
        HelpTab.Search => Language.Translate("help.tabs.search", "搜索"),
        HelpTab.MyInfo => Language.Translate("help.tabs.myInfo", "我的职业"),
        HelpTab.Roles => Language.Translate("help.tabs.roles", "职业"),
        HelpTab.Overview => Language.Translate("help.tabs.overview", "概览"),
        HelpTab.Options => Language.Translate("help.tabs.options", "设置"),
        HelpTab.Achievements => Language.Translate("help.tabs.achievements", "成就"),
        HelpTab.Stamps => Language.Translate("help.tabs.stamps", "印章"),
        _ => "?",
    };

    /// <summary>建顶部页签栏 —— 只在开窗时建一次，切页不动它。</summary>
    private static void BuildTabBar(HudUIWindow win)
    {
        try
        {
            _tabButtons.Clear();

            var tabs = TabOrder.Where(IsTabValid).ToList();
            float total = tabs.Count * TabBtnW + Math.Max(0, tabs.Count - 1) * TabGap;
            float x = -total * 0.5f + TabBtnW * 0.5f;

            foreach (var tab in tabs)
            {
                var local = tab;
                var btn = HudUIButton.Create(win.Screen.transform, GetTabName(local),
                    new Vector2(TabBtnW, TabBtnH), () => SwitchTab(local));
                btn.SetPosition(new Vector3(x, TabRowY, -1f));
                SetButtonFont(btn, TabFontSize);

                // 选中态默认那块 ButtonSelected 太亮(整块高亮)，换成和悬浮同一个观感
                try { btn.SetSelectedSprite(HudUIAssets.ButtonHover, HudUIAssets.ButtonHover); } catch { }

                _tabButtons.Add((local, btn));
                x += TabBtnW + TabGap;
            }

            RefreshTabSelection();
        }
        catch (Exception ex)
        {
            LightLogger.LogError("HelpScreen.BuildTabBar", ex);
        }
    }

    private static void RefreshTabSelection()
    {
        foreach (var (tab, btn) in _tabButtons)
        {
            try { btn?.SetSelected(tab == _tab); } catch { }
        }
    }

    private static void SwitchTab(HelpTab tab)
    {
        try
        {
            if (_tab == tab) return;
            _tab = tab;
            _page = 0;
            RefreshTabSelection();
            BuildContent();
        }
        catch (Exception ex)
        {
            LightLogger.LogError("HelpScreen.SwitchTab", ex);
        }
    }

    // =====================================================================
    // 内容区（原地换内容，对象池复用）
    // =====================================================================

    private static void BuildContent()
    {
        var win = _mainWindow;
        if (win == null) return;

        try
        {
            BeginContent();

            switch (_tab)
            {
                case HelpTab.Search: BuildSearchPage(win); break;
                case HelpTab.MyInfo: BuildMyInfoPage(win); break;
                case HelpTab.Roles: BuildRolesPage(win); break;
                case HelpTab.Overview: BuildOverviewPage(win); break;
                case HelpTab.Options: BuildOptionsPage(win); break;
                case HelpTab.Achievements:
                    BuildPlaceholderPage(win, "help.tabs.achievements", "成就");
                    break;
                case HelpTab.Stamps:
                    BuildPlaceholderPage(win, "help.tabs.stamps", "印章");
                    break;
            }

            EndContent();

            // 新对象默认 order=0 → 抬排序必须在内容建完之后
            win.AscendSorting(BaseOrder);
        }
        catch (Exception ex)
        {
            LightLogger.LogError("HelpScreen.BuildContent", ex);
        }
    }

    /// <summary>开始一轮内容铺设：池游标归零。</summary>
    private static void BeginContent()
    {
        _textUsed = 0;
        _btnUsed = 0;
    }

    /// <summary>结束一轮铺设：没用到的池对象隐藏（下次复用），搜索框只在搜索页显示。</summary>
    private static void EndContent()
    {
        for (int i = _textUsed; i < _textPool.Count; i++)
        {
            try { _textPool[i].Holder.SetActive(false); } catch { }
        }
        for (int i = _btnUsed; i < _btnPool.Count; i++)
        {
            try { _btnPool[i].SetVisible(false); } catch { }
        }

        // ⚠️ 搜索页内的重铺（回车/翻页）不能反复禁用输入框：OnDisable 会走失焦逻辑，
        //    在输入法合成中途打断它就是"卡输入法"的来源；只有离开搜索页才隐藏。
        if (_searchField != null)
        {
            try { _searchField.GameObject.SetActive(_tab == HelpTab.Search); } catch { }
        }
    }

    private static void DestroyPools()
    {
        foreach (var slot in _textPool)
        {
            try { if (slot.Holder != null) UnityEngine.Object.Destroy(slot.Holder); } catch { }
        }
        _textPool.Clear();
        _textUsed = 0;

        foreach (var btn in _btnPool)
        {
            try { btn?.Destroy(); } catch { }
        }
        _btnPool.Clear();
        _btnUsed = 0;

        if (_searchField != null)
        {
            try { UnityEngine.Object.Destroy(_searchField.GameObject); } catch { }
            _searchField = null;
        }
    }

    private static void BuildPlaceholderPage(HudUIWindow win, string key, string name)
    {
        AcquireText(win, name, HeaderFontSize, HeaderY);
        AcquireText(win, Language.Translate(key + ".empty", name + "内容尚未实装"), BodyFontSize, GridTopY);
    }

    // ---------------------------------------------------------------------
    // 角色页（网格 + 分页）
    // ---------------------------------------------------------------------

    /// <summary>网格里的一行：标题行 或 职业行（带全局索引，点开详情时要用）。</summary>
    private sealed class GridRow
    {
        public string? Header;
        public Color HeaderColor = Color.White;
        public List<(RoleTemplate Role, int Index)> Roles = new();
    }

    /// <summary>按分类铺行：分类标题各占一行，职业按列数切行。</summary>
    private static List<GridRow> BuildRoleRows(List<RoleTemplate> roles)
    {
        var rows = new List<GridRow>();

        void AddCategory(RoleCategory category, string title, Color titleColor)
        {
            var list = roles.Where(r => r.RoleCategory == category).ToList();
            if (list.Count == 0) return;

            rows.Add(new GridRow { Header = title, HeaderColor = titleColor });

            for (int i = 0; i < list.Count; i += RoleColumns)
            {
                var slice = list.GetRange(i, Math.Min(RoleColumns, list.Count - i));
                var row = new GridRow();
                foreach (var role in slice)
                {
                    int index = roles.IndexOf(role);
                    row.Roles.Add((role, index < 0 ? 0 : index));
                }
                rows.Add(row);
            }
        }

        AddCategory(RoleCategory.Impostor, Language.Translate("role.category.impostor", "内鬼"), Color.ImpostorColor);
        AddCategory(RoleCategory.Neutral, Language.Translate("role.category.neutral", "中立"), new Color(1f, 0.7f, 0f));
        AddCategory(RoleCategory.Crewmate, Language.Translate("role.category.crewmate", "船员"), Color.CrewmateColor);

        return rows;
    }

    private static void BuildRolesPage(HudUIWindow win)
    {
        var all = SortedRoles();
        var rows = RoleRows();
        int pages = Math.Max(1, (rows.Count + RowsPerPage - 1) / RowsPerPage);
        _page = Math.Clamp(_page, 0, pages - 1);

        // 页码交给底部分页栏显示，标题不再重复
        AcquireText(win, Language.Translate("help.tabs.roles", "职业"), HeaderFontSize, HeaderY);

        float y = GridTopY;
        foreach (var row in rows.Skip(_page * RowsPerPage).Take(RowsPerPage))
        {
            if (row.Header != null)
            {
                AcquireText(win, Colorize(row.Header, row.HeaderColor), SectionFontSize, y);
                y -= 0.30f;
                continue;
            }

            // 每行按本行按钮数居中
            float total = row.Roles.Count * RoleBtnW + Math.Max(0, row.Roles.Count - 1) * RoleGapX;
            float x = -total * 0.5f + RoleBtnW * 0.5f;
            foreach (var (role, index) in row.Roles)
            {
                var btn = AcquireButton(win, Colorize(role.Name, role.Color),
                    new Vector2(RoleBtnW, RoleBtnH), () => OpenDetail(all, index), RoleFontSize);
                btn.SetPosition(new Vector3(x, y, -1f));
                x += RoleBtnW + RoleGapX;
            }
            y -= RoleBtnH + RoleGapY;
        }

        AddPager(win, pages, p => { _page = p; BuildContent(); });
    }

    // ---------------------------------------------------------------------
    // 我的职业
    // ---------------------------------------------------------------------

    private static void BuildMyInfoPage(HudUIWindow win)
    {
        AcquireText(win, Language.Translate("help.tabs.myInfo", "我的职业"), HeaderFontSize, HeaderY);

        var role = LightGameManager.Instance?.LocalPlayer?.Role;
        if (role == null)
        {
            AcquireText(win, Language.Translate("help.myInfo.none", "当前未分配职业"), BodyFontSize, GridTopY);
            return;
        }

        var single = new List<RoleTemplate> { role.Role };
        var btn = AcquireButton(win, Colorize(role.Role.Name, role.Role.Color),
            new Vector2(2.30f, 0.40f), () => OpenDetail(single, 0), RoleFontSize);
        btn.SetPosition(new Vector3(0f, GridTopY, -1f));

        AcquireText(win, Language.Translate("help.myInfo.hint", "点上面的按钮看职业详情"), BodyFontSize, GridTopY - 0.50f);
    }

    // ---------------------------------------------------------------------
    // 搜索（输入框整个窗口只建一次，回车后保持焦点）
    // ---------------------------------------------------------------------

    private static void BuildSearchPage(HudUIWindow win)
    {
        AcquireText(win, Language.Translate("help.tabs.search", "搜索"), HeaderFontSize, HeaderY);

        var field = AcquireSearchField(win);

        var searchBtn = AcquireButton(win, Language.Translate("help.search.search", "搜索"),
            new Vector2(1.25f, 0.28f), () =>
            {
                _searchKeyword = field.Text ?? "";
                _page = 0;
                BuildContent();
            }, RoleFontSize);
        searchBtn.SetPosition(new Vector3(2.10f, GridTopY, -1f));

        var keyword = (_searchKeyword ?? "").Trim();
        if (keyword.Length == 0)
        {
            AcquireText(win, Language.Translate("help.search.hint", "输入关键词搜索职业"), BodyFontSize, GridTopY - 0.52f);
            return;
        }

        var matched = SortedRoles()
            .Select((role, index) => (Role: role, Index: index))
            .Where(x => x.Role.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                     || x.Role.GetDocumentText().Contains(keyword, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (matched.Count == 0)
        {
            AcquireText(win, Language.Translate("help.search.noResult", "未找到相关职业"), BodyFontSize, GridTopY - 0.52f);
            return;
        }

        // 分页（每页 4 列 × 4 行）
        int perPage = RoleColumns * 4;
        int pages = Math.Max(1, (matched.Count + perPage - 1) / perPage);
        _page = Math.Clamp(_page, 0, pages - 1);

        // 详情窗口左右箭头只在**搜索结果**里循环
        var matchedRoles = matched.Select(x => x.Role).ToList();

        float top = GridTopY - 0.52f;
        float gridLeft = -(RoleColumns * RoleBtnW + (RoleColumns - 1) * RoleGapX) * 0.5f + RoleBtnW * 0.5f;
        int start = _page * perPage;
        for (int slot = 0; slot < perPage && start + slot < matched.Count; slot++)
        {
            var role = matchedRoles[start + slot];
            int col = slot % RoleColumns;
            int row = slot / RoleColumns;

            var btn = AcquireButton(win, Colorize(role.Name, role.Color),
                new Vector2(RoleBtnW, RoleBtnH), () => OpenDetail(matchedRoles, start + slot), RoleFontSize);
            btn.SetPosition(new Vector3(gridLeft + col * (RoleBtnW + RoleGapX),
                                        top - row * (RoleBtnH + RoleGapY), -1f));
        }

        AddPager(win, pages, p => { _page = p; BuildContent(); });
    }

    /// <summary>取搜索输入框（只建一次，切页只隐藏）。</summary>
    private static GUITextField AcquireSearchField(HudUIWindow win)
    {
        if (_searchField == null)
        {
            _searchField = GUITextField.Create(win.Screen.transform, new Vector2(3.7f, 0.28f),
                Language.Translate("help.search.inputHint", "输入关键词"),
                keyword =>
                {
                    _searchKeyword = keyword ?? "";
                    _page = 0;
                    BuildContent();
                });
            _searchField.SetPosition(new Vector3(-0.70f, GridTopY, -1f));
        }

        try
        {
            _searchField.GameObject.SetActive(true);
            _searchField.SetText(_searchKeyword);
        }
        catch { }

        return _searchField;
    }

    // ---------------------------------------------------------------------
    // 概览（分配计划，按分类分段 + 分页）
    // ---------------------------------------------------------------------

    private static void BuildOverviewPage(HudUIWindow win)
    {
        AcquireText(win, Language.Translate("help.overview.header", "分配计划"), HeaderFontSize, HeaderY);
        AcquireText(win, Language.Translate("help.overview.players", "当前玩家数") + ": " + PlayerCount(),
            BodyFontSize, HeaderY - 0.28f);

        var all = SortedRoles();
        var sections = new List<(string Title, Color Color, List<RoleTemplate> Roles)>
        {
            (Language.Translate("help.category.impostor", "内鬼"), Color.ImpostorColor,
                all.Where(r => r.RoleCategory == RoleCategory.Impostor).ToList()),
            (Language.Translate("help.category.neutral", "中立"), new Color(1f, 0.7f, 0f),
                all.Where(r => r.RoleCategory == RoleCategory.Neutral).ToList()),
            (Language.Translate("help.category.crewmate", "船员"), Color.CrewmateColor,
                all.Where(r => r.RoleCategory == RoleCategory.Crewmate).ToList()),
        };

        var lines = new List<(string Text, bool IsHeader, Color Color)>();
        foreach (var s in sections)
        {
            if (s.Roles.Count == 0) continue;
            lines.Add((s.Title, true, s.Color));
            foreach (var role in s.Roles) lines.Add((AllocLine(role), false, s.Color));
        }

        int pages = Math.Max(1, (lines.Count + TextPageLines - 1) / TextPageLines);
        _page = Math.Clamp(_page, 0, pages - 1);

        float textWidth = HelpSize.x - TextSideMargin;
        float y = GridTopY - 0.20f;                // 概览页多一行"当前玩家数"，正文整体下移一点
        foreach (var line in lines.Skip(_page * TextPageLines).Take(TextPageLines))
        {
            AcquireText(win, line.IsHeader ? Colorize(line.Text, line.Color) : line.Text,
                line.IsHeader ? SectionFontSize : LineFontSize, y, TextAlignmentOptions.Left, 0f, textWidth);
            y -= LineStepY;
        }

        AddPager(win, pages, p => { _page = p; BuildContent(); });
    }

    private static int PlayerCount()
    {
        try
        {
            if (PlayerControl.AllPlayerControls == null) return 0;
            int n = 0;
            foreach (var pc in PlayerControl.AllPlayerControls) n++;
            return n;
        }
        catch { return 0; }
    }

    // ---------------------------------------------------------------------
    // 设置（游戏规则一览 + 分页）
    // ---------------------------------------------------------------------

    private static void BuildOptionsPage(HudUIWindow win)
    {
        AcquireText(win, Language.Translate("help.tabs.options", "设置"), HeaderFontSize, HeaderY);

        var lines = new List<string>();
        try
        {
            var options = GameOptionsManager.Instance.CurrentGameOptions;
            if (options != null)
            {
                void AddLine(string name, string value) => lines.Add($"{name}: {value}");

                string Sec() => Language.Translate("options.sec", "秒");

                AddLine(Language.Translate("options.map", "地图"), GetMapName(options.MapId));
                AddLine(Language.Translate("options.impostors", "内鬼数量"), options.NumImpostors.ToString());
                AddLine(Language.Translate("options.killCooldown", "击杀冷却"), ReadOption(options, "KillCooldown") + Sec());
                AddLine(Language.Translate("options.playerSpeed", "玩家速度"), ReadOption(options, "PlayerSpeedMod") + "×");
                AddLine(Language.Translate("options.crewLight", "船员视野"), ReadOption(options, "CrewLightMod") + "×");
                AddLine(Language.Translate("options.impostorLight", "内鬼视野"), ReadOption(options, "ImpostorLightMod") + "×");
                AddLine(Language.Translate("options.killDistance", "击杀距离"), GetKillDistance(ReadOption(options, "KillDistance")));
                AddLine(Language.Translate("options.commonTasks", "普通任务"), ReadOption(options, "NumCommonTasks"));
                AddLine(Language.Translate("options.longTasks", "长任务"), ReadOption(options, "NumLongTasks"));
                AddLine(Language.Translate("options.shortTasks", "短任务"), ReadOption(options, "NumShortTasks"));
                AddLine(Language.Translate("options.emergencyMeetings", "紧急会议"), ReadOption(options, "NumEmergencyMeetings"));
                AddLine(Language.Translate("options.emergencyCooldown", "会议冷却"), ReadOption(options, "EmergencyCooldown") + Sec());
                AddLine(Language.Translate("options.discussionTime", "讨论时间"), ReadOption(options, "DiscussionTime") + Sec());
                AddLine(Language.Translate("options.votingTime", "投票时间"), ReadOption(options, "VotingTime") + Sec());
                AddLine(Language.Translate("options.anonymousVotes", "匿名投票"), GetBoolText(ReadOption(options, "AnonymousVotes") == "True"));
                AddLine(Language.Translate("options.confirmImpostor", "确认内鬼"), GetBoolText(ReadOption(options, "ConfirmImpostor") == "True"));
                AddLine(Language.Translate("options.visualTasks", "视觉任务"), GetBoolText(ReadOption(options, "VisualTasks") == "True"));
            }
        }
        catch (Exception ex)
        {
            LightLogger.LogError("HelpScreen.BuildOptionsPage", ex);
        }

        if (lines.Count == 0)
        {
            AcquireText(win, Language.Translate("help.options.unavailable", "无法读取游戏设置"), BodyFontSize, GridTopY);
            return;
        }

        int pages = Math.Max(1, (lines.Count + TextPageLines - 1) / TextPageLines);
        _page = Math.Clamp(_page, 0, pages - 1);

        float textWidth = HelpSize.x - TextSideMargin;
        float y = GridTopY;
        foreach (var line in lines.Skip(_page * TextPageLines).Take(TextPageLines))
        {
            AcquireText(win, line, LineFontSize, y, TextAlignmentOptions.Left, 0f, textWidth);
            y -= LineStepY;
        }

        AddPager(win, pages, p => { _page = p; BuildContent(); });
    }

    /// <summary>读游戏选项字段（字段/属性按类型缓存，避免每次切页都反射一遍）。</summary>
    private static string ReadOption(object options, string name)
    {
        try
        {
            var type = options.GetType();
            if (!_memberCache.TryGetValue(type, out var members))
            {
                members = new Dictionary<string, MemberInfo?>();
                _memberCache[type] = members;
            }

            if (!members.TryGetValue(name, out var member))
            {
                member = (MemberInfo?)type.GetField(name) ?? type.GetProperty(name);
                members[name] = member;
            }

            if (member is FieldInfo field) return field.GetValue(options)?.ToString() ?? "?";
            if (member is PropertyInfo prop) return prop.GetValue(options)?.ToString() ?? "?";
        }
        catch { }
        return "?";
    }

    // =====================================================================
    // 职业详情（窗口只建一次，切换职业只换内容）
    // =====================================================================

    private static void OpenDetail(List<RoleTemplate> roles, int index)
    {
        try
        {
            if (roles == null || roles.Count == 0) return;

            _detailRoles = roles;
            int count = roles.Count;
            _detailIndex = ((index % count) + count) % count;
            BuildDetail();
        }
        catch (Exception ex)
        {
            LightLogger.LogError("HelpScreen.OpenDetail", ex);
        }
    }

    private static void BuildDetail()
    {
        try
        {
            if (_detailRoles.Count == 0) return;

            if (_detailWindow == null || _detailWindow.Screen == null)
            {
                var parent = FindParent();
                if (parent == null) return;

                var win = HudUIWindow.Create("", DetailSize, parent, blockInputBehind: true,
                    sortingGroupOrder: DetailOrder, z: -100f);
                if (win == null) return;
                _detailWindow = win;
                _detailBuilt = false;
            }

            if (!_detailBuilt) BuildDetailSkeleton();

            UpdateDetailContent();
            _detailWindow!.AscendSorting(DetailOrder);
        }
        catch (Exception ex)
        {
            LightLogger.LogError("HelpScreen.BuildDetail", ex);
        }
    }

    /// <summary>详情窗口骨架：立绘 + 5 段文字 + 左右箭头 + 关闭按钮（只建一次）。</summary>
    private static void BuildDetailSkeleton()
    {
        var win = _detailWindow;
        if (win == null) return;

        // 立绘（外框 + 画像），内容更新时只换 sprite
        try
        {
            var frame = new GameObject("PortraitFrame");
            frame.layer = LayerExpansion.GetUILayer();
            frame.transform.SetParent(win.Screen.transform, false);
            frame.transform.localPosition = new Vector3(0f, PortraitY, -1f);
            var frameSr = frame.AddComponent<SpriteRenderer>();
            frameSr.sprite = HudUIAssets.FrameSprite;
            frameSr.drawMode = SpriteDrawMode.Sliced;
            frameSr.size = new Vector2(PortraitSize + 0.08f, PortraitSize + 0.08f);

            var img = new GameObject("PortraitIcon");
            img.layer = LayerExpansion.GetUILayer();
            img.transform.SetParent(frame.transform, false);
            img.transform.localPosition = new Vector3(0f, 0f, -0.05f);
            var imgSr = img.AddComponent<SpriteRenderer>();
            imgSr.drawMode = SpriteDrawMode.Sliced;
            imgSr.size = new Vector2(PortraitSize, PortraitSize);

            _detailPortrait = frame;
            _detailPortraitIcon = imgSr;
        }
        catch (Exception ex)
        {
            LightLogger.LogWarning($"[HelpScreen.BuildDetailSkeleton] 立绘创建失败：{ex.Message}");
        }

        // 标题 / 开场白 / 说明 / 阵营 / 分配
        for (int i = 0; i < 5; i++) _detailTexts.Add(CreateTextSlot(win.Screen.transform));

        // 左右循环切换（自己建：悬浮样式由 TickNavHover 每帧驱动，不依赖 PassiveButton 的 OnMouseOut）
        CreateDetailNav(win, false);
        CreateDetailNav(win, true);

        // 关闭按钮固定在窗口底部
        var close = HudUIButton.Create(win.Screen.transform, Language.Translate("help.close", "关闭"),
            new Vector2(1.70f, 0.38f), CloseDetail);
        close.SetPosition(new Vector3(0f, DetailCloseY, -1f));
        SetButtonFont(close, PagerFontSize);

        _detailBuilt = true;
    }

    /// <summary>把当前职业的内容写进详情窗口（不重建任何对象）。</summary>
    private static void UpdateDetailContent()
    {
        if (_detailTexts.Count < 5) return;

        var role = _detailRoles[_detailIndex];
        bool hasPortrait = role.IconImage != null && _detailPortraitIcon != null;

        if (_detailPortrait != null)
        {
            try
            {
                _detailPortrait.SetActive(hasPortrait);
                if (hasPortrait) _detailPortraitIcon!.sprite = role.IconImage;
            }
            catch { }
        }

        float y = hasPortrait
            ? DetailSize.y * 0.5f - 0.5f - (PortraitSize + 0.55f)      // 让开立绘占的高度
            : DetailSize.y * 0.5f - 0.5f;
        float width = DetailSize.x - TextSideMargin;

        // 标题：职业色 + 第 n/m
        y = PlaceDetailText(0, Colorize(role.Name, role.Color)
                + $" <size=55%>{_detailIndex + 1}/{_detailRoles.Count}</size>",
            DetailTitleFontSize, y, TextAlignmentOptions.Center, width);

        // 开场白
        if (!string.IsNullOrEmpty(role.IntroText))
            y = PlaceDetailText(1, Colorize(role.IntroText, role.Color), DetailBodyFontSize, y,
                TextAlignmentOptions.Center, width);
        else HideDetailText(1);

        // 说明 / 阵营 / 分配
        y = PlaceDetailText(2, role.GetDocumentText(), DetailBodyFontSize, y, TextAlignmentOptions.Left, width);
        y = PlaceDetailText(3, Language.Translate("help.role.category", "阵营") + ": " + GetCategoryName(role.RoleCategory),
            BodyFontSize, y, TextAlignmentOptions.Left, width);
        PlaceDetailText(4, AllocLine(role), BodyFontSize, y, TextAlignmentOptions.Left, width);
    }

    /// <summary>写一段详情文字并返回下一段的 y（文字中心落在 y 上）。</summary>
    private static float PlaceDetailText(int slotIndex, string text, float fontSize, float y,
        TextAlignmentOptions alignment, float width)
    {
        var slot = _detailTexts[slotIndex];
        try
        {
            slot.Holder.SetActive(true);
            ApplyText(slot.Tmp, text, fontSize, alignment, width);
            slot.Holder.transform.localPosition = new Vector3(0f, y, -1f);
            return y - (slot.Tmp.preferredHeight + 0.1f) - DetailGapY;
        }
        catch (Exception ex)
        {
            LightLogger.LogWarning($"[HelpScreen.PlaceDetailText] {ex.Message}");
            return y;
        }
    }

    private static void HideDetailText(int slotIndex)
    {
        try { _detailTexts[slotIndex].Holder.SetActive(false); } catch { }
    }

    /// <summary>建一个详情箭头（位置与尺寸照 <c>MetaScreen.SetUpNavButton</c>）。</summary>
    private static void CreateDetailNav(HudUIWindow win, bool right)
    {
        try
        {
            var screen = win.Screen;
            var meta = screen != null ? screen.transform.parent : null;
            if (meta == null) return;

            float x = right ? 0.3f : 0.7f;
            var go = new GameObject(right ? "HelpNavRight" : "HelpNavLeft");
            go.layer = LayerExpansion.GetUILayer();
            go.transform.SetParent(meta, false);
            go.transform.localPosition = new Vector3(screen.Border.x / 2f + 0.3f - x, screen.Border.y / 2f + 0.25f, 0f);
            go.transform.localScale = new Vector3(0.57f, 0.57f, 1f);

            var col = go.AddComponent<BoxCollider2D>();
            col.isTrigger = true;
            col.size = new Vector2(0.65f, 0.65f);

            var sr = go.AddComponent<SpriteRenderer>();
            var normal = right ? HudUIAssets.NavRightNormal : HudUIAssets.NavLeftNormal;
            var hover = right ? HudUIAssets.NavRightHover : HudUIAssets.NavLeftHover;
            sr.sprite = normal;

            // 不传 renderer：SetUpButton 会自己加"悬浮变亮"的颜色监听，这里统一用 sprite 表达悬浮
            var btn = go.SetUpButton(true, null, playSound: true);
            btn.OnClick.AddListener((UnityAction)(() => StepDetail(right ? 1 : -1)));

            _detailNavs.Add(new NavButton { Renderer = sr, Collider = col, Normal = normal, Hover = hover });
        }
        catch (Exception ex)
        {
            LightLogger.LogError("HelpScreen.CreateDetailNav", ex);
        }
    }

    private static void StepDetail(int delta)
    {
        try
        {
            int count = _detailRoles.Count;
            if (count == 0) return;
            _detailIndex = ((_detailIndex + delta) % count + count) % count;
            BuildDetail();
        }
        catch (Exception ex)
        {
            LightLogger.LogError("HelpScreen.DetailNav", ex);
        }
    }

    /// <summary>
    /// 详情箭头的悬浮样式：**每帧按鼠标位置判定**。
    /// PassiveButton 的 OnMouseOut 在窗口复用后可能丢失，按钮会一直停在悬浮态，
    /// 所以不依赖事件，自己每帧把 sprite 摆正。
    /// </summary>
    public static void TickNavHover()
    {
        if (_detailNavs.Count == 0) return;
        try
        {
            // 箭头在 UI 层，必须用渲染 UI 的相机换算，不能写死 Camera.main
            var cam = LightInDark.UI.Window.UnityHelper.FindCamera(LayerExpansion.GetUILayer());
            if (cam == null) return;

            var mp = cam.ScreenToWorldPoint(Input.mousePosition);
            foreach (var nav in _detailNavs)
            {
                if (nav.Renderer == null || nav.Collider == null) continue;
                var bounds = nav.Collider.bounds;
                bool inside = mp.x >= bounds.min.x && mp.x <= bounds.max.x
                           && mp.y >= bounds.min.y && mp.y <= bounds.max.y;
                var want = inside ? nav.Hover : nav.Normal;
                if (nav.Renderer.sprite != want) nav.Renderer.sprite = want;
            }
        }
        catch { }
    }

    // =====================================================================
    // 对象池：文字 / 按钮
    // =====================================================================

    private static TextSlot CreateTextSlot(Transform parent)
    {
        var holder = new GameObject("HelpText");
        holder.layer = LayerExpansion.GetUILayer();
        holder.transform.SetParent(parent, false);

        var tmp = HudUITextHelper.Create(holder.transform);
        return new TextSlot { Holder = holder, Tmp = tmp };
    }

    /// <summary>
    /// 取一段文字并摆到指定 y（池化：已有的复用，没有才新建）。
    /// 左对齐文字必须传 <paramref name="width"/>，否则会从窗口左边一直排到右边。
    /// </summary>
    private static TextMeshPro AcquireText(HudUIWindow win, string text, float fontSize, float y,
        TextAlignmentOptions alignment = TextAlignmentOptions.Center, float x = 0f, float? width = null)
    {
        TextSlot slot;
        if (_textUsed < _textPool.Count)
        {
            slot = _textPool[_textUsed];
            slot.Holder.SetActive(true);
        }
        else
        {
            slot = CreateTextSlot(win.Screen.transform);
            _textPool.Add(slot);
        }
        _textUsed++;

        try
        {
            ApplyText(slot.Tmp, text, fontSize, alignment, width ?? HelpSize.x - TextSideMargin);
            slot.Holder.transform.localPosition = new Vector3(x, y, -1f);
        }
        catch (Exception ex)
        {
            LightLogger.LogWarning($"[HelpScreen.AcquireText] {ex.Message}");
        }

        return slot.Tmp;
    }

    /// <summary>把文字内容、样式与尺寸写进 TMP（不新建对象）。</summary>
    private static void ApplyText(TextMeshPro tmp, string text, float fontSize,
        TextAlignmentOptions alignment, float width)
    {
        tmp.text = text;
        ApplyConfigTextStyle(tmp, fontSize);
        tmp.alignment = alignment;
        tmp.color = UnityEngine.Color.white;
        tmp.enableWordWrapping = alignment != TextAlignmentOptions.Center;

        tmp.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        tmp.rectTransform.sizeDelta = new Vector2(width, tmp.preferredHeight + 0.1f);
        tmp.ForceMeshUpdate();
        tmp.rectTransform.sizeDelta = new Vector2(width, tmp.preferredHeight + 0.1f);
        tmp.ForceMeshUpdate();
    }

    /// <summary>取一个按钮（池化：已有的改文字/回调复用，没有才新建）。</summary>
    private static HudUIButton AcquireButton(HudUIWindow win, string text, Vector2 size, Action onClick,
        float fontSize = RoleFontSize)
    {
        HudUIButton btn;
        if (_btnUsed < _btnPool.Count)
        {
            btn = _btnPool[_btnUsed];
            btn.SetVisible(true);
            btn.SetSize(size);
        }
        else
        {
            btn = HudUIButton.Create(win.Screen.transform, text, size, null);
            _btnPool.Add(btn);
        }
        _btnUsed++;

        btn.SetText(text);
        btn.SetOnClick(onClick);
        SetButtonFont(btn, fontSize);
        return btn;
    }

    /// <summary>底部翻页栏（固定在窗口下部，不参与流水线）。</summary>
    private static void AddPager(HudUIWindow win, int pages, Action<int> onChange)
    {
        if (pages <= 1) return;

        try
        {
            int page = _page;
            var size = new Vector2(PagerBtnW, PagerBtnH);

            var prev = AcquireButton(win, Language.Translate("help.page.prev", "上一页"), size,
                () => { if (page > 0) onChange(page - 1); }, PagerFontSize);
            prev.SetPosition(new Vector3(-1.15f, PagerY, -1f));

            var next = AcquireButton(win, Language.Translate("help.page.next", "下一页"), size,
                () => { if (page < pages - 1) onChange(page + 1); }, PagerFontSize);
            next.SetPosition(new Vector3(1.15f, PagerY, -1f));

            AcquireText(win, $"{page + 1} / {pages}", PagerFontSize, PagerY);
        }
        catch (Exception ex)
        {
            LightLogger.LogWarning($"[HelpScreen.AddPager] {ex.Message}");
        }
    }

    // =====================================================================
    // 排版小工具
    // =====================================================================

    /// <summary>
    /// 把一段文字套成**配置项 UI 那套样式**（照抄 <c>RoleInfoPanel.MakeLine</c> / <c>RoleListPage</c>）：
    ///   · 字体 = <see cref="MenuTextTemplate2"/>（简中字体，Nebula 同款）
    ///   · **Bold**（用户要求：除特殊说明所有自建文字都 Bold）
    ///   · 关掉 autoSizing 并锁死 fontSize（开着 autoSizing 时 fontSize 完全无效）
    ///   · overflow = Overflow（Truncate 会把放大的字整段裁掉）
    /// </summary>
    private static void ApplyConfigTextStyle(TextMeshPro? tmp, float fontSize)
    {
        if (tmp == null) return;
        try
        {
            var font = MenuTextTemplate2.Font;
            var mat = MenuTextTemplate2.FontMaterial;
            if (font != null) tmp.font = font;
            if (mat != null) tmp.fontSharedMaterial = mat;

            tmp.enableAutoSizing = false;
            tmp.fontSize = fontSize;
            tmp.fontSizeMin = fontSize;
            tmp.fontSizeMax = fontSize;
            tmp.fontStyle = FontStyles.Bold;
            tmp.overflowMode = TextOverflowModes.Overflow;
        }
        catch (Exception ex)
        {
            LightLogger.LogWarning($"[HelpScreen.ApplyConfigTextStyle] {ex.Message}");
        }
    }

    /// <summary>把按钮文字设成配置项 UI 样式（HudUIButton 内部 TMP 默认自动缩放，字号不受控）。</summary>
    private static void SetButtonFont(HudUIButton? btn, float size)
    {
        try { ApplyConfigTextStyle(btn?.Text, size); } catch { }
    }

    /// <summary>把文字染成指定颜色（TMP 富文本）。</summary>
    private static string Colorize(string text, Color color)
    {
        try
        {
            var c = color.ToUnityColor();
            return $"<color=#{ColorUtility.ToHtmlStringRGB(c)}>{text}</color>";
        }
        catch
        {
            return text;
        }
    }

    // =====================================================================
    // 数据（开窗时失效一次，切页/翻页直接用缓存）
    // =====================================================================

    /// <summary>清空缓存：每次开窗调用一次，保证配置改动后数据是最新的。</summary>
    private static void InvalidateCaches()
    {
        _rolesCache = null;
        _rowsCache = null;
        _allocCache = null;
    }

    /// <summary>按注册序号（再按内部名）排序的职业列表，保证各页显示稳定</summary>
    private static List<RoleTemplate> SortedRoles()
    {
        return _rolesCache ??= RoleRegistry.AllRoles.OrderBy(r => r.Id).ThenBy(r => r.CodeName).ToList();
    }

    private static List<GridRow> RoleRows()
    {
        return _rowsCache ??= BuildRoleRows(SortedRoles());
    }

    /// <summary>分配信息行（MaxCount==0 显示不参与分配）</summary>
    private static string AllocLine(RoleTemplate role)
    {
        _allocCache ??= new Dictionary<RoleTemplate, string>();
        if (_allocCache.TryGetValue(role, out var cached)) return cached;

        string result;
        try
        {
            // 统一走分配器那两个入口（它们已经带夹紧），保证帮助页写的和真正会出的一致
            int maxCount = Light.Roles.Assignment.StandardRoleAllocator.GetMaxCount(role);
            int chance = Light.Roles.Assignment.StandardRoleAllocator.GetChance(role);
            int guaranteed = role.Allocation.GuaranteedCount;

            if (maxCount <= 0)
            {
                result = role.Name + ": " + Language.Translate("help.overview.noAssign", "不参与分配");
            }
            else
            {
                if (guaranteed > maxCount) guaranteed = maxCount;

                string text = $"{role.Name} × {maxCount}";
                if (guaranteed > 0)
                    text += $" ({Language.Translate("help.overview.guaranteed", "必出")} {guaranteed})";
                else if (chance < 100)
                    text += $" ({Language.Translate("help.overview.chance", "概率")} {chance}%)";
                result = text;
            }
        }
        catch (Exception ex)
        {
            LightLogger.LogError("HelpScreen.AllocLine", ex);
            result = Language.Translate("help.page.error", "该页面加载失败");
        }

        _allocCache[role] = result;
        return result;
    }

    private static string GetCategoryName(RoleCategory category) => category switch
    {
        RoleCategory.Impostor => Language.Translate("role.category.impostor", "内鬼"),
        RoleCategory.Neutral => Language.Translate("role.category.neutral", "中立"),
        _ => Language.Translate("role.category.crewmate", "船员"),
    };

    private static string GetBoolText(bool value) =>
        value ? Language.Translate("options.on", "开") : Language.Translate("options.off", "关");

    /// <summary>地图编号转名称</summary>
    private static string GetMapName(int mapId) => mapId switch
    {
        0 => Language.Translate("map.skeld", "飞船"),
        1 => Language.Translate("map.mira", "米拉"),
        2 => Language.Translate("map.polus", "波卢斯"),
        4 => Language.Translate("map.airship", "飞艇"),
        5 => Language.Translate("map.fungle", "真菌"),
        _ => mapId.ToString(),
    };

    /// <summary>击杀距离数值转文本</summary>
    private static string GetKillDistance(string value) => value switch
    {
        "0" => Language.Translate("killDistance.short", "短"),
        "1" => Language.Translate("killDistance.medium", "中"),
        "2" => Language.Translate("killDistance.long", "长"),
        _ => value,
    };
}
