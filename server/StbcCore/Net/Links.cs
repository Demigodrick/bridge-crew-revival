using System;
using System.Collections.Generic;
using System.Linq;

namespace StbcServer.Net;

/// <summary>Client end of a virtual connection to a server: send client bytes, close.</summary>
public interface IClientLink
{
    void Send(byte[] data);
    void Close();
}

/// <summary>
/// In-process connection: the game talking to the server running inside the same game process.
/// </summary>
public static class LocalLink
{
    /// <param name="deliver">Receives each server frame (framed message or ping reply).</param>
    /// <param name="closed">Called when the server closes the connection (not when the client does).</param>
    public static IClientLink Connect(IPeerHandler server, Func<ICryptoSession> crypto, string gameServerAddress,
        Action<byte[]> deliver, Action closed)
    {
        var link = new Link(deliver, closed);
        var connection = new Connection(server, link, crypto, "local", gameServerAddress);
        link.Connection = connection;
        connection.Open();
        return link;
    }

    private sealed class Link : IClientLink, ITransport
    {
        private readonly Action<byte[]> deliver;
        private readonly Action closed;
        private bool clientClosed;

        public Link(Action<byte[]> deliver, Action closed)
        {
            this.deliver = deliver;
            this.closed = closed;
        }

        public Connection? Connection { get; set; }

        // Client side
        public void Send(byte[] data) => Connection!.Receive(data, 0, data.Length);

        void IClientLink.Close()
        {
            clientClosed = true;
            Connection!.Close();
        }

        // Server side
        void ITransport.Send(byte[] frame) => deliver(frame);

        void ITransport.Close()
        {
            if (!clientClosed) closed();
        }
    }
}

/// <summary>
/// Photon connections multiplexed over a peer-to-peer message channel (Steam P2P in the game).
/// Packets: kind (1 open, 2 data, 3 close, 4 hello, 5 loose), int32 connection id (big-endian), payload.
/// Data packets carry client bytes towards the host and server frames back, on a reliable and ordered channel.
///
/// Loose packets carry the frames Photon itself sends unreliably (positions, mostly), so one late packet no
/// longer holds up everything behind it. They may be lost or arrive out of order, and are put in order here as
/// Photon's own UDP protocol does: each has a sequence number (an older one than the last taken is dropped) and
/// the count of data packets sent before it (it waits until those have arrived, so it never overtakes a reliable
/// message it was sent after). They're only sent on a link whose other end has said hello: a version from before
/// them ignores both kinds, and gets everything as data.
/// </summary>
public static class Relay
{
    public const byte Open = 1, Data = 2, CloseKind = 3, Hello = 4, Loose = 5;

    /// <summary>Hello's payload: what this end understands.</summary>
    public const byte CanLoose = 1;

    /// <summary>The largest frame sent loose (Steam's unreliable packets carry 1200 bytes).</summary>
    public const int MaxLooseFrame = 1100;

    /// <summary>Off: no hello is sent or answered, and everything goes as data.</summary>
    public static bool LooseEnabled = true;

    public static byte[] Packet(byte kind, int id, byte[]? payload = null)
    {
        var p = new byte[5 + (payload?.Length ?? 0)];
        p[0] = kind;
        p[1] = (byte)(id >> 24); p[2] = (byte)(id >> 16); p[3] = (byte)(id >> 8); p[4] = (byte)id;
        if (payload != null) Buffer.BlockCopy(payload, 0, p, 5, payload.Length);
        return p;
    }

    public static bool TryParse(byte[] packet, int length, out byte kind, out int id, out byte[] payload)
    {
        kind = 0; id = 0; payload = new byte[0];
        if (length < 5) return false;
        kind = packet[0];
        id = (packet[1] << 24) | (packet[2] << 16) | (packet[3] << 8) | packet[4];
        payload = new byte[length - 5];
        Buffer.BlockCopy(packet, 5, payload, 0, payload.Length);
        return true;
    }

    /// <summary>One whole framed message that Photon marked unreliable, small enough to send loose.</summary>
    public static bool IsLooseFrame(byte[] frame) =>
        frame.Length >= 9 && frame.Length <= MaxLooseFrame && frame[0] == 0xFB && frame[6] == 0
        && ((frame[1] << 24) | (frame[2] << 16) | (frame[3] << 8) | frame[4]) == frame.Length;
}

/// <summary>One end of one relayed connection: which packets go loose, and the order they're taken in.</summary>
public sealed class LooseLink
{
    private const int MaxHeld = 256;
    private readonly object gate = new();
    private readonly SortedDictionary<int, KeyValuePair<int, byte[]>> held = new(); // by sequence: (data packets before it, frame)
    private bool peerCan;
    private int sentData, sentLoose, gotData, lastLoose;

    /// <summary>The other end said hello.</summary>
    public void PeerSaidHello(byte[] payload)
    {
        lock (gate) peerCan = Relay.LooseEnabled && payload.Length > 0 && (payload[0] & Relay.CanLoose) != 0;
    }

    /// <summary>The packet for a frame going out: loose if it may be and the other end takes them, else data.</summary>
    public byte[] Outgoing(int id, byte[] frame, out bool loose)
    {
        lock (gate)
        {
            loose = peerCan && Relay.LooseEnabled && Relay.IsLooseFrame(frame);
            if (!loose)
            {
                sentData++;
                return Relay.Packet(Relay.Data, id, frame);
            }
            int seq = ++sentLoose;
            var payload = new byte[8 + frame.Length];
            Write(payload, 0, seq);
            Write(payload, 4, sentData);
            Buffer.BlockCopy(frame, 0, payload, 8, frame.Length);
            return Relay.Packet(Relay.Loose, id, payload);
        }
    }

    /// <summary>A data packet came in: the frames to hand on, in order (it, then any loose ones that waited for it).</summary>
    public List<byte[]> IncomingData(byte[] frame)
    {
        var ready = new List<byte[]> { frame };
        lock (gate)
        {
            gotData++;
            Release(ready);
        }
        return ready;
    }

    /// <summary>A loose packet came in: the frames to hand on now (none if it's old, or must wait).</summary>
    public List<byte[]> IncomingLoose(byte[] payload)
    {
        var ready = new List<byte[]>();
        if (payload.Length < 9) return ready;
        int seq = Read(payload, 0), after = Read(payload, 4);
        var frame = new byte[payload.Length - 8];
        Buffer.BlockCopy(payload, 8, frame, 0, frame.Length);
        lock (gate)
        {
            if (seq <= lastLoose) return ready; // older than one already taken, or a repeat
            held[seq] = new KeyValuePair<int, byte[]>(after, frame);
            if (held.Count > MaxHeld) held.Remove(held.Keys.First());
            Release(ready);
        }
        return ready;
    }

    // Held loose frames whose data packets have all arrived, oldest first. One still waiting holds back the
    // newer ones behind it only if they wait too (a newer one that's ready goes, and the older is then dropped).
    private void Release(List<byte[]> ready)
    {
        foreach (int seq in held.Keys.ToList())
        {
            var entry = held[seq];
            if (seq <= lastLoose) { held.Remove(seq); continue; }
            if (entry.Key > gotData) continue;
            held.Remove(seq);
            lastLoose = seq;
            ready.Add(entry.Value);
        }
        foreach (int seq in held.Keys.Where(k => k <= lastLoose).ToList()) held.Remove(seq);
    }

    private static void Write(byte[] b, int i, int v)
    {
        b[i] = (byte)(v >> 24); b[i + 1] = (byte)(v >> 16); b[i + 2] = (byte)(v >> 8); b[i + 3] = (byte)v;
    }

    private static int Read(byte[] b, int i) => (b[i] << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3];
}

/// <summary>Sends one relay packet to a peer; loose ones may go over an unreliable channel.</summary>
public delegate void RelaySend(ulong to, byte[] packet, bool loose);

/// <summary>Host side of the relay: remote players' connections into the local server.</summary>
public sealed class RelayHost
{
    private readonly IPeerHandler server;
    private readonly Func<ICryptoSession> crypto;
    private readonly RelaySend send;
    private readonly Dictionary<string, Connection> connections = new();
    private readonly Dictionary<string, LooseLink> loose = new();

    public RelayHost(IPeerHandler server, Func<ICryptoSession> crypto, RelaySend send)
    {
        this.server = server;
        this.crypto = crypto;
        this.send = send;
    }

    public int ConnectionCount { get { lock (connections) return connections.Count; } }

    public void OnPacket(ulong from, byte[] packet, int length)
    {
        if (!Relay.TryParse(packet, length, out var kind, out var id, out var payload)) return;
        var key = from + "/" + id;
        Connection? connection;
        LooseLink? link;
        switch (kind)
        {
            case Relay.Open:
                link = new LooseLink();
                connection = new Connection(server, new Transport(this, from, id, key, link), crypto, "p2p " + key, "steam-host");
                lock (connections)
                {
                    if (connections.TryGetValue(key, out var old)) old.Close();
                    connections[key] = connection;
                    loose[key] = link;
                }
                connection.Open();
                break;
            case Relay.Hello:
                lock (connections) loose.TryGetValue(key, out link);
                if (link == null || !Relay.LooseEnabled) break;
                link.PeerSaidHello(payload);
                send(from, Relay.Packet(Relay.Hello, id, new[] { Relay.CanLoose }), false);
                break;
            case Relay.Data:
            case Relay.Loose:
                lock (connections)
                {
                    connections.TryGetValue(key, out connection);
                    loose.TryGetValue(key, out link);
                }
                if (connection != null && link != null)
                {
                    foreach (var frame in kind == Relay.Data ? link.IncomingData(payload) : link.IncomingLoose(payload))
                        connection.Receive(frame, 0, frame.Length);
                }
                else if (kind == Relay.Data) send(from, Relay.Packet(Relay.CloseKind, id), false); // unknown: tell the client it's gone
                break;
            case Relay.CloseKind:
                lock (connections)
                {
                    if (!connections.TryGetValue(key, out connection)) return;
                    connections.Remove(key);
                    loose.Remove(key);
                }
                connection.Close();
                break;
        }
    }

    /// <summary>The remote peer is unreachable (P2P session failed): drop all its connections.</summary>
    public void PeerLost(ulong peer)
    {
        List<Connection> lost;
        lock (connections)
        {
            var keys = connections.Keys.Where(k => k.StartsWith(peer + "/")).ToList();
            lost = keys.Select(k => connections[k]).ToList();
            foreach (var k in keys) { connections.Remove(k); loose.Remove(k); }
        }
        foreach (var c in lost) c.Close();
    }

    private sealed class Transport : ITransport
    {
        private readonly RelayHost host;
        private readonly ulong peer;
        private readonly int id;
        private readonly string key;
        private readonly LooseLink link;

        public Transport(RelayHost host, ulong peer, int id, string key, LooseLink link)
        {
            this.host = host;
            this.peer = peer;
            this.id = id;
            this.key = key;
            this.link = link;
        }

        public void Send(byte[] frame)
        {
            var packet = link.Outgoing(id, frame, out bool loose);
            host.send(peer, packet, loose);
        }

        public void Close()
        {
            bool known;
            lock (host.connections)
            {
                known = host.connections.Remove(key);
                host.loose.Remove(key);
            }
            if (known) host.send(peer, Relay.Packet(Relay.CloseKind, id), false);
        }
    }
}

/// <summary>Client side of the relay: this player's connections to remote hosts.</summary>
public sealed class RelayClient
{
    private readonly RelaySend send;
    private readonly Dictionary<int, Link> links = new();
    private int nextId = new Random().Next(1, int.MaxValue / 2);

    public RelayClient(RelaySend send) => this.send = send;

    public IClientLink Connect(ulong host, Action<byte[]> deliver, Action closed)
    {
        Link link;
        lock (links)
        {
            link = new Link(this, host, nextId++, deliver, closed);
            links[link.Id] = link;
        }
        send(host, Relay.Packet(Relay.Open, link.Id), false);
        if (Relay.LooseEnabled) send(host, Relay.Packet(Relay.Hello, link.Id, new[] { Relay.CanLoose }), false);
        return link;
    }

    public void OnPacket(ulong from, byte[] packet, int length)
    {
        if (!Relay.TryParse(packet, length, out var kind, out var id, out var payload)) return;
        Link? link;
        lock (links) links.TryGetValue(id, out link);
        if (link == null || link.Host != from) return;
        if (kind == Relay.Data) foreach (var frame in link.Loose.IncomingData(payload)) link.Deliver(frame);
        else if (kind == Relay.Loose) foreach (var frame in link.Loose.IncomingLoose(payload)) link.Deliver(frame);
        else if (kind == Relay.Hello) link.Loose.PeerSaidHello(payload);
        else if (kind == Relay.CloseKind) link.RemoteClosed();
    }

    /// <summary>The host is unreachable (P2P session failed): close every link to it.</summary>
    public void PeerLost(ulong host)
    {
        List<Link> lost;
        lock (links) lost = links.Values.Where(l => l.Host == host).ToList();
        foreach (var l in lost) l.RemoteClosed();
    }

    private sealed class Link : IClientLink
    {
        private readonly RelayClient owner;
        private readonly Action<byte[]> deliver;
        private readonly Action closed;

        public Link(RelayClient owner, ulong host, int id, Action<byte[]> deliver, Action closed)
        {
            this.owner = owner;
            Host = host;
            Id = id;
            this.deliver = deliver;
            this.closed = closed;
        }

        public ulong Host { get; }
        public int Id { get; }
        public LooseLink Loose { get; } = new();

        public void Send(byte[] data)
        {
            var packet = Loose.Outgoing(Id, data, out bool loose);
            owner.send(Host, packet, loose);
        }

        public void Close()
        {
            if (!Forget()) return;
            owner.send(Host, Relay.Packet(Relay.CloseKind, Id), false);
        }

        public void Deliver(byte[] frame) => deliver(frame);

        public void RemoteClosed()
        {
            if (Forget()) closed();
        }

        private bool Forget()
        {
            lock (owner.links) return owner.links.Remove(Id);
        }
    }
}
