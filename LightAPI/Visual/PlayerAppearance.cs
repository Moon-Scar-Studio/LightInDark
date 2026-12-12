using System;
using System.Collections.Generic;
using LightInDark.Core;
using LightInDark.Game;
using LightInDark.RPCs;
using UnityEngine;

namespace LightInDark.Visual
{
    /// <summary>
    /// 匿名外观（小黑人）管理器。
    ///
    /// 设计要点：
    ///   · **状态**在本地维护（`_global` 全场开关 + `_single` 单人开关集合），外观由 <see cref="OutfitStack"/> 落地；
    ///   · **同步**：发起端本地先落地再把状态广播给其他客户端，接收端只落地不转发；
    ///   · **恢复**靠外观栈按标签弹出，弹空后回原版默认外观，不依赖"入栈前快照"；
    ///   · 玩家遍历一律用原版 `PlayerControl.AllPlayerControls` —— 客户端不跑 `RoleManager.SelectRoles`，
    ///     模组玩家表可能整局为空，只查表会导致"技能放了但没人变黑"。
    /// </summary>
    public static class PlayerAppearance
    {
        /// <summary>全场匿名使用的标签。</summary>
        public const string GlobalTag = "appearance.anonymous.global";

        /// <summary>单人匿名使用的默认标签（角色 / Buff 可传自己的标签隔离）。</summary>
        public const string SingleTag = "appearance.anonymous.one";

        /// <summary>匿名外观的身体颜色：AU 原版调色板第 6 号（深灰黑）。</summary>
        public const int AnonymousColorId = 6;

        /// <summary>匿名外观的优先级（数值大者优先）。</summary>
        public const int AnonymousPriority = 100;

        private const string RpcAllName = "LID.Appearance.AnonymousAll";
        private const string RpcOneName = "LID.Appearance.AnonymousOne";

        private static bool _global;
        private static byte _globalOwner = byte.MaxValue;
        private static readonly HashSet<byte> _single = new();

        private static bool _rpcReady;
        private static RemoteProcess<(byte, bool)>? _rpcAll;
        private static RemoteProcess<(byte, bool, string)>? _rpcOne;

        /// <summary>全场小黑人是否开启（本地状态，广播后各端一致）。</summary>
        public static bool IsGlobalAnonymous => _global;

        /// <summary>这个玩家现在是不是小黑人（全场开启，或身上有任一层匿名外观）。</summary>
        public static bool IsAnonymous(Player player) => IsAnonymous(player?.Control);

        /// <summary>这个玩家现在是不是小黑人（不看模组玩家表）。</summary>
        public static bool IsAnonymous(PlayerControl control)
        {
            if (control == null) return false;
            if (_global) return true;
            if (_single.Contains(control.PlayerId)) return true;
            return OutfitStack.Has(control, GlobalTag) || OutfitStack.Has(control, SingleTag);
        }

        /// <summary>
        /// 构造一层匿名外观（无帽 / 无皮肤 / 无面罩 / 无宠物 + 深灰身体 + 空名字）。
        /// 空装扮 ID 用字面量：`CosmeticsLayer.EMPTY_*` 是 C# const，编译期内联，
        /// IL2CPP 元数据里没有这些字段，运行时访问会抛异常。
        /// </summary>
        public static OutfitLayer CreateAnonymousLayer(string tag, int priority = AnonymousPriority)
            => new()
            {
                Tag = tag,
                Priority = priority,
                Name = "",
                ColorId = AnonymousColorId,
                HatId = "hat_NoHat",
                SkinId = "skin_None",
                VisorId = "visor_EmptyVisor",
                PetId = "pet_EmptyPet",
            };

        // =====================================================================
        //  对外：全场 / 单人
        // =====================================================================

        /// <summary>全场开关。发起端先落地再广播；接收端只落地不转发。</summary>
        public static void SetAnonymousAll(bool enabled, bool broadcast = true)
        {
            var local = PlayerControl.LocalPlayer;
            byte owner = enabled && local != null ? local.PlayerId : byte.MaxValue;

            ApplyGlobalLocal(enabled, owner);

            // 不限制房主：房主的 AmClient 为 false，且技能常在客户端触发；
            // 接收端 handler 不会再转发，不会形成风暴
            if (broadcast) RpcAll.Invoke((owner, enabled));
        }

        /// <summary>
        /// 施法者掉线/被移除后本地收尾：没人会替它发 false，各端自己结束。
        /// 不广播 —— 每台客户端都在做同一件事。
        /// </summary>
        public static void DropIfOwnerGone()
        {
            if (!_global || _globalOwner == byte.MaxValue) return;

            // 玩家列表尚未建立时不能当作"施法者已离开"，否则会误关效果
            var controls = AllControls();
            if (controls.Count == 0) return;

            if (FindControl(_globalOwner) != null) return;

            ApplyGlobalLocal(false, byte.MaxValue);
        }

        /// <summary>
        /// 单个玩家开关。不同来源用不同 <paramref name="tag"/> 隔开，互不影响；
        /// 发起端先落地再广播，接收端只落地。
        /// </summary>
        public static void SetAnonymous(Player player, bool enabled,
                                        string tag = SingleTag, bool broadcast = true)
            => SetAnonymous(player?.Control, enabled, tag, broadcast);

        /// <summary>单个玩家开关（不看模组玩家表）。</summary>
        public static void SetAnonymous(PlayerControl control, bool enabled,
                                        string tag = SingleTag, bool broadcast = true)
        {
            if (control == null || string.IsNullOrEmpty(tag)) return;

            ApplySingleLocal(control.PlayerId, enabled, tag);
            if (broadcast) RpcOne.Invoke((control.PlayerId, enabled, tag));
        }

        // =====================================================================
        //  对外：兜底与清理
        // =====================================================================

        /// <summary>低频兜底：全场开关与栈状态不一致时补齐（换装 / 会议 / 重连后）。</summary>
        public static void EnsureApplied(Player player) => EnsureApplied(player?.Control);

        /// <summary>低频兜底（不看模组玩家表）。</summary>
        public static void EnsureApplied(PlayerControl control)
        {
            try
            {
                if (control == null) return;

                if (_global)
                {
                    if (!OutfitStack.Has(control, GlobalTag))
                        OutfitStack.Push(control, CreateAnonymousLayer(GlobalTag));
                }
                else if (OutfitStack.Has(control, GlobalTag))
                {
                    OutfitStack.Pop(control, GlobalTag);
                }

                OutfitStack.Refresh(control);
            }
            catch (Exception ex)
            {
                LightLogger.LogWarning($"[PlayerAppearance] EnsureApplied 失败: {ex.Message}");
            }
        }

        /// <summary>对所有当前玩家做一次兜底（客户端玩家表为空时也能生效）。</summary>
        public static void EnsureAllApplied()
        {
            foreach (var control in AllControls()) EnsureApplied(control);
        }

        /// <summary>换局 / 离开：清空全部外观层并复位状态（各端各自清理，不广播）。</summary>
        public static void ClearAll()
        {
            try { OutfitStack.ClearAll(); } catch { }
            _global = false;
            _globalOwner = byte.MaxValue;
            _single.Clear();
        }

        // =====================================================================
        //  本地落地
        // =====================================================================

        private static void ApplyGlobalLocal(bool enabled, byte owner)
        {
            _global = enabled;
            _globalOwner = enabled ? owner : byte.MaxValue;

            int total = 0, applied = 0;
            foreach (var control in AllControls())
            {
                total++;
                try
                {
                    if (enabled) OutfitStack.Push(control, CreateAnonymousLayer(GlobalTag));
                    else OutfitStack.Pop(control, GlobalTag);
                    applied++;
                }
                catch (Exception ex)
                {
                    LightLogger.LogWarning($"[PlayerAppearance] 应用到玩家 {control.PlayerId} 失败: {ex}");
                }
            }

            // 关闭时清掉残留（玩家已离开 / 换了 PlayerId 的层不会被上面的循环覆盖）
            if (!enabled)
            {
                try { OutfitStack.PopAll(GlobalTag); } catch { }
            }

            LightLogger.Log($"[PlayerAppearance] 全场小黑人 {(enabled ? "开启" : "关闭")}（共 {total} 人，成功 {applied}）");
        }

        private static void ApplySingleLocal(byte playerId, bool enabled, string tag)
        {
            if (enabled) _single.Add(playerId);
            else _single.Remove(playerId);

            var control = FindControl(playerId);
            if (control == null) return;

            try
            {
                if (enabled) OutfitStack.Push(control, CreateAnonymousLayer(tag, AnonymousPriority));
                else OutfitStack.Pop(control, tag);
            }
            catch { }
        }

        // =====================================================================
        //  玩家查找
        // =====================================================================

        /// <summary>
        /// 当前所有玩家（原版列表）。
        /// 客户端不跑 `RoleManager.SelectRoles`，模组玩家表可能整局为空 ——
        /// 外观落地不能依赖它。
        /// </summary>
        private static List<PlayerControl> AllControls()
        {
            var list = new List<PlayerControl>();
            try
            {
                foreach (var pc in PlayerControl.AllPlayerControls)
                {
                    if (pc != null && pc.Data != null) list.Add(pc);
                }
            }
            catch (Exception ex)
            {
                LightLogger.LogWarning($"[PlayerAppearance] 遍历玩家失败: {ex.Message}");
            }
            return list;
        }

        /// <summary>按 PlayerId 找玩家：优先原版列表，模组表只作兜底。</summary>
        private static PlayerControl FindControl(byte playerId)
        {
            foreach (var pc in AllControls())
            {
                if (pc.PlayerId == playerId) return pc;
            }

            try { return Player.Get(playerId)?.Control; } catch { }
            return null;
        }

        // =====================================================================
        //  同步
        // =====================================================================

        private static RemoteProcess<(byte, bool)> RpcAll
        {
            get
            {
                EnsureRpc();
                return _rpcAll!;
            }
        }

        private static RemoteProcess<(byte, bool, string)> RpcOne
        {
            get
            {
                EnsureRpc();
                return _rpcOne!;
            }
        }

        private static void EnsureRpc()
        {
            if (_rpcReady) return;
            _rpcReady = true;

            try
            {
                // 接收端只落地，不再转发
                _rpcAll = new RemoteProcess<(byte, bool)>(RpcAllName, (arg, _) => ApplyGlobalLocal(arg.Item2, arg.Item1));
                _rpcOne = new RemoteProcess<(byte, bool, string)>(RpcOneName, (arg, _) => ApplySingleLocal(arg.Item1, arg.Item2, arg.Item3));
            }
            catch (Exception ex)
            {
                _rpcReady = false;
                LightLogger.LogError("[PlayerAppearance] 注册同步 RPC 失败", ex);
            }
        }

        /// <summary>模组加载时调用一次，保证接收端在别的客户端也注册好。</summary>
        public static void EnsureRegistered() => EnsureRpc();
    }
}
