using System.Collections.Generic;
using System.Linq;
using Hkmp.Api.Client;
using UnityEngine;

namespace BossParty;

/// <summary>
/// The game saves a won trial of the Colosseum only for the player whose game runs the waves, so the others could not go on
/// to the next trial. Here everybody in the arena wins, and nobody walks out of it by accident while it is running.
/// </summary>
internal static class Trials {
    public static readonly Dictionary<string, string> Names = new() {
        ["Room_Colosseum_Bronze"] = "Trial of the Warrior", ["Room_Colosseum_Silver"] = "Trial of the Conqueror", ["Room_Colosseum_Gold"] = "Trial of the Fool"
    };
    /// <summary>The trial that was won since the player came in, which opens the way out.</summary>
    private static string _won;
    private static string _scene;
    private static BoxCollider2D _wall;
    private static float _edge;
    private static float _told = -100f;

    public static void Install(IClientApi api) {
        On.TransitionPoint.OnTriggerEnter2D += (orig, self, other) => { if (!Block(self, other)) orig(self, other); };
        On.TransitionPoint.OnTriggerStay2D += (orig, self, other) => { if (!Block(self, other)) orig(self, other); };
        ModHooksUpdate.Add(() => {
            var scene = GameManager.instance.sceneName;
            if (scene != _scene) { _scene = scene; _won = null; if (Names.ContainsKey(scene)) BuildWall(); }
            UpdateWall();
        });
        Rescue.Register(api, "/credit", ShareCredit);
    }

    private static string Field(string trial) => "colosseum" + trial.Substring("Room_Colosseum_".Length) + "Completed";

    /// <summary>Called in the game of each player who was there until the end.</summary>
    public static void OnWon(string trial) {
        if (!Names.ContainsKey(trial) || GameManager.instance.sceneName != trial) return;
        _won = trial;
        Win(trial);
    }

    private static bool Win(string trial) {
        if (PlayerData.instance.GetBool(Field(trial))) return false;
        // This also tells HKMP, which keeps the progress of each player
        PlayerData.instance.SetBool(Field(trial), true);
        BossParty.Instance.Log($"Won {trial}");
        return true;
    }

    /// <summary>For trials that were won together before everybody got them: give our wins to those in this room.</summary>
    private static void ShareCredit() {
        var won = Names.Keys.Where(t => PlayerData.instance.GetBool(Field(t))).ToArray();
        if (!PartyClient.IsConnected || won.Length == 0) { PartyClient.Tell("You have no won trials to share"); return; }
        PartyClient.Send(NoteKind.Credit, GameManager.instance.sceneName + "\n" + string.Join("\n", won));
        PartyClient.Tell("Everybody in this room gets your won trials");
    }

    public static void OnCredit(string name, string text) {
        var parts = text.Split('\n');
        if (parts[0] != GameManager.instance.sceneName) return;
        var gained = parts.Skip(1).Where(Names.ContainsKey).Where(Win).Select(t => Names[t]).ToArray();
        if (gained.Length > 0) PartyClient.Tell($"{name} shared: {string.Join(", ", gained)}");
    }

    private static bool IsClosed {
        get {
            var game = GameManager.instance;
            return PartyClient.IsConnected && Names.ContainsKey(game.sceneName) && _won != game.sceneName &&
                   game.gameState == GlobalEnums.GameState.PLAYING && !game.IsInSceneTransition && Fight.IsOn;
        }
    }

    private static bool Block(TransitionPoint gate, Collider2D other) => !gate.isADoor && other.gameObject.layer == 9 && IsClosed;

    /// <summary>
    /// A wall in front of the way out that is only there while the trial runs. It is part of the ground for the game, so the
    /// knight stops there like at any other wall. Coming in is behind it: it closes after the knight went past.
    /// </summary>
    private static void UpdateWall() {
        var hero = HeroController.instance;
        if (!_wall || !hero) return;
        var distance = hero.transform.position.x - _wall.bounds.max.x;
        var isClosed = IsClosed && !Downed.IsDown;
        if (!isClosed) _wall.enabled = false;
        else if (!_wall.enabled && hero.transform.position.x - _edge > 0.6f) _wall.enabled = true;
        if (!_wall.enabled || distance > 0.6f || !hero.cState.onGround || Time.realtimeSinceStartup - _told < 8f) return;
        _told = Time.realtimeSinceStartup;
        PartyClient.Tell("The trial is running. To leave, pause and choose Back to Bench");
    }

    private static void BuildWall() {
        var gates = Object.FindObjectsOfType<TransitionPoint>().Where(g => !g.isADoor && g.GetGatePosition() == GlobalEnums.GatePosition.left)
            .Select(g => g.GetComponent<Collider2D>()).Where(c => c).ToArray();
        if (gates.Length == 0) return;
        _edge = gates.Max(c => c.bounds.max.x) + 0.1f;
        var o = new GameObject("Boss Party Way Out") { layer = (int) GlobalEnums.PhysLayers.TERRAIN };
        o.transform.position = new Vector3(_edge - 0.5f, 20f, 0f);
        _wall = o.AddComponent<BoxCollider2D>();
        _wall.size = new Vector2(1f, 60f);
        _wall.enabled = false;
        // Otherwise the knight could cling to it
        o.AddComponent<NonSlider>();
    }
}
