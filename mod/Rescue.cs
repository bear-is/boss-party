using System;
using System.Collections;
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
        api.CommandManager.RegisterCommand(new Command("/bench", ToBench));
        api.CommandManager.RegisterCommand(new Command("/unstuck", Unstuck));
        api.CommandManager.RegisterCommand(new Command("/stay", PartyClient.Stay));
        ModHooksUpdate.Add(CheckWall);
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
        // The middle of the knight never touches ground normally, only when it is really inside of it
        var hit = Physics2D.OverlapPoint(body.bounds.center, 1 << (int) PhysLayers.TERRAIN);
        return hit && !hit.isTrigger && !hit.usedByEffector;
    }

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
