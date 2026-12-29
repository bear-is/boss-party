using System.Collections.Generic;
using System.Linq;
using Hkmp.Api.Server;
using Hkmp.Api.Server.Networking;

namespace BossParty;

internal class PartyServer : ServerAddon {
    protected override string Name => "BossParty";
    protected override string Version => BossParty.ModVersion;
    public override bool NeedsNetwork => true;

    /// <summary>The fight of each room, while somebody is in it or on the way.</summary>
    private readonly Dictionary<string, StatueFight> _fights = new();
    private readonly object _lock = new();
    private IServerAddonNetworkSender<ToClient> _sender;

    public override void Initialize(IServerApi api) {
        _sender = api.NetServer.GetNetworkSender<ToClient>(this);
        var receiver = api.NetServer.GetNetworkReceiver<ToServer>(this, id => id == ToServer.Note ? new Note() : new StatueFight());
        receiver.RegisterPacketHandler<StatueFight>(ToServer.StatueFight, (id, fight) => OnFight(api, id, fight));
        receiver.RegisterPacketHandler<Note>(ToServer.Note, (id, note) => {
            foreach (var player in api.ServerManager.Players.Where(p => p.Id != id)) {
                _sender.SendSingleData(ToClient.Note, new Note { PlayerId = id, Kind = note.Kind, Text = note.Text }, player.Id);
            }
        });
        api.ServerManager.PlayerEnterSceneEvent += player => OnMove(api, player);
        api.ServerManager.PlayerDisconnectEvent += player => OnMove(api, player, true);
    }

    private void OnFight(IServerApi api, ushort id, StatueFight fight) {
        lock (_lock) {
            fight.PlayerId = id;
            fight.Over = false;
            fight.Pull = false;
            // HKMP keeps players together in a pantheon by itself after the start
            if (!fight.Pantheon) _fights[fight.Scene] = fight;
            foreach (var player in api.ServerManager.Players.Where(p => p.Id != id)) {
                _sender.SendSingleData(ToClient.StatueFight, Copy(fight, player.CurrentScene == fight.From), player.Id);
            }
        }
        Logger.Info($"Player {id} started '{fight.Statue}' level {fight.Level} in {fight.Scene}");
    }

    private void OnMove(IServerApi api, IServerPlayer moved, bool left = false) {
        lock (_lock) {
            // A fight is over when nobody is in its room anymore. The player who started it may still be on the way
            foreach (var fight in _fights.Values.ToList()) {
                var others = api.ServerManager.Players.Where(p => !left || p.Id != moved.Id).ToList();
                if (others.Any(p => p.CurrentScene == fight.Scene)) { fight.Pull = true; continue; }
                var starter = others.FirstOrDefault(p => p.Id == fight.PlayerId);
                if (starter != null && starter.CurrentScene == fight.From && !fight.Pull) continue;
                if (moved.CurrentScene == fight.Scene && !left) continue;
                _fights.Remove(fight.Scene);
                var over = Copy(fight, false);
                over.Over = true;
                _sender.BroadcastSingleData(ToClient.StatueFight, over);
            }
        }
    }

    private static StatueFight Copy(StatueFight f, bool pull) => new() {
        PlayerId = f.PlayerId, Pull = pull, Over = f.Over, Statue = f.Statue, Dream = f.Dream, Level = f.Level, Scene = f.Scene, From = f.From, Pantheon = f.Pantheon
    };
}
