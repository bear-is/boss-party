using Hkmp.Networking.Packet;

namespace BossParty;

internal enum ToServer { StatueFight, Note }
internal enum ToClient { StatueFight, Note }
internal enum NoteKind : byte { Down, Wave, Score, Credit }

/// <summary>A boss fight that a player started at a statue in the Hall of Gods.</summary>
internal class StatueFight : IPacketData {
    public bool IsReliable => true;
    public bool DropReliableDataIfNewerExists => false;

    /// <summary>The player who started it. Filled in by the server.</summary>
    public ushort PlayerId;
    /// <summary>Whether players in the Hall of Gods go there now. Otherwise it is only known as a fight to join.</summary>
    public bool Pull;
    /// <summary>Whether the fight is over.</summary>
    public bool Over;
    /// <summary>Name of the player data field of the statue, which is unique for each statue.</summary>
    public string Statue = "";
    public bool Dream;
    public byte Level;
    /// <summary>The room of the fight.</summary>
    public string Scene = "";
    /// <summary>The room that it was started in. Everybody who is there goes along.</summary>
    public string From = "";
    /// <summary>Whether this is a pantheon. Statue is then its door, and Level its bindings.</summary>
    public bool Pantheon;

    public void WriteData(IPacket packet) {
        packet.Write(PlayerId);
        packet.Write(Pull);
        packet.Write(Over);
        packet.Write(Statue);
        packet.Write(Dream);
        packet.Write(Level);
        packet.Write(Scene);
        packet.Write(From);
        packet.Write(Pantheon);
    }

    public void ReadData(IPacket packet) {
        PlayerId = packet.ReadUShort();
        Pull = packet.ReadBool();
        Over = packet.ReadBool();
        Statue = packet.ReadString();
        Dream = packet.ReadBool();
        Level = packet.ReadByte();
        Scene = packet.ReadString();
        From = packet.ReadString();
        Pantheon = packet.ReadBool();
    }
}

/// <summary>Something short that all other players should know.</summary>
internal class Note : IPacketData {
    public bool IsReliable => true;
    public bool DropReliableDataIfNewerExists => false;
    public ushort PlayerId;
    public NoteKind Kind;
    public string Text = "";
    public void WriteData(IPacket packet) { packet.Write(PlayerId); packet.Write((byte) Kind); packet.Write(Text); }
    public void ReadData(IPacket packet) { PlayerId = packet.ReadUShort(); Kind = (NoteKind) packet.ReadByte(); Text = packet.ReadString(); }
}
