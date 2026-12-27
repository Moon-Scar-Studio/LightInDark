using System.Reflection;
using Hazel;
using InnerNet;

namespace HarmonyLib
{
    public class HarmonyPatch : Attribute { public HarmonyPatch(Type type, string name) { } }
    public class HarmonyMethod { public HarmonyMethod(Type type, string name) { } }
    public class Harmony
    {
        public int PatchCount;
        public void Patch(MethodInfo method, HarmonyMethod prefix) => PatchCount++;
    }
}

namespace UnityEngine
{
    public struct Vector2(float x, float y) { public float x = x, y = y; }
    public struct Vector3(float x, float y, float z) { public float x = x, y = y, z = z; }
}

namespace InnerNet
{
    public class InnerNetClient
    {
        public enum GameStates { NotJoined, Joined, Started }
        public GameStates GameState;
    }

    public record ClientData(PlayerControl Character);
}

public class PlayerControl
{
    public static PlayerControl LocalPlayer;
    public static readonly PlayerControl[] AllPlayerControls =
    [
        new() { PlayerId = 3, OwnerId = 101, NetId = 301 },
        new() { PlayerId = 7, OwnerId = 202, NetId = 702 }
    ];
    public byte PlayerId;
    public int OwnerId;
    public uint NetId;
    public bool isDummy;
    public void HandleRpc(byte callId, MessageReader reader) { }
}

public record Packet(uint NetId, byte CallId, SendOption Option, int TargetId, byte[] Bytes);

public class AmongUsClient : InnerNetClient
{
    public static readonly AmongUsClient Instance = new();
    public readonly List<Packet> Wire = new();
    public int HostId = PlayerControl.AllPlayerControls[0].OwnerId;
    public int ClientId;
    public bool AmHost => ClientId == HostId;

    public void SwitchTo(PlayerControl player)
    {
        PlayerControl.LocalPlayer = player;
        ClientId = player.OwnerId;
    }

    public ClientData GetClient(int id)
    {
        var player = PlayerControl.AllPlayerControls.FirstOrDefault(p => p.OwnerId == id);
        return player == null ? null : new ClientData(player);
    }

    public MessageWriter StartRpcImmediately(uint netId, byte callId, SendOption option, int targetId)
        => new(new Packet(netId, callId, option, targetId, []));

    public void FinishRpcImmediately(MessageWriter writer)
        => Wire.Add(writer.Packet with { Bytes = writer.ToArray() });
}

namespace Hazel
{
    public enum SendOption { None, Reliable }

    public class MessageWriter(Packet packet) : BinaryWriter(new MemoryStream())
    {
        public Packet Packet => packet;
        public byte[] ToArray() => ((MemoryStream)BaseStream).ToArray();
        public void Recycle() => Dispose();
    }

    public class MessageReader(byte[] data) : BinaryReader(new MemoryStream(data)) { }
}

namespace LightInDark.Core
{
    public static class LightLogger
    {
        public static void Log(string value) { }
        public static void LogWarning(string value) { }
        public static void LogError(string value, Exception error) => Console.WriteLine(value + ": " + error.Message);
    }
}

namespace LightInDark.Modifiers.Buffs
{
    public static class BuffSync { public static void EnsureRegistered() { } }
}

namespace LightInDark.Visual
{
    public static class PlayerAppearance { public static void EnsureRegistered() { } }
}
