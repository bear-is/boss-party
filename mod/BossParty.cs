using System.Collections;
using Hkmp.Api.Client;
using Hkmp.Api.Server;
using Modding;
using UnityEngine;

namespace BossParty;

/// <summary>
/// Add-on for HKMP that keeps players together in boss fights. The loader in the Mods folder starts the newest version of
/// this, so that everybody gets fixes without installing anything again.
/// </summary>
public static class BossParty {
    public const string ModVersion = "1.2.1";
    internal static readonly SimpleLogger Instance = new("BossParty");

    /// <summary>Called by the loader.</summary>
    public static void Start() {
        ClientAddon.RegisterAddon(new PartyClient());
        ServerAddon.RegisterAddon(new PartyServer());
        HitFreeze.Install();
        TakeOver.Install();
        Instance.Log($"Boss Party {ModVersion}");
    }
}

/// <summary>
/// The game stops time for a moment when the knight is hit or a boss staggers. One player's game moves the enemies for
/// everyone, so that froze them for all. While connected, only the player who was hit is held in place briefly.
/// </summary>
internal static class HitFreeze {
    private const float MaxHold = 0.15f;

    public static void Install() {
        On.GameManager.FreezeMoment_float_float_float_float += (orig, self, down, wait, up, speed) =>
            PartyClient.IsConnected ? Hold(down + wait + up) : orig(self, down, wait, up, speed);
        On.GameManager.FreezeMoment_float_float_float_bool += (orig, self, down, wait, up, gc) =>
            PartyClient.IsConnected ? Hold(down + wait + up) : orig(self, down, wait, up, gc);
        On.GameManager.FreezeMomentGC += (orig, self, down, wait, up, speed) =>
            PartyClient.IsConnected ? Hold(down + wait + up) : orig(self, down, wait, up, speed);
    }

    private static IEnumerator Hold(float time) {
        time = Mathf.Min(time, MaxHold);
        for (var timer = 0f; timer < time; timer += Time.unscaledDeltaTime) yield return null;
    }
}
