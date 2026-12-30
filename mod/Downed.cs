using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using GlobalEnums;
using Hkmp.Api.Client;
using UnityEngine;

namespace BossParty;

/// <summary>
/// There is no way back into a trial of the Colosseum or a pantheon, so a player who loses all health there while others
/// still fight does not leave. They watch until the next wave (Colosseum), for a short time (pantheon) or until the fight is
/// won, and then continue. If everybody is down, everybody dies and it starts over.
/// Everywhere else a death is a normal death, with a shade and the bench, and the player can walk back into the fight.
/// </summary>
internal static class Downed {
    private const float BossTime = 20f;
    private static readonly string[] Trials = ["Room_Colosseum_Bronze", "Room_Colosseum_Silver", "Room_Colosseum_Gold"];
    /// <summary>The other players that are down.</summary>
    private static readonly HashSet<ushort> Others = new();
    private static IClientApi _api;
    private static string _wave = "";
    private static string _sentWave = "";
    public static bool IsDown { get; private set; }

    public static void Install(IClientApi api) {
        _api = api;
        // Nothing hurts a player who is down. A second death would throw them out of the room while others still fight
        On.HeroController.Die += (orig, self) => IsDown ? Nothing() : ShouldGoDown() ? GoDown(orig, self) : orig(self);
        On.HeroController.TakeDamage += (orig, self, source, side, amount, hazard) => { if (!IsDown) orig(self, source, side, amount, hazard); };
        api.ClientManager.ConnectEvent += Clear;
        api.ClientManager.DisconnectEvent += Clear;
        api.ClientManager.PlayerDisconnectEvent += p => Others.Remove(p.Id);
        api.ClientManager.PlayerLeaveSceneEvent += p => Others.Remove(p.Id);
        api.ClientManager.PlayerEnterSceneEvent += _ => { if (IsDown) PartyClient.Send(NoteKind.Down, "1"); };
        ModHooksUpdate.Add(OnUpdate);
    }

    private static IEnumerator Nothing() { yield break; }

    private static void Clear() { Others.Clear(); _wave = _sentWave = ""; }

    public static void OnNote(Note note) {
        if (note.Kind == NoteKind.Wave) { _wave = note.Text; return; }
        if (note.Text == "1") Others.Add(note.PlayerId); else Others.Remove(note.PlayerId);
    }

    private static bool IsTrial => Array.IndexOf(Trials, GameManager.instance.sceneName) >= 0;
    private static IEnumerable<IClientPlayer> Standing => _api.ClientManager.Players.Where(p => p.IsInLocalScene && !Others.Contains(p.Id));

    private static bool ShouldGoDown() =>
        PartyClient.IsConnected && !IsDown && PlayerData.instance.permadeathMode == 0 && (IsTrial || BossSequenceController.IsInSequence) && Standing.Any() && Fight.IsOn;

    private static IEnumerator GoDown(On.HeroController.orig_Die orig, HeroController hero) {
        IsDown = true;
        Hkmp.ForgetGodhomeDeath();
        var scene = GameManager.instance.sceneName;
        var wave = _wave;
        var body = hero.GetComponent<Rigidbody2D>();
        var picture = hero.GetComponent<MeshRenderer>();
        PartyClient.Send(NoteKind.Down, "1");
        Summary.WentDown();
        PartyClient.Tell(IsTrial ? "You are down. You come back with the next wave" : "You are down. You come back soon");
        BossParty.Instance.Log($"Down in {scene}, wave '{wave}'");

        hero.RelinquishControl();
        hero.StopAnimationControl();
        hero.ResetHardLandingTimer();
        hero.AffectedByGravity(false);
        body.isKinematic = true;
        HeroBox.inactive = true;
        hero.gameObject.layer = 2;
        PlayerData.instance.isInvincible = true;
        var won = false;
        // Where the player went down. If nobody is left they die here and not where the last friend was
        var safe = hero.transform.position;
        var speed = Vector2.zero;

        for (var time = 0f;; time += Time.unscaledDeltaTime) {
            yield return null;
            if (!hero || GameManager.instance.sceneName != scene || GameManager.instance.IsInSceneTransition) break;
            picture.enabled = false;
            body.velocity = Vector2.zero;
            var friend = Standing.FirstOrDefault(p => p.PlayerObject);
            if (friend != null) {
                // The camera follows the knight, and enemies look for the nearest player
                // The place of a friend comes in steps over the network, so go there smoothly
                Vector2 at = friend.PlayerObject.transform.position, from = hero.transform.position;
                var next = (at - from).magnitude > 40f ? at : Vector2.SmoothDamp(from, at, ref speed, 0.35f, 60f, Time.unscaledDeltaTime);
                hero.transform.position = new Vector3(next.x, next.y, hero.transform.position.z);
            } else if (!Standing.Any()) {
                BossParty.Instance.Log("Everybody is down");
                hero.transform.position = safe;
                body.position = safe;
                Restore(hero, body, picture);
                PartyClient.Send(NoteKind.Down, "0");
                IsDown = false;
                PlayerData.instance.health = 0;
                Hkmp.RememberGodhomeDeath();
                PartyClient.Tell("Everybody is down");
                var real = orig(hero);
                while (real.MoveNext()) yield return real.Current;
                yield break;
            }
            won = time > 2f && !Fight.IsOn;
            if (won || (IsTrial ? _wave != wave : time > BossTime)) break;
        }

        if (hero && GameManager.instance.sceneName == scene) {
            // Right next to somebody who is standing, and never where the last one fell
            if (Standing.FirstOrDefault(p => p.PlayerObject) is { } near) hero.transform.position = near.PlayerObject.transform.position;
            else hero.transform.position = safe;
            Land(hero, body, safe);
        }
        Restore(hero, body, picture);
        IsDown = false;
        PartyClient.Send(NoteKind.Down, "0");
        Hkmp.ForgetGodhomeDeath();
        if (!hero) yield break;
        hero.MaxHealth();
        BossParty.Instance.Log($"Back up in {GameManager.instance.sceneName}, won={won}");
        if (GameManager.instance.sceneName != scene || GameManager.instance.IsInSceneTransition) yield break;
        hero.RegainControl();
        hero.StartAnimationControl();
        PlayerData.instance.isInvincible = true;
        yield return new WaitForSeconds(2f);
        PlayerData.instance.isInvincible = false;
    }

    /// <summary>Put the knight on the ground below a friend, or where it went down if there is no room for it.</summary>
    private static void Land(HeroController hero, Rigidbody2D body, Vector3 safe) {
        const int ground = 1 << (int) PhysLayers.TERRAIN;
        var box = hero.GetComponent<BoxCollider2D>();
        var size = box.size - new Vector2(0.05f, 0.05f);
        var from = hero.transform.position;
        foreach (var start in new Vector2[] { from + Vector3.up * 0.5f, from + Vector3.up * 1.5f, from, safe + Vector3.up * 0.5f }) {
            if (Physics2D.OverlapBox(start + box.offset, size, 0f, ground)) continue;
            var hit = Physics2D.BoxCast(start + box.offset, size, 0f, Vector2.down, 30f, ground);
            if (!hit) continue;
            var at = start + Vector2.down * Mathf.Max(0f, hit.distance - 0.05f);
            hero.transform.position = new Vector3(at.x, at.y, hero.transform.position.z);
            body.position = at;
            return;
        }
        hero.transform.position = safe;
        body.position = safe;
    }

    private static void Restore(HeroController hero, Rigidbody2D body, MeshRenderer picture) {
        HeroBox.inactive = false;
        PlayerData.instance.isInvincible = false;
        PlayerData.instance.disablePause = false;
        if (!hero) return;
        body.isKinematic = false;
        body.velocity = Vector2.zero;
        hero.gameObject.layer = (int) PhysLayers.PLAYER;
        picture.enabled = true;
        hero.cState.dead = false;
        hero.AffectedByGravity(true);
    }

    private static void OnUpdate() {
        if (!PartyClient.IsConnected) return;
        // Others do not see players who are down. HKMP turns the picture on again when an animation plays
        foreach (var id in Others) {
            if (_api.ClientManager.TryGetPlayer(id, out var player) && player.IsInLocalScene && player.PlayerObject &&
                player.PlayerObject.GetComponent<MeshRenderer>() is { enabled: true } picture) {
                picture.enabled = false;
                Hidden.Add(picture);
            }
        }
        if (Hidden.Count > 0) {
            var shown = Hidden.Where(p => !p || !Others.Any(id => _api.ClientManager.TryGetPlayer(id, out var o) && o.PlayerObject && o.PlayerObject.GetComponent<MeshRenderer>() == p)).ToList();
            foreach (var picture in shown) { if (picture) picture.enabled = true; Hidden.Remove(picture); }
        }
        if (IsTrial && Hkmp.IsRoomHost && Fight.Trial is { } trial && trial.ActiveStateName is { } state && state.StartsWith("Wave") &&
            !state.StartsWith("WaveCheck") && state != _sentWave) {
            _sentWave = _wave = state;
            PartyClient.Send(NoteKind.Wave, state);
        }
        if (!IsTrial) _sentWave = "";
    }

    private static readonly HashSet<MeshRenderer> Hidden = new();
}
