using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GlobalEnums;
using Hkmp.Api.Client;
using Modding;
using UnityEngine;
using UnityEngine.UI;

namespace BossParty;

/// <summary>
/// Shows what everybody did after a won fight. Each game counts only what its own player does, which it knows exactly, and
/// tells the others at the end.
/// </summary>
internal static class Summary {
    private static readonly string[] Helpers = ["Grimmball", "Weaverling", "Knight Hatchling", "Orbit Shield"];
    private static readonly Dictionary<string, string> Trials = new() {
        ["Room_Colosseum_Bronze"] = "Trial of the Warrior", ["Room_Colosseum_Silver"] = "Trial of the Conqueror", ["Room_Colosseum_Gold"] = "Trial of the Fool"
    };
    /// <summary>How long no boss may be there until a fight outside of Godhome is won. Some hide between their phases.</summary>
    private const float QuietTime = 6f;
    private const float CollectTime = 2f;

    private sealed class Score { public string Name; public int Damage, Hits, Downs; }

    private static IClientApi _api;
    /// <summary>What is being fought, the same for everybody, or null.</summary>
    private static string _key;
    private static string _scene;
    private static int _index;
    private static int _damage, _hits, _downs;
    private static float _start, _quiet;
    private static bool _sent;
    /// <summary>The name of the boss or pantheon that was chosen last.</summary>
    private static string _chosen = "";

    private static readonly Dictionary<string, Score> Scores = new();
    private static string _title = "";
    private static int _seconds;
    private static float _showAt = -1f;

    /// <summary>Whether the damage that is being done right now comes from our player.</summary>
    private static bool _isOwn;

    public static void Install(IClientApi api) {
        _api = api;
        api.ClientManager.ConnectEvent += Reset;
        api.ClientManager.DisconnectEvent += Reset;

        On.HealthManager.Hit += (orig, self, hit) => As(IsOwn(hit), () => orig(self, hit));
        On.SpellFluke.DoDamage += (orig, self, target, up, burst) => As(!IsRemote(self), () => orig(self, target, up, burst));
        On.DamageEffectTicker.Update += (orig, self) => As(!IsRemote(self), () => orig(self));
        // Everything above ends here
        On.HealthManager.SubtractHealth += (orig, self, amount) => {
            var before = self.hp;
            orig(self, amount);
            if (_isOwn) Count(before, self.hp);
        };
        // Weaverlings set the health themselves
        On.SetHP.OnEnter += (orig, self) => {
            var target = IsHelper(self.Fsm.GameObject) ? self.Fsm.GetOwnerDefaultTarget(self.target) : null;
            var health = target ? target.GetComponent<HealthManager>() : null;
            var before = health ? health.hp : 0;
            orig(self);
            if (health) Count(before, health.hp);
        };
        On.HeroController.TakeDamage += (orig, self, source, side, amount, hazard) => {
            var before = PlayerData.instance.health + PlayerData.instance.healthBlue;
            orig(self, source, side, amount, hazard);
            if (_key != null && !_sent && PlayerData.instance.health + PlayerData.instance.healthBlue < before) { Begin(); _hits++; }
        };
        On.BossSceneController.EndBossScene += (orig, self) => {
            orig(self);
            if (!self.customExitPoint && (!BossSequenceController.IsInSequence || BossSequenceController.IsLastBossScene)) Finish();
        };
        ModHooksUpdate.Add(Update);
    }

    public static void Choose(string name) => _chosen = name ?? "";
    public static void WentDown() { if (_key != null && !_sent) { Begin(); _downs++; } }

    private static void As(bool isOwn, Action action) {
        var before = _isOwn;
        _isOwn = isOwn;
        try { action(); } finally { _isOwn = before; }
    }

    // HKMP marks the attacks of other players with this
    private static bool IsRemote(Component attack) => attack.GetComponentsInParent<MonoBehaviour>(true).Any(c => c && c.GetType().Name == "RemoteNail");

    private static bool IsHelper(GameObject source) {
        for (var at = source ? source.transform : null; at; at = at.parent)
            if (Helpers.Any(name => at.name.StartsWith(name, StringComparison.Ordinal))) return true;
        return false;
    }

    private static bool IsOwn(HitInstance hit) {
        if (_key == null || _sent || !hit.Source || IsRemote(hit.Source.transform)) return false;
        return hit.Source.transform.root.CompareTag("Player") || IsHelper(hit.Source) ||
               hit.AttackType is AttackTypes.Spell or AttackTypes.NailBeam && !hit.Source.GetComponentInParent<HealthManager>();
    }

    private static void Count(int before, int after) {
        if (_key == null || _sent || before <= 0 || after >= before) return;
        Begin();
        // What goes beyond the last health does not count
        _damage += before - Mathf.Max(after, 0);
    }

    private static void Begin() { if (_start < 0f) _start = Time.realtimeSinceStartup; }

    private static void Reset() { _key = null; _scene = null; _index = 0; Clear(); _showAt = -1f; }
    private static void Clear() { _damage = _hits = _downs = 0; _start = -1f; _quiet = 0f; _sent = false; }

    private static void Update() {
        if (!PartyClient.IsConnected) return;
        if (_showAt >= 0f && Time.realtimeSinceStartup >= _showAt && CanShow()) { _showAt = -1f; Show(); }

        var game = GameManager.instance;
        if (game.IsInSceneTransition || game.gameState != GameState.PLAYING) return;
        var isNew = _scene != game.sceneName;
        _scene = game.sceneName;

        if (BossSequenceController.IsInSequence && BossSceneController.Instance) {
            // One result for the whole pantheon
            if (_key != "pantheon" || BossSequenceController.BossIndex < _index) Start("pantheon");
            _index = BossSequenceController.BossIndex;
            return;
        }
        if (BossSceneController.Instance) { if (isNew) Start(_scene); return; }
        if (Trials.ContainsKey(_scene)) {
            if (isNew) Start(_scene);
            // Only the player who runs the room sees this, the others follow
            if (!_sent && _start >= 0f && Hkmp.IsRoomHost && Fight.Trial is { } trial && trial.ActiveStateName is "Final Reset" or "End Pause" or "End") Finish();
            return;
        }

        if (isNew) _key = null;
        if (Fight.IsOn) { _quiet = 0f; if (_key != _scene || _sent) Start(_scene); return; }
        if (_key == null || _sent) return;
        _quiet += Time.unscaledDeltaTime;
        if (_quiet < QuietTime) return;
        if (_start >= 0f && PlayerData.instance.health > 0) Finish(); else _key = null;
    }

    private static void Start(string key) { Clear(); _key = key; }

    /// <summary>The fight is won. Tell the others what our player did, who then do the same.</summary>
    private static void Finish() {
        if (!PartyClient.IsConnected || _key == null || _sent) return;
        _sent = true;
        var title = Trials.TryGetValue(_key, out var trial) ? trial : BossSceneController.Instance ? _chosen : "";
        var seconds = _start < 0f ? 0 : Mathf.RoundToInt(Time.realtimeSinceStartup - _start);
        var name = _api.ClientManager.Username;
        PartyClient.Send(NoteKind.Score, string.Join("\n", _key, title, seconds.ToString(CultureInfo.InvariantCulture),
            _damage.ToString(CultureInfo.InvariantCulture), _hits.ToString(CultureInfo.InvariantCulture), _downs.ToString(CultureInfo.InvariantCulture)));
        Add(new Score { Name = name, Damage = _damage, Hits = _hits, Downs = _downs }, title, seconds);
    }

    public static void OnScore(string name, string text) {
        var parts = text.Split('\n');
        if (parts.Length != 6 || parts[0] != _key) return;
        int Number(int i) => int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
        Add(new Score { Name = name, Damage = Number(3), Hits = Number(4), Downs = Number(5) }, parts[1], Number(2));
        Finish();
    }

    private static void Add(Score score, string title, int seconds) {
        if (_showAt < 0f) { Scores.Clear(); _title = ""; _seconds = 0; _showAt = Time.realtimeSinceStartup + CollectTime; }
        Scores[score.Name] = score;
        if (_title == "") _title = title;
        _seconds = Mathf.Max(_seconds, seconds);
    }

    /// <summary>After Godhome fights everybody first goes back, so wait until the player can look at it.</summary>
    private static bool CanShow() {
        var game = GameManager.instance;
        return game.gameState == GameState.PLAYING && !game.IsInSceneTransition && !BossSceneController.Instance && HeroController.SilentInstance is { } hero && hero && !hero.cState.transitioning;
    }

    private static void Show() {
        BossParty.Instance.Log($"Result of {_key} '{_title}' {_seconds}s: {string.Join(", ", Scores.Values.Select(s => $"{s.Name} {s.Damage}/{s.Hits}/{s.Downs}").ToArray())}");
        // There is nothing to compare alone
        if (Scores.Count < 2) return;
        try { SummaryPanel.Show(_title == "" ? "Victory" : _title, _seconds, Scores.Values.OrderByDescending(s => s.Damage).Select(s => (s.Name, s.Damage, s.Hits, s.Downs)).ToList()); }
        catch (Exception e) { BossParty.Instance.LogError($"Could not show the result: {e}"); }
    }
}

/// <summary>The result on the screen. It can't be clicked and goes away by itself.</summary>
internal sealed class SummaryPanel : MonoBehaviour {
    private const float FadeTime = 0.5f, StayTime = 10f, Width = 860f, RowHeight = 46f;
    private static SummaryPanel _open;
    private CanvasGroup _group;
    private float _time;
    private Font _font;

    public static void Show(string title, int seconds, List<(string Name, int Damage, int Hits, int Downs)> rows) {
        if (_open) Destroy(_open.gameObject);
        var o = new GameObject("Boss Party Result");
        DontDestroyOnLoad(o);
        var canvas = o.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;
        var scaler = o.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 1f;
        _open = o.AddComponent<SummaryPanel>();
        _open.Build(title, seconds, rows);
    }

    private void Build(string title, int seconds, List<(string Name, int Damage, int Hits, int Downs)> rows) {
        _group = gameObject.AddComponent<CanvasGroup>();
        _group.alpha = 0f;
        _group.interactable = _group.blocksRaycasts = false;
        var pause = UIManager.instance.pauseMenuScreen.transform;
        _font = pause.GetComponentInChildren<Text>(true).font;

        const float top = 190f;
        var height = 150f + rows.Count * RowHeight;
        var shade = Make<Image>("Shade", 0f, top + height / 2f - 10f, Width + 420f, height + 260f);
        shade.sprite = Menu.Glow();
        shade.color = new Color(0f, 0f, 0f, 0.85f);

        Write(title, 0f, top, Width, 44, TextAnchor.MiddleCenter, Color.white);
        var grey = new Color(0.72f, 0.72f, 0.72f);
        Write($"{seconds / 60}:{seconds % 60:00}", 0f, top + 44f, Width, 26, TextAnchor.MiddleCenter, grey);
        Row(top + 92f, "", "Damage", "Hits taken", "Downs", 22, grey);
        for (var i = 0; i < rows.Count; i++) Row(top + 134f + i * RowHeight, rows[i].Name, rows[i].Damage.ToString(), rows[i].Hits.ToString(), rows[i].Downs.ToString(), 30, Color.white);

        void Row(float y, string name, string damage, string hits, string downs, int size, Color color) {
            Write(name, -190f, y, 320f, size, TextAnchor.MiddleLeft, color);
            Write(damage, 60f, y, 180f, size, TextAnchor.MiddleCenter, color);
            Write(hits, 215f, y, 180f, size, TextAnchor.MiddleCenter, color);
            Write(downs, 345f, y, 140f, size, TextAnchor.MiddleCenter, color);
        }
    }

    private void Write(string words, float x, float y, float width, int size, TextAnchor anchor, Color color) {
        var text = Make<Text>("Text", x, y, width, size + 16f);
        text.font = _font;
        text.fontSize = text.resizeTextMaxSize = size;
        text.resizeTextMinSize = 12;
        text.resizeTextForBestFit = true;
        text.alignment = anchor;
        text.color = color;
        text.supportRichText = false;
        text.text = words;
    }

    /// <summary>Positions are counted from the middle of the top of the screen.</summary>
    private T Make<T>(string name, float x, float y, float width, float height) where T : Graphic {
        var o = new GameObject(name);
        var place = o.AddComponent<RectTransform>();
        place.SetParent(transform, false);
        place.anchorMin = place.anchorMax = new Vector2(0.5f, 1f);
        place.anchoredPosition = new Vector2(x, -y);
        place.sizeDelta = new Vector2(width, height);
        var graphic = o.AddComponent<T>();
        graphic.raycastTarget = false;
        return graphic;
    }

    private void Update() {
        _time += Time.unscaledDeltaTime;
        _group.alpha = Mathf.Min(_time / FadeTime, (FadeTime + StayTime - _time) / FadeTime);
        if (_time > FadeTime + StayTime) Destroy(gameObject);
    }
}
