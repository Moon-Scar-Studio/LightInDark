using HarmonyLib;
using InnerNet;
using LightInDark.Events;
using LightInDark.Game;
using LightInDark.Core;
using ModGameManager = LightInDark.Game.GameManager;
using ModEndGameManager = LightInDark.Game.EndGameManager;
using LightInDark.Language;

namespace Light.Patches;

[HarmonyPatch(typeof(ExileController))]
internal static class ExileSceneEndPatch
{
    private static ExileController _gameplayController;
    private static byte? _exiledPlayerId;
    private static bool _exiledWasJester;
    private static bool _isTie;
    private static bool _confirmImpostor;
    private static bool _victoryAttempted;

    [HarmonyPatch(nameof(ExileController.BeginForGameplay))]
    [HarmonyPrefix]
    public static void BeginForGameplayPrefix(ExileController __instance, NetworkedPlayerInfo player, bool voteTie)
    {
        _gameplayController = IsGameplayStarted() ? __instance : null;
        _exiledPlayerId = null;
        _exiledWasJester = false;
        _isTie = voteTie;
        _confirmImpostor = false;
        _victoryAttempted = false;
        if (_gameplayController == null || player == null || voteTie) return;

        _exiledPlayerId = player.PlayerId;
        var runtimePlayer = ModGameManager.Instance?.GetPlayer(player.PlayerId);
        _exiledWasJester = string.Equals(runtimePlayer?.VictoryRole?.CodeName, "Jester", System.StringComparison.OrdinalIgnoreCase);
    }

    [HarmonyPatch(nameof(ExileController.BeginForGameplay))]
    [HarmonyPostfix]
    public static void BeginForGameplayPostfix(ExileController __instance)
    {
        if (!ReferenceEquals(_gameplayController, __instance) || !_exiledWasJester) return;
        _confirmImpostor = __instance.initData != null && __instance.initData.confirmImpostor;
        if (_confirmImpostor
            && __instance.ImpostorText != null
            && __instance.ImpostorText.gameObject.activeSelf
            && !string.IsNullOrEmpty(__instance.ImpostorText.text))
            __instance.ImpostorText.text = Language.Translate("role.Jester.exileLine", "真正的表演，刚刚开始！");
    }

    [HarmonyPatch(nameof(ExileController.WrapUp))]
    [HarmonyPostfix]
    public static void WrapUpPostfix(ExileController __instance)
    {
        if (__instance == null || !ReferenceEquals(_gameplayController, __instance) || !IsGameplayStarted()) return;

        try
        {
            EventTriggers.OnExileSceneEnd(_exiledPlayerId, _isTie);
            TryEndJesterVictory(_exiledPlayerId, _isTie);
        }
        finally
        {
            _gameplayController = null;
            _exiledPlayerId = null;
            _exiledWasJester = false;
            _isTie = false;
            _confirmImpostor = false;
            _victoryAttempted = false;
        }
    }

    private static void TryEndJesterVictory(byte? playerId, bool isTie)
    {
        if (_victoryAttempted || !_exiledWasJester || !_exiledPlayerId.HasValue || isTie || playerId != _exiledPlayerId) return;
        _victoryAttempted = true;
        var client = AmongUsClient.Instance;
        if (client == null || !client.AmHost || !GameModeManager.AllowAutomaticEnd || DebugMode.Enabled) return;
        ModEndGameManager.TryEndGame(new VictoryResult(GameEndReason.CustomWin, "Jester", new[] { _exiledPlayerId.Value }), false, true);
    }

    private static bool IsGameplayStarted()
        => AmongUsClient.Instance?.GameState == InnerNetClient.GameStates.Started;
}
