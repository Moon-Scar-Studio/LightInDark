using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Light.UI.MainMenu;
using TMPro;
using UnityEngine.UI;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine.SceneManagement;
using LightInDark.Core;
using LightInDark.Utilities;
using Object = Il2CppSystem.Object;

namespace Light.Patches;

[HarmonyPatch(typeof(CreateGameOptions), nameof(CreateGameOptions.Start))]
public class ServerSelectPatch
{
    public static void Postfix(CreateGameOptions __instance)
    {
        try
        {
            __instance.tooltip.transform.parent.gameObject.SetActive(false);
            __instance.SelectMode(0, true);
            __instance.modeButtons[0].transform.parent.gameObject.SetActive(false);
            __instance.mapPicker.transform.SetLocalY(-1.245f);
            __instance.capacityOption.transform.SetLocalY(-1.15f);
            __instance.levelButtons[0].transform.parent.gameObject.SetActive(false);
            __instance.serverButton.transform.parent.SetLocalY(-1.84f);
            __instance.serverDropdown.transform.SetLocalY(-2.63f);
            __instance.capacityOption.ValidRange.max = LightUtils.IsCustomServer() ? 24 : 15;
            __instance.capacityOption.ValidRange.min = 4;
        }
        catch (System.Exception)
        {
        }
    }
}

[HarmonyPatch]
internal static class EnterCodeServerPatch
{
    private static EnterCodeManager? _panel;
    private static GameObject? _selector;
    private static GameObject? _originalRow;
    private static PassiveButton? _button;
    private static ServerDropdown? _dropdown;
    private static bool _rowWasActive;

    [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.OpenEnterCodeMenu))]
    [HarmonyPostfix]
    internal static void Open(MainMenuManager __instance)
    {
        Clear();
        try
        {
            var panel = __instance.enterCodeButtons.GetComponentInChildren<EnterCodeManager>(true);
            var create = __instance.createGameScreen;
            if (panel == null || panel.serverText == null || create == null || create.serverButton == null ||
                create.serverDropdown == null || LightServerList.AllowedRegions().Count == 0) return;

            _panel = panel;
            _originalRow = panel.serverText.transform.parent.gameObject;
            _rowWasActive = _originalRow.activeSelf;
            // 查询前原版信息容器可能隐藏，选服行独立挂在同一缩放层。
            var parent = panel.fieldsContainer.transform.parent;
            var template = create.serverButton.transform.parent;
            _selector = UnityEngine.Object.Instantiate(template.gameObject, parent, false);
            _selector.name = "LightEnterCodeServer";
            _selector.SetActive(false);
            var position = parent.InverseTransformPoint(_originalRow.transform.position);
            _selector.transform.localPosition = new Vector3(position.x, position.y, -5f);
            var box = _selector.transform.Find(create.serverButton.name);
            _button = box.GetComponentInChildren<PassiveButton>(true);
            _button.OnClick = new Button.ButtonClickedEvent();
            _button.OnClick.AddListener((Action)ShowOptions);

            _dropdown = UnityEngine.Object.Instantiate(create.serverDropdown, _selector.transform, false);
            _dropdown.gameObject.SetActive(false);
            _dropdown.transform.localScale = Vector3.one;
            var offset = create.serverDropdown.transform.localPosition - template.localPosition;
            _dropdown.transform.localPosition = new Vector3(offset.x / template.localScale.x, offset.y / template.localScale.y, -10f);
            UpdateLabel();
            _originalRow.SetActive(false);
            _selector.SetActive(true);
            if (ControllerManager.Instance != null) ControllerManager.Instance.AddSelectableUiElement(_button, false);
        }
        catch (Exception ex)
        {
            Clear();
            LightLogger.LogError("[选服] 输入代码界面初始化失败", ex);
        }
    }

    private static void ShowOptions()
    {
        if (_panel == null || _dropdown == null) return;
        if (_panel.enterCodeField.hasFocus) _panel.enterCodeField.LoseFocus();
        if (_panel.loadingIcon.activeInHierarchy || _dropdown.gameObject.activeSelf) return;
        _dropdown.Initialize((Action<string>)OnServerChanged, (Action)CloseOptions);
        _dropdown.gameObject.SetActive(true);
    }

    private static void CloseOptions()
    {
        if (_dropdown != null) _dropdown.gameObject.SetActive(false);
    }

    private static void UpdateLabel(string? name = null)
    {
        name ??= RegionName(DestroyableSingleton<ServerManager>.Instance.CurrentRegion);
        foreach (var label in _button!.GetComponentsInChildren<TextMeshPro>(true))
        {
            label.enableWordWrapping = false;
            label.enableAutoSizing = true;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.text = name;
        }
    }

    private static void OnServerChanged(string name)
    {
        CloseOptions();
        if (_panel == null) return;
        UpdateLabel(name);
        // 旧服的房间信息和令牌不能用于新服务器。
        _panel.SetGameFields(false);
        _panel.gameFound = null;
        _panel.matchmakerToken = null;
        _panel.enterCodeCheckmark.SetActive(false);
        _panel.joinGamePassiveButton.SetButtonEnableState(false);
        var field = _panel.enterCodeField;
        if (!string.IsNullOrEmpty(field.text) && field.text.Length == field.characterLimit)
            _panel.LookForGame();
    }

    internal static string RegionName(IRegionInfo region) =>
        DestroyableSingleton<TranslationController>.Instance.GetStringWithDefault(
            region.TranslateName, region.Name, new Il2CppReferenceArray<Object>(0));

    internal static bool Owns(ServerDropdown dropdown) => _dropdown != null && _dropdown == dropdown;

    [HarmonyPatch(typeof(EnterCodeManager), nameof(EnterCodeManager.OnDisable))]
    [HarmonyPrefix]
    internal static void OnDisable(EnterCodeManager __instance)
    {
        if (_panel == __instance) Clear();
    }

    private static void Clear()
    {
        if (_button != null && ControllerManager.Instance != null)
            ControllerManager.Instance.RemoveSelectableUiElement(_button);
        if (_selector != null)
        {
            _selector.SetActive(false);
            UnityEngine.Object.Destroy(_selector);
        }
        if (_originalRow != null) _originalRow.SetActive(_rowWasActive);
        _panel = null;
        _originalRow = null;
        _button = null;
        _selector = null;
        _dropdown = null;
    }
}

[HarmonyPatch]
public static class ServerDropDownPatch
{
    [HarmonyPatch(typeof(ServerDropdown), nameof(ServerDropdown.FillServerOptions))]
    [HarmonyPrefix]
    internal static bool FillServerOptions_Prefix(ServerDropdown __instance)
    {
        if (SceneManager.GetActiveScene().name == "FindAGame")
            return true;
        bool enterCode = EnterCodeServerPatch.Owns(__instance);
        int maxPerColumn = enterCode ? 5 : 6;
        float columnWidth = enterCode ? 4.2f : 4.15f;
        float buttonSpacing = enterCode ? 0.55f : 0.5f;
        var regions = LightServerList.AllowedRegions().OrderBy(ServerManager.DefaultRegions.Contains).ToList();
        var current = DestroyableSingleton<ServerManager>.Instance.CurrentRegion;
        int removed = regions.RemoveAll(region => region.Name == current.Name);
        if (enterCode || removed > 0)
        {
            __instance.defaultButtonSelected = __instance.firstOption;
            __instance.firstOption.ChangeButtonText(EnterCodeServerPatch.RegionName(current));
        }
        int options = regions.Count;
        int totalColumns = Math.Max(1, (options + maxPerColumn - 1) / maxPerColumn);
        for (int i = 0; i < regions.Count; i++)
        {
            var region = regions[i];
            var serverListButton = __instance.ButtonPool.Get<ServerListButton>();
            float xPos = (i / maxPerColumn - (totalColumns - 1) / 2f) * columnWidth;
            float yPos = __instance.y_posButton - buttonSpacing * (i % maxPerColumn);

            serverListButton.transform.localPosition = new Vector3(xPos, yPos, -1f);
            serverListButton.transform.localScale = Vector3.one;

            serverListButton.Text.enableWordWrapping = false;
            serverListButton.Text.enableAutoSizing = true;
            serverListButton.Text.overflowMode = TextOverflowModes.Ellipsis;
            serverListButton.Text.text = EnterCodeServerPatch.RegionName(region);
            serverListButton.Text.ForceMeshUpdate();
            serverListButton.Button.OnClick.RemoveAllListeners();
            serverListButton.Button.OnClick.AddListener((Action)(() => __instance.ChooseOption(region)));
            if (!__instance.controllerSelectable.Contains(serverListButton.Button))
                __instance.controllerSelectable.Add(serverListButton.Button);
        }
        int rows = Math.Clamp(options, 1, maxPerColumn);
        float backgroundHeight = 1.2f + (enterCode ? 0.6f : buttonSpacing) * (rows - 1);
        float backgroundWidth = columnWidth * totalColumns;
        __instance.background.transform.localPosition = new Vector3(0f,__instance.initialYPos - (backgroundHeight - 1.2f) / 2f,0f);
        __instance.background.size = new Vector2(backgroundWidth, backgroundHeight);
        return false;
    }
    [HarmonyPatch(typeof(ServerDropdown), nameof(ServerDropdown.FillServerOptions))]
    [HarmonyPostfix]
    internal static void FillServerOptions_Postfix(ServerDropdown __instance)
    {
        if (SceneManager.GetActiveScene().name != "FindAGame") return;

        const float buttonSpacing = 0.6f;
        const float columnSpacing = 7.2f;

        List<ServerListButton> allButtons = [.. __instance.GetComponentsInChildren<ServerListButton>().OrderByDescending(b => b.transform.localPosition.y)];

        if (allButtons.Count == 0) return;

        const int buttonsPerColumn = 7;
        int columnCount = (allButtons.Count + buttonsPerColumn - 1) / buttonsPerColumn;

        for (int i = 0; i < allButtons.Count; i++)
        {
            int col = i / buttonsPerColumn;
            int row = i % buttonsPerColumn;
            allButtons[i].transform.localPosition = new Vector3(col * columnSpacing,-row * buttonSpacing,0f);
        }
        int maxRows = Math.Min(buttonsPerColumn, allButtons.Count);
        float backgroundHeight = 1.2f + buttonSpacing * (maxRows - 1);
        float backgroundWidth = columnCount > 1 ? columnSpacing * (columnCount - 1) + 5 : 5;

        float centerX = (columnCount - 1) * columnSpacing / 2f;
        __instance.background.transform.localPosition = new Vector3(centerX, __instance.initialYPos - (backgroundHeight - 1.2f) / 2f, 0f);
        __instance.background.size = new Vector2(backgroundWidth, backgroundHeight);
    }
}
//[HarmonyPatch(typeof(AuthManager._CoConnect_d__4), nameof(AuthManager._CoConnect_d__4.MoveNext))]
//public static class AuthPatch
//{
//    [HarmonyPrefix]
//    public static bool Auth_Prefix() => false;
//}
