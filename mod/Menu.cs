using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GlobalEnums;
using Modding;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BossParty;

/// <summary>
/// The pause menu gets its own entries for multiplayer, made from the entries of the game, instead of a box in the corner.
/// The screen for choosing a skin gets the look of the menus of the game.
/// </summary>
internal static class Menu {
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Dictionary<string, MenuButton> Added = new();
    private static MenuScreen _screen;
    private static bool _isOnline, _isStyled, _failed;

    private static MonoMod.RuntimeDetour.Hook _noSecondButton;

    public static void Install() {
        ModHooksUpdate.Add(() => {
            if (_failed) return;
            try { Update(); } catch (Exception e) { _failed = true; BossParty.Instance.LogError($"The menus stay as they were: {e}"); }
        });
        // Since easy25, HKMP adds "I'm Stuck", which does the same as "Back to Bench" and takes over the way through the menu
        var update = typeof(global::Hkmp.Api.Client.IClientApi).Assembly.GetType("Hkmp.Ui.StuckButton")?.GetMethod("Update", Any, null, [typeof(UIManager)], null);
        if (update == null) return;
        _noSecondButton = new MonoMod.RuntimeDetour.Hook(update, new Action<Action<object, UIManager>, object, UIManager>((orig, self, ui) => { if (_failed) orig(self, ui); }));
    }

    private static void Update() {
        var ui = UIManager.instance;
        if (!ui || !ui.pauseMenuScreen || ui.uiState == UIState.PAUSED) return;
        if (!_isStyled) { _isStyled = true; StyleSkins(ui); }
        if (_screen == ui.pauseMenuScreen && _isOnline == PartyClient.IsConnected) return;
        _isOnline = PartyClient.IsConnected;
        Arrange(ui);
    }

    private static void Arrange(UIManager ui) {
        if (_screen != ui.pauseMenuScreen) { Added.Clear(); _screen = ui.pauseMenuScreen; }
        var list = _screen.GetComponent<MenuButtonList>();
        var own = _screen.GetComponentsInChildren<PauseMenuButton>(true);
        PauseMenuButton Own(PauseMenuButton.PauseButtonType type) => own.First(b => b.pauseButtonType == type);
        var options = Own(PauseMenuButton.PauseButtonType.Options);

        var order = new List<MenuSelectable> { Own(PauseMenuButton.PauseButtonType.Continue), Get("Skins", options, OpenSkins) };
        var bench = Get("Back to Bench", options, () => Leave(Rescue.ToBench));
        var unstuck = Get("Unstuck", options, () => Leave(Rescue.Unstuck));
        // Alone, quitting to the menu does the same
        if (_isOnline) { order.Add(bench); order.Add(unstuck); } else { bench.gameObject.SetActive(false); unstuck.gameObject.SetActive(false); }
        order.Add(options);
        order.Add(Own(PauseMenuButton.PauseButtonType.Quit));

        list.ClearSelectables();
        foreach (var button in order) { button.gameObject.SetActive(true); list.AddSelectable(button); }
        // The list finds out what is above and below each entry when the menu opens the next time
        ReflectionHelper.SetField(list, "isDirty", true);

        const float space = 84f;
        var top = 12f + space * (order.Count - 1) / 2f;
        for (var i = 0; i < order.Count; i++) ((RectTransform) order[i].transform).anchoredPosition = new Vector2(0f, top - i * space);
        Move("TopFleur", top + 133f);
        Move("BottomFleur", top - space * (order.Count - 1) - 109f);

        void Move(string name, float y) {
            if (_screen.transform.Find(name) is RectTransform ornament) ornament.anchoredPosition = new Vector2(ornament.anchoredPosition.x, y);
        }
    }

    private static MenuButton Get(string text, PauseMenuButton like, Action onPress) {
        if (Added.TryGetValue(text, out var known) && known) return known;
        var copy = Object.Instantiate(like.gameObject, like.transform.parent);
        copy.name = text;
        var old = copy.GetComponent<PauseMenuButton>();
        var (left, right, highlight, flash) = (old.leftCursor, old.rightCursor, old.selectHighlight, old.flashEffect);
        Object.DestroyImmediate(old);
        foreach (var localized in copy.GetComponentsInChildren<AutoLocalizeTextUI>(true)) Object.DestroyImmediate(localized);
        copy.GetComponentInChildren<Text>(true).text = text;

        var button = copy.AddComponent<MenuButton>();
        (button.leftCursor, button.rightCursor, button.selectHighlight, button.flashEffect) = (left, right, highlight, flash);
        button.buttonType = MenuButton.MenuButtonType.CustomSubmit;
        button.proceed = true;
        button.submitAction = _ => onPress();
        button.cancelAction = CancelAction.CustomCancelAction;
        button.customCancelAction = _ => Continue();
        return Added[text] = button;
    }

    private static void Continue() { if (UIManager.instance.uiState == UIState.PAUSED) UIManager.instance.TogglePauseGame(); }

    private static void Leave(Action then) => then();

    private static object Picker => Hkmp.Field(Hkmp.ClientManager, "<SkinPicker>k__BackingField");

    private static void OpenSkins() {
        var picker = Picker;
        var type = picker.GetType();
        var problem = type.GetProperty("CanUseSkins", Any).GetValue(picker, null) is true
            ? (string) type.GetMethod("GetLastingProblem", Any).Invoke(null, null)
            : "The host turned skins off.";
        if (problem == null) { type.GetMethod("OpenFromPauseMenu", Any).Invoke(picker, null); return; }
        Continue();
        PartyClient.Tell(problem);
    }

    private static void StyleSkins(UIManager ui) {
        var picker = Picker;
        if (picker == null) { BossParty.Instance.LogWarn("No skin picker"); return; }
        static GameObject Of(object component) => component.GetType().GetProperty("GameObject", Any)?.GetValue(component, null) as GameObject ?? Hkmp.Field(component, "GameObject") as GameObject;

        // The entry in the menu replaces the box in the corner
        var corner = Of(Hkmp.Field(picker, "_button")).AddComponent<CanvasGroup>();
        corner.alpha = 0f;
        corner.interactable = corner.blocksRaycasts = false;

        var panel = Of(Hkmp.Field(picker, "_view"));
        panel.GetComponent<Image>().color = Color.clear;
        var size = ((RectTransform) panel.transform).sizeDelta;
        var shade = Add("Shade", null, new Vector2(size.x / 2f, size.y / 2f), new Vector2(6000f, 4000f));
        shade.color = new Color(0f, 0f, 0f, 0.8f);
        shade.transform.SetAsFirstSibling();
        // The ornaments of the pause menu, above the heading and below everything
        Ornament("TopFleur", size.y + 74f);
        Ornament("BottomFleur", -34f);

        void Ornament(string name, float y) {
            var from = ui.pauseMenuScreen.transform.Find(name);
            if (!from) return;
            var copy = Object.Instantiate(from.gameObject, panel.transform);
            var place = (RectTransform) copy.transform;
            place.anchorMin = place.anchorMax = Vector2.zero;
            place.pivot = new Vector2(0.5f, 0.5f);
            place.anchoredPosition = new Vector2(size.x / 2f, y);
            copy.GetComponent<Image>().raycastTarget = false;
            copy.AddComponent<ShowOnOpen>();
        }

        // A soft light behind the chosen skin instead of a grey box
        if (Hkmp.Field(Hkmp.Field(picker, "_view"), "_wheelBox") is Image light) {
            light.sprite = Glow();
            light.rectTransform.sizeDelta *= new Vector2(1.9f, 1.5f);
            light.rectTransform.anchoredPosition -= new Vector2(light.rectTransform.sizeDelta.x * (0.9f / 1.9f) / 2f, light.rectTransform.sizeDelta.y / 6f);
        }

        Image Add(string name, Sprite sprite, Vector2 at, Vector2 of) {
            var o = new GameObject(name);
            var place = o.AddComponent<RectTransform>();
            place.SetParent(panel.transform, false);
            place.anchorMin = place.anchorMax = Vector2.zero;
            place.anchoredPosition = at;
            place.sizeDelta = of;
            var image = o.AddComponent<Image>();
            image.sprite = sprite;
            image.raycastTarget = false;
            return image;
        }
    }

    public static Sprite Glow() {
        const int size = 128;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color[size * size];
        for (var i = 0; i < pixels.Length; i++) {
            var far = Mathf.Clamp01(new Vector2(i % size - size / 2f, i / size - size / 2f).magnitude / (size / 2f));
            pixels[i] = new Color(1f, 1f, 1f, Mathf.Pow(1f - far, 1.6f));
        }
        texture.SetPixels(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f));
    }

    /// <summary>The ornaments of the game draw themselves when they are told to.</summary>
    private sealed class ShowOnOpen : MonoBehaviour {
        private void OnEnable() {
            if (GetComponent<Animator>() is not { } animator || !animator) return;
            animator.updateMode = AnimatorUpdateMode.UnscaledTime;
            animator.ResetTrigger("hide");
            animator.SetTrigger("show");
        }
    }
}
