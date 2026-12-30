using System;
using System.Collections;
using System.Linq;
using GlobalEnums;
using UnityEngine;

namespace BossParty;

/// <summary>
/// Sometimes the white that covers the way out of a dream does not go away again. This looks at the picture itself, so it
/// does not matter what covers it, and only after a dream. It also writes down what it was, to find the reason.
/// </summary>
internal static class WhiteScreen {
    /// <summary>The game itself is white for about two seconds after it lets the player move.</summary>
    private const float FirstCheck = 4f, NextCheck = 2f, StopAfter = 40f;
    private static string _scene;
    private static bool _wasDream, _isChecking;
    private static float _since = -1f, _next;
    private static int _found;

    public static void Install() => ModHooksUpdate.Add(Update);

    private static void Update() {
        var game = GameManager.instance;
        if (game.IsInSceneTransition || game.gameState != GameState.PLAYING) return;
        if (game.sceneName != _scene) {
            _scene = game.sceneName;
            var isDream = _scene.StartsWith("Dream_") || _scene.StartsWith("GG_");
            _since = _wasDream && !isDream ? Time.realtimeSinceStartup : -1f;
            _next = _since + FirstCheck;
            _found = 0;
            _wasDream = isDream;
        }
        if (_since < 0f || _isChecking || Time.realtimeSinceStartup < _next) return;
        if (Time.realtimeSinceStartup - _since > StopAfter) { _since = -1f; return; }
        _next = Time.realtimeSinceStartup + NextCheck;
        game.StartCoroutine(Check());
    }

    private static IEnumerator Check() {
        _isChecking = true;
        yield return new WaitForEndOfFrame();
        var isWhite = false;
        try { isWhite = IsWhite(); } catch (Exception e) { BossParty.Instance.LogWarn($"Could not look at the screen: {e.Message}"); _since = -1f; }
        _isChecking = false;
        if (!isWhite) yield break;
        _found++;
        BossParty.Instance.LogWarn($"The screen is still white {Time.realtimeSinceStartup - _since:0} s after a dream in {_scene}, covered by: {Covers()}");
        foreach (var fsm in Whites()) fsm.SendEvent("FADE OUT");
        // If asking does not help, take it away. The game turns it on again when it needs it the next time
        if (_found > 1) foreach (var fsm in Whites()) if (fsm.GetComponent<Renderer>() is { } cover && cover) cover.enabled = false;
        if (_found == 1) PartyClient.Tell("The screen stayed white, clearing it");
    }

    private static PlayMakerFSM[] Whites() => Resources.FindObjectsOfTypeAll<PlayMakerFSM>()
        .Where(f => f.gameObject.scene.IsValid() && f.gameObject.activeInHierarchy && f.FsmName == "Blanker Control" && f.name.Contains("White")).ToArray();

    private static string Covers() => string.Join(", ", Resources.FindObjectsOfTypeAll<PlayMakerFSM>()
        .Where(f => f.gameObject.scene.IsValid() && f.name.IndexOf("Blanker", StringComparison.OrdinalIgnoreCase) >= 0)
        .Select(f => $"{f.name}/{f.FsmName}={f.ActiveStateName}")
        .Concat(UnityEngine.Object.FindObjectsOfType<Renderer>().Where(r => r.enabled && r.isVisible && r.bounds.size.x > 25f && r.bounds.size.y > 14f && r.name.IndexOf("white", StringComparison.OrdinalIgnoreCase) >= 0).Select(r => $"{r.name} ({r.bounds.size.x:0}x{r.bounds.size.y:0})"))
        .Take(30).ToArray());

    /// <summary>Whether nearly everything is plain white. Even the brightest rooms have a knight, walls and ground.</summary>
    private static bool IsWhite() {
        var picture = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
        try {
            picture.ReadPixels(new Rect(0f, 0f, Screen.width, Screen.height), 0, 0);
            const int across = 40, down = 24;
            var white = 0;
            for (var x = 0; x < across; x++) for (var y = 0; y < down; y++) {
                var color = picture.GetPixel((int) ((x + 0.5f) / across * Screen.width), (int) ((y + 0.5f) / down * Screen.height));
                if (color.r > 0.93f && color.g > 0.93f && color.b > 0.93f) white++;
            }
            return white > across * down * 0.9f;
        } finally { UnityEngine.Object.Destroy(picture); }
    }
}
