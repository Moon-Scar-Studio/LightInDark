using LightInDark;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Light.Patches;

// From : AUnlocker
[HarmonyPatch(typeof(HudManager), nameof(HudManager.SetHudActive), typeof(PlayerControl), typeof(RoleBehaviour), typeof(bool))]
public static class HudManager_SetHudActive
{
    public static void Postfix(HudManager __instance, RoleBehaviour role, bool isActive)
    {
        if (!LightPlugin.LightSettingsData.ShowTaskPanelInMeeting) return;
        if (!MeetingHud.Instance) return;
        if (__instance.TaskPanel == null) return;

        // Modify openPosition so the task panel appears on top of the meeting screen
        var openPosition = __instance.TaskPanel.openPosition;
        openPosition.z = -20f;
        __instance.TaskPanel.openPosition = openPosition;

        __instance.TaskPanel.gameObject.SetActive(true);
    }
}
[HarmonyPatch(typeof(TaskPanelBehaviour), nameof(TaskPanelBehaviour.SetTaskText))]
public static class MyTaskPanelPatch
{
    public static void Postfix(TaskPanelBehaviour __instance, string __0)
    {
        if (__instance == null || __instance.taskText == null) return;

        var local = LightPlayer.LocalPlayer;
        if (local == null || local.Role == null) return;

        string header = $"<color=#{ColorUtility.ToHtmlStringRGB(local.Role.Color.ToUnityColor())}>{local.Role.Name}:\n{local.Role.IntroText}</color>";
        __instance.taskText.text = string.IsNullOrEmpty(__0) ? header : $"{header}\n<size=90%>{__0}</size>";
    }
}
