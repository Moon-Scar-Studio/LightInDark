using LightInDark.Core;
using LightInDark.Events;
using LightInDark.Game;
using LightInDark.Roles;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace LightInDark.RPCs
{
    /// <summary>
    /// RPC 定义文件。使用 [LidRPC] 属性，定义即用。
    /// </summary>
    public static class RpcDefinitions
    {
        // ═══════════════════════════════════════════════════════════════════
        //  【2026-11-01 自 D:\Coding\C#\LightInDark (2) 合并进来】
        //  挑战者 / 交换者 / 会议投票 / 修饰器 这几套功能依赖的 RPC。
        //  形状与对面**完全一致**（事件 + 一行转发 ✓），所以调用方不用改：
        //    · `MeetingVoteApi.Initialize()` 订阅 OnMeeting* 三个事件 ✓
        //    · Challenger 职业订阅 OnChallenger* ✓
        // ═══════════════════════════════════════════════════════════════════
        public static event Action<byte, byte>? OnChallengerSetRival;
        public static event Action<byte, byte>? OnChallengerSelect;
        public static event Action<byte>? OnChallengerResult;

        [LidRPC]
        public static void ChallengerSetRival(byte challengerId, byte rivalId)
            => OnChallengerSetRival?.Invoke(challengerId, rivalId);

        [LidRPC]
        public static void ChallengerSelect(byte playerId, byte choice)
            => OnChallengerSelect?.Invoke(playerId, choice);

        [LidRPC]
        public static void ChallengerResult(byte result)
            => OnChallengerResult?.Invoke(result);

        public static event Action<byte, string, float>? OnAddModifier;
        public static event Action<byte, string>? OnRemoveModifier;

        [LidRPC]
        public static void AddModifier(byte playerId, string key, float value)
            => OnAddModifier?.Invoke(playerId, key, value);

        [LidRPC]
        public static void RemoveModifier(byte playerId, string key)
            => OnRemoveModifier?.Invoke(playerId, key);

        public static event Action<byte, byte, int>? OnMeetingStoreVote;
        public static event Action<byte, byte, int>? OnMeetingCustomVote;
        public static event Action<byte, int>? OnMeetingSetStored;

        [LidRPC]
        public static void MeetingStoreVote(byte playerId, byte targetId, int amount)
            => OnMeetingStoreVote?.Invoke(playerId, targetId, amount);

        [LidRPC]
        public static void MeetingCustomVote(byte voterId, byte targetId, int weight)
            => OnMeetingCustomVote?.Invoke(voterId, targetId, weight);

        [LidRPC]
        public static void MeetingSetStored(byte playerId, int value)
            => OnMeetingSetStored?.Invoke(playerId, value);

        [LidRPC]
        public static void MeetingSwap(byte first, byte second)
            => MeetingVoteApi.SetSwap(first, second);

        [LidRPC(OnlyHost = true)]
        public static void SyncVictory(GameEndReason reason, string teamCode, byte[] winnerIds)
            => Game.EndGameManager.ApplyResult(reason, teamCode, winnerIds);

        [LidRPC(OnlyHost = true)]
        public static void SyncGameMode(string modeId) => GameModeManager.ApplyRemote(modeId);

        [LidRPC]
        public static void RequestFreePlayRole(byte playerId, string roleCode)
        {
            try
            {
                var client = AmongUsClient.Instance;
                if (client == null || !client.AmHost || !GameModeManager.IsRoundActive
                    || !GameModeManager.AllowRoleChanges) return;

                // ⚠️⚠️ 2026-10-25 修（用户："自由模式多开为什么只有房主有切换职业"）：
                //   旧代码是 `if (sender == byte.MaxValue) sender = LocalPlayer.PlayerId;` ✗
                //   → 房主收到**别的客户端**的请求时，若来源解析不出来（MaxValue），
                //     就把"发送者"当成**房主自己** → `sender != playerId` → **直接 return** ✗
                //     表现就是"只有房主自己能换职业" ✓ 完全对上用户描述。
                //   现在：**来源未知时不猜**（只信参数）；来源已知时才校验（防冒充）✓
                byte sender = CustomRPC.CurrentSender;
                if (sender != byte.MaxValue && sender != playerId)
                {
                    LightLogger.LogWarning($"[RPC] RequestFreePlayRole 被拒绝：声称 {playerId}，实际来自 {sender}");
                    return;
                }

                var role = RoleRegistry.GetByName(roleCode);
                if (role != null) SetRoleByCode(playerId, role.CodeName, null);
                LightLogger.Log($"[RPC] 自由模式换职业：玩家 {playerId} → {roleCode}（请求者={sender}）");
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.RequestFreePlayRole", ex);
            }
        }
        // ============ 角色同步 ============

        /// <summary>
        /// **早到的职业 RPC 挂起表**（playerId → (CodeName, arguments)）。
        ///
        /// ⚠️ 为什么需要：房主在自己的 `RoleManager.SelectRoles` 里就把 N 条 `SetRole` 发出来了，
        ///    而客户端那一刻**可能还没建 Player 表** → 原来 `gamePlayer == null` 直接 `return`，
        ///    **静默丢弃且不重试** → 客户端整局没有职业，而房主日志一切正常 ✗
        ///    （AGENTS §4.2.3 记的"时机不对就晚点做"同款问题）
        ///    现在改成挂起，等 `GameManager.Initialize()` 建好表后由 <see cref="FlushPendingRoles"/> 重放。
        ///
        /// ⚠️ 键是 **CodeName（字符串）**，不是 Id —— 见 <see cref="SetRoleByCode"/> 的说明。
        /// </summary>
        private static readonly System.Collections.Generic.Dictionary<byte, (string CodeName, int[] Arguments)> PendingRoles = new();

        /// <summary>
        /// 房主下发职业（**按内部名 CodeName** —— 审查 A3 的根治版）。
        ///
        /// ⚠️⚠️ 为什么不再用 `roleId`：
        ///   `RoleTemplate.Id` 是**按注册顺序**发的号（`RoleRegistry` 里 `_nextId++`）。
        ///   只要两端注册顺序/数量有一点差别（某个职业构造抛异常、`ReflectionTypeLoadException`
        ///   只加载了一半类型、第三方职业注册时机不同…），**后面所有 Id 会整体错位** ✗
        ///   → 对端拿这个 Id 查表会解析成**另一个职业**，而且全程无异常、无日志 ✗✗
        ///   `CodeName` 是职业自己声明的**稳定字符串**（`role.{CodeName}.*` 那套键就是它）✓
        ///   → 从此"发错职业"在协议层不可能再发生 ✓
        ///   （`SetRole(byte,int,int[])` 保留兼容旧调用，但它内部也转成 CodeName 路径 ✓）
        /// </summary>
        [LidRPC(OnlyHost = true)]
        public static void SetRoleByCode(byte playerId, string codeName, int[] arguments)
        {
            try
            {
                if (string.IsNullOrEmpty(codeName))
                {
                    LightLogger.LogError($"[RPC] SetRoleByCode 收到空 CodeName（playerId={playerId}）");
                    return;
                }

                var definedRole = RoleRegistry.GetByName(codeName);
                if (definedRole == null)
                {
                    LightLogger.LogError($"[RPC] SetRoleByCode 收到未注册职业「{codeName}」（playerId={playerId}）");
                    return;
                }

                QueueOrApply(playerId, definedRole, arguments);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.SetRoleByCode", ex);
            }
        }

        /// <summary>
        /// 房主下发职业（**旧的按 Id 版本**，保留兼容）。
        ///
        /// ⚠️ `OnlyHost = true`（2026-10-06 审查）：不加的话**任何客户端都能广播"我是召集者"** ——
        ///   接收端原来只按 hash 执行、不校验来源（`LidRPC.cs:122` 的 `OnlyHost` 检查是现成的闸门，白不用）。
        /// ⚠️ 内部已转成 CodeName 路径（挂起表也按 CodeName 存）✓ 所以即使有人还在调它，
        ///    重放时也不会因为 Id 错位而丢职业 ✓
        /// </summary>
        [LidRPC(OnlyHost = true)]
        public static void SetRole(byte playerId, int roleId, int[] arguments)
        {
            try
            {
                var definedRole = RoleRegistry.GetById(roleId);
                if (definedRole == null)
                {
                    // 原来是 LogWarning + return，太轻了：这等于"这个玩家的职业没了"
                    LightLogger.LogError($"[RPC] SetRole 收到未知角色 Id={roleId}（playerId={playerId}）");
                    return;
                }

                QueueOrApply(playerId, definedRole, arguments);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.SetRole", ex);
            }
        }

        /// <summary>玩家表还没建好就挂起（按 CodeName 存），否则立刻落地。两条 RPC 共用。</summary>
        private static void QueueOrApply(byte playerId, RoleTemplate definedRole, int[] arguments)
        {
            var gamePlayer = Game.GameManager.Instance.GetPlayer(playerId);
            if (gamePlayer == null)
            {
                PendingRoles[playerId] = (definedRole.CodeName, arguments);
                LightLogger.Log($"[RPC] SetRole({playerId},{definedRole.CodeName}) 早到 → 挂起，" +
                                $"等 Player 表就绪后重放（当前挂起 {PendingRoles.Count} 条）");
                return;
            }

            ApplyRole(gamePlayer, definedRole, arguments);
        }

        /// <summary>真正落到玩家身上（SetRole 与重放共用）。</summary>
        private static void ApplyRole(Game.Player gamePlayer, RoleTemplate definedRole, int[] arguments)
        {
            gamePlayer.SetRoleLocal(definedRole, arguments);

            // ★ 审查 A16：持久数据里存 **CodeName**（稳定内部名），不再存本地化显示名 ✗
            //   原来存 `definedRole.Name`（按语言解析出来的文字）→ 两个职业译名相同就混淆、
            //   换语言后历史与新记录语言不一致、也**无法反查回 RoleTemplate** ✗
            //   显示时再用 RoleRegistry 翻回本地化名字（`LightPlayerData.DisplayRole` ✓）
            Game.LightPlayerDataManager.SetRole(gamePlayer.Control.PlayerId, definedRole.CodeName);

            // ★ 中立职业的任务不计入进度（PR 带来的逻辑）。
            //   ⚠️ 刻意放在这个**共用落地函数**里，而不是只写在 SetRole 里：
            //      早到的职业 RPC 是走 FlushPendingRoles → ApplyRole 重放的，
            //      写在上面就会让"重放的那批玩家"漏掉这一步。
            if (gamePlayer.Control != null && gamePlayer.Control.Data != null && gamePlayer.Control.Data.Role != null)
                gamePlayer.Control.Data.Role.TasksCountTowardProgress = definedRole.IsGhostRole
                    ? gamePlayer.VictoryRole?.CountsTasksTowardVictory ?? definedRole.CountsTasksTowardVictory
                    : definedRole.CountsTasksTowardVictory;

            EventTriggers.OnPlayerRoleSet(gamePlayer.Control, gamePlayer.Role);
        }

        /// <summary>
        /// 重放挂起的职业 RPC —— **由 `GameManager.Initialize()` 在玩家表建好后调用**。
        /// 没有这一步，早到的职业就永久丢了（客户端表现为"整局没职业"）。
        /// </summary>
        public static void FlushPendingRoles()
        {
            if (PendingRoles.Count == 0) return;
            try
            {
                var pending = new List<KeyValuePair<byte, (string CodeName, int[] Arguments)>>(PendingRoles);
                PendingRoles.Clear();

                int ok = 0, lost = 0;
                foreach (var kv in pending)
                {
                    // ★ 按 CodeName 还原（审查 A3）：Id 会因注册顺序错位，CodeName 不会 ✓
                    var role = RoleRegistry.GetByName(kv.Value.CodeName);
                    var player = Game.GameManager.Instance.GetPlayer(kv.Key);
                    if (role == null || player == null) { lost++; continue; }
                    ApplyRole(player, role, kv.Value.Arguments);
                    ok++;
                }

                LightLogger.Log($"[RPC] 重放挂起的职业 RPC：成功 {ok} 条" + (lost > 0 ? $"，{lost} 条找不到玩家/职业（已丢弃）" : ""));
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.FlushPendingRoles", ex);
            }
        }

        // ============ Buff 同步 ============

        /// <summary>房主广播：给玩家叠加一个限时 Buff。</summary>
        [LidRPC(OnlyHost = true)]
        public static void SyncBuff(byte playerId, string buffKey, float duration)
        {
            try
            {
                var definition = Modifiers.Buffs.BuffRegistry.Get(buffKey);
                if (definition == null)
                {
                    LightLogger.LogWarning($"[RPC] 未知 Buff：{buffKey}（本地未注册）");
                    return;
                }

                var player = Game.GameManager.Instance.GetPlayer(playerId);
                if (player == null) return;

                Modifiers.Buffs.BuffManager.Add(player, definition, duration);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.SyncBuff", ex);
            }
        }

        /// <summary>房主广播：移除玩家身上的指定 Buff。</summary>
        [LidRPC(OnlyHost = true)]
        public static void RemoveBuff(byte playerId, string buffKey)
        {
            try
            {
                var player = Game.GameManager.Instance.GetPlayer(playerId);
                if (player != null) Modifiers.Buffs.BuffManager.Remove(player, buffKey);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.RemoveBuff", ex);
            }
        }

        // ============ 玩家操作 ============

        [LidRPC]
        public static void Suicide(PlayerControl player, bool needLog = true, string state = "suicide",
                                   PlayerState playerState = PlayerState.Suicide, string causeId = null)
        {
            try
            {
                if (player == null || player.Data.IsDead) return;
                // 自杀不能走原版 RpcMurderPlayer：它在本端先执行一次，广播回来又执行一次 → 两次死亡动画。
                // 本 RPC 本身全端同步，各端本地执行一次即可。
                player.MurderPlayer(player, MurderResultFlags.Succeeded);
                EventTriggers.OnPlayerSuicide(player, state, playerState, needLog);
                LightPlayerDataManager.SetDeath(player.PlayerId, playerState, player.PlayerId,
                    LightPlayerDataManager.CurrentMeetingNumber, causeId);
                if (needLog) LightLogger.Log($"[RPC] {player.name} suicide. state:{state}");
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.Suicide", ex);
            }
        }

        /// <summary>
        /// 记录一次击杀（`[LidRPC]` → **所有客户端一致** ✓）。
        ///
        /// ⚠️ `causeId` = **自定义死因 id**（照 Nebula 的 `PlayerStates` 做法，见 <see cref="Game.DeathCause"/>）✓
        ///    角色/模组可以传自己的，例如：
        ///    <code>
        ///      DeathCause.Register("lid.death.jackal_bite", "death.jackal_bite", "被豺狼撕咬");
        ///      RpcDefinitions.MurderPlayer(killer, victim, PlayerState.BeKilled, "lid.death.jackal_bite");
        ///      // 或给同一个玩家再记一条额外死因（Nebula 的 ExtraDeadInfo ✓）
        ///      RpcDefinitions.MurderPlayer(killer, victim, PlayerState.BeKilled, "lid.death.jackal_bite", "lid.death.cursed");
        ///    </code>
        ///    不传则按 `state` 自动映射成内置 id ✓（行为与改动前一致 ✓）
        /// </summary>
        [LidRPC]
        public static void MurderPlayer(PlayerControl killer, PlayerControl victim,
                                        PlayerState state = PlayerState.BeKilled,
                                        string causeId = null, string extraCauseId = null)
        {
            try
            {
                if (killer == null || victim == null) return;
                // 本方法已是全端同步的 LidRPC：每端本地执行一次即可。
                // 再调原版 RpcMurderPlayer 会让每个客户端各自广播一次 → 重复击杀/多具尸体。
                killer.MurderPlayer(victim, MurderResultFlags.Succeeded);
                EventTriggers.OnPlayerMurder(killer, victim, state);
                LightPlayerDataManager.SetDeath(victim.PlayerId, state, killer.PlayerId,
                    LightPlayerDataManager.CurrentMeetingNumber, causeId, extraCauseId);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.MurderPlayer", ex);
            }
        }

        /// <summary>
        /// 同步**职业数据位**（对齐 Nebula 的 roleData 同步；房主权威）。
        /// 职业状态不用再自己写 RPC —— 用 <see cref="RoleData.Set"/>，框架走这条。
        /// </summary>
        [LidRPC(OnlyHost = true)]
        public static void SetRoleData(byte playerId, int dataId, int value)
        {
            try
            {
                RoleData.Apply(playerId, dataId, value);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.SetRoleData", ex);
            }
        }

        /// <summary>恢复玩家（取消死亡状态）</summary>
        [LidRPC(OnlyHost = true)]
        public static void RevivePlayer(byte playerId)
        {
            try
            {
                ReviveLocal(playerId);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.RevivePlayer", ex);
            }
        }

        [LidRPC]
        public static void FreePlayRevive(byte playerId)
        {
            try
            {
                if (!GameModeManager.AllowRoleChanges) return;
                ReviveLocal(playerId);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.FreePlayRevive", ex);
            }
        }

        private static void ReviveLocal(byte playerId)
        {
            foreach (var pc in PlayerControl.AllPlayerControls)
                if (pc != null && pc.PlayerId == playerId && pc.Data != null && pc.Data.IsDead)
                {
                    pc.Revive();
                    ClearBodies(playerId);
                    LightLogger.Log($"[RPC] {pc.name} 已复活");
                    break;
                }
        }

        /// <summary>清掉这个玩家留下的尸体（原版 Revive 不会清，复活后地上会一直躺着）。</summary>
        private static void ClearBodies(byte playerId)
        {
            try
            {
                foreach (var body in UnityEngine.Object.FindObjectsOfType<DeadBody>())
                {
                    if (body == null || body.ParentId != playerId) continue;
                    UnityEngine.Object.Destroy(body.gameObject);
                }
            }
            catch (Exception ex)
            {
                LightLogger.LogWarning($"[RPC] 清理尸体失败: {ex.Message}");
            }
        }

        /// <summary>设置玩家可见性</summary>
        [LidRPC]
        public static void SetPlayerInvisible(byte playerId, bool invisible)
        {
            try
            {
                foreach (var pc in PlayerControl.AllPlayerControls)
                    if (pc.PlayerId == playerId)
                    {
                        pc.SetInvisibility(invisible);
                        break;
                    }
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.SetPlayerInvisible", ex);
            }
        }

        /// <summary>传送玩家到指定位置</summary>
        [LidRPC(OnlyHost = true)]
        public static void TeleportPlayer(byte playerId, Vector2 position)
        {
            try
            {
                foreach (var pc in PlayerControl.AllPlayerControls)
                    if (pc.PlayerId == playerId)
                    {
                        var pos = new UnityEngine.Vector3(position.x, position.y, pc.transform.position.z);
                        pc.NetTransform.SnapTo(pos);
                        LightLogger.Log($"[RPC] {pc.name} 传送到 {position}");
                        break;
                    }
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.TeleportPlayer", ex);
            }
        }

        // ============ 会议 ============

        /// <summary>
        /// **开始会议**（强制召开 ✓）
        /// <para>⚠️ 2026-10-25 修：原来 `reportedId` 被写成 `null`（`// TODO`）✗ → "报告尸体"永远没尸体 ✗；
        /// 现在按 id 解析成 `NetworkedPlayerInfo` ✓</para>
        /// </summary>
        /// <param name="reporterId">主持人（报告者）id ✓</param>
        /// <param name="reportedId">被报告的死者 id；`255` = 紧急会议（没有尸体 ✓）</param>
        [LidRPC]
        public static void StartMeeting(byte reporterId, byte reportedId)
        {
            try
            {
                if (MeetingHud.Instance != null) return;
                PlayerControl reporter = FindPlayer(reporterId);
                if (reporter == null) return;

                // ★ 尸体 = 按 id 反查（255 = 没有尸体 ✓）
                NetworkedPlayerInfo reportedBody = null;
                if (reportedId != byte.MaxValue && GameData.Instance != null)
                    reportedBody = GameData.Instance.GetPlayerById(reportedId);

                if (AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost)
                    MeetingRoomManager.Instance.AssignSelf(reporter, reportedBody);

                reporter.RpcStartMeeting(reportedBody);
                LightLogger.Log($"[RPC] 会议开始: reporter={reporter.name}, body={(reportedBody == null ? "无" : reportedBody.PlayerId.ToString())}");
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.StartMeeting", ex);
            }
        }

        // ═════════════════════════════════════════════════════════════════════
        //  ★ 2026-10-25 补齐"原版已有、但我们没暴露"的操作
        //    （用户："还有 Rpc，比如报告尸体的 Rpc 就没有。记得对照原版和 NOS 做"）
        //
        //  ⚠️ 下面这些**故意不标 `[LidRPC]`** ✗ —— 原版方法**自己就会广播** ✓：
        //     `PlayerControl.CmdReportDeadBody`      → `RpcReportDeadBodyMessage`
        //     `PlayerPhysics.RpcEnterVent/RpcExitVent` → `RpcEnterVentMessage/…`
        //     `ShipStatus.RpcCloseDoorsOfType/RpcUpdateSystem` → 原版 RPC
        //     再加 `[LidRPC]` 会**双重广播**（同一条消息发 N 次 ✗ 抽搐 / 重复报告）
        //     → 这里只是"给常用操作一个统一入口"，同步交给原版 ✓
        // ═════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **报告尸体**（走原版 `CmdReportDeadBody` ✓ 自动同步 ✓）
        /// <para>保留原版校验（游戏结束 / 会议中 / 死者不能报告 ✓）；
        /// 要"房主强制代报"用 <see cref="UncheckedReportDeadBody"/> ✓（对照 NOS 的 Unchecked 版）</para>
        /// </summary>
        /// <param name="reporter">报告者（**必须活着** ✓，一般是本地玩家）</param>
        /// <param name="target">被报告的尸体（null = 按紧急按钮 ✓）</param>
        /// <returns>是否发出（原版校验没过 → false ✓）</returns>
        public static bool ReportDeadBody(PlayerControl reporter, PlayerControl target = null)
        {
            try
            {
                if (reporter == null || reporter.Data == null) return false;
                if (MeetingHud.Instance != null) return false;
                if (reporter.Data.IsDead) return false;

                reporter.CmdReportDeadBody(target == null ? null : target.Data);
                LightLogger.Log($"[RPC] 报告: {reporter.name} → {(target == null ? "紧急按钮" : target.name)}");
                return true;
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.ReportDeadBody", ex);
                return false;
            }
        }

        /// <summary>
        /// **房主代报告**（不检查报告者死活 ✓ 对照 NOS 的 `UncheckedCmdReportDeadBody`）
        /// <para>用途：诱饵（Bait）这类"别人杀了你 → 你的尸体自动被报告" ✓</para>
        /// </summary>
        /// <param name="reporterId">报告者 id ✓</param>
        /// <param name="targetId">尸体 id；`255` = 紧急会议 ✓</param>
        /// <remarks>只处理**已注册过的**尸体（原版 `ReportDeadBody` 会自己找 `DeadBody` 对象 ✓）</remarks>
        [LidRPC]
        public static void UncheckedReportDeadBody(byte reporterId, byte targetId)
        {
            try
            {
                if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
                if (MeetingHud.Instance != null) return;

                PlayerControl reporter = FindPlayer(reporterId);
                if (reporter == null) return;

                NetworkedPlayerInfo body = null;
                if (targetId != byte.MaxValue && GameData.Instance != null)
                    body = GameData.Instance.GetPlayerById(targetId);

                reporter.ReportDeadBody(body);      // 原版私有方法（interop 里可访问 ✓，NOS 也这么做 ✓）
                LightLogger.Log($"[RPC] 强制报告: reporter={reporter.name}, body={(body == null ? "无" : targetId.ToString())}");
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.UncheckedReportDeadBody", ex);
            }
        }

        /// <summary>**进入管道**（走原版 `PlayerPhysics.RpcEnterVent` ✓ 自动同步 ✓）</summary>
        /// <param name="player">进管道的玩家 ✓</param>
        /// <param name="ventId">管道 id（`Vent.Id` ✓）</param>
        public static bool EnterVent(PlayerControl player, int ventId)
        {
            try
            {
                var phys = player == null ? null : player.MyPhysics;
                if (phys == null) return false;
                phys.RpcEnterVent(ventId);
                return true;
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.EnterVent", ex);
                return false;
            }
        }

        /// <summary>**离开管道**（走原版 `PlayerPhysics.RpcExitVent` ✓ 自动同步 ✓）</summary>
        /// <param name="player">出管道的玩家 ✓</param>
        /// <param name="ventId">管道 id（`Vent.Id` ✓）</param>
        public static bool ExitVent(PlayerControl player, int ventId)
        {
            try
            {
                var phys = player == null ? null : player.MyPhysics;
                if (phys == null) return false;
                phys.RpcExitVent(ventId);
                return true;
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.ExitVent", ex);
                return false;
            }
        }

        /// <summary>**关掉某类门**（走原版 `ShipStatus.RpcCloseDoorsOfType` ✓ 自动同步 ✓，**房主**调用 ✓）</summary>
        /// <param name="room">房间（`SystemTypes` ✓，如 `SystemTypes.Electrical`）</param>
        public static bool CloseDoors(SystemTypes room)
        {
            try
            {
                if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return false;
                if (ShipStatus.Instance == null) return false;

                ShipStatus.Instance.RpcCloseDoorsOfType(room);
                LightLogger.Log($"[RPC] 关门: {room}");
                return true;
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.CloseDoors", ex);
                return false;
            }
        }

        /// <summary>
        /// **通用系统更新**（走原版 `ShipStatus.RpcUpdateSystem` ✓ 自动同步 ✓，**房主**调用 ✓）
        /// <para>用途：破坏（灯/通信/反应堆）、门、净水器…… 具体 `amount` 语义看原版各系统 ✓</para>
        /// </summary>
        /// <param name="system">系统类型 ✓</param>
        /// <param name="amount">数值（各系统自定义 ✓）</param>
        public static bool UpdateSystem(SystemTypes system, byte amount)
        {
            try
            {
                if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return false;
                if (ShipStatus.Instance == null) return false;

                ShipStatus.Instance.RpcUpdateSystem(system, amount);
                LightLogger.Log($"[RPC] 系统更新: {system} = {amount}");
                return true;
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.UpdateSystem", ex);
                return false;
            }
        }

        [LidRPC]
        public static void RpcStartMeeting()
        {
            try
            {
                var local = PlayerControl.LocalPlayer;
                if (local == null) return;
                if (MeetingHud.Instance != null) return;
                if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;

                MeetingRoomManager.Instance.AssignSelf(local, null);
                HudManager.Instance.OpenMeetingRoom(local);
                local.RpcStartMeeting(null);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.RpcStartMeeting", ex);
            }
        }

        [LidRPC]
        public static void GuesserShoot(byte killerId, byte dyingId, string guessedRole)
        {
            try
            {
                var killer = FindPlayer(killerId);
                var dying = FindPlayer(dyingId);
                if (killer == null || dying == null) return;
                if (dying.Data != null && dying.Data.IsDead) return;

                dying.Die(DeathReason.Exile, false);

                var meeting = MeetingHud.Instance;
                if (meeting != null && meeting.playerStates != null)
                    foreach (var area in meeting.playerStates)
                        if (area != null && (byte)area.PlayerId == dyingId)
                        {
                            area.SetDead(true);
                            break;
                        }

                LightPlayerDataManager.SetDeath(dyingId, PlayerState.BeGuessed, killerId,
                    LightPlayerDataManager.CurrentMeetingNumber);
                EventTriggers.OnPlayerMurder(killer, dying, PlayerState.BeGuessed);
            }
            catch { }
        }

        private static PlayerControl FindPlayer(byte playerId)
        {
            foreach (var pc in PlayerControl.AllPlayerControls)
                if (pc != null && pc.PlayerId == playerId) return pc;
            return null;
        }

        [LidRPC(OnlyHost = true)]
        public static void ForceEndGameInvalid()
        {
            LightInDark.Game.EndGameManager.MarkInvalid();

            var client = AmongUsClient.Instance;
            if (client == null || !client.AmHost) return;

            LightInDark.Game.EndGameManager.TryEndGame(LightInDark.Game.GameEndReason.Invalid);
        }

        [LidRPC(OnlyHost = true)]
        public static void ForceEndMeeting()
        {
            try
            {
                if (MeetingHud.Instance == null) return;
                // 简单关闭会议
                MeetingHud.Instance.gameObject.SetActive(false);
                LightLogger.Log("[RPC] 强制结束会议");
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.ForceEndMeeting", ex);
            }
        }

        [LidRPC(OnlyHost = true)]
        public static void BreakEmergencyButton()
        {
            try
            {
                if (ShipStatus.Instance != null)
                {
                    ShipStatus.Instance.BreakEmergencyButton();
                    EventTriggers.OnEmergencyButtonBroken();
                }
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.BreakEmergencyButton", ex);
            }
        }

        // ============ 聊天 ============

        /// <summary>免费聊天显示状态变更（由主插件订阅实现）</summary>
        public static event Action<bool> OnFreeChatStateChanged;

        [LidRPC]
        public static void ShowChat()
        {
            try
            {
                OnFreeChatStateChanged?.Invoke(true);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.ShowChat", ex);
            }
        }

        [LidRPC]
        public static void HideChat()
        {
            try
            {
                OnFreeChatStateChanged?.Invoke(false);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.HideChat", ex);
            }
        }

        [LidRPC]
        public static void SendChatMessage(byte playerId, string message)
        {
            try
            {
                foreach (var pc in PlayerControl.AllPlayerControls)
                    if (pc.PlayerId == playerId)
                    {
                        HudManager.Instance?.Chat?.AddChat(pc, message, false);
                        EventTriggers.OnChatMessage(pc, message);
                        break;
                    }
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.SendChatMessage", ex);
            }
        }

        // ============ 踢出 ============

        [LidRPC(OnlyHost = true)]
        public static void KickPlayer(byte playerId)
        {
            try
            {
                foreach (var pc in PlayerControl.AllPlayerControls)
                    if (pc.PlayerId == playerId)
                    {
                        var client = Utilities.LightUtils.GetClient(pc);
                        if (client != null) AmongUsClient.Instance.KickPlayer(client.Id, false);
                        break;
                    }
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.KickPlayer", ex);
            }
        }

        [LidRPC]
        public static void SetKickReason(byte targetPlayerId, string reason)
        {
            try
            {
                if (PlayerControl.LocalPlayer?.PlayerId == targetPlayerId)
                {
                    Utilities.LightUtils.KickManager.kickReason = reason;
                    Utilities.LightUtils.KickManager.kickReasonWaitUntil = Time.realtimeSinceStartup + 30f;
                    Utilities.LightUtils.KickManager.kickReasonConsumeUntil = 0f;
                }
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.SetKickReason", ex);
            }
        }

        // ============ 职业预定（/up） ============

        /// <summary>玩家预定下一局强制分配的职业（发送者 → 房主处理）</summary>
        [LidRPC]
        public static void RequestPinnedRole(byte senderPlayerId, string roleName)
        {
            try
            {
                if (!AmongUsClient.Instance.AmHost) return;

                // ★★ 审查 B11：**校验发送者身份** —— 不允许"替别人预定" ✓
                //   原来 `senderPlayerId` 只是个**参数**、房主照单全收 ✗
                //   → 任何客户端都能发"给 X 预定职业 Y"，而且日志里看起来完全合法 ✗
                //   现在拿 `CustomRPC.CurrentSender`（RPC 层分发期间写入的**真实** PlayerId，
                //   由承载该 RPC 的 InnerNetObject 推导 —— `CustomRPC.ResolveSenderId`）比对 ✓
                //   `byte.MaxValue` = 来源不可信 / 本地直调 → 不拦 ✓
                byte real = CustomRPC.CurrentSender;
                if (real != byte.MaxValue && real != senderPlayerId)
                {
                    LightLogger.LogWarning($"[RPC] **拒绝伪造来源的预定请求**：声称来自 playerId={senderPlayerId}，" +
                                           $"实际来自 playerId={real}（职业={roleName}）");
                    return;
                }

                Roles.Assignment.RolePinManager.HandleRequest(senderPlayerId, roleName);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.RequestPinnedRole", ex);
            }
        }

        /// <summary>取消职业预定（发送者 → 房主处理）</summary>
        [LidRPC]
        public static void CancelPinnedRole(byte senderPlayerId)
        {
            try
            {
                if (!AmongUsClient.Instance.AmHost) return;

                // ★ 同 B11：也**不允许替别人取消**（取消他人的预定同样是越权 ✓）
                byte real = CustomRPC.CurrentSender;
                if (real != byte.MaxValue && real != senderPlayerId)
                {
                    LightLogger.LogWarning($"[RPC] **拒绝伪造来源的取消请求**：声称={senderPlayerId} 实际={real}");
                    return;
                }

                Roles.Assignment.RolePinManager.HandleCancel(senderPlayerId);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.CancelPinnedRole", ex);
            }
        }

        /// <summary>
        /// 向指定玩家聊天框显示一条系统消息（仅目标玩家本地显示）。
        ///
        /// ⚠️ 2026-10-06 审查 B12：`SelectRoles` 阶段（`HudManager.Chat` 还没就绪）发出的提示
        ///   原来**直接 return 丢弃** → 玩家永远看不到，而对应状态（比如"预定已被消耗"）早已生效 ✗
        ///   现在改成**挂起 + 每帧补发**（AGENTS §4.2.3 的"时机不对就晚点做"）。
        /// ⚠️ 顺带修掉 `HudManager.Instance?.Chat`：`HudManager` 是 Unity 对象，假 null 时 `?.` 挡不住（§4.6.1）✗
        /// </summary>
        [LidRPC]
        public static void ShowSystemMessage(byte targetPlayerId, string message)
        {
            try
            {
                if (string.IsNullOrEmpty(message)) return;

                switch (TryShowSystemMessage(targetPlayerId, message))
                {
                    case ShowResult.Shown:
                    case ShowResult.NotForMe:      // 不是给我的 → 直接丢（绝不能排队，否则会越堆越多）
                        return;

                    case ShowResult.NotReady:
                        if (!_pendingMessages.Contains((targetPlayerId, message)))
                        {
                            _pendingMessages.Add((targetPlayerId, message));
                            LightLogger.Log($"[RPC] 系统消息挂起（聊天框未就绪）：{message}（待发 {_pendingMessages.Count} 条）");
                        }
                        return;
                }
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.ShowSystemMessage", ex);
            }
        }

        private enum ShowResult { Shown, NotForMe, NotReady }

        private static readonly List<(byte PlayerId, string Message)> _pendingMessages = new();

        /// <summary>尝试立刻显示：`NotForMe` = 目标不是我；`NotReady` = 聊天框还没就绪（可延后重试）。</summary>
        private static ShowResult TryShowSystemMessage(byte targetPlayerId, string message)
        {
            var pc = PlayerControl.LocalPlayer;
            if (pc == null || pc.PlayerId != targetPlayerId) return ShowResult.NotForMe;

            var hud = HudManager.Instance;
            if (hud == null) return ShowResult.NotReady;
            var chat = hud.Chat;
            if (chat == null || !chat.gameObject.activeInHierarchy) return ShowResult.NotReady;

            string orig = pc.name;
            pc.SetName("System");
            chat.AddChat(pc, message, false);
            pc.SetName(orig);
            return ShowResult.Shown;
        }

        /// <summary>每帧补发挂起的系统消息（由 `PlayerControl.FixedUpdate` 补丁驱动）。</summary>
        internal static void TickPendingMessages()
        {
            if (_pendingMessages.Count == 0) return;

            try
            {
                for (int i = _pendingMessages.Count - 1; i >= 0; i--)
                {
                    var (pid, msg) = _pendingMessages[i];
                    if (TryShowSystemMessage(pid, msg) != ShowResult.Shown) continue;   // 还没就绪 → 留到下帧
                    _pendingMessages.RemoveAt(i);
                }
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.TickPendingMessages", ex);
            }
        }

        [LidRPC(OnlyHost = true)]
        public static void KickPlayerWithReason(byte playerId, string reason)
        {
            try
            {
                foreach (var pc in PlayerControl.AllPlayerControls)
                    if (pc.PlayerId == playerId)
                    {
                        if (PlayerControl.LocalPlayer.PlayerId == playerId)
                        {
                            Utilities.LightUtils.KickManager.kickReason = reason;
                            Utilities.LightUtils.KickManager.kickReasonConsumeUntil = Time.realtimeSinceStartup + 5f;
                        }
                        var client = Utilities.LightUtils.GetClient(pc);
                        if (client != null) AmongUsClient.Instance.KickPlayer(client.Id, false);
                        break;
                    }
            }
            catch (Exception ex)
            {
                LightLogger.LogError("RpcDefinitions.KickPlayerWithReason", ex);
            }
        }
    }

    // =====================================================================
    // 可复用的 static 方法
    // =====================================================================

    /// <summary>
    /// 游戏操作工具。提供常用操作的静态方法。
    /// </summary>
    public static class GameActions
    {
        /// <summary>分配角色给玩家（同步）</summary>
        public static void AssignRole(Game.Player player, RoleTemplate role)
        {
            try
            {
                player.SetRole(role, role.DefaultArguments);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("GameActions.AssignRole", ex);
            }
        }

        /// <summary>让玩家自杀</summary>
        public static void KillSelf(PlayerControl player, string reason = "suicide")
        {
            try
            {
                RpcDefinitions.Suicide(player, true, reason);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("GameActions.KillSelf", ex);
            }
        }

        /// <summary>击杀玩家</summary>
        public static void Murder(PlayerControl killer, PlayerControl victim)
        {
            try
            {
                RpcDefinitions.MurderPlayer(killer, victim);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("GameActions.Murder", ex);
            }
        }

        /// <summary>复活玩家（仅房主）</summary>
        public static void Revive(PlayerControl player)
        {
            try
            {
                RpcDefinitions.RevivePlayer(player.PlayerId);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("GameActions.Revive", ex);
            }
        }

        /// <summary>传送玩家</summary>
        public static void Teleport(PlayerControl player, Vector2 position)
        {
            try
            {
                RpcDefinitions.TeleportPlayer(player.PlayerId, position);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("GameActions.Teleport", ex);
            }
        }

        /// <summary>隐身/显形</summary>
        public static void SetInvisible(PlayerControl player, bool invisible)
        {
            try
            {
                RpcDefinitions.SetPlayerInvisible(player.PlayerId, invisible);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("GameActions.SetInvisible", ex);
            }
        }

        /// <summary>召开紧急会议</summary>
        public static void StartMeeting()
        {
            try
            {
                RpcDefinitions.RpcStartMeeting();
            }
            catch (Exception ex)
            {
                LightLogger.LogError("GameActions.StartMeeting", ex);
            }
        }

        /// <summary>强制结束会议</summary>
        public static void ForceEndMeeting()
        {
            try
            {
                RpcDefinitions.ForceEndMeeting();
            }
            catch (Exception ex)
            {
                LightLogger.LogError("GameActions.ForceEndMeeting", ex);
            }
        }

        /// <summary>破坏紧急按钮</summary>
        public static void BreakEmergencyButton()
        {
            try
            {
                RpcDefinitions.BreakEmergencyButton();
            }
            catch (Exception ex)
            {
                LightLogger.LogError("GameActions.BreakEmergencyButton", ex);
            }
        }

        /// <summary>显示聊天</summary>
        public static void ShowChat()
        {
            try
            {
                RpcDefinitions.ShowChat();
            }
            catch (Exception ex)
            {
                LightLogger.LogError("GameActions.ShowChat", ex);
            }
        }

        /// <summary>隐藏聊天</summary>
        public static void HideChat()
        {
            try
            {
                RpcDefinitions.HideChat();
            }
            catch (Exception ex)
            {
                LightLogger.LogError("GameActions.HideChat", ex);
            }
        }

        /// <summary>发送聊天消息</summary>
        public static void SendMessage(PlayerControl player, string message)
        {
            try
            {
                RpcDefinitions.SendChatMessage(player.PlayerId, message);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("GameActions.SendMessage", ex);
            }
        }

        /// <summary>踢出玩家</summary>
        public static void Kick(PlayerControl player, string reason = "")
        {
            try
            {
                if (!string.IsNullOrEmpty(reason))
                    RpcDefinitions.SetKickReason(player.PlayerId, reason);
                RpcDefinitions.KickPlayer(player.PlayerId);
            }
            catch (Exception ex)
            {
                LightLogger.LogError("GameActions.Kick", ex);
            }
        }

        /// <summary>获取所有存活玩家</summary>
        public static System.Collections.Generic.IEnumerable<PlayerControl> AlivePlayers()
        {
            foreach (var pc in PlayerControl.AllPlayerControls)
                if (pc != null && !pc.Data.IsDead) yield return pc;
        }

        /// <summary>获取所有内鬼</summary>
        public static System.Collections.Generic.IEnumerable<PlayerControl> Impostors()
        {
            foreach (var pc in PlayerControl.AllPlayerControls)
                if (pc?.Data?.Role?.IsImpostor == true) yield return pc;
        }

        /// <summary>获取最近玩家</summary>
        public static PlayerControl GetClosestPlayer(PlayerControl source, float maxDistance = 2f)
        {
            try
            {
                PlayerControl closest = null;
                float closestDist = maxDistance;
                foreach (var pc in AlivePlayers())
                {
                    if (pc == source) continue;
                    float dist = Vector2.Distance(source.transform.position, pc.transform.position);
                    if (dist < closestDist) { closestDist = dist; closest = pc; }
                }
                return closest;
            }
            catch (Exception ex)
            {
                LightLogger.LogError("GameActions.GetClosestPlayer", ex);
                return null;
            }
        }

        /// <summary>获取本地玩家</summary>
        public static Game.Player LocalPlayer => Game.GameManager.Instance?.LocalPlayer;

        /// <summary>是否是房主</summary>
        public static bool IsHost => AmongUsClient.Instance?.AmHost ?? false;

        /// <summary>是否在游戏中</summary>
        public static bool InGame => AmongUsClient.Instance?.GameState == InnerNet.InnerNetClient.GameStates.Started;
    }
}
