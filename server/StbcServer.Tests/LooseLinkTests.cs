using StbcServer.Net;

namespace StbcServer.Tests;

/// <summary>The relay's unreliable packets: which frames go loose, and the order they're taken in.</summary>
public class LooseLinkTests
{
    private static byte[] Frame(bool reliable, byte tag, int size = 20)
    {
        var f = new byte[size];
        f[0] = 0xFB;
        f[1] = (byte)(size >> 24); f[2] = (byte)(size >> 16); f[3] = (byte)(size >> 8); f[4] = (byte)size;
        f[6] = (byte)(reliable ? 1 : 0);
        f[7] = 0xF3;
        f[8] = 4;
        f[9] = tag;
        return f;
    }

    private static byte[] Payload(byte[] packet)
    {
        Assert.True(Relay.TryParse(packet, packet.Length, out _, out _, out var payload));
        return payload;
    }

    private static LooseLink Greeted()
    {
        var link = new LooseLink();
        link.PeerSaidHello(new[] { Relay.CanLoose });
        return link;
    }

    [Fact]
    public void NothingGoesLooseBeforeHello()
    {
        var link = new LooseLink();
        var packet = link.Outgoing(7, Frame(false, 1), out bool loose);
        Assert.False(loose);
        Assert.Equal(Relay.Data, packet[0]);
    }

    [Fact]
    public void OnlySmallUnreliableWholeFramesGoLoose()
    {
        var link = Greeted();
        link.Outgoing(7, Frame(false, 1), out bool loose);
        Assert.True(loose);
        link.Outgoing(7, Frame(true, 1), out loose);
        Assert.False(loose);
        link.Outgoing(7, Frame(false, 1, Relay.MaxLooseFrame + 1), out loose);
        Assert.False(loose);
        link.Outgoing(7, new byte[] { 0xF0, 0, 0, 0, 1 }, out loose); // a ping
        Assert.False(loose);
        var two = Frame(false, 1).Concat(Frame(false, 2)).ToArray(); // not one whole frame
        link.Outgoing(7, two, out loose);
        Assert.False(loose);
    }

    [Fact]
    public void OlderLoosePacketsAreDropped()
    {
        var sender = Greeted();
        var receiver = new LooseLink();
        var first = Payload(sender.Outgoing(7, Frame(false, 1), out _));
        var second = Payload(sender.Outgoing(7, Frame(false, 2), out _));
        Assert.Equal(2, Assert.Single(receiver.IncomingLoose(second))[9]);
        Assert.Empty(receiver.IncomingLoose(first));
        Assert.Empty(receiver.IncomingLoose(second)); // a repeat
    }

    [Fact]
    public void ALoosePacketWaitsForTheDataSentBeforeIt()
    {
        var sender = Greeted();
        var receiver = new LooseLink();
        var data = Payload(sender.Outgoing(7, Frame(true, 1), out _));
        var loose = Payload(sender.Outgoing(7, Frame(false, 2), out _));
        Assert.Empty(receiver.IncomingLoose(loose)); // arrived first: held
        var ready = receiver.IncomingData(data);
        Assert.Equal(new byte[] { 1, 2 }, ready.Select(f => f[9]).ToArray());
    }

    [Fact]
    public void ANewerReadyPacketGoesAheadOfAnOlderWaitingOne()
    {
        var sender = Greeted();
        var receiver = new LooseLink();
        var early = Payload(sender.Outgoing(7, Frame(false, 1), out _));
        var data = Payload(sender.Outgoing(7, Frame(true, 2), out _));
        var late = Payload(sender.Outgoing(7, Frame(false, 3), out _));
        Assert.Empty(receiver.IncomingLoose(late));                           // waits for the data
        Assert.Equal(1, Assert.Single(receiver.IncomingLoose(early))[9]);     // needs none: taken
        Assert.Equal(new byte[] { 2, 3 }, receiver.IncomingData(data).Select(f => f[9]).ToArray());
    }

    [Fact]
    public void AHostFromBeforeLooseNeverGetsOne()
    {
        // An older host ignores hello and never answers it: the client's link stays on data.
        var sent = new List<byte[]>();
        var client = new RelayClient((to, packet, loose) => { Assert.False(loose); sent.Add(packet); });
        var link = client.Connect(1, _ => { }, () => { });
        link.Send(Frame(false, 1));
        Assert.Equal(new[] { Relay.Open, Relay.Hello, Relay.Data }, sent.Select(p => p[0]).ToArray());
    }
}
