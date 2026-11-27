using System.Collections;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using HarmonyLib;
using Light.Utilities;
using LightInDark.Core;
using UnityEngine;

namespace Light.Patches;

/// <summary>
/// 会议结束黑屏兜底：放逐流程结束后检查原版 <c>HudManager.FullScreen</c>，
/// 若仍是接近不透明的黑（黑幕没随原版协程退掉）就复位透明。
/// 原版流程正常时这里不会写入任何东西（纯差量）。
///
/// ⚠️ 协程必须挂在常驻对象（<see cref="Dispatcher"/>）上：
///   原来挂在 <c>ExileController</c> 自己身上，而该对象在放逐结束就被销毁，
///   协程会一起终止 —— 永远等不到 `Instance == null`，兜底从未真正执行过。
/// </summary>
[HarmonyPatch(typeof(ExileController), nameof(ExileController.Begin))]
public static class MeetingBlackScreenFixPatch
{
    public static void Postfix()
    {
        try
        {
            var host = Dispatcher.Instance;
            if (host != null) host.StartCoroutine(CoFixAfterExile().WrapToIl2Cpp());
        }
        catch (System.Exception ex)
        {
            LightLogger.LogWarning($"[BlackScreenFix] 启动失败: {ex.Message}");
        }
    }

    private static IEnumerator CoFixAfterExile()
    {
        // 等放逐控制器销毁（上限 10 秒，防卡死）
        float wait = 0f;
        while (ExileController.Instance != null && wait < 10f)
        {
            wait += Time.deltaTime;
            yield return null;
        }

        // 留出原版黑幕淡出的时间，避免把正常的过渡截断
        for (float t = 0f; t < 0.5f; t += Time.deltaTime) yield return null;

        var hud = HudManager.Instance;
        var screen = hud != null ? hud.FullScreen : null;
        if (screen == null) yield break;

        var c = screen.color;
        if (c.a > 0.95f && c.r < 0.05f && c.g < 0.05f && c.b < 0.05f)
        {
            screen.color = new Color(c.r, c.g, c.b, 0f);
            LightLogger.Log($"[BlackScreenFix] 会议后残留黑幕（等待 {wait:0.0}s）→ 已复位 FullScreen");
        }
    }
}
