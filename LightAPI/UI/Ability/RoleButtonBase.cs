using System;
using AmongUs.GameOptions;
using LightInDark.Audio;
using LightInDark.Core;
using LightInDark.Game;
using LightInDark.Roles;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LightInDark.UI.Ability
{
    /// <summary>
    /// 按钮内部抽象基类。四种公开按钮（普通/持续/会议目标/会议右下角）共享的骨架：
    /// 绑定职业与玩家、冷却计时、使用次数、可见性/可用性、以及 SFX 调用点。
    ///
    /// SFX 调用点（播放实现 TODO，见 <see cref="SfxManager"/>）：
    ///  - <see cref="PlayOnClickSFX"/>：点击时调用
    ///  - <see cref="PlayCooldownReadySFX"/>：冷却归零时调用
    /// </summary>
    public abstract class RoleButtonBase : ILifespan, IGameOperator, IReleasable, IAbilityButton
    {
        protected readonly RuntimeRoleTemplate _role;
        protected readonly Player _player;
        protected readonly RoleButtonConfig _config;
        protected Action _onClick;

        protected GameObject _gameObject;
        public AbilityTimer CooldownTimer { get; } = new(0f);
        public virtual IAbilityTimer CurrentTimer => CooldownTimer;
        protected float _cooldownTimer { get => CooldownTimer.Remaining; set => CooldownTimer.SetRemaining(value); }
        protected bool _inCooldown { get => CooldownTimer.IsProgressing; set { if (value) CooldownTimer.Resume(); else CooldownTimer.Pause(); } }
        protected bool _hudActive = true;
        protected int _usesLeft;
        private bool _released;
        private bool _createdOnce;

        private const float MouseClickRadius = 150f;
        private const float FlashInterval = 0.9f;

        private SpriteRenderer _flashRenderer;
        private float _flashAlpha = -1f;
        private float _nextFlashAt;

        private SpriteRenderer _brokenRenderer;
        private bool _broken;

        private GameObject _usesIcon;
        private TextMeshPro _usesIconText;
        private TextMeshPro _keyHint;
        protected RoleButtonBase(RuntimeRoleTemplate role, Player player, RoleButtonConfig config, Action onClick)
        {
            _role = role;
            _player = player;
            _config = config ?? new RoleButtonConfig();
            _onClick = onClick;
            _usesLeft = _config.MaxUses;
            CooldownTimer.SetDuration(Math.Max(0f, _config.Cooldown));
            CooldownTimer.Completed += OnCooldownFinished;
        }

        /// <summary>所属职业运行时实例。</summary>
        public RuntimeRoleTemplate Role => _role;
        public Predicate<float> CanRunCooldown => _config.CanRunCooldown;
        /// <summary>绑定的玩家。</summary>
        public Player MyPlayer => _player;

        /// <summary>是否属于本地玩家。</summary>
        public bool AmOwner => _player?.AmOwner ?? false;

        /// <summary>按钮 GameObject 是否已销毁。</summary>
        public bool IsDeadObject => _released;
        public bool HasUI => _gameObject != null;
        public float CooldownRemaining => _cooldownTimer;

        /// <summary>是否处于冷却。</summary>
        public bool IsInCooldown => _inCooldown;

        /// <summary>剩余使用次数。</summary>
        public int UsesLeft => _usesLeft;

        /// <summary>是否限制使用次数。</summary>
        public bool HasLimitedUses => _config.MaxUses > 0;

        /// <summary>当前是否可见。</summary>
        public bool IsVisible => _gameObject != null && _gameObject.activeSelf;

        /// <summary>点击回调（可整体替换）。</summary>
        public Action OnClick { set => _onClick = value; }

        // =====================================================================
        // SFX 调用点（TODO：播放实现见 SfxManager）
        // =====================================================================

        /// <summary>点击音效调用点。</summary>
        protected void PlayOnClickSFX()
        {
            try { SfxManager.Play(_config.OnClickSFX); }
            catch (Exception ex) { LightLogger.LogWarning($"[RoleButton] 点击音效失败: {ex.Message}"); }
        }

        /// <summary>冷却完成音效调用点。</summary>
        protected void PlayCooldownReadySFX()
        {
            try { SfxManager.Play(_config.CooldownReadySFX); }
            catch (Exception ex) { LightLogger.LogWarning($"[RoleButton] 冷却音效失败: {ex.Message}"); }
        }

        // =====================================================================
        // 生命周期（子类实现 UI）
        // =====================================================================

        /// <summary>子类覆写：创建 UI 并绑定点击。</summary>
        protected abstract void CreateUI();

        /// <summary>子类覆写：销毁 UI。</summary>
        protected virtual void DestroyUI()
        {
            if (_gameObject != null)
            {
                Object.Destroy(_gameObject);
                _gameObject = null;
            }
        }

        /// <summary>创建按钮（由 RoleButtonManager 调用）。</summary>
        internal void Create()
        {
            try
            {
                if (_released || HasUI) return;
                // 预热点击/冷却音效：避免首次播放的异步解码延迟导致第一次点击无声
                SfxManager.Warmup(_config.OnClickSFX);
                SfxManager.Warmup(_config.CooldownReadySFX);

                CreateUI();
                PrepareVisuals();
                if (!_createdOnce && _config.StartOnCooldown && _config.Cooldown > 0f) StartCooldown();
                _createdOnce = true;

                // ★ 诊断：按钮系统以前**只在出错时**打日志 → 出问题时完全没线索（AGENTS §4.8）。
                //   这里把"建成了没有 / 建在哪 / 冷却与次数"打出来：
                //   · `_gameObject == null` 说明 CreateUI 悄悄没建出东西 → 按钮永远不出现，这是最难查的一种。
                string code = _role != null ? _role.CodeName : "?";
                if (_gameObject == null)
                {
                    LightLogger.LogWarning($"[RoleButton] {GetType().Name}({code}) 创建后 **没有 GameObject** —— " +
                                           "CreateUI 没建出东西，按钮不会出现在 HUD 上");
                }
                else
                {
                    LightLogger.Log($"[RoleButton] {GetType().Name}({code}) 已创建：" +
                                    $"pos={_gameObject.transform.localPosition} active={_gameObject.activeSelf} " +
                                    $"冷却={_config.Cooldown}s 次数={(_config.MaxUses > 0 ? _config.MaxUses.ToString() : "∞")} " +
                                    $"标签={_config.Label}");
                }
            }
            catch (Exception ex)
            {
                DestroyUI();
                LightLogger.LogError("[RoleButtonBase.Create]", ex);
            }
        }

        /// <summary>每帧更新（由 RoleButtonManager 驱动）。</summary>
        public virtual void Update()
        {
            if (IsDeadObject || !HasUI) return;
            try
            {
                // ★ 冷却推进（抽成 TickCooldown —— 效果型按钮在效果期间也要调它 ✓）
                TickCooldown();
                _config.OnUpdate?.Invoke(this);

                // ② UI 刷新：**唯一出口** ✓
                //    （对齐 Nebula `ModAbilityButtonImpl.UpdateVisibility()` 的形状 ——
                //      子类只要覆写 `Refresh()` 就能整体接管刷新顺序，
                //      不必再各自拼 "Visibility → Usability → 进度 → 补色" 这种序列 ✗）
                Refresh();

                // ③ 输入（不属于 UI 刷新，单独走）
                UpdateHotkey();
                UpdateSubHotkey();
                UpdateMouseClick();
            }
            catch (Exception ex)
            {
                LightLogger.LogWarning($"[RoleButtonBase.Update] {ex.Message}");
            }
        }

        /// <summary>
        /// **冷却推进**（从 `Update()` 抽出，供效果型按钮在效果期间复用 ✓）。
        ///
        /// 推进条件 = 三者同时满足：
        ///   ① `ShouldTickCooldown()` —— 用不了技能的场合（管道 / 会议 / 放逐 / 开场 / 非白名单小游戏）不走 ✓
        ///   ② `_config.CanRunCooldown` —— 按钮级可配谓词（对面 merge 进来的，默认 = 原版 `IsKillTimerEnabled`）✓
        ///   ③ 真的在冷却中 ✓
        ///
        /// ⚠️ 2026-10-06 用户报「点击后进入 CD，但 **CD 不转**」——
        ///    根因：`EffectButton` 原来在效果期间走自己的分支、**完全不推冷却** ✗
        ///    → 持续型效果（`EffectDuration &lt;= 0`）期间 CD **永远不走**（表现就是 CD 卡住）✗
        /// </summary>
        protected void TickCooldown()
        {
            try
            {
                if (!_inCooldown) return;

                bool tickGate = ShouldTickCooldown();
                bool configGate = _config.CanRunCooldown?.Invoke(_cooldownTimer) ?? true;

                // ★ 取证：冷却期间每秒打一条（上限 12 条 ✓），把每个闸门的真实取值打出来 ——
                //   用户报「CD 不转」时，这一条就能指出到底卡在哪个条件上 ✓（AGENTS §4.8）
                DiagnoseCooldown(tickGate, configGate);

                if (!tickGate) return;
                if (!configGate) return;

                CooldownTimer.Tick(Time.deltaTime);
            }
            catch (Exception ex)
            {
                LightLogger.LogWarning($"[RoleButtonBase.TickCooldown] {ex.Message}");
            }
        }

        /// <summary>冷却推进诊断（每秒一条、最多 12 条 ✓）。</summary>
        private void DiagnoseCooldown(bool tickGate, bool configGate)
        {
            try
            {
                if (_diagCooldownCount >= 12) return;
                if (Time.unscaledTime - _diagCooldownLast < 1f) return;
                _diagCooldownLast = Time.unscaledTime;
                _diagCooldownCount++;

                var c = _player?.Control;
                if (c == null) c = PlayerControl.LocalPlayer;

                bool inVent = false, meeting = false, intro = false, movable = false, killTimer = false;
                string mini = "null";
                try { if (c != null) { inVent = c.inVent; movable = c.moveable; killTimer = c.IsKillTimerEnabled; } } catch { }
                try { meeting = MeetingHud.Instance != null; } catch { }
                try { intro = IntroCutscene.Instance != null; } catch { }
                try { var mg = Minigame.Instance; if (mg != null) mini = mg.GetType().Name; } catch { }

                LightLogger.LogVerbose($"[CD] {GetType().Name}({_config.Label}) 剩余={_cooldownTimer:0.00}/{_config.Cooldown:0.00} " +
                                $"推进={tickGate} 配置谓词={configGate} | inVent={inVent} moveable={movable} " +
                                $"killTimer={killTimer} 会议={meeting} 开场={intro} 小游戏={mini}");
            }
            catch { }
        }

        private int _diagCooldownCount;
        private float _diagCooldownLast;

        /// <summary>
        /// **单一 UI 刷新出口**（第 4 批）。
        ///
        /// 顺序固定为：显示/隐藏 → 可用性（灰/亮）→ 冷却进度环 → 闪白。
        /// ⚠️ 子类要在"可用性写完之后"补东西（例如 `EffectButton` 的绿色提示 ——
        ///    `SetEnabled()` 会写 `buttonLabelText.color`，晚写才能生效 §4.4），
        ///    **覆写本方法并在 `base.Refresh()` 之后写**即可 ✓ 不用再去改 `Update()` 的调用序列 ✓
        /// </summary>
        protected virtual void Refresh()
        {
            UpdateVisibility();
            UpdateUsability();
            UpdateCooldownDisplay();
            UpdateFlash();
            UpdateKeyHint();
        }

        /// <summary>
        /// **冷却是否应当推进** —— 对齐 Nebula 的谓词（新版 `TimerImpl.SetAsAbilityCoolDown()` /
        /// 老版 `Nebula\Helpers.cs:35-68` 的 `ProceedTimer`，后者第 46 行就是 `if (LocalPlayer.inVent) return false;`）。
        ///
        /// 依据：原版 `PlayerControl.CanMove`（19.0 `PlayerControl.cs:23-27`）本身就要求
        /// `<c>!inVent &amp;&amp; !Minigame &amp;&amp; !MeetingHud &amp;&amp; !ExileController &amp;&amp; !IntroCutscene</c>` 等等 ——
        /// 这些场合玩家**根本用不了技能**，所以 CD 也不该前进 ✓
        /// （用户 2026-10-06 报的「管道里技能能走 CD」就是这条谓词缺失的直接后果 ✓）
        ///
        /// ⚠️ 小游戏做了**白名单**：做任务时（`MyNormTask`）以及开关/门卡/生命体征小游戏里
        ///    Nebula 是**允许继续走 CD** 的 ✓（否则做个任务回来 CD 白等 ✗）—— 这里照抄同一份白名单 ✓
        /// ⚠️ 想改某个职业的行为，覆写本方法即可 ✓
        /// </summary>
        protected virtual bool ShouldTickCooldown()
        {
            try
            {
                var control = _player?.Control;
                if (control == null) control = PlayerControl.LocalPlayer;
                if (control == null) return true;                 // 拿不到就当正常（宁可正常走 CD，也别卡死）

                var data = control.Data;
                if (data == null) return false;                   // 数据没就绪：先别走
                if (data.IsDead || data.Disconnected) return false;

                // —— 用不了技能的场合（照抄 PlayerControl.CanMove 的那几条）——
                if (control.inVent) return false;                  // ★ 通风管（用户报的那条）
                if (control.shapeshifting) return false;
                if (MeetingHud.Instance != null) return false;      // 会议
                if (ExileController.Instance != null) return false; // 放逐动画
                if (IntroCutscene.Instance != null) return false;   // 开场动画
                if (PlayerCustomizationMenu.Instance != null) return false;

                var hud = HudManager.Instance;
                if (hud != null && hud.IsIntroDisplayed) return false;

                // —— 小游戏：白名单内仍然推进（与 Nebula 一致）——
                var minigame = Minigame.Instance;
                if (minigame != null && !IsCooldownAllowedMinigame(minigame)) return false;

                return true;
            }
            catch (Exception ex)
            {
                LightLogger.LogWarning($"[RoleButtonBase.ShouldTickCooldown] {ex.Message}");
                return true;
            }
        }

        /// <summary>
        /// 冷却在小游戏里是否照常推进（Nebula 的白名单：做任务 + 开关 + 门卡 + 生命体征）。
        /// ⚠️ 用 `TryCast`（AGENTS §4.2.0：IL2CPP 下 `is` 判断会静默为 false ✗）
        /// </summary>
        private static bool IsCooldownAllowedMinigame(Minigame minigame)
        {
            try
            {
                if (minigame == null) return false;
                if (minigame.MyNormTask != null) return true;                       // 普通任务
                if (minigame.TryCast<SwitchMinigame>() != null) return true;
                if (minigame.TryCast<IDoorMinigame>() != null) return true;
                if (minigame.TryCast<VitalsMinigame>() != null) return true;
                return false;
            }
            catch { return false; }
        }

        /// <summary>冷却归零时的处理（子类可覆写，默认播放冷却完成音效）。</summary>
        protected virtual void OnCooldownFinished()
        {
            PlayCooldownReadySFX();
            // 清掉残留的进度遮罩与倒计时数字
            var action = Button;
            if (action != null)
            {
                try
                {
                    action.SetCooldownFill(0f);
                    if (action.cooldownTimerText != null)
                        action.cooldownTimerText.gameObject.SetActive(false);
                }
                catch { }
            }
        }

        /// <summary>
        /// 克隆体上的 ActionButton（无则为 null）。
        ///
        /// ⚠️ **必须缓存**：这个属性每帧被 `UpdateUsability` / `UpdateCooldownDisplay` 读好几次，
        ///    原来每次都 `GetComponent<ActionButton>()`（IL2CPP 下是跨托管/原生边界的查找，很贵）。
        ///    Nebula 的按钮实现也是缓存的（`ModAbilityButtonImpl` / `CustomButton`）。
        /// ⚠️ 缓存失效时（对象被销毁成假 null，见 AGENTS §4.6.1）这里会用 Unity 的 `!=` 判出来并重新取 ✓
        /// </summary>
        protected ActionButton Button
        {
            get
            {
                if (_actionButton != null) return _actionButton;
                _actionButton = _gameObject != null ? _gameObject.GetComponent<ActionButton>() : null;
                return _actionButton;
            }
        }

        private ActionButton? _actionButton;

        /// <summary>上次处理点击的帧号（同一帧只处理一次）。</summary>
        /// <summary>
        /// 上次点击的帧号（**同一帧去重**，AGENTS §13.3）。
        /// ⚠️ 必须是 `protected`：`EffectButton` 覆写了 `HandleClick`，也要用同一套去重 ✓
        ///    （2026-10-06 用户报"按钮可以点两次"的根因就是子类覆写时漏掉了这一步 ✗）
        /// </summary>
        protected int _lastClickFrame = -1;

        /// <summary>
        /// 让**运行期新建**的渲染器继承克隆体的排序层级（AGENTS §4.3）。
        ///
        /// `GameObject.layer` 决定哪台相机渲染、`sortingLayerID/sortingOrder` 决定前后顺序；
        /// 新 `AddComponent&lt;SpriteRenderer&gt;()` 默认是"Default 层 + order 0"，
        /// 在别的相机/排序层下就可能被底板或图标盖住（表现：闪白/破损图标"看不见"，但逻辑在跑）。
        /// </summary>
        private void InheritSortingFromButton(SpriteRenderer sr, int orderBias)
        {
            try
            {
                if (sr == null || _gameObject == null) return;

                SpriteRenderer? reference = null;
                foreach (var r in _gameObject.GetComponentsInChildren<SpriteRenderer>(true))
                {
                    if (r == null || ReferenceEquals(r, sr) || !r.enabled) continue;
                    reference = r;
                    break;
                }
                if (reference == null) return;

                sr.sortingLayerID = reference.sortingLayerID;
                sr.sortingOrder = reference.sortingOrder + orderBias;
            }
            catch (Exception ex)
            {
                LightLogger.LogWarning($"[RoleButton] 继承排序层级失败: {ex.Message}");
            }
        }

        /// <summary>
        /// **干掉克隆体自带的 `TextTranslatorTMP`**（AGENTS §5.2 同类坑，本工程已经踩过 6 次）。
        ///
        /// 它会在第一次 `SetActive(true)` 时跑 `Start()` → `ResetText()`，按 `StringNames` 把文字
        /// **改回原版串**；之后换语言还会再刷一次。于是我们 `ApplyConfig` 设的 `Label` / `LabelKey`
        /// 全部失效（表现就是"按钮文字不对 / 一换语言就变回英文"）。
        /// Nebula 也是显式处理这个组件（`ModAbilityButtonImpl` 里 `enabled = false`、`CustomButton` 里 Destroy）。
        /// </summary>
        protected void KillTextTranslator()
        {
            if (_gameObject == null) return;
            try
            {
                var count = 0;
                foreach (var t in _gameObject.GetComponentsInChildren<TextTranslatorTMP>(true))
                {
                    if (t == null) continue;
                    t.enabled = false;          // 先禁用：Start() 不会再跑
                    UnityEngine.Object.Destroy(t);  // 再销毁，双保险
                    count++;
                }
                if (count > 0) LightLogger.Log($"[RoleButton] {GetType().Name} 已清理 {count} 个 TextTranslatorTMP（防止文字被改回原版串）");
            }
            catch (Exception ex)
            {
                LightLogger.LogWarning($"[RoleButton] 清理 TextTranslatorTMP 失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 刷新冷却显示（进度遮罩 + 倒计时数字）。
        /// 子类可覆写以自定义 CD 表现（如持续效果期间改显效果时长）。
        /// </summary>
        protected virtual void UpdateCooldownDisplay()
        {
            if (!_inCooldown || CooldownTimer.Duration <= 0f) return;
            var action = Button;
            if (action == null) return;
            try { action.SetCoolDown(_cooldownTimer, CooldownTimer.Duration); }
            catch (Exception ex) { LightLogger.LogWarning($"[RoleButton] 冷却显示失败: {ex.Message}"); }
        }

        /// <summary>开始冷却。</summary>
        public void StartCooldown()
        {
            CooldownTimer.SetDuration(Math.Max(0f, _config.Cooldown));
            CooldownTimer.Start();
            if (!_inCooldown) return;
            var action = Button;
            if (action != null && action.cooldownTimerText != null)
                action.cooldownTimerText.gameObject.SetActive(true);
        }

        /// <summary>立即结束冷却。</summary>
        public void StopCooldown()
        {
            _cooldownTimer = 0f;
            _inCooldown = false;
            OnCooldownFinished();
        }

        /// <summary>全局 HUD 激活状态（SetHudActive 调用）。</summary>
        public void SetHudActive(bool active)
        {
            _hudActive = active;
        }

        /// <summary>直接设置可见性。</summary>
        public void SetVisible(bool visible)
        {
            if (_gameObject != null) _gameObject.SetActive(visible);
        }

        /// <summary>计算应否显示（子类可覆写）。</summary>
        protected virtual bool ShouldShow
        {
            get
            {
                // ★ 地图打开时不该显示（原版 HUD 按钮这时都被藏起来）。
                //   Nebula 的 HudGrid 也是这么做的：`content.ActiveFunc = () => obj.activeSelf && !AmongUsUtil.MapIsOpen`
                if (MapBehaviour.Instance != null && MapBehaviour.Instance.IsOpen) return false;

                if (_config.AlwaysShow) return _hudActive && _player.IsLocal && _config.CanShow();
                return _hudActive && _player.IsLocal && !_player.IsDead
                    && MeetingHud.Instance == null && _config.CanShow();
            }
        }

        protected void UpdateVisibility()
        {
            if (_gameObject == null) return;
            bool shouldShow = ShouldShow;
            if (_gameObject.activeSelf != shouldShow)
                _gameObject.SetActive(shouldShow);
        }

        /// <summary>计算应否可用（子类可覆写）。</summary>
        protected virtual bool ShouldBeUsable
            => !_broken && _config.CanUse() && !_inCooldown && (!HasLimitedUses || _usesLeft > 0);

        protected void UpdateUsability()
        {
            if (_gameObject == null || !_gameObject.activeSelf) return;
            var action = Button;      // ★ 走缓存（原来每帧 GetComponent<ActionButton>()）
            if (action == null) return;
            if (ShouldBeUsable) action.SetEnabled();
            else action.SetDisabled();
        }

        /// <summary>
        /// 输入闸门：**小游戏 / 地图打开 / 会议中 / 聊天框聚焦**时都不该响应热键与鼠标点击。
        ///
        /// ⚠️ 原来热键只判 `activeSelf`（按钮还"显示着"就触发）→ 开会/看地图/做小游戏时按快捷键
        ///    照样把技能放出去。Nebula 用的是 `VirtualInput.KeyDownInGame` + `NebulaInput.SomeUiIsActive`。
        /// </summary>
        protected virtual bool InputBlocked()
        {
            try
            {
                if (HudLayoutSettings.IsModalOpen?.Invoke() == true) return true;
                if (Minigame.Instance != null) return true;
                if (MeetingHud.Instance != null && !_config.AllowDuringMeeting) return true;
                if (MapBehaviour.Instance != null && MapBehaviour.Instance.IsOpen) return true;

                var hud = HudManager.Instance;
                if (hud != null)
                {
                    var chat = hud.Chat;
                    if (chat != null && chat.freeChatField != null && chat.freeChatField.textArea != null
                        && chat.freeChatField.textArea.hasFocus) return true;
                }
            }
            catch { }
            return false;
        }

        protected void UpdateHotkey()
        {
            if (_config.Hotkey == KeyCode.None) return;
            if (_gameObject == null || !_gameObject.activeSelf) return;
            if (InputBlocked()) return;
            if (Input.GetKeyDown(_config.Hotkey))
                HandleClick();
        }

        protected void UpdateSubHotkey()
        {
            if (_config.SubHotkey == KeyCode.None || _config.SubAction == null) return;
            if (_gameObject == null || !_gameObject.activeSelf) return;
            if (InputBlocked()) return;
            if (Input.GetKeyDown(_config.SubHotkey))
                HandleSubClick();
        }

        protected void UpdateMouseClick()
        {
            if (!_config.UseByMouseClick) return;
            if (_gameObject == null || !_gameObject.activeSelf) return;
            if (!Input.GetMouseButtonDown(0)) return;
            if (InputBlocked()) return;

            var camera = Camera.main;
            if (camera == null) return;

            var buttonScreen = camera.WorldToScreenPoint(_gameObject.transform.position);
            var pointer = (Vector2)Input.mousePosition;
            if (Vector2.Distance(new Vector2(buttonScreen.x, buttonScreen.y), pointer) > MouseClickRadius) return;

            HandleClick();
        }

        protected virtual void HandleSubClick()
        {
            if (!CanAcceptInput || !ShouldBeUsable || InputBlocked()) return;
            if (_lastClickFrame == Time.frameCount) return;
            _lastClickFrame = Time.frameCount;

            PlayOnClickSFX();
            _config.SubAction?.Invoke();
        }

        protected void ApplyLabelType()
        {
            if (_gameObject == null) return;
            var label = Button?.buttonLabelText;
            var material = ResolveLabelMaterial(_config.LabelType);
            if (label != null && material != null) label.SetSharedMaterial(material);
        }

        private static Material ResolveLabelMaterial(ButtonLabelType type)
        {
            switch (type)
            {
                case ButtonLabelType.Impostor:
                    return RoleManager.Instance?.GetRole(RoleTypes.Shapeshifter)?.Ability?.FontMaterial;
                case ButtonLabelType.Utility:
                    return ResolveUseButtonMaterial(ImageNames.PolusAdminButton);
                case ButtonLabelType.Crewmate:
                    return RoleManager.Instance?.GetRole(RoleTypes.Engineer)?.Ability?.FontMaterial;
                default:
                    return ResolveUseButtonMaterial(ImageNames.UseButton);
            }
        }

        private static Material ResolveUseButtonMaterial(ImageNames image)
        {
            try
            {
                // ⚠️ 别用 `HudManager.Instance?.UseButton?...`（AGENTS §4.6.1）：
                //   HudManager 是 Unity 对象，场景切换后被销毁成假 null，`?.` 挡不住、访问属性会抛 ✗
                var hud = HudManager.Instance;
                if (hud == null) return null;
                var useButton = hud.UseButton;
                if (useButton == null) return null;

                var settings = useButton.fastUseSettings;
                if (settings == null) return null;

                var raw = settings[image];
                if (raw == null) return null;
                return raw.FontMaterial;
            }
            catch { return null; }
        }

        public bool IsBroken => _broken;

        public void PlayFlash()
        {
            if (_gameObject == null) return;
            var icon = Button?.graphic;
            if (icon == null || icon.sprite == null) return;

            try
            {
                if (_flashRenderer == null)
                {
                    var flash = new GameObject("Flash");
                    flash.transform.SetParent(_gameObject.transform, false);
                    flash.layer = _gameObject.layer;
                    flash.transform.localPosition = new Vector3(0f, 0f, -1f);
                    _flashRenderer = flash.AddComponent<SpriteRenderer>();
                    InheritSortingFromButton(_flashRenderer, 1);   // ★ 否则可能被图标盖住（闪白看不见）

                    var shader = Shader.Find("Sprites/Default");
                    if (shader != null) _flashRenderer.material = new Material(shader);
                }

                _flashRenderer.sprite = icon.sprite;
                _flashRenderer.gameObject.SetActive(true);
                _flashRenderer.transform.localScale = Vector3.one;
                _flashRenderer.color = new UnityEngine.Color(1f, 1f, 1f, 1f);
                _flashAlpha = 1f;
            }
            catch { }
        }

        private void UpdateFlash()
        {
            if (_gameObject == null) return;

            if (_config.FlashWhile != null && IsVisible && _config.FlashWhile())
            {
                _nextFlashAt -= Time.deltaTime;
                if (_nextFlashAt <= 0f)
                {
                    _nextFlashAt = FlashInterval;
                    PlayFlash();
                }
            }
            else
            {
                _nextFlashAt = 0f;
            }

            if (_flashRenderer == null || _flashAlpha < 0f) return;

            _flashAlpha -= Time.deltaTime * 1.5f;
            if (_flashAlpha <= 0f)
            {
                _flashAlpha = -1f;
                _flashRenderer.gameObject.SetActive(false);
                return;
            }

            _flashRenderer.color = new UnityEngine.Color(1f, 1f, 1f, _flashAlpha * 0.85f);
            _flashRenderer.transform.localScale = Vector3.one * (2f - _flashAlpha);
        }

        public void Break()
        {
            if (_broken) return;
            _broken = true;
            _config.OnBroken?.Invoke(this);

            try
            {
                if (_gameObject == null) return;

                var icon = Button?.graphic;
                if (icon != null) icon.enabled = false;

                if (_brokenRenderer == null)
                {
                    var broken = new GameObject("Broken");
                    broken.transform.SetParent(_gameObject.transform, false);
                    broken.layer = _gameObject.layer;
                    broken.transform.localPosition = Vector3.zero;
                    _brokenRenderer = broken.AddComponent<SpriteRenderer>();
                    InheritSortingFromButton(_brokenRenderer, 1);   // ★ 否则破损图标可能画在底板后面（看不见）
                }

                _brokenRenderer.sprite = _config.BrokenIcon != null
                    ? _config.BrokenIcon
                    : icon != null ? icon.sprite : null;
                _brokenRenderer.color = new UnityEngine.Color(0.32f, 0.32f, 0.32f, 0.85f);
                _brokenRenderer.gameObject.SetActive(true);
            }
            catch { }
        }

        public void ShowUsesIcon(string text)
        {
            try
            {
                if (_gameObject == null) return;

                if (_usesIcon == null)
                {
                    // ⚠️ 别用 `HudManager.Instance?.AbilityButton?...`（AGENTS §4.6.1，Unity 假 null）
                    var hud = HudManager.Instance;
                    var source = hud != null && hud.AbilityButton != null ? hud.AbilityButton.transform : null;
                    if (source == null || source.childCount <= 2)
                    {
                        // ⚠️ 原来是**空 catch + 静默 return**（补丁审查 #18）：次数图标建不出来时毫无痕迹
                        LightLogger.LogWarning($"[RoleButton] 次数图标跳过：原版 AbilityButton 结构不符（childCount={(source != null ? source.childCount : -1)}）");
                        return;
                    }

                    // ⚠️ `GetChild(2)` 是硬编码索引（审查 #18）：原版改结构就默默拿错东西。
                    //    这里**校验**拿到的模板里确实有 TMP**，没有就报警并放弃（不猜别的索引）。
                    var template = source.GetChild(2);
                    var templateTmp = template.GetComponentInChildren<TextMeshPro>(true);
                    if (templateTmp == null)
                    {
                        LightLogger.LogWarning("[RoleButton] 次数图标跳过：AbilityButton 第 3 个子物体里没有 TMP（原版结构可能变了）");
                        return;
                    }

                    _usesIcon = Object.Instantiate(template.gameObject, _gameObject.transform);
                    _usesIcon.name = "UsesIcon";
                    _usesIcon.transform.localScale = template.localScale;
                    _usesIcon.transform.localPosition = template.localPosition * 1.2f;

                    _usesIconText = _usesIcon.transform.childCount > 0
                        ? _usesIcon.transform.GetChild(0).GetComponent<TextMeshPro>()
                        : null;
                }

                _usesIcon.SetActive(true);
                UpdateUsesIcon(text);
            }
            catch { }
        }

        public void UpdateUsesIcon(string text)
        {
            if (_usesIconText != null) _usesIconText.SetText(text);
        }

        public void HideUsesIcon()
        {
            if (_usesIcon != null) _usesIcon.SetActive(false);
        }

        /// <summary>点击入口（子类可覆写；默认：可用性重算 → SFX → 回调 → 扣次数 → 冷却）。</summary>
        protected virtual void HandleClick()
        {
            try
            {
                if (!CanAcceptInput || InputBlocked()) return;
                // ⚠️⚠️ **每次点击都重算可用性**。
                //   原版 `PassiveButton.ReceiveClickDown` **不检查** `ActionButton.CanInteract()`，
                //   而我们替换了 OnClick —— 于是 `SetDisabled()` 只是改了颜色，
                //   "灰掉的 / 冷却中的 / 已 Break 的"按钮**照样能点**（用户看到的就是"点了还有效果"）。
                //   Nebula 的 `DoClick()` 同样每次重算（它注释里写着"发火时机与可见性更新时机会有偏差，所以这里重算"）。
                if (!ShouldBeUsable) return;

                var action = Button;
                if (action != null && !action.CanInteract()) return;

                // ⚠️ 同一帧去重：原版 PassiveButton 的 OnClick 与我们自己的 UpdateMouseClick（鼠标半径判定）
                //    **会在同一帧各触发一次** → 技能连放两次 / 次数扣两次。这里按帧号挡掉第二次。
                if (_lastClickFrame == Time.frameCount) return;
                _lastClickFrame = Time.frameCount;

                PlayOnClickSFX();
                _onClick?.Invoke();

                if (HasLimitedUses)
                {
                    _usesLeft--;
                    if (action != null) action.SetUsesRemaining(_usesLeft);
                }
                if (_config.Cooldown > 0f) StartCooldown();
            }
            catch (Exception ex)
            {
                LightLogger.LogWarning($"[RoleButtonBase.HandleClick] {ex.Message}");
            }
        }

        // =====================================================================
        // 释放
        // =====================================================================

        public virtual void Release()
        {
            if (_released) return;
            _released = true;
            try
            {
                DestroyUI();
                _onClick = null;
                _config.OnReleased?.Invoke(this);
            }
            catch (Exception ex)
            {
                LightLogger.LogWarning($"[RoleButtonBase.Release] {ex.Message}");
            }
        }

        void IGameOperator.OnReleased() => Release();

        protected virtual bool CanAcceptInput => !_released && _gameObject != null && _gameObject.activeInHierarchy && ShouldShow;
        public bool TryClick()
        {
            int previous = _lastClickFrame;
            HandleClick();
            return previous != _lastClickFrame;
        }
        public void SetUses(int remaining)
        {
            _usesLeft = Math.Max(0, remaining);
            var button = Button;
            if (button != null && HasLimitedUses) button.SetUsesRemaining(_usesLeft);
        }
        public void SetLabel(string label)
        {
            _config.Label = label ?? "";
            var button = Button;
            if (button != null) button.OverrideText(_config.ResolvedLabel);
        }
        public void SetIcon(Sprite icon)
        {
            _config.Icon = icon;
            var button = Button;
            if (button != null && button.graphic != null && icon != null)
            {
                button.graphic.sprite = icon;
                button.graphic.SetCooldownNormalizedUvs();
            }
        }
        protected void PrepareVisuals()
        {
            KillTextTranslator();
            ApplyLabelType();
            var button = Button;
            if (button == null) return;

            // ⚠️⚠️ 2026-10-10 用户报「AbilityButton 的字体和冷却字体均不对，用原版的」——
            //   根因就在这段：我们原来**强制**改了原版按钮的两个文字 ✗
            //     · `label.enableAutoSizing = false`  → 关掉了原版的自适应 → 字号/字重变了 ✗
            //     · `label.fontStyle |= FontStyles.Bold` → 原版标签**不是粗体** ✗
            //     · `cooldown.fontStyle |= FontStyles.Bold` → 冷却数字变粗 ✗（这就是"冷却字体不对"）
            //   → 现在：**两处都不碰** ✓ —— 克隆体自带原版的字体 / 材质 / 字重 / 描边，
            //     一个都不改，自然就和原版一模一样 ✓✓
            //   （只有显式开了 `PlainLabel` 的职业才按配置改成平体 ✓ 见下）
            var label = button.buttonLabelText;
            if (label != null && _config.PlainLabel)
            {
                if (_config.PlainFont != null)
                {
                    label.font = _config.PlainFont;
                    if (_config.PlainFontMaterial != null) label.fontSharedMaterial = _config.PlainFontMaterial;
                }
                label.fontStyle = FontStyles.Normal;
                label.outlineWidth = 0f;
            }

            // 冷却数字：**不改**（原版什么样就什么样 ✓）
        }
        // =====================================================================
        //  原版 `ActionButton.SetFillUp` 的等价实现（"持续型"按钮用 ✓）
        // =====================================================================

        private Vector3? _graphicBasePos;

        /// <summary>图标（`graphic`）的原始本地坐标 —— 抖动之后要能回到原位 ✓</summary>
        protected Vector3 GraphicBasePos
        {
            get
            {
                if (_graphicBasePos == null)
                {
                    var a = Button;
                    var g = a != null ? a.graphic : null;
                    _graphicBasePos = g != null ? g.transform.localPosition : Vector3.zero;
                }
                return _graphicBasePos.Value;
            }
        }

        /// <summary>把图标放回原位（停止抖动时用 ✓）</summary>
        protected void ResetGraphicPos()
        {
            try
            {
                var a = Button;
                var g = a != null ? a.graphic : null;
                if (g != null) g.transform.localPosition = GraphicBasePos;
            }
            catch { }
        }

        /// <summary>
        /// **原版 `ActionButton.SetFillUp` 的等价实现**（19.0 `ActionButton.cs:82-97` ✓）。
        ///
        /// 原版"解除变形"那个按钮就是这么显示的 ✓：
        /// <code>
        ///   float num = Mathf.Clamp((maxTimer - timer) / maxTimer, 0f, 1f);   // 进度 = **已用时间**比例
        ///   if (isCoolingDown &amp;&amp; timer &lt; 3f) {
        ///       graphic.transform.localPosition = position + Random.insideUnitCircle * 0.05f;   // 抖动
        ///       cooldownTimerText.text = CeilToInt(timer).ToString();                          // 才显示数字
        ///       cooldownTimerText.gameObject.SetActive(true);
        ///   } else graphic.transform.localPosition = position;                                 // 复位
        ///   SetCooldownFill(num);
        /// </code>
        ///
        /// ⚠️ 与原版的唯一区别：**抖动的阈值可配** ✓（原版写死 3f ✗）
        ///    `jitter = false` 时完全不抖 ✓（数字还是照原版那样，最后 3 秒才出现 ✓）
        /// </summary>
        /// <param name="remain">剩余时间（秒）</param>
        /// <param name="max">总时长（秒）</param>
        /// <param name="jitter">是否启用"快没了就抖" ✓</param>
        /// <param name="jitterThreshold">剩余多少秒开始抖（默认 3f，与原版一致 ✓）</param>
        protected void ApplyFillUpDisplay(float remain, float max, bool jitter, float jitterThreshold)
        {
            try
            {
                var a = Button;
                if (a == null || max <= 0f) return;

                if (remain < 0f) remain = 0f;
                if (remain > max) remain = max;

                float ratio = Mathf.Clamp((max - remain) / max, 0f, 1f);   // ★ 已用时间比例（原版语义 ✓）
                bool cooling = ratio > 0f;

                // ── 抖动（原版：Random.insideUnitCircle * 0.05 ✓）──
                var g = a.graphic;
                if (g != null)
                {
                    if (jitter && cooling && remain < jitterThreshold)
                        g.transform.localPosition = GraphicBasePos + (Vector3)(UnityEngine.Random.insideUnitCircle * 0.05f);
                    else
                        g.transform.localPosition = GraphicBasePos;
                }

                // ── 进度环 ──
                a.SetCooldownFill(ratio);

                // ── 数字：原版是"最后 3 秒才出现" ✓（这里沿用原版的 3f 判断 ✓）──
                var t = a.cooldownTimerText;
                if (t != null)
                {
                    bool showNumber = cooling && remain < 3f;
                    if (showNumber)
                    {
                        t.text = Mathf.CeilToInt(remain).ToString();
                        if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
                    }
                    else if (t.gameObject.activeSelf)
                    {
                        t.gameObject.SetActive(false);
                    }
                }
            }
            catch (Exception ex)
            {
                LightLogger.LogWarning($"[RoleButtonBase.ApplyFillUpDisplay] {ex.Message}");
            }
        }

        /// <summary>按原版 `SetCoolDown` 显示普通冷却（进度 = **剩余**比例、数字一直在 ✓）</summary>
        protected void ApplyCooldownDisplay(float remain, float max)
        {
            try
            {
                var a = Button;
                if (a == null || max <= 0f) return;
                a.SetCoolDown(remain, max);   // 原版实现 ✓（含数字与进度环 ✓）
            }
            catch (Exception ex)
            {
                LightLogger.LogWarning($"[RoleButtonBase.ApplyCooldownDisplay] {ex.Message}");
            }
        }

        internal virtual void NotifyMeetingStarted()
        {
            _config.MeetingStarted?.Invoke();
        }
        internal virtual void NotifyMeetingEnded()
        {
            if (_config.ResetCooldownAfterMeeting) StartCooldown();
            _config.MeetingEnded?.Invoke();
        }
        public void SetHotkey(KeyCode key) => _config.Hotkey = key;
        public void InvokeSubAction() => HandleSubClick();
        private void UpdateKeyHint()
        {
            var button = Button;
            if (button == null || button.buttonLabelText == null) return;
            bool show = _config.ShowKeyHint && _config.Hotkey != KeyCode.None;
            if (_keyHint == null && show)
            {
                _keyHint = Object.Instantiate(button.buttonLabelText, _gameObject.transform);
                _keyHint.gameObject.name = "AbilityKeyHint";
                _keyHint.transform.localPosition = new Vector3(0.55f, 0.3f, -1f);
                _keyHint.transform.localScale = Vector3.one * 0.5f;
                _keyHint.enableAutoSizing = false;
                _keyHint.fontStyle = FontStyles.Bold;
            }
            if (_keyHint == null) return;
            _keyHint.gameObject.SetActive(show);
            if (show) _keyHint.text = _config.Hotkey.ToString();
        }
    }
}
