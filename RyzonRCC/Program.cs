using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using RyzonRCC.Protocol;
using RyzonRCC.Transport;
using RyzonRCC.World;

namespace RyzonRCC;

public static class Program
{
    sealed record ClientSession(RakNetPeer Peer, Replicator Replicator);

    public static async Task<int> Main(string[] args)
    {
        if (args.Contains("--genkeys"))
        {
            EnsureServerKeys();
            Console.WriteLine($"server keys in {KeysDir}");
            return 0;
        }
        var options = Options.Parse(args);
        Log.Open(options.LogDir, options.GamePort);
        Log.Info($"RyzonRCCService: place {options.PlaceId} ({options.PlaceFile ?? "no file"}), game port {options.GamePort}");
        Protocol.R15Rig.PlaceId = options.PlaceId;
        World.ServerLuau.Badges.GamePort = options.GamePort;
        Protocol.Voice.Start(options.Api);
        if (Protocol.R15Rig.EnabledHere) _ = Protocol.R15Rig.Template;   // load (and log) it now rather than on the first join

        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };

        var (serverSk, serverPk) = LoadServerKeys();
        var schema = new NetSchema();
        var world = PlaceLoader.Load(options.PlaceFile);
        var chat = new ChatManager(schema, world);
        var physics = new PhysicsWorld(world);
        var runtime = World.ServerLuau.ScriptRuntime.TryStart(world, schema, physics, options.PlaceId);
        Log.Info($"Schema ready: packet 0x97 = {schema.Packet97.Length}B");

        // The website asks for a clean stop by setting this event; it only kills the process if that takes too long.
        if (OperatingSystem.IsWindows())
        {
            var stopRequest = new EventWaitHandle(false, EventResetMode.ManualReset, $"RyzonRCC-stop-{Environment.ProcessId}");
            new Thread(() =>
            {
                stopRequest.WaitOne();
                Log.Info("stop requested: letting the game scripts save");
                runtime?.Close();
                Thread.Sleep(5000);
                Log.Info("stopped");
                Environment.Exit(0);
            }) { IsBackground = true, Name = "StopRequest" }.Start();
        }

        var website = new Website(options);
RyzonRCC.Protocol.Appearance.Api = options.Api;
        // On a host with several addresses, replies must leave from the one players connect to: Windows may otherwise
        // pick another, and many home routers drop a reply from an address they did not send to.
        var bind = IPAddress.TryParse(Environment.GetEnvironmentVariable("RYZON_BIND_ADDRESS"), out var configured) ? configured : IPAddress.Any;
        using var udp = new UdpClient(new IPEndPoint(bind, options.GamePort));
        Log.Info($"game socket on {bind}:{options.GamePort}");
        udp.Client.IOControl(-1744830452 /* SIO_UDP_CONNRESET */, [0], null);
        udp.Client.SendBufferSize = 4 * 1024 * 1024;
        udp.Client.ReceiveBufferSize = 4 * 1024 * 1024;

        var sessions = new ConcurrentDictionary<IPEndPoint, ClientSession>();

        _ = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                var activeUsers = sessions.Values
                    .Where(s => !s.Peer.Disconnected && s.Replicator.UserId.HasValue)
                    .Select(s => s.Replicator.UserId!.Value)
                    .Distinct()
                    .ToArray();
                await website.HeartbeatAsync(activeUsers);
                try { await Task.Delay(TimeSpan.FromSeconds(15), stop.Token); } catch (OperationCanceledException) { }
            }
        });

        // Retransmit timer for unacked reliable datagrams
        _ = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                foreach (var kv in sessions)
                {
                    if (kv.Value.Peer.Disconnected)
                    {
                        if (sessions.TryRemove(kv.Key, out var gone))
                        {
                            gone.Replicator.OnDisconnected();
                            gone.Peer.Dispose();
                        }
                        continue;
                    }
                    try { await kv.Value.Peer.TickRetransmitAsync(); }
                    catch (Exception ex) { Log.Warn($"retransmit tick error: {ex.Message}"); }
                }
                try { await Task.Delay(50, stop.Token); } catch (OperationCanceledException) { }
            }
        });

        // Server-side physics step + replication broadcast loop (30 Hz)
        _ = Task.Run(async () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            double lastTime = 0;
            while (!stop.IsCancellationRequested)
            {
                double now = sw.Elapsed.TotalSeconds;
                float dt = (float)Math.Clamp(now - lastTime, 0.001, 0.05);
                lastTime = now;

                try
                {
                    var ownerChanges = physics.Step(dt);
                    foreach (var s in sessions.Values)
                    {
                        if (s.Peer.Disconnected || !s.Replicator.PhysicsReady) continue;
                        if (ownerChanges.Count > 0)
                        {
                            foreach (var oc in ownerChanges)
                                await s.Replicator.SendOwnershipChangeAsync(oc);
                        }
                        await s.Replicator.SendPhysicsTickAsync();
                    }
                    physics.ClearDirtyFlags();
                }
                catch (Exception ex)
                {
                    Log.Warn($"physics tick error: {ex.Message}");
                }
                try { await Task.Delay(33, stop.Token); } catch (OperationCanceledException) { }
            }
        });

        if (Relay.Configured() is { } upstream)
        {
            await new Relay(udp, upstream, options.LogDir).RunAsync(stop.Token);
            return 0;
        }

        var guid = (ulong)Random.Shared.NextInt64();
        int nextPeerId = 4;

        while (!stop.IsCancellationRequested)
        {
            UdpReceiveResult got;
            try { got = await udp.ReceiveAsync(stop.Token); }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { continue; }

            var b = got.Buffer;
            var ep = got.RemoteEndPoint;

            if (Offline.HasMagic(b))
            {
                if (b[0] == Offline.OpenRequest1)
                {
                    Log.Info($"[{ep}] <- RbxOpenRequest1 len={b.Length}");
                    await udp.SendAsync(Offline.Reply1(guid, b.Length), ep);
                    continue;
                }
                if (b[0] == Offline.OpenRequest2)
                {
                    Log.Info($"[{ep}] <- RbxOpenRequest2 len={b.Length}");
                    var hs = Offline.HandleRequest2(b, ep, guid, serverSk, serverPk);
                    if (hs is not null)
                    {
                        if (sessions.TryRemove(ep, out var old))
                        {
                            old.Replicator.OnDisconnected();
                            old.Peer.Dispose();
                        }
                        byte peerId = (byte)Math.Clamp(Interlocked.Increment(ref nextPeerId), 4, 250);
                        var peer = new RakNetPeer(ep, hs.ClientGuid, hs.Mtu, hs.Crypto, data => udp.SendAsync(data, ep).AsTask());
                        Func<byte[], Task> broadcast = async pkt =>
                        {
                            foreach (var s in sessions.Values)
                            {
                                if (!s.Peer.Disconnected)
                                    await s.Peer.SendReliableOrderedAsync(pkt, channel: 0);
                            }
                        };
                        var rep = new Replicator(peer, schema, world, peerId, broadcast, chat, physics, runtime);
                        sessions[ep] = new ClientSession(peer, rep);
                        Log.Info($"[{ep}] -> RbxOpenReply2 len={hs.Reply2Packet.Length} guid={hs.ClientGuid:x16} mtu={hs.Mtu} enc={hs.EncryptionMode} peerId={peerId}");
                        await udp.SendAsync(hs.Reply2Packet, ep);
                    }
                    continue;
                }
            }

            if (sessions.TryGetValue(ep, out var session))
            {
                await session.Peer.OnEncryptedDatagramAsync(b, session.Replicator.OnAppMessageAsync);
            }
        }
        return 0;
    }

    static string KeysDir => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "keys"));

    /// <summary>Creates keys\server.key / server.pub (X25519, base64) when they do not exist yet, e.g. in a fresh clone.</summary>
    static void EnsureServerKeys()
    {
        var dir = KeysDir;
        var skPath = Path.Combine(dir, "server.key");
        var pkPath = Path.Combine(dir, "server.pub");
        if (File.Exists(skPath) && File.Exists(pkPath)) return;
        Directory.CreateDirectory(dir);
        var sk = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        sk[0] &= 248; sk[31] &= 127; sk[31] |= 64;
        var pk = Crypto.X25519Public(sk);
        File.WriteAllText(skPath, Convert.ToBase64String(sk));
        File.WriteAllText(pkPath, Convert.ToBase64String(pk));
    }

    static (byte[]? Sk, byte[]? Pk) LoadServerKeys()
    {
        EnsureServerKeys();
        var dir = KeysDir;
        var skPath = Path.Combine(dir, "server.key");
        var pkPath = Path.Combine(dir, "server.pub");
        if (!File.Exists(skPath) || !File.Exists(pkPath)) return (null, null);
        try
        {
            var sk = Convert.FromBase64String(File.ReadAllText(skPath).Trim());
            var pk = Convert.FromBase64String(File.ReadAllText(pkPath).Trim());
            return (sk, pk);
        }
        catch { return (null, null); }
    }
}
