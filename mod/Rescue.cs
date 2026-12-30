using System;
using System.Collections;
using System.Linq;
using GlobalEnums;
using Hkmp.Api.Client;
using Hkmp.Api.Command.Client;
using UnityEngine;

namespace BossParty;

/// <summary>Ways out of a broken situation that do not end the multiplayer session.</summary>
internal static class Rescue {
    /// <summary>How long the knight has to be inside a wall before it is brought out.</summary>
    private const float WallTime = 2f;
    private static bool _busy;
    private static float _inWall;

    public static void Install(IClientApi api) {
        Register(api, "/bench", ToBench);
        Register(api, "/unstuck", Unstuck);
        Register(api, "/stay", PartyClient.Stay);
        ModHooksUpdate.Add(CheckWall);
    }

    /// <summary>Newer versions of Easy HKMP have some commands themselves.</summary>
    public static void Register(IClientApi api, string trigger, Action action) {
        try { api.CommandManager.RegisterCommand(new Command(trigger, action)); }
        catch (Exception) { BossParty.Instance.Log($"{trigger} is there already"); }
    }

    private static bool CanStart(out GameManager game, out HeroController hero) {
        game = GameManager.instance;
        hero = HeroController.SilentInstance;
        return !_busy && game && hero && !game.IsInSceneTransition && !hero.cState.dead && !hero.cState.hazardDeath &&
               !hero.cState.transitioning && PlayerData.instance.health > 0 && game.gameState is GameState.PLAYING or GameState.PAUSED;
    }

    /// <summary>Like saving, quitting and continuing: back to the last bench with everything that was reached.</summary>
    public static void ToBench() {
        if (!CanStart(out var game, out var hero)) { PartyClient.Tell("Can't do that right now, try again in a moment"); return; }
        game.StartCoroutine(Run());

        IEnumerator Run() {
            _busy = true;
            yield return Unpause(game);
            PartyClient.Tell("Going back to the bench");
            // The same as what the game does when saving and quitting, without leaving to the menu
            if (BossSequenceController.IsInSequence) BossSequenceController.RestoreBindings();
            BossSceneController.SetupEvent = null;
            hero.RelinquishControl();
            hero.StopAnimationControl();
            hero.ResetHardLandingTimer();
            PlayerData.instance.isInvincible = true;
            game.ResetSemiPersistentItems();
            var saved = false;
            game.SaveGame(_ => saved = true);
            for (var t = 0f; !saved && t < 5f; t += Time.unscaledDeltaTime) yield return null;
            game.cameraCtrl.FreezeInPlace(true);
            game.cameraCtrl.FadeOut(CameraFadeType.HERO_DEATH);
            yield return new WaitForSecondsRealtime(0.8f);
            game.ReadyForRespawn(false);
            yield return WaitForArrival(game);
            _busy = false;
        }
    }

    /// <summary>Back to the last safe ground in this room, without losing health.</summary>
    public static void Unstuck() {
        if (!CanStart(out var game, out var hero)) { PartyClient.Tell("Can't do that right now, try again in a moment"); return; }
        game.StartCoroutine(Run());

        IEnumerator Run() {
            _busy = true;
            yield return Unpause(game);
            hero.RelinquishControl();
            yield return game.StartCoroutine(game.PlayerDeadFromHazard(0f));
            yield return WaitForArrival(game);
            hero.RegainControl();
            hero.StartAnimationControl();
            _busy = false;
        }
    }

    private static IEnumerator Unpause(GameManager game) {
        if (game.gameState != GameState.PAUSED) yield break;
        UIManager.instance.TogglePauseGame();
        for (var t = 0f; game.gameState == GameState.PAUSED && t < 3f; t += Time.unscaledDeltaTime) yield return null;
        yield return new WaitForSecondsRealtime(0.2f);
    }

    private static IEnumerator WaitForArrival(GameManager game) {
        yield return new WaitForSecondsRealtime(1f);
        for (var t = 0f; t < 20f; t += Time.unscaledDeltaTime) {
            var hero = HeroController.SilentInstance;
            if (hero && !game.IsInSceneTransition && game.gameState == GameState.PLAYING && !hero.cState.transitioning &&
                !hero.cState.hazardRespawning) yield break;
            yield return null;
        }
    }

    /// <summary>Gates that close and enemies of other players can push the knight into solid ground.</summary>
    private static void CheckWall() {
        var hero = HeroController.SilentInstance;
        if (!PartyClient.IsConnected || _busy || !hero || GameManager.instance.gameState != GameState.PLAYING ||
            hero.cState.transitioning || hero.cState.dead || hero.cState.hazardDeath || hero.cState.hazardRespawning ||
            hero.controlReqlinquished || PlayerData.instance.atBench || !IsInside(hero)) {
            _inWall = 0f;
            return;
        }
        _inWall += Time.deltaTime;
        if (_inWall < WallTime) return;
        _inWall = 0f;
        BossParty.Instance.Log($"The knight is inside a wall at {hero.transform.position}, bringing it out");
        PartyClient.Tell("You were stuck in a wall");
        Unstuck();
    }

    private static bool IsInside(HeroController hero) {
        var body = hero.GetComponent<BoxCollider2D>();
        if (!body || !body.enabled) return false;
        // Below or beside the level there is nothing to stand on
        var game = GameManager.instance;
        Vector2 middle = body.bounds.center;
        if (game.sceneWidth > 0 && (middle.x < -3f || middle.x > game.sceneWidth + 3f || middle.y < -3f || middle.y > game.sceneHeight + 3f)) return true;
        return IsInGround(middle);
    }

    /// <summary>
    /// The ground of a room is made of closed outlines without an inside, so physics does not notice a knight in there.
    /// A line from inside of an outline crosses it an odd number of times.
    /// </summary>
    public static bool IsInGround(Vector2 point) {
        var scene = GameManager.instance.sceneName;
        if (_groundScene != scene) {
            _groundScene = scene;
            _ground = UnityEngine.Object.FindObjectsOfType<EdgeCollider2D>().Where(c => c.name.StartsWith("Chunk") && c.gameObject.layer == (int) PhysLayers.TERRAIN).ToArray();
        }
        var inside = false;
        // A tiny shift keeps the line away from corners, which are at whole numbers
        point += new Vector2(0.0137f, 0.0071f);
        foreach (var outline in _ground) {
            if (!outline || !outline.isActiveAndEnabled) continue;
            var bounds = outline.bounds;
            if (point.x < bounds.min.x || point.x > bounds.max.x || point.y > bounds.max.y) continue;
            var points = outline.points;
            var shift = (Vector2) outline.transform.position + outline.offset;
            for (var n = 1; n < points.Length; n++) {
                Vector2 a = points[n - 1] + shift, b = points[n] + shift;
                if (a.x > point.x != b.x > point.x && a.y + (point.x - a.x) * (b.y - a.y) / (b.x - a.x) > point.y) inside = !inside;
            }
        }
        return inside;
    }

    private static string _groundScene;
    private static EdgeCollider2D[] _ground = [];

    private sealed class Command(string trigger, Action action) : IClientCommand {
        public string Trigger { get; } = trigger;
        public string[] Aliases => Array.Empty<string>();
        public void Execute(string[] arguments) => action();
    }
}

/// <summary>Runs something every frame while a knight exists.</summary>
internal static class ModHooksUpdate {
    public static void Add(Action action) => Modding.ModHooks.HeroUpdateHook += () => {
        try { action(); } catch (Exception e) { BossParty.Instance.LogError(e); }
    };
}
