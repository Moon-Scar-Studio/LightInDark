using AmongUs.GameOptions;
using HarmonyLib;
using InnerNet;
using Light.Config;
using Light.Utilities;
using LightInDark.Configuration;
using LightInDark.Game;

namespace Light.Patches;

[HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.FinallyBegin))]
public static class FreePlayDummyPatch
{
    public static void Prefix()
    {
        var client = AmongUsClient.Instance;
        if (client == null || !client.AmHost || client.GameState != InnerNetClient.GameStates.Joined) return;
        if (GameModeConfigRegistrar.SelectedMode?.Id != GameModeRegistry.FreePlay) return;
        var options = GameOptionsManager.Instance;
        if (options == null || !options.HasOptions || options.CurrentGameOptions.GameMode != GameModes.Normal) return;

        // 倒计时结束后再确认没有房客，包括已连接但尚未生成角色的连接。
        int target = ConfigRegistry.GetInt(GameModeConfigRegistrar.DummyKey);
        var local = PlayerControl.LocalPlayer;
        if (target <= 0 || local == null || client.allClients.Count != 1) return;
        int current = 0;
        foreach (var pc in PlayerControl.AllPlayerControls)
        {
            if (pc == null || pc == local) continue;
            if (!pc.isDummy) return;
            current++;
        }
        if (current < target) DummySpawner.SpawnNow(target - current);
    }
}
