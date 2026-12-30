using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Api.Client;
using Hkmp.Api.Client.Networking;
using Modding;
using UnityEngine;

namespace BossParty;

internal class PartyClient : ClientAddon {
    private const string Hall = "GG_Workshop";
    protected override string Name => "BossParty";
    protected override string Version => BossParty.ModVersion;
    public override bool NeedsNetwork => true;

    /// <summary>How long the game takes at a statue before it goes to the boss.</summary>
    private const float StartTime = 2.5f;

    /// <summary>The invitation that the player did not turn down.</summary>
    private static object _stay;
    public static void Stay() { _stay = null; Tell("You stay here"); }

    private static PartyClient _instance;
    public static bool IsConnected => _instance?._api?.NetClient.IsConnected == true;

    private IClientApi _api;
    private IClientAddonNetworkSender<ToServer> _sender;
    /// <summary>The fights of other players, by the statue they started at.</summary>
    private readonly Dictionary<string, StatueFight> _fights = new();

    public override void Initialize(IClientApi api) {
        _instance = this;
        _api = api;
        _sender = api.NetClient.GetNetworkSender<ToServer>(this);
        var receiver = api.NetClient.GetNetworkReceiver<ToClient>(this, id => id == ToClient.Note ? new Note() : new StatueFight());
        receiver.RegisterPacketHandler<StatueFight>(ToClient.StatueFight, OnFight);
        receiver.RegisterPacketHandler<Note>(ToClient.Note, note => { if (note.Kind == NoteKind.Score) Summary.OnScore(NameOf(note.PlayerId), note.Text); else if (note.Kind == NoteKind.Credit) Trials.OnCredit(NameOf(note.PlayerId), note.Text); else Downed.OnNote(note); });
        api.ClientManager.ConnectEvent += _fights.Clear;
        api.ClientManager.DisconnectEvent += _fights.Clear;
        On.BossChallengeUI.LoadBoss_int_bool += OnLoadBoss;
        On.BossDoorChallengeUI.Begin += OnBeginPantheon;
        Try("log", () => { if (System.Environment.GetEnvironmentVariable("PARTY_LOUD") == null && !global::Hkmp.Logging.BossParty.QuietLogger.Install()) Logger.Warn("The log could not be made quiet"); });
        Try("menu", Menu.Install);
        Try("rescue", () => Rescue.Install(api));
        Try("going down", () => Downed.Install(api));
        Try("fights", Fight.Install);
        Try("white screen", WhiteScreen.Install);
        Try("trials", () => Trials.Install(api));
        Try("result", () => Summary.Install(api));

        // A part that does not work with another version of HKMP must not stop the others
        static void Try(string part, System.Action install) {
            try { install(); } catch (System.Exception e) { BossParty.Instance.LogError($"No {part}: {e}"); }
        }
    }

    private static string Key(BossStatue statue, bool dream) => dream ? statue.dreamStatueStatePD : statue.statueStatePD;

    private static string BossName(BossStatue statue, bool dream) {
        var details = dream ? statue.dreamBossDetails : statue.bossDetails;
        return Words(details.nameKey, details.nameSheet);
    }

    private static string DoorName(BossSequenceDoor door) =>
        $"{Words(door.titleSuperKey, door.titleSuperSheet)} {Words(door.titleMainKey, door.titleMainSheet)}".Trim();

    private static string Words(string key, string sheet) =>
        string.IsNullOrEmpty(key) ? "" : TeamCherry.Localization.Language.Get(key, sheet).Replace("<br>", " ").Replace("\n", " ").Trim();

    private static string SceneOf(BossStatue statue, bool dream, int level) {
        var scene = dream ? statue.dreamBossScene : statue.bossScene;
        if (!scene) return null;
        return level switch { 0 => scene.Tier1Scene, 1 => scene.Tier2Scene, 2 => scene.Tier3Scene, _ => scene.sceneName };
    }

    /// <summary>The player chose a level at a statue. If others already fight that boss, they go to that fight.</summary>
    private void OnLoadBoss(On.BossChallengeUI.orig_LoadBoss_int_bool orig, BossChallengeUI self, int level, bool anim) {
        var statue = ReflectionHelper.GetField<BossChallengeUI, BossStatue>(self, "bossStatue");
        if (!IsConnected || !statue) { orig(self, level, anim); return; }

        var dream = statue.UsingDreamVersion;
        var joined = _fights.TryGetValue(Key(statue, dream), out var fight);
        if (joined && fight.Level != level) {
            Logger.Info($"Joining level {fight.Level} instead of {level}");
            level = fight.Level;
            Say($"Joining {NameOf(fight.PlayerId)}'s fight");
        }

        Summary.Choose(BossName(statue, dream));
        orig(self, level, anim);

        if (!joined) {
            _sender.SendSingleData(ToServer.StatueFight, new StatueFight {
                Statue = Key(statue, dream), Dream = dream, Level = (byte) level, Scene = SceneOf(statue, dream, level) ?? "", From = GameManager.instance.sceneName
            });
        }
    }

    private void OnFight(StatueFight fight) {
        if (fight.Over) {
            foreach (var key in _fights.Where(p => p.Value.Scene == fight.Scene).Select(p => p.Key).ToList()) _fights.Remove(key);
            return;
        }
        if (!fight.Pantheon) _fights[fight.Statue] = fight;
        if (fight.Pull) GameManager.instance.StartCoroutine(Follow(fight));
    }

    /// <summary>Bring our player from the Hall of Gods to the fight that somebody started there.</summary>
    private IEnumerator Follow(StatueFight fight) {
        var name = NameOf(fight.PlayerId);
        var stay = _stay = new object();
        Say(fight.Pantheon ? $"{name} started a pantheon, joining. Type /stay to stay here" : $"{name} started a boss fight, joining. Type /stay to stay here");
        // The knight of the player who chose the boss first shows its animation at the statue
        yield return new WaitForSecondsRealtime(StartTime);
        if (_stay != stay) yield break;
        for (var time = 0f; time < 20f; time += Time.unscaledDeltaTime) {
            var game = GameManager.instance;
            var hero = HeroController.SilentInstance;
            if (!IsConnected || game.sceneName != fight.From) yield break;
            if (!fight.Pantheon && (!_fights.TryGetValue(fight.Statue, out var now) || now != fight)) yield break;

            if (hero && game.gameState == GlobalEnums.GameState.PLAYING && !game.IsInSceneTransition &&
                !hero.cState.transitioning && !hero.cState.dead && PlayerData.instance.health > 0) {
                if (fight.Pantheon) { EnterPantheon(fight); yield break; }
                var statue = Object.FindObjectsOfType<BossStatue>().FirstOrDefault(s => Key(s, fight.Dream) == fight.Statue);
                if (!statue || !Application.CanStreamedLevelBeLoaded(fight.Scene)) {
                    Logger.Warn($"No statue for {fight.Statue}");
                    yield break;
                }
                Enter(statue, fight);
                yield break;
            }
            yield return null;
        }
        Say($"{name} is fighting a boss. Choose the same statue to join");
    }

    /// <summary>Do what the game does after choosing a level at a statue.</summary>
    private void Enter(BossStatue statue, StatueFight fight) {
        var game = GameManager.instance;
        var data = PlayerData.instance;
        foreach (var open in Object.FindObjectsOfType<BossChallengeUI>()) open.Hide(false);

        Summary.Choose(BossName(statue, fight.Dream));
        StaticVariableList.SetValue("bossSceneToLoad", fight.Scene);
        BossStatueLoadManager.RecordBossScene(fight.Dream ? statue.dreamBossScene : statue.bossScene);
        data.SetString("bossReturnEntryGate", statue.dreamReturnGate.name);
        data.SetString("dreamReturnScene", Hall);

        BossSceneController.SetupEvent = self => {
            self.BossLevel = fight.Level;
            self.DreamReturnEvent = "DREAM RETURN";
            self.OnBossesDead += () => {
                var done = game.GetPlayerDataVariable<BossStatue.Completion>(fight.Statue);
                if (fight.Level == 0) done.completedTier1 = true;
                else if (fight.Level == 1) done.completedTier2 = true;
                else if (fight.Level == 2) done.completedTier3 = true;
                game.SetPlayerDataVariable(fight.Statue, done);
                data.SetString("currentBossStatueCompletionKey", fight.Statue);
                data.SetInt("bossStatueTargetLevel", fight.Level);
            };
            self.OnBossSceneComplete += self.DoDreamReturn;
        };

        GoTo(fight.Scene);
    }

    /// <summary>The player begins a pantheon at its door.</summary>
    private void OnBeginPantheon(On.BossDoorChallengeUI.orig_Begin orig, BossDoorChallengeUI self) {
        orig(self);
        var door = ReflectionHelper.GetField<BossDoorChallengeUI, BossSequenceDoor>(self, "door");
        if (door) Summary.Choose(DoorName(door));
        // Somebody who catches up with others starts in a later room
        if (!IsConnected || !door || BossSequenceController.BossIndex > 0) return;
        var bindings = 0;
        if (self.boundNailButton.Selected) bindings |= (int) BossSequenceController.ChallengeBindings.Nail;
        if (self.boundHeartButton.Selected) bindings |= (int) BossSequenceController.ChallengeBindings.Shell;
        if (self.boundCharmsButton.Selected) bindings |= (int) BossSequenceController.ChallengeBindings.Charms;
        if (self.boundSoulButton.Selected) bindings |= (int) BossSequenceController.ChallengeBindings.Soul;
        SendPantheon(door, bindings);
    }

    public static void SendPantheon(BossSequenceDoor door, int bindings) =>
        _instance._sender.SendSingleData(ToServer.StatueFight, new StatueFight {
            Statue = door.playerDataString, Level = (byte) bindings, Pantheon = true,
            Scene = door.bossSequence.GetSceneAt(0), From = GameManager.instance.sceneName
        });

    private void EnterPantheon(StatueFight fight) {
        var door = Object.FindObjectsOfType<BossSequenceDoor>().FirstOrDefault(d => d.playerDataString == fight.Statue);
        if (!door || !door.bossSequence) { Logger.Warn($"No pantheon {fight.Statue}"); return; }
        Summary.Choose(DoorName(door));
        var data = PlayerData.instance;
        data.SetString("bossReturnEntryGate", door.dreamReturnGate.name);
        data.SetString("dreamReturnScene", fight.From);
        BossSequenceController.SetupNewSequence(door.bossSequence, (BossSequenceController.ChallengeBindings) fight.Level, door.playerDataString);
        GoTo(fight.Scene);
    }

    private static void GoTo(string scene) {
        HeroController.instance.RelinquishControl();
        HeroController.instance.StopAnimationControl();
        GameManager.instance.BeginSceneTransition(new GameManager.SceneLoadInfo {
            SceneName = scene, EntryGateName = "door_dreamEnter", EntryDelay = 0f,
            Visualization = GameManager.SceneLoadVisualizations.GodsAndGlory, WaitForSceneTransitionCameraFade = true
        });
    }

    private string NameOf(ushort id) => _api.ClientManager.TryGetPlayer(id, out var player) ? player.Username : "A friend";
    public static void Send(NoteKind kind, string text) {
        if (IsConnected) _instance._sender.SendSingleData(ToServer.Note, new Note { Kind = kind, Text = text });
    }

    public static void Tell(string text) => _instance?.Say(text);
    private void Say(string text) => _api.UiManager.ChatBox.AddMessage(text);
}
