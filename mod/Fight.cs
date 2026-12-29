using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace BossParty;

/// <summary>What is being fought in the current room.</summary>
internal static class Fight {
    /// <summary>The time in seconds after which a wave without enemies goes on by itself.</summary>
    private const float EmptyWaveTime = 12f;
    private const float ArenaLeft = 80f;
    private const float ArenaRight = 126f;
    private static PlayMakerFSM _trial;
    private static float _empty;
    private static string _emptyWave;
    private static float _checkedAt = -1f;
    private static bool _on;

    public static void Install() {
        On.HealthManager.Die += OnEnemyDie;
        ModHooksUpdate.Add(CheckWave);
    }

    /// <summary>The script that runs the waves of the Colosseum.</summary>
    public static PlayMakerFSM Trial {
        get {
            if (!GameManager.instance.sceneName.StartsWith("Room_Colosseum_")) return null;
            if (!_trial || !_trial.gameObject.activeInHierarchy) {
                _trial = UnityEngine.Object.FindObjectsOfType<PlayMakerFSM>()
                    .FirstOrDefault(f => f.FsmName == "Battle Control" && f.name.StartsWith("Colosseum Manager") && !f.name.EndsWith("(Clone)"));
            }
            return _trial;
        }
    }

    /// <summary>Whether there is a trial or a boss in this room that is not over yet.</summary>
    public static bool IsOn {
        get {
            if (Time.time - _checkedAt < 0.5f && Time.time >= _checkedAt) return _on;
            _checkedAt = Time.time;
            return _on = Check();
        }
    }

    private static bool Check() {
        var scene = GameManager.instance.sceneName;
        if (scene is "Room_Colosseum_Bronze" or "Room_Colosseum_Silver" or "Room_Colosseum_Gold") {
            // Only the player who runs the room knows the wave, for others it goes on while the gates are there
            return Trial is not { } trial || trial.ActiveStateName is not ("End" or "Init" or "Idle" or "Final Reset");
        }
        return Hkmp.LivingBosses().Any();
    }

    /// <summary>
    /// An enemy tells the wave that it died, but only knows the wave in the game of the player who made it appear. After
    /// another player took the room over, the wave waited for ever for enemies that were already dead.
    /// </summary>
    private static void OnEnemyDie(On.HealthManager.orig_Die orig, HealthManager self, float? direction, AttackTypes type, bool ignoreEvasion) {
        // Only if the wave still waits for more enemies than are left, because not everything that dies belongs to it
        if (PartyClient.IsConnected && Hkmp.IsRoomHost && !self.GetIsDead() && Trial is { } trial &&
            Modding.ReflectionHelper.GetField<HealthManager, GameObject>(self, "battleScene") != trial.gameObject &&
            trial.FsmVariables.FindFsmInt("Battle Enemies") is { } left && left.Value > Living().Count(h => h != self)) {
            BossParty.Instance.Log($"{self.name} counts for {trial.ActiveStateName}");
            self.SetBattleScene(trial.gameObject);
        }
        orig(self, direction, type, ignoreEvasion);
    }

    private static float _nextCages;

    private static IEnumerable<PlayMakerFSM> Cages() => Resources.FindObjectsOfTypeAll<PlayMakerFSM>().Where(f =>
        f.gameObject.scene.IsValid() && f.name.StartsWith("Colosseum Cage") && !f.name.EndsWith("(Clone)") && f.FsmName == "Spawn");

    /// <summary>
    /// The first thing that a trial does is to turn on the objects of all waves. A player who takes the room over goes on in
    /// the wave that is running, so they were never turned on there and no enemy appeared anymore.
    /// </summary>
    private static void TurnWavesOn(PlayMakerFSM trial) {
        if (trial.ActiveStateName is null or "" or "Init") return;
        var off = Cages().Where(c => c.transform.parent && !c.transform.parent.gameObject.activeSelf && c.transform.IsChildOf(trial.transform)).ToList();
        if (off.Count == 0) return;
        // Like the game: everything next to those waves too, because some waves have their enemies in place without a cage
        var waves = off.Select(c => c.transform.parent.parent).Where(p => p).Distinct()
            .SelectMany(p => p.Cast<Transform>()).Select(t => t.gameObject).Where(o => !o.activeSelf && !o.name.EndsWith("(Clone)")).ToList();
        BossParty.Instance.Log($"Turning on {waves.Count} waves after taking over in {trial.ActiveStateName}");
        foreach (var wave in waves) wave.SetActive(true);
        GameManager.instance.StartCoroutine(OpenAgain(trial, trial.ActiveStateName));
    }

    /// <summary>The cages of the running wave start over, so those whose enemy did not appear yet are opened again.</summary>
    private static IEnumerator OpenAgain(PlayMakerFSM trial, string wave) {
        yield return new WaitForSeconds(1f);
        if (!trial || trial.ActiveStateName != wave) yield break;
        foreach (var cage in Cages().Where(c => c.transform.parent && c.transform.parent.name == wave && c.ActiveStateName == "Summon Idle")) {
            var enemy = cage.FsmVariables.FindFsmGameObject("Enemy")?.Value;
            var health = enemy ? enemy.GetComponent<HealthManager>() : null;
            if (!health || health.GetIsDead() || health.hp <= 0 || enemy.activeSelf || TakeOver.WasTakenOver(health)) continue;
            cage.SendEvent("SPAWN");
        }
    }

    private static IEnumerable<HealthManager> Living() => UnityEngine.Object.FindObjectsOfType<HealthManager>()
        .Where(h => h.hp > 0 && !h.GetIsDead() && !h.name.StartsWith("Hollow Shade") && IsFighting(h));

    /// <summary>
    /// Some enemies of later waves are there from the start: asleep and not visible yet, or outside of the arena like the
    /// beast of the God Tamer.
    /// </summary>
    private static bool IsFighting(HealthManager enemy) =>
        enemy.GetComponent<Renderer>() is { enabled: true } &&
        enemy.transform.position.x is > ArenaLeft and < ArenaRight;

    /// <summary>If a wave still ends up without enemies, let it end instead of leaving everyone stuck.</summary>
    private static void CheckWave() {
        if (!PartyClient.IsConnected || !Hkmp.IsRoomHost || Trial is not { } trial) { _empty = 0f; return; }
        if (Time.time >= _nextCages) {
            _nextCages = Time.time + 0.5f;
            TurnWavesOn(trial);
        }
        if (!trial.ActiveStateName.StartsWith("Wave")) { _empty = 0f; return; }
        var left = trial.FsmVariables.FindFsmInt("Battle Enemies");
        if (left == null) return;
        if (_emptyWave != trial.ActiveStateName) { _emptyWave = trial.ActiveStateName; _empty = 0f; }
        _empty += Time.deltaTime;
        // Some waves do not count their enemies, so those get more time
        if (_empty < (left.Value > 0 ? EmptyWaveTime : EmptyWaveTime * 2f)) return;
        _empty = 0f;
        if (Living().Any() || Cages().Any(c => c.gameObject.activeInHierarchy && c.ActiveStateName is "Spawn Pause" or "Anim" or "Spawn")) return;
        BossParty.Instance.LogWarn($"{trial.ActiveStateName} waits for {left.Value} enemies that are not there, going on");
        if (left.Value > 0) left.Value = 0; else trial.SendEvent("WAVE END");
    }
}
