using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LibreLancer;
using LibreLancer.Data.Schema.Save;
using LibreLancer.Net;
using LibreLancer.Net.Protocol;
using LibreLancer.Net.Protocol.RpcPackets;
using LibreLancer.Server;
using OpenLancer.Runtime.Play;

namespace OpenLancer.DataTests;

/// <summary>
/// A game server without a window, with one local player on a <see cref="LocalPacketClient"/>. It builds what
/// <c>EmbeddedServer</c> builds. <c>EmbeddedServer</c> takes a <c>GameResourceManager</c>, which needs a window, so this
/// helper takes the convex shapes from the resource manager of the data. The saves and the scripts folder of the player
/// are in a temporary folder.
/// </summary>
/// <remarks>
/// No client reads the packet queue, so each packet of the server stays in it. A test waits for a packet by the name of
/// its generated class. A later rename of the class makes the wait time out, so the test fails and does not pass by
/// mistake. The helper answers each spawn packet with the report of a loaded system, as the client does after its load.
/// The server holds the launch events and the mission clock until that report (fork commit OL-0103). A test can hold
/// the reports with <see cref="HoldReports"/>.
/// </remarks>
internal sealed class HeadlessServer : IDisposable
{
    /// <summary>The spawn action of the server sends this packet first, then it spawns the ship.</summary>
    public const string SpawnPacket = "IClientPlayer_SpawnPlayerPacket";

    /// <summary>The server sends this packet when the player enters a base.</summary>
    public const string BaseEnterPacket = "IClientPlayer_BaseEnterPacket";

    /// <summary>The limit of a wait for one world action.</summary>
    public static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);

    private readonly string folder;
    private readonly CancellationTokenSource answering = new();
    private readonly Task answers;
    private volatile bool holdingReports;
    private bool started;
    private bool stopped;

    public HeadlessServer(GameDataManager data)
    {
        folder = Path.Combine(Path.GetTempPath(), "openlancer-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        Server = new GameServer(data, data.Resources.ConvexCollection)
        {
            ScriptsFolder = Path.Combine(folder, "scripts"),
            ThreadCount = 1,
            UseDatabase = false,
        };
        Player = new Player(Client, Server, Guid.Empty, default) { SaveFolder = folder };
        Server.LocalPlayer = Player;
        Server.ConnectedPlayers.Add(Player);
        answers = Task.Run(() => AnswerSpawns(answering.Token));
    }

    public GameServer Server { get; }

    public LocalPacketClient Client { get; } = new();

    public Player Player { get; }

    /// <summary>Starts the server thread and queues the save, in the order of <c>EmbeddedServer.StartFromSave</c>.</summary>
    public void Start(SaveGame save)
    {
        Server.Start();
        started = true;
        Server.LoadSaveGame(save);
    }

    /// <summary>Starts the server with the autosave of a reload, as the play host does:
    /// <see cref="PlayReload.Resume"/>.</summary>
    public void Resume(PlayPlace place)
    {
        PlayReload.Resume(Server, place);
        started = true;
    }

    /// <summary>Saves the player, stops the server and gives the place, as the play host does:
    /// <see cref="PlayReload.Leave"/>. With fork commit OL-0021, the stop frees the worlds.</summary>
    public PlayPlace Leave()
    {
        var place = PlayReload.Leave(Server);
        stopped = true;
        return place;
    }

    /// <summary>Waits until the client has a packet whose class has the name <paramref name="typeName"/>.</summary>
    /// <exception cref="TimeoutException">No such packet came in <paramref name="limit"/>.</exception>
    public void WaitForPacket(string typeName, TimeSpan limit)
    {
        var clock = Stopwatch.StartNew();
        while (!Client.Packets.Any(p => p.GetType().Name == typeName))
        {
            if (clock.Elapsed > limit)
            {
                var names = Client.Packets.Select(p => p.GetType().Name).Distinct();
                throw new TimeoutException(
                    $"No packet {typeName} in {limit.TotalSeconds} s. The client has: {string.Join(", ", names)}.");
            }
            Thread.Sleep(10);
        }
    }

    /// <summary>
    /// Runs <paramref name="read"/> in the world of the player, on the thread of that world, and gives its result. The
    /// world runs its actions one at a time and in order. So an action that a test queues after the spawn packet runs
    /// after the spawn action. An exception of <paramref name="read"/> goes to the test. It must not escape on the
    /// thread of the world, because that thread has no catch and the process would end.
    /// </summary>
    /// <exception cref="TimeoutException">The world did not run the action in <see cref="WaitLimit"/>.</exception>
    public T OnWorld<T>(Func<ServerWorld, T> read)
    {
        var world = Player.Space?.World ?? throw new InvalidOperationException("The player is not in space.");
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        world.EnqueueAction(() =>
        {
            try
            {
                result.SetResult(read(world));
            }
            catch (Exception e)
            {
                result.SetException(e);
            }
        });
        return result.Task.WaitAsync(WaitLimit).GetAwaiter().GetResult();
    }

    /// <summary>The player launches from the base, as the client asks the server.</summary>
    public void Launch() => Remote().Launch();

    /// <summary>The player accepts an offer of the job board, as the client asks the server.</summary>
    public void AcceptMissionOffer(int id) => Remote().AcceptMissionOffer(id);

    /// <summary>The offers of the job board in the last base entry packet. The packet class has no public type, so the
    /// helper reads its field by name. A later rename of the field makes the read fail.</summary>
    /// <exception cref="InvalidOperationException">The client has no base entry packet.</exception>
    public IReadOnlyList<NetMissionOffer> BaseEnterOffers()
    {
        var packet = Client.Packets.LastOrDefault(p => p.GetType().Name == BaseEnterPacket) ??
                     throw new InvalidOperationException("The client has no base entry packet.");
        var field = packet.GetType().GetField("missionOffers") ??
                    throw new InvalidOperationException($"{BaseEnterPacket} has no field missionOffers.");
        return (NetMissionOffer[])field.GetValue(packet)!;
    }

    /// <summary>Holds the report of each spawn packet until <see cref="ReleaseReports"/>, as a client that loads the
    /// system for a long time does. Call it before <see cref="Start"/>.</summary>
    public void HoldReports() => holdingReports = true;

    /// <summary>Sends the held reports, and later reports at once.</summary>
    public void ReleaseReports() => holdingReports = false;

    /// <summary>
    /// Sends the report of a loaded system for each spawn packet, in the order of the packets. The client sends it from
    /// <c>CGameSession.WorldReady</c>. The packet goes to the server as a packet of the local client does.
    /// </summary>
    private async Task AnswerSpawns(CancellationToken token)
    {
        var client = Remote();
        var answered = 0;
        while (!token.IsCancellationRequested)
        {
            var spawns = Client.Packets.Count(p => p.GetType().Name == SpawnPacket);
            for (; answered < spawns && !holdingReports; answered++)
                client.SpaceLoaded();
            try
            {
                await Task.Delay(10, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>The calls of the client to the server. Each call sends a packet as the local client does.</summary>
    private RemoteServerPlayer Remote() => new(new LocalSender(Server), new NetResponseHandler());

    /// <summary>Gives each packet of the client to the server, as <c>EmbeddedServer</c> does.</summary>
    private sealed class LocalSender(GameServer server) : IPacketSender
    {
        public int MaxSequencedSize => int.MaxValue;

        public bool Connected => true;

        public void SendPacket(IPacket packet, PacketDeliveryMethod method) => server.OnLocalPacket(packet);
    }

    /// <summary>Stops the server once. With fork commit OL-0021, the stop frees the worlds.</summary>
    public void Stop()
    {
        if (!started || stopped)
            return;
        stopped = true;
        Server.Stop();
    }

    public void Dispose()
    {
        answering.Cancel();
        answers.Wait(WaitLimit);
        answering.Dispose();
        Stop();
        Directory.Delete(folder, true);
    }
}
