using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Modding;
using UnityEngine;

namespace BossParty;

/// <summary>
/// The game gives an enemy its full health for the difficulty when its object starts. For players who do not run a room, the
/// real object of a boss only starts when they take the room over, because the player who ran it died or left. HKMP gives it
/// the health it had, but then the start put it back to full health.
/// </summary>
internal static class TakeOver {
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    /// <summary>The number of frames after taking over in which an object that was already fighting starts.</summary>
    private const int Frames = 5;

    /// <summary>The enemies that were already fighting when we took them over.</summary>
    private static readonly HashSet<HealthManager> Taken = new();
    public static bool WasTakenOver(HealthManager enemy) => Taken.Contains(enemy);

    public static void Install() => On.HealthManager.Start += OnStart;

    private static void OnStart(On.HealthManager.orig_Start orig, HealthManager self) {
        orig(self);
        if (!PartyClient.IsConnected) return;
        try {
            if (HealthBeforeTakeOver(self) is not { } health) return;
            Taken.RemoveWhere(h => !h);
            Taken.Add(self);
            if (health == self.hp) return;
            BossParty.Instance.Log($"{self.name} keeps {health} health instead of {self.hp}");
            self.hp = health;
        } catch (Exception e) {
            BossParty.Instance.LogError(e);
        }
    }

    private static int? HealthBeforeTakeOver(HealthManager enemy) {
        var entities = Hkmp.Field(Hkmp.EntityManager, "_entities") as IDictionary;
        if (entities == null) return null;
        foreach (var entity in entities.Values) {
            var pair = entity.GetType().GetProperty("Object", Any)?.GetValue(entity, null);
            if (pair?.GetType().GetProperty("Host")?.GetValue(pair, null) as GameObject != enemy.gameObject) continue;
            foreach (var component in ((IDictionary) Hkmp.Field(entity, "_components")).Values) {
                if (component.GetType().Name != "HealthManagerComponent") continue;
                var frame = (int) Hkmp.Field(component, "_takeOverFrame");
                var health = (int?) Hkmp.Field(component, "_lastHealth");
                return Time.frameCount - frame <= Frames && health > 0 ? health : null;
            }
            return null;
        }
        return null;
    }
}

/// <summary>Parts of HKMP that its add-on interface does not offer.</summary>
internal static class Hkmp {
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static object _entityManager;

    public static object Field(object of, string name) {
        for (var type = of?.GetType(); type != null; type = type.BaseType) {
            var field = type.GetField(name, Any | BindingFlags.DeclaredOnly);
            if (field != null) return field.GetValue(of);
        }
        return null;
    }

    private static ICollection<object> _bossTypes;

    /// <summary>Whether our game moves the enemies of this room for everyone.</summary>
    public static bool IsRoomHost => EntityManager?.GetType().GetProperty("IsSceneHost", Any)?.GetValue(EntityManager, null) is true;

    /// <summary>The bosses of this room that are fighting, as objects of our own or copies of those of another player.</summary>
    public static IEnumerable<GameObject> LivingBosses() {
        if (Field(EntityManager, "_entities") is not IDictionary entities) yield break;
        _bossTypes ??= ((IEnumerable) EntityManager.GetType().Assembly.GetType("Hkmp.Game.Client.Entity.BossHealth")
            .GetField("Bosses", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null)).Cast<object>().ToList();
        foreach (var entity in entities.Values) {
            if (!_bossTypes.Contains(entity.GetType().GetProperty("Type", Any).GetValue(entity, null))) continue;
            var pair = entity.GetType().GetProperty("Object", Any).GetValue(entity, null);
            foreach (var side in new[] { "Host", "Client" }) {
                if (pair.GetType().GetProperty(side).GetValue(pair, null) is GameObject o && o && o.activeInHierarchy &&
                    o.GetComponent<HealthManager>() is { } health && health && health.hp > 0 && !health.GetIsDead()) yield return o;
            }
        }
    }

    /// <summary>HKMP remembers that we died in a Godhome room, and would then not let us leave it when the fight is won.</summary>
    public static void ForgetGodhomeDeath() => SetDeathRoom(null);
    public static void RememberGodhomeDeath() => SetDeathRoom(BossSceneController.Instance);

    private static void SetDeathRoom(BossSceneController room) {
        var sync = Field(ClientManager, "_pantheonSync");
        sync?.GetType().GetField("_deathRoom", Any)?.SetValue(sync, room);
    }

    public static object ClientManager => Field(Field(ModHooks.GetMod("HKMP"), "_gameManager"), "ClientManager");
    public static object EntityManager => _entityManager ??= Field(ClientManager, "_entityManager");
}
