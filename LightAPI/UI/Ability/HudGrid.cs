using System;
using System.Collections.Generic;
using LightInDark.Events;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LightInDark.UI.Ability
{
    public class HudGrid
    {
        private const int MaxColumns = 3;

        public static HudGrid Instance { get; private set; }

        private readonly List<HudContent>[] _contents = { new List<HudContent>(), new List<HudContent>() };
        private Transform _holder;
        private Transform _staticHolder;
        private int _nextSubPriority;

        public bool IsAlive => _holder != null && _staticHolder != null && HudManager.Instance != null &&
            _holder.parent == HudManager.Instance.transform;

        public static HudGrid Ensure()
        {
            if (Instance != null && Instance.IsAlive) return Instance;

            var hud = HudManager.Instance;
            if (hud == null) return null;
            if (hud.UseButton == null) return null;
            if (hud.UseButton.transform.parent == null) return null;

            var grid = new HudGrid();
            grid.Initialize(hud);
            Instance = grid.IsAlive ? grid : null;
            return Instance;
        }

        private void Initialize(HudManager hud)
        {
            try
            {
                // UseButton 的父级可能就是整个 HUD。只接管按钮，不归零或删除共享父级的锚点。
                var vanillaParent = hud.UseButton.transform.parent;
                var arrange = vanillaParent.GetComponent<GridArrange>();
                if (arrange != null) arrange.enabled = false;
                _holder = new GameObject("LightActionButtons").transform;
                _holder.SetParent(hud.transform, false);
                _holder.gameObject.layer = hud.UseButton.gameObject.layer;

                _staticHolder = new GameObject("StaticButtons").transform;
                _staticHolder.SetParent(hud.transform, false);
                _staticHolder.gameObject.layer = _holder.gameObject.layer;
                _staticHolder.localPosition = new Vector3(0f, 0f, -90f);

                RegisterVanilla(hud.UseButton, 1000);
                RegisterVanilla(hud.PetButton, 1000);
                RegisterVanilla(hud.SabotageButton, 998);
                RegisterVanilla(hud.ReportButton, 999);
                RegisterVanilla(hud.ImpostorVentButton, 997);
                RegisterVanilla(hud.KillButton, -1, true);

                try
                {
                    LightInDark.Core.LightLogger.Log(
                        $"[HudGrid] vanilla scales ability={hud.AbilityButton?.transform.lossyScale} " +
                        $"kill={hud.KillButton?.transform.lossyScale} use={hud.UseButton?.transform.lossyScale} " +
                        $"vent={hud.ImpostorVentButton?.transform.lossyScale} report={hud.ReportButton?.transform.lossyScale}");
                }
                catch { }
            }
            catch (Exception ex) { Core.LightLogger.LogError("[HudGrid.Initialize]", ex); }
        }

        private void RegisterVanilla(Component button, int priority, bool asKillButton = false)
        {
            if (button == null) return;
            var target = button.gameObject;
            if (target == null) return;

            var content = new HudContent(target);
            content.SetPriority(priority);
            content.ActiveFunc = () => target != null && target.activeSelf;
            if (asKillButton) content.MarkAsKillButtonContent();
            RegisterContent(content, false);
        }

        public void RegisterContent(HudContent content, bool toLeft)
        {
            if (content == null || !content.IsAlive) return;
            try
            {
                foreach (var side in _contents)
                    if (side.Exists(c => c.Transform == content.Transform)) return;
                _contents[toLeft ? 0 : 1].Add(content);
                content.SetSide(toLeft);
                content.UpdateSubPriority(_nextSubPriority++);

                var parent = content.IsStaticContent ? _staticHolder : _holder;
                if (parent != null && content.Transform.parent != parent)
                {
                    var source = content.Transform.parent;
                    content.Transform.SetParent(parent, true);
                    // 紧凑模式下后创建的按钮也应随网格一起缩放。
                    if (source != _holder && source != _staticHolder)
                        content.Transform.localScale = Vector3.Scale(content.Transform.localScale, parent.localScale);
                }
                // 只禁用被网格管理的按钮自身的布局驱动，保留 HUD/菜单的自适应布局。
                var aspect = content.Transform.GetComponent<AspectPosition>();
                if (aspect != null) aspect.enabled = false;
            }
            catch { }
        }

        public void Tick()
        {
            if (!IsAlive)
            {
                if (Instance == this) Instance = null;
                return;
            }

            try
            {
                Layout();

                foreach (var side in _contents)
                    foreach (var content in side)
                        content.Tick();
            }
            catch { }
        }

        private void Layout()
        {
            // ★ 第 5 批：小 HUD → 整个按钮阵缩放（**只在档位变化时写一次**，避免每帧写 transform，§4.4）
            //   ⚠️ HudGrid 本身不是 MonoBehaviour（每帧由 HudGridTicker 驱动），
            //      所以要缩的是它保存的 `_holder`（= `UseButton.transform.parent` ✓）
            try
            {
                float want = HudContent.SmallHud ? HudContent.SmallHudScale : 1f;
                if (_holder != null && Mathf.Abs(_holder.localScale.x - want) > 0.001f)
                {
                    _holder.localScale = new Vector3(want, want, 1f);
                    if (_staticHolder != null) _staticHolder.localScale = new Vector3(want, want, 1f);
                    LightInDark.Core.LightLogger.Log($"[HudGrid] 小 HUD={(HudContent.SmallHud ? "开" : "关")} → 按钮阵缩放 {want:0.##}");
                }
            }
            catch { }

            int columns = Math.Clamp((int)(HudContent.EdgeRight + 0.5f), 1, MaxColumns);
            bool inMeeting = MeetingHud.Instance != null || ExileController.Instance != null;
            for (int side = 0; side < _contents.Length; side++)
            {
                var list = _contents[side];
                list.RemoveAll(c => !c.IsAlive);

                list.Sort((a, b) =>
                {
                    int group = a.LayoutGroup.CompareTo(b.LayoutGroup);
                    if (group != 0) return group;
                    int priority = b.Priority.CompareTo(a.Priority);
                    return priority != 0 ? priority : a.SubPriority.CompareTo(b.SubPriority);
                });

                if (list.Count == 0) continue;

                int killSlot = -1;
                int slot = 0;
                foreach (var content in list)
                {
                    if (!content.IsActive || !content.IsActiveInHierarchy || (inMeeting && !content.IsStaticContent)) continue;
                    if (content.OccupiesLine)
                    {
                        if (slot % columns != 0) slot = (slot / columns + 1) * columns;
                        content.CurrentPos = new Vector2(0, slot / columns);
                        slot += columns;
                        continue;
                    }
                    if (killSlot < 0 && content.MarkedAsKillButtonContent)
                    {
                        killSlot = slot + columns;
                        content.CurrentPos = new Vector2(0, killSlot / columns);
                        continue;
                    }
                    // 末行也按完整格子换行，不能压缩点击区域或覆盖击杀键。
                    if (slot == killSlot) slot++;
                    content.CurrentPos = new Vector2(slot % columns, slot / columns);
                    slot++;
                }
            }
        }
    }

    public class HudContent
    {
        private const float FollowSpeed = 5.2f;

        private readonly GameObject _gameObject;
        private int _priority;
        private int _subPriority;
        private bool _lastLine;
        private bool _placed;
        private bool _wasActive;

        public HudContent(GameObject gameObject)
        {
            _gameObject = gameObject;
            CurrentPos = new Vector2(-1f, -1f);
        }

        public Vector2 CurrentPos { get; set; }
        public bool OccupiesLine;
        public bool IsStaticContent;
        public bool MarkedAsKillButtonContent { get; private set; }
        public bool IsLeftSide { get; private set; }
        public Func<bool> ActiveFunc;

        public bool IsAlive => _gameObject != null;
        public Transform Transform => _gameObject != null ? _gameObject.transform : null;

        public int Priority => (OccupiesLine ? 20000 : MarkedAsKillButtonContent ? 10000 : 0) + _priority;
        public int SubPriority => _subPriority;
        internal int LayoutGroup => OccupiesLine ? 0 : MarkedAsKillButtonContent ? 1 : ShouldBeInLastLine ? 3 : 2;

        public bool ShouldBeInLastLine
        {
            get => !OccupiesLine && _lastLine;
            set => _lastLine = value;
        }

        public bool IsActive => ActiveFunc != null
            ? ActiveFunc()
            : _gameObject != null && _gameObject.activeSelf;

        public bool IsActiveInHierarchy => _gameObject != null && _gameObject.activeInHierarchy;

        // =====================================================================
        //  第 5 批：**按钮自动排版优化**（用户 2026-10-06 点名的"自己的特色"）
        //  照抄 Nebula 的两项（`NebulaPluginNova\Modules\HudGrid.cs`）：
        //    ① 小 HUD：整个按钮阵缩到 0.72 倍 + 换一套边距公式（Nebula :55-66 / :210-226）
        //    ② 排列档位：把按钮整体/左侧一列抬高 0.85（Nebula :234-235）
        //  ⚠️ 两者都由**配置项**驱动，**默认关闭/0 档 = 与改动前逐字节一致** ✓（纯增量）
        // =====================================================================

        /// <summary>小 HUD 时的整体缩放（与 Nebula 一致 = 0.72）。</summary>
        internal const float SmallHudScale = 0.72f;

        /// <summary>排列档位带来的抬高量（与 Nebula 一致 = 0.85）。</summary>
        internal const float ArrangementRaiseY = 0.85f;

        /// <summary>是否启用"小 HUD"布局（设置菜单 → Light 页签 → HUD 紧凑化，默认关 ✓）。</summary>
        internal static bool SmallHud => HudLayoutSettings.Compact;

        /// <summary>按钮排列档位（设置菜单 → Light 页签 → 按钮排列：0=默认 1=只抬高左侧 2=全部抬高 ✓）。</summary>
        internal static int Arrangement => HudLayoutSettings.Arrangement;

        /// <summary>
        /// 右边距（Nebula `HudContent.EdgeX` 的等价物）。
        /// ★ 第 5 批：加了**小 HUD** 分支 —— 用户开了"小 HUD"时整个按钮阵会缩到 0.72 倍，
        ///   边距也必须跟着换公式，否则缩完之后会飘到屏幕外（Nebula `HudGrid.cs:210-226`）✓
        /// </summary>
        internal static float EdgeRight => Math.Max(0.5f, (SmallHud ? 3f / SmallHudScale : 3f) *
            Screen.width / Math.Max(1, Screen.height) - (SmallHud ? 0.67f : 0.8f));

        /// <summary>下边距（Nebula `HudContent.EdgeY` 的等价物，普通 HUD = -2.3f ✓）。</summary>
        private static float EdgeBottom => SmallHud
            ? -(3.0f / SmallHudScale - 0.65f)
            : -2.3f;

        public Vector3 TargetLocalPos => new Vector3(
            (EdgeRight - CurrentPos.x) * (IsLeftSide ? -1f : 1f),
            EdgeBottom + CurrentPos.y + ArrangementOffsetY,
            CurrentPos.x * 0.05f);

        /// <summary>按钮排列档位带来的整体抬高量（0 = 不动 ✓ 默认）。</summary>
        private float ArrangementOffsetY
        {
            get
            {
                if (Arrangement == 0) return 0f;
                if (MeetingHud.Instance != null) return 0f;        // 会议里不抬高（原版布局优先）✓
                if (Arrangement == 2) return ArrangementRaiseY;    // 全部抬高
                return IsLeftSide ? ArrangementRaiseY : 0f;        // 只抬高左侧那一列
            }
        }

        public HudContent SetPriority(int priority)
        {
            _priority = priority;
            return this;
        }

        public HudContent UpdateSubPriority(int subPriority)
        {
            _subPriority = subPriority;
            return this;
        }

        public HudContent MarkAsKillButtonContent(bool mark = true)
        {
            MarkedAsKillButtonContent = mark;
            return this;
        }

        public HudContent SetSide(bool toLeft)
        {
            IsLeftSide = toLeft;
            return this;
        }

        public void Tick()
        {
            var transform = Transform;
            if (transform == null) return;

            if (!_gameObject.activeSelf)
            {
                _wasActive = false;
                _placed = false;
                CurrentPos = new Vector2(-1f, -1f);
                return;
            }

            if (!_wasActive)
            {
                _wasActive = true;
                _placed = false;
                // Layout 已在本帧分配了位置，不能在按钮重新显示时丢掉它。
            }

            if (CurrentPos.x < 0f) return;

            var target = TargetLocalPos;
            if (!_placed || Math.Abs(transform.localPosition.x - target.x) >= 0.99f ||
                Math.Abs(transform.localPosition.y - target.y) >= 0.99f)
            {
                transform.localPosition = target;
                _placed = true;
            }
            else
            {
                transform.localPosition += (target - transform.localPosition) * Mathf.Clamp01(Time.deltaTime * FollowSpeed);
            }
        }
    }

    [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
    internal static class HudGridTicker
    {
        // 大厅里的 Use/Pet 也需要布局；不能只依赖 Started 状态才派发的游戏事件。
        [HarmonyPriority(Priority.Last)]
        public static void Postfix()
        {
            HudGrid.Instance?.Tick();
        }
    }
}
