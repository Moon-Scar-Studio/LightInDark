using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Hazel;
using InnerNet;
using LightInDark.Core;
using UnityEngine;

namespace LightInDark.RPCs
{
    /// <summary>标记一个静态方法为 RPC。定义即用。</summary>
    [AttributeUsage(AttributeTargets.Method)]
    public class LidRPCAttribute : Attribute
    {
        public bool OnlyHost { get; set; } = false;
        /// <summary>请求仅交给房主处理，房客不执行本地副本。</summary>
        public bool ToHost { get; set; }
        public bool AllowInLobby { get; set; }
        public bool Reliable { get; set; } = true;
        /// <summary>是否在发送端本地执行（默认 true）</summary>
        public bool LocalExecute { get; set; } = true;
    }

    /// <summary>
    /// RPC 自动注册器。
    /// 扫描 [LidRPC] 方法，
    /// Harmony Prefix 拦截调用，序列化参数发送，
    /// 发送成功后按配置在本地执行一次。
    /// </summary>
    public static class LidRpcRegistry
    {
        private static readonly HashSet<Assembly> ScannedAssemblies = new();

        private class RpcEntry
        {
            public string HashStr;
            public int Hash;
            public MethodInfo Method;
            public ParameterInfo[] Parameters;
            public bool OnlyHost;
            public bool ToHost;
            public bool AllowInLobby;
            public bool Reliable;
            public bool LocalExecute;
        }

        private static readonly Dictionary<int, RpcEntry> _entries = new();

        /// <summary>
        /// **已注册的 RPC 清单**（给调试工具用 ✓ 2026-10-25 用户要求"RPC 触发器"）
        /// <para>按名字排序 ✓，含参数类型（调试面板靠它显示 + 生成默认参数 ✓）</para>
        /// </summary>
        public static List<LidRpcInfo> GetRpcs()
        {
            var list = new List<LidRpcInfo>(_entries.Count);
            foreach (var entry in _entries.Values)
            {
                try
                {
                    list.Add(new LidRpcInfo(entry.HashStr, entry.Hash, entry.OnlyHost, entry.Method, entry.Parameters));
                }
                catch { }
            }
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return list;
        }

        /// <summary>**触发**一条已注册的 RPC（调试用 ✓）：参数按类型填默认值（byte → 本地玩家 id ✓）</summary>
        /// <param name="info"><see cref="GetRpcs"/> 里的一项 ✓</param>
        /// <param name="overrides">可选：按下标覆盖参数值 ✓（null 的项自动填默认 ✓）</param>
        /// <returns>是否真的调用了 ✓</returns>
        public static bool Invoke(LidRpcInfo info, object[] overrides = null)
        {
            if (info == null) return false;

            try
            {
                var args = new object[info.Parameters.Length];
                for (int i = 0; i < args.Length; i++)
                {
                    if (overrides != null && i < overrides.Length && overrides[i] != null)
                    {
                        args[i] = overrides[i];
                        continue;
                    }
                    args[i] = DefaultArg(info.Parameters[i].ParameterType);
                }

                // 走正常调用（会被 Prefix 拦截 → 广播 + 本地执行 ✓，跟业务代码调它一模一样 ✓）
                info.Method.Invoke(null, args);
                LightLogger.Log($"[RpcTrigger] 已触发 {info.Name}（{(info.OnlyHost ? "OnlyHost" : "广播")}）参数：{Describe(args)}");
                return true;
            }
            catch (Exception ex)
            {
                LightLogger.LogError($"[RpcTrigger] 触发 {info.Name} 失败", ex);
                return false;
            }
        }

        private static object DefaultArg(Type type)
        {
            try
            {
                if (type == typeof(byte))
                    return PlayerControl.LocalPlayer != null ? PlayerControl.LocalPlayer.PlayerId : (byte)0;
                if (type == typeof(string)) return "";
                if (type == typeof(bool)) return false;
                if (type == typeof(float)) return 0f;
                if (type == typeof(int)) return 0;
                if (type == typeof(PlayerControl)) return PlayerControl.LocalPlayer;
                if (type == typeof(byte[])) return Array.Empty<byte>();
                return type.IsValueType ? Activator.CreateInstance(type) : null;
            }
            catch { return null; }
        }

        private static string Describe(object[] args)
        {
            if (args == null || args.Length == 0) return "无";
            var parts = new string[args.Length];
            for (int i = 0; i < args.Length; i++)
                parts[i] = args[i] == null ? "null" : args[i].ToString();
            return string.Join(", ", parts);
        }

        public static void ScanAndPatch(Harmony harmony) => ScanAndPatch(harmony, typeof(LidRpcRegistry).Assembly);

        public static void ScanAndPatch(Harmony harmony, Assembly assembly)
        {
            try
            {
                if (ScannedAssemblies.Contains(assembly)) return;
                foreach (var type in assembly.GetTypes())
                {
                    foreach (var method in type.GetMethods(
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
                    {
                        var attr = method.GetCustomAttribute<LidRPCAttribute>();
                        if (attr == null) continue;

                        var hashStr = $"{type.FullName}.{method.Name}";
                        var hash = hashStr.ComputeConstantHash();
                        if (_entries.TryGetValue(hash, out var registered))
                        {
                            if (registered.Method != method)
                                LightLogger.LogWarning($"[LidRPC] 重复标识：{hashStr} 与 {registered.HashStr}");
                            continue;
                        }

                        var entry = new RpcEntry
                        {
                            HashStr = hashStr,
                            Hash = hash,
                            Method = method,
                            Parameters = method.GetParameters(),
                            OnlyHost = attr.OnlyHost,
                            ToHost = attr.ToHost,
                            AllowInLobby = attr.AllowInLobby,
                            Reliable = attr.Reliable,
                            LocalExecute = attr.LocalExecute,
                        };
                        var prefix = new HarmonyMethod(typeof(LidRpcRegistry), nameof(RpcPrefix));
                        harmony.Patch(method, prefix: prefix);
                        _entries.Add(hash, entry);

                        CustomRPC.Register(hashStr, reader =>
                        {
                            if (!CanDispatch(entry, CustomRPC.Sender)) return;
                            if (entry.ToHost && !AmongUsClient.Instance.AmHost) return;
                            var args = DeserializeArgs(reader, entry.Parameters);
                            InvokeLocally(entry.Method, args);
                        });

                        LightLogger.Log($"[LidRPC] 注册: {hashStr} (hash={hash}, {entry.Parameters.Length} params, local={entry.LocalExecute})");
                    }
                }

                ScannedAssemblies.Add(assembly);
                LightLogger.Log($"[LidRPC] 已扫描 {assembly.GetName().Name}，共 {_entries.Count} 个 RPC");
                if (assembly != typeof(LidRpcRegistry).Assembly) return;

                // Buff 的定向同步 RPC（不走 LidRPC 的"全广播"，见 BuffSync 的注释）
                // 每个客户端都会跑到这里（Light\LightPlugin.cs:90 / LightAPI\LIDPlugin.cs:44）
                Modifiers.Buffs.BuffSync.EnsureRegistered();

                // 小黑人（匿名外观）的全场 / 单人同步 RPC，同样需要每个客户端都注册
                Visual.PlayerAppearance.EnsureRegistered();
            }
            catch (Exception ex)
            {
                LightLogger.LogError("LidRpcRegistry.ScanAndPatch", ex);
            }
        }

        // 只放行本次反射调用，处理器发起的新 RPC 仍需正常发送。
        [ThreadStatic] private static MethodBase _delivering;
        private static void InvokeLocally(MethodInfo method, object[] args)
        {
            var previous = _delivering;
            _delivering = method;
            try { method.Invoke(null, args); }
            finally { _delivering = previous; }
        }

        private static bool CanDispatch(RpcEntry entry, PlayerControl sender)
        {
            var client = AmongUsClient.Instance;
            if (client == null || sender == null) return false;
            if (client.GameState != InnerNetClient.GameStates.Started &&
                !(entry.AllowInLobby && client.GameState == InnerNetClient.GameStates.Joined)) return false;
            return !entry.OnlyHost || (sender == PlayerControl.LocalPlayer ? client.AmHost : sender.OwnerId == client.HostId);
        }

        /// <summary>向单个远端玩家发送已注册的单参数 RPC，不在本机执行。</summary>
        public static void SendTo<T>(PlayerControl target, Action<T> rpc, T value)
        {
            if (rpc == null || target == null || target == PlayerControl.LocalPlayer) return;
            var method = rpc.Method;
            string name = $"{method.DeclaringType?.FullName}.{method.Name}";
            if (!_entries.TryGetValue(name.ComputeConstantHash(), out var entry) || entry.Method != method ||
                entry.ToHost || !CanDispatch(entry, PlayerControl.LocalPlayer)) return;
            CustomRPC.SendTo(target, name, writer => SerializeArgs(writer, new object[] { value }, entry.Parameters), entry.Reliable);
        }

        /// <summary>
        /// Harmony Prefix — 拦截 [LidRPC] 方法调用。
        /// 发送 RPC + 本地执行。
        /// </summary>
        internal static bool RpcPrefix(MethodBase __originalMethod, object[] __args)
        {
            try
            {
                if (_delivering == __originalMethod)
                {
                    _delivering = null;
                    return true;
                }

                var name = $"{__originalMethod.DeclaringType?.FullName}.{__originalMethod.Name}";
                if (!_entries.TryGetValue(name.ComputeConstantHash(), out var entry)) return false;
                if (!CanDispatch(entry, PlayerControl.LocalPlayer)) return false;

                if (entry.ToHost)
                {
                    var client = AmongUsClient.Instance;
                    if (client.AmHost)
                    {
                        if (entry.LocalExecute)
                            CustomRPC.Dispatch(PlayerControl.LocalPlayer, () => InvokeLocally(entry.Method, __args));
                    }
                    else if (client.HostId >= 0)
                    {
                        var host = client.GetClient(client.HostId)?.Character;
                        if (host != null && host.OwnerId == client.HostId)
                            CustomRPC.SendTo(host, name, writer => SerializeArgs(writer, __args, entry.Parameters), entry.Reliable);
                    }
                    return false;
                }

                bool sent = CustomRPC.TrySend(entry.HashStr,
                    writer => SerializeArgs(writer, __args, entry.Parameters), entry.Reliable);
                if (sent && entry.LocalExecute)
                    CustomRPC.Dispatch(PlayerControl.LocalPlayer, () => InvokeLocally(entry.Method, __args));
            }
            catch (Exception ex)
            {
                LightLogger.LogError($"[LidRPC] {__originalMethod.Name} 执行失败", ex);
            }
            return false;
        }

        // ---- 序列化 ----

        private static void SerializeArgs(MessageWriter writer, object[] args, ParameterInfo[] parameters)
        {
            for (int i = 0; i < parameters.Length; i++)
            {
                var type = parameters[i].ParameterType;
                var value = args[i];
                if (value is Array array) CheckLength(array.Length);
                if (type.IsEnum) writer.Write(Convert.ToInt32(value));
                else if (type == typeof(byte)) writer.Write((byte)value);
                else if (type == typeof(int)) writer.Write((int)value);
                else if (type == typeof(float)) writer.Write((float)value);
                else if (type == typeof(bool)) writer.Write((bool)value);
                else if (type == typeof(string)) writer.Write((string?)value ?? "");
                else if (type == typeof(PlayerControl)) writer.WritePlayer((PlayerControl?)value);
                else if (type == typeof(Vector2)) writer.WriteVector2((Vector2)value);
                else if (type == typeof(Vector3)) writer.WriteVector3((Vector3)value);
                else if (type == typeof(byte[])) _WriteByteArray(writer, (byte[]?)value);
                else if (type == typeof(int[])) _WriteIntArray(writer, (int[]?)value);
                else if (type == typeof(string[])) _WriteStringArray(writer, (string[]?)value);
                else throw new NotSupportedException($"[LidRPC] 不支持的类型: {type.Name}");
            }
        }

        private static object?[] DeserializeArgs(MessageReader reader, ParameterInfo[] parameters)
        {
            var args = new object?[parameters.Length];
            for (int i = 0; i < parameters.Length; i++)
                args[i] = DeserializeArg(reader, parameters[i].ParameterType);
            return args;
        }

        private static object? DeserializeArg(MessageReader reader, Type type)
        {
            if (type.IsEnum) return Enum.ToObject(type, reader.ReadInt32());
            if (type == typeof(byte)) return reader.ReadByte();
            if (type == typeof(int)) return reader.ReadInt32();
            if (type == typeof(float)) return reader.ReadSingle();
            if (type == typeof(bool)) return reader.ReadBoolean();
            if (type == typeof(string)) return reader.ReadString();
            if (type == typeof(PlayerControl)) return reader.ReadPlayer();
            if (type == typeof(Vector2)) return reader.ReadVector2();
            if (type == typeof(Vector3)) return reader.ReadVector3();
            if (type == typeof(byte[])) return _ReadByteArray(reader);
            if (type == typeof(int[])) return _ReadIntArray(reader);
            if (type == typeof(string[])) return _ReadStringArray(reader);
            throw new NotSupportedException($"[LidRPC] 不支持的类型: {type.Name}");
        }

        private static void CheckLength(int length)
        {
            if (length is < 0 or > 1024) throw new FormatException($"RPC 数组长度无效：{length}");
        }

        // ---- 数组序列化辅助 ----

        private static void _WriteByteArray(MessageWriter writer, byte[]? arr)
        {
            if (arr == null) { writer.Write(0); return; }
            writer.Write(arr.Length);
            foreach (var v in arr) writer.Write(v);
        }

        private static void _WriteIntArray(MessageWriter writer, int[]? arr)
        {
            if (arr == null) { writer.Write(0); return; }
            writer.Write(arr.Length);
            foreach (var v in arr) writer.Write(v);
        }

        private static void _WriteStringArray(MessageWriter writer, string[]? arr)
        {
            if (arr == null) { writer.Write(0); return; }
            writer.Write(arr.Length);
            foreach (var v in arr) writer.Write(v ?? "");
        }

        private static byte[] _ReadByteArray(MessageReader reader)
        {
            int len = reader.ReadInt32();
            CheckLength(len);
            var arr = new byte[len];
            for (int i = 0; i < len; i++) arr[i] = reader.ReadByte();
            return arr;
        }

        private static int[] _ReadIntArray(MessageReader reader)
        {
            int len = reader.ReadInt32();
            CheckLength(len);
            var arr = new int[len];
            for (int i = 0; i < len; i++) arr[i] = reader.ReadInt32();
            return arr;
        }

        private static string[] _ReadStringArray(MessageReader reader)
        {
            int len = reader.ReadInt32();
            CheckLength(len);
            var arr = new string[len];
            for (int i = 0; i < len; i++) arr[i] = reader.ReadString();
            return arr;
        }
    }
/// <summary>
    /// **一条已注册 RPC 的元信息**（调试工具用 ✓ 2026-10-25）
    /// </summary>
    public sealed class LidRpcInfo
    {
        /// <summary>完整名（`命名空间.类.方法` ✓，调试面板搜名字用得到 ✓）</summary>
        public string Name { get; }

        /// <summary>短名（只有方法名 ✓）</summary>
        public string ShortName { get; }

        /// <summary>常量哈希（= 网络里的 id ✓，搜 id 就用它 ✓）</summary>
        public int Hash { get; }

        /// <summary>是否只接受房主 ✓</summary>
        public bool OnlyHost { get; }
        public bool ToHost { get; }

        /// <summary>被 patch 的静态方法 ✓</summary>
        public System.Reflection.MethodInfo Method { get; }

        /// <summary>形参（含名字 ✓）</summary>
        public System.Reflection.ParameterInfo[] Parameters { get; }

        /// <summary>显示用签名，如 `StartMeeting(byte reporterId, byte reportedId)` ✓</summary>
        public string Signature { get; }

        public LidRpcInfo(string name, int hash, bool onlyHost,
                          System.Reflection.MethodInfo method,
                          System.Reflection.ParameterInfo[] parameters)
        {
            Name = name ?? "";
            Hash = hash;
            OnlyHost = onlyHost;
            ToHost = method?.GetCustomAttribute<LidRPCAttribute>()?.ToHost == true;
            Method = method;
            Parameters = parameters ?? System.Array.Empty<System.Reflection.ParameterInfo>();

            int dot = Name.LastIndexOf('.');
            ShortName = dot >= 0 && dot + 1 < Name.Length ? Name.Substring(dot + 1) : Name;

            var parts = new string[Parameters.Length];
            for (int i = 0; i < Parameters.Length; i++)
                parts[i] = Parameters[i].ParameterType.Name + " " + Parameters[i].Name;
            Signature = ShortName + "(" + string.Join(", ", parts) + ")";
        }

        public override string ToString() => Signature;
    }
}
