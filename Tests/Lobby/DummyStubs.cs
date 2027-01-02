using AmongUs.GameOptions;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using InnerNet;
using UnityEngine;

namespace UnityEngine
{
    public readonly record struct Vector2(float X, float Y);
    public class Transform { public Vector2 position; }
    public static class Random { public static int Range(int min, int max) => min; }
}
namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    public class Il2CppStructArray<T>(int length) { public int Length => length; }
}
namespace InnerNet
{
    public enum SpawnFlags { None, IsClientCharacter }
    public class InnerNetObject : UnityEngine.Object { public uint NetId; public SpawnFlags SpawnFlags; }
    public class ClientData { public PlayerControl Character; }
}
public partial class AmongUsClient
{
    public PlayerControl PlayerPrefab = new();
    public readonly Dictionary<uint, InnerNetObject> Objects = new();
    public bool RejectControl;
    private uint nextId = 100;

    public void Spawn(InnerNetObject obj, int owner, SpawnFlags flags)
    {
        if (owner != -2 || flags != SpawnFlags.None || Objects.ContainsValue(obj))
            throw new InvalidOperationException("错误的身份或重复登记");
        if (RejectControl && obj is PlayerControl) return;
        obj.NetId = nextId++;
        Objects.Add(obj.NetId, obj);
    }
    public void Despawn(InnerNetObject obj) => Objects.Remove(obj.NetId);
    public T FindObjectByNetId<T>(uint id) where T : InnerNetObject => Objects.GetValueOrDefault(id) as T;
}
public partial class GameData
{
    public readonly List<NetworkedPlayerInfo> AllPlayers = new();
    public bool AutoRegister;
    public sbyte? NextId;
    public sbyte GetAvailableId() => NextId ?? (sbyte)Enumerable.Range(0, 15)
        .FirstOrDefault(i => GetPlayerById((byte)i) == null, -1);
    public NetworkedPlayerInfo GetPlayerById(byte id) => AllPlayers.Find(p => p.PlayerId == id);
    public NetworkedPlayerInfo AddDummy(PlayerControl pc)
    {
        var info = new NetworkedPlayerInfo { PlayerId = pc.PlayerId, _object = pc };
        AllPlayers.Add(info);
        PlayerCount++;
        if (AutoRegister) AmongUsClient.Instance.Spawn(info, -2, SpawnFlags.None);
        return info;
    }
    public bool RemovePlayer(byte id)
    {
        if (!AllPlayers.Remove(GetPlayerById(id))) return false;
        PlayerCount--;
        return true;
    }
}
public class NetworkedPlayerInfo : InnerNetObject
{
    public byte PlayerId;
    public bool Disconnected, IsDead, Dirty;
    public PlayerControl _object;
    public PlayerControl Object => _object;
    public RoleTypes? Role;
    public int TaskCount = -1;
    public void RpcSetTasks(Il2CppStructArray<byte> tasks) => TaskCount = tasks.Length;
    public void MarkDirty() => Dirty = true;
}
public class DummyBehaviour { public bool enabled; }
public class NetTransform
{
    public Vector2 Position;
    public void SnapTo(Vector2 position) => Position = position;
}
public class CosmeticsLayer
{
    public const string EMPTY_HAT_ID = "", EMPTY_VISOR_ID = "", EMPTY_SKIN_ID = "", EMPTY_PET_ID = "";
    public byte ColorId;
}
public partial class PlayerControl
{
    public Transform transform = new();
    public UnityEngine.Object gameObject = new();
    public NetTransform NetTransform = new();
    public CosmeticsLayer cosmetics = new();
    public DummyBehaviour Behaviour = new();
    public T GetComponent<T>() where T : class => Behaviour as T;
    public void SetName(string name) { }
    public void SetColor(byte id) => cosmetics.ColorId = id;
    public void SetHat(string name, byte id) { }
    public void SetVisor(string name, byte id) { }
    public void SetSkin(string name, byte id) { }
    public void SetPet(string name, byte id) { }
    public void RpcSetRole(RoleTypes role, bool replace)
    {
        if (Data.Role != role) throw new InvalidOperationException("广播前没有设置底色职业");
    }
}
public class AccountManager { public static AccountManager Instance = new(); public string GetRandomName() => "dummy"; }
public class ShipStatus : InnerNetObject
{
    public static ShipStatus Instance;
    public void SpawnPlayer(PlayerControl pc, int count, bool initial) => pc.transform.position = new(count, 1);
}
public class GameManager { public void StartGame() { } public void FixedUpdate() { } }
public class MainMenuManager { public void Start() { } }
public class MeetingHud { public static MeetingHud Instance; }
public class ExileController { public static ExileController Instance; }
namespace AmongUs.GameOptions { public enum RoleTypes { Crewmate } }
public class RoleManager
{
    public static RoleManager Instance = new();
    public void SetRole(PlayerControl pc, RoleTypes role) => pc.Data.Role = role;
}
namespace LightInDark.Roles
{
    public record RoleTemplate(string CodeName) { public int[] DefaultArguments => []; }
    public static class RoleRegistry
    {
        public static bool Ready = true;
        public static RoleTemplate GetByName(string name) => Ready && name == "crewmate" ? new(name) : null;
    }
}
namespace LightInDark.RPCs
{
    public class LidRPCAttribute : Attribute
    {
        public bool OnlyHost { get; set; }
        public bool ToHost { get; set; }
        public bool LocalExecute { get; set; }
    }
    public static class LidRpcRegistry
    {
        public static readonly List<byte> Targets = new();
        public static void SendTo<T>(PlayerControl target, Action<T> rpc, T value) => Targets.Add(target.PlayerId);
    }
    public static class CustomRPC { public static byte CurrentSender = byte.MaxValue; }
    public static partial class RpcDefinitions
    {
        public static int Applications;
        private static void ApplyRole(Game.Player player, Roles.RoleTemplate role, int[] args)
        {
            player.Role = role.CodeName;
            Applications++;
        }
    }
}
