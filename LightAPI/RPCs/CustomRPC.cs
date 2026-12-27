using System;
using System.Collections.Generic;
using HarmonyLib;
using Hazel;
using InnerNet;
using LightInDark.Core;
using UnityEngine;

namespace LightInDark.RPCs
{
    public static class CustomRPC
    {
        public const byte RpcCallId = 200;
        private static readonly Dictionary<int, Action<MessageReader>> _handlers = new();

        [field: ThreadStatic] internal static PlayerControl Sender { get; private set; }
        public static byte CurrentSender => Sender == null ? byte.MaxValue : Sender.PlayerId;

        public static void Register(string hash, Action<MessageReader> handler)
        {
            int id = hash.ComputeConstantHash();
            _handlers[id] = handler;
            LightLogger.Log($"[CustomRPC] 注册: {hash} (hash={id})");
        }

        public static void Send(string hash, Action<MessageWriter> writer, bool reliable = true)
            => SendOnly(hash, writer, reliable);

        public static void SendOnly(string hash, Action<MessageWriter> writer, bool reliable = true)
            => TrySend(hash, writer, reliable);

        public static void SendTo(PlayerControl target, string hash, Action<MessageWriter> writer, bool reliable = true)
        {
            // 负数是广播或未分配的连接，不能把定向消息发给全房间。
            var client = AmongUsClient.Instance;
            if (client == null || target == null || target.isDummy || target.OwnerId < 0) return;
            if (client.GetClient(target.OwnerId)?.Character != target) return;
            TrySend(hash, writer, reliable, target.OwnerId);
        }

        internal static bool TrySend(string name, Action<MessageWriter> write, bool reliable, int targetId = -1)
        {
            var client = AmongUsClient.Instance;
            var local = PlayerControl.LocalPlayer;
            if (client == null || local == null || local.PlayerId == byte.MaxValue ||
                client.GameState is not (InnerNetClient.GameStates.Joined or InnerNetClient.GameStates.Started))
                return false;

            try
            {
                var writer = client.StartRpcImmediately(local.NetId, RpcCallId,
                    reliable ? SendOption.Reliable : SendOption.None, targetId);
                try
                {
                    writer.Write(name.ComputeConstantHash());
                    write?.Invoke(writer);
                }
                catch
                {
                    writer.Recycle();
                    throw;
                }
                client.FinishRpcImmediately(writer);
                return true;
            }
            catch (Exception ex)
            {
                LightLogger.LogError($"[CustomRPC] 发送失败: {name}", ex);
                return false;
            }
        }

        internal static void Dispatch(PlayerControl sender, Action invoke)
        {
            var previous = Sender;
            Sender = sender;
            try { invoke(); }
            finally { Sender = previous; }
        }

        internal static void HandleRpcFrom(PlayerControl sender, MessageReader reader)
        {
            try
            {
                var client = AmongUsClient.Instance;
                if (client == null || sender == null || sender == PlayerControl.LocalPlayer || sender.isDummy ||
                    sender.PlayerId == byte.MaxValue || client.GetClient(sender.OwnerId)?.Character != sender) return;

                int hash = reader.ReadInt32();
                if (_handlers.TryGetValue(hash, out var handler))
                    Dispatch(sender, () => handler(reader));
                else
                    LightLogger.LogWarning($"[CustomRPC] 未知 RPC hash: {hash}");
            }
            catch (Exception ex)
            {
                LightLogger.LogError("[CustomRPC] 接收失败", ex);
            }
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.HandleRpc))]
    public static class PlayerControlRpcPatch
    {
        public static bool Prefix(PlayerControl __instance, byte callId, MessageReader reader)
        {
            if (callId != CustomRPC.RpcCallId) return true;
            CustomRPC.HandleRpcFrom(__instance, reader);
            return false;
        }
    }

    public static class MessageWriterExtensions
    {
        public static void WritePlayer(this MessageWriter writer, PlayerControl player)
            => writer.Write(player == null ? byte.MaxValue : player.PlayerId);

        public static void WriteVector2(this MessageWriter writer, Vector2 value)
        {
            writer.Write(value.x);
            writer.Write(value.y);
        }

        public static void WriteVector3(this MessageWriter writer, Vector3 value)
        {
            writer.Write(value.x);
            writer.Write(value.y);
            writer.Write(value.z);
        }
    }

    public static class MessageReaderExtensions
    {
        public static PlayerControl ReadPlayer(this MessageReader reader)
        {
            byte id = reader.ReadByte();
            if (id == byte.MaxValue) return null;
            foreach (var pc in PlayerControl.AllPlayerControls)
                if (pc != null && pc.PlayerId == id) return pc;
            return null;
        }

        public static Vector2 ReadVector2(this MessageReader reader)
            => new(reader.ReadSingle(), reader.ReadSingle());

        public static Vector3 ReadVector3(this MessageReader reader)
            => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
    }

    internal static class HashHelper
    {
        public static int ComputeConstantHash(this string str)
        {
            int hash = 0;
            foreach (char c in str) hash = unchecked(hash * 31 + c);
            return hash;
        }
    }
}
