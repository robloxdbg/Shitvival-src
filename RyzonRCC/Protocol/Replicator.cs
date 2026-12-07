using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Numerics;
using System.Text;
using RyzonRCC.Transport;
using RyzonRCC.World;

namespace RyzonRCC.Protocol;

/// <summary>
/// Standalone Roblox 0.712 ServerReplicator for a single connected client peer.
/// Implements the full join sequence: 0x93 (flags) -> 0x90 (ticket) -> 0x97 (schema) ->
/// 0x81 (globals/services) -> 0x83 (Player + JoinDataItemV2 Roblox HQ + R6 Character) -> 0x84 (Marker 1).
/// </summary>
public sealed class Replicator
{
    readonly RakNetPeer _peer;
    readonly NetSchema _schema;
    readonly PlaceWorld _world;
    readonly byte _peerId;
    readonly Func<byte[], Task>? _broadcast;
    readonly ChatManager? _chat;
    readonly PhysicsWorld? _physics;
    readonly World.ServerLuau.ScriptRuntime? _runtime;
    Dictionary<uint, uint>? _cloneMapSink;
    List<WorldInstance>? _charRecord;
    byte[]? _charPacket;

    readonly ConcurrentDictionary<uint, uint> _canonicalToPeerId = new();
    readonly ConcurrentDictionary<uint, uint> _peerToCanonicalId = new();

    bool _flagsSent;
    bool _joined;
    bool _disconnected;
    bool _physicsReady;
    bool _physicsLogged;
    int _physicsCount;
    uint _nextDynamicId;
    uint _hrpId;
    // respawn state
    JoinInfo? _joinInfo;
    uint _playerId, _backpackId, _charId, _humId;
    readonly HashSet<uint> _toolsInCharacter = new();
    int _respawnPending; // 0/1, Interlocked
    uint _generalTextSourceId;
    uint _systemTextSourceId;

    public long? UserId { get; private set; }
    public string? UserName { get; private set; }
    public bool MarkerAcked { get; private set; }
    public byte PeerId => _peerId;
    public bool PhysicsReady => _physicsReady && !_disconnected;
    public bool IsDisconnected => _disconnected;

    // ---- how the other players see this one (see Roster) -------------------------------------------------------

    public void Observe(uint playerId, uint characterId) => _runtime?.Observed(_peerId, playerId, characterId);

    byte[] OtherPlayerPacket(JoinInfo info, uint playerId)
    {
        var w = new NetWriter(256);
        w.WriteU8(0x83);
        EmitNewInstance(w, playerId, _schema.Get("Player"), _world.ServiceIds["Players"], null, [
            ("AccountAgeReplicate", info.AccountAge),
            ("DisplayName", info.DisplayName),
            ("HasVerifiedBadge", PlayerFlags.Get(info.UserId)?.Verified ?? false),
            ("MembershipTypeReplicate", PlayerFlags.Get(info.UserId)?.MembershipType ?? 0),
            ("Neutral", true),
            ("UserId", info.UserId),
            ("userId", info.UserId),
            ("Name", info.UserName),
        ]);
        w.WriteU8(0x00);
        return w.ToArray();
    }

    byte[] SetCharacterPacket(uint playerId, uint charId)
    {
        var w = new NetWriter(32);
        w.WriteU8(0x83);
        w.WriteU8(0x03);
        w.WriteRef(playerId);
        w.WriteU16LE(_schema.Get("Player").PropByName["Character"].GlobalIndex);
        w.WriteU8(0);
        w.WriteRef(charId);
        w.WriteU8(0x00);
        return w.ToArray();
    }

    static byte[] DeletePacket(uint id)
    {
        var w = new NetWriter(16);
        w.WriteU8(0x83);
        w.WriteU8(0x01);
        w.WriteRef(id);
        w.WriteU8(0x00);
        return w.ToArray();
    }

    public Replicator(
        RakNetPeer peer, NetSchema schema, PlaceWorld world, byte peerId,
        Func<byte[], Task>? broadcast = null, ChatManager? chat = null, PhysicsWorld? physics = null,
        World.ServerLuau.ScriptRuntime? runtime = null)
    {
        _peer = peer;
        _schema = schema;
        _world = world;
        _peerId = peerId;
        _broadcast = broadcast;
        _chat = chat;
        _physics = physics;
        _runtime = runtime;
        _nextDynamicId = 0x400000u + (uint)peerId * 0x10000u;
    }

    public void OnDisconnected()
    {
        if (_disconnected) return;
        _disconnected = true;
        if (Interlocked.Exchange(ref _voiceConnection, null) is { } vc) Voice.Server?.Leave(vc);
        _physicsReady = false;
        _physics?.UnregisterPeer(_peerId);
        _ = Roster.LeaveAsync(this, DeletePacket);
        _runtime?.PlayerLeft(_peerId);
        if (_chat is not null)
            _ = _chat.UnregisterAsync(_peerId);
    }

    public uint MapCanonicalToPeerId(uint canonicalId) =>
        _canonicalToPeerId.TryGetValue(canonicalId, out uint peerId) ? peerId
        : canonicalId >= 0x20000000u ? canonicalId : 0u; // script-made instances use the same id on every peer

    /// <summary>Sends a ready-made packet on the reliable ordered channel (used by the script runtime).</summary>
    public Task SendRawAsync(byte[] pkt) => _disconnected ? Task.CompletedTask : _peer.SendReliableOrderedAsync(pkt, channel: 0);

    public uint MapPeerToCanonicalId(uint peerPartId) =>
        _peerToCanonicalId.TryGetValue(peerPartId, out uint canonicalId) ? canonicalId : peerPartId;

    public async Task SendPhysicsTickAsync()
    {
        if (!PhysicsReady || _physics is null) return;
        var packets = _physics.BuildServerPacketsForPeer(_peerId, MapCanonicalToPeerId);
        for (int i = 0; i < packets.Count; i++)
            await _peer.SendUnreliableAsync(packets[i]);
    }

    public async Task SendOwnershipChangeAsync(PhysicsWorld.OwnershipChange change)
    {
        if (!PhysicsReady) return;
        uint peerPartId = MapCanonicalToPeerId(change.CanonicalPartId);
        if (peerPartId == 0) return;
        var pkt = PhysicsCodec.BuildNetworkOwnerPacket(_schema, change.ClassName, peerPartId, change.NewOwnerPeerId);
        if (pkt is not null)
            await _peer.SendReliableOrderedAsync(pkt, channel: 0);
    }

    uint AllocDynamicId() => _nextDynamicId++;

    public async Task OnAppMessageAsync(byte[] msg)
    {
        if (msg.Length == 0) return;
        byte id = msg[0];
        if (id != 0x1b && DebugFlags.On("RYZON_DUMP_PACKETS"))
            Log.Info($"[{_peer.EndPoint}] <- RAW {Convert.ToHexString(msg.AsSpan(0, Math.Min(msg.Length, 300)))}");

        switch (id)
        {
            case RakNetPeer.IdNewIncomingConnection:
            {
                if (!_flagsSent)
                {
                    _flagsSent = true;
                    await SendServerFlags93Async();
                }
                break;
            }
            case 0x90: // ID_SUBMIT_TICKET
            {
                if (_joined) return;
                var info = TicketDecrypt.ParsePacket90(msg);
                if (info is null)
                {
                    Log.Warn($"[{_peer.EndPoint}] Failed to decrypt/parse 0x90 ticket (len={msg.Length})");
                    return;
                }
                _joined = true;
                UserId = info.UserId;
                UserName = info.UserName;
                Log.Info($"[{_peer.EndPoint}] Ticket accepted: UserId={info.UserId} UserName={info.UserName} DisplayName={info.DisplayName}");
                _ = Task.Run(async () =>
                {
                    try { await SendFullJoinAsync(info); }
                    catch (Exception ex) { Log.Warn($"[{_peer.EndPoint}] SendFullJoinAsync error: {ex}"); }
                });
                break;
            }
            case 0x83: // ID_REPLIC_DATA from client
            {
                HandleClientReplicData(msg);
                break;
            }
            case 0x1b: // ID_TIMESTAMP + Physics (0x85)
            {
                if (!_joined) return;
                if (!_physicsLogged)
                {
                    _physicsLogged = true;
                    Log.Info($"[{_peer.EndPoint}] *** CLIENT LIVE PHYSICS ACTIVE (0x1b len={msg.Length}) ***");
                }
                if (_physics is not null)
                {
                    var (accepted, fell, died) = _physics.ApplyClientPhysicsPacket(_peerId, msg, MapPeerToCanonicalId);
                    if (died && _humId != 0 && Volatile.Read(ref _respawnPending) == 0)
                    {
                        Log.Info($"[{_peer.EndPoint}] character died (humanoid state Dead)");
                        _runtime?.ClientSetProp(_peerId, ((byte)1, _humId), "Health_XML", 0f);
                        ScheduleRespawn();
                    }
                    if (fell && _hrpId != 0 && _humId != 0 && Volatile.Read(ref _respawnPending) == 0)
                    {
                        // as on Roblox: below FallenPartsDestroyHeight the character dies and respawns after RespawnTime
                        // (moving it back is ignored: the client owns its character's physics)
                        Log.Info($"[{_peer.EndPoint}] character fell below FallenPartsDestroyHeight -> dies");
                        await SendHumanoidHealthAsync(0f);
                        _runtime?.ClientSetProp(_peerId, ((byte)1, _humId), "Health_XML", 0f);
                        ScheduleRespawn();
                    }
                    if (DebugFlags.On("RYZON_DEBUG_PHYSICS"))
                    {
                        _physicsCount++;
                        if (_physicsCount <= 3 || _physicsCount % 30 == 0)
                        {
                            var cpos = _physics.GetPeerCharacterPosition(_peerId);
                            Log.Info($"[{_peer.EndPoint}] PHYS #{_physicsCount} len={msg.Length} accepted={accepted} pos={cpos}");
                        }
                    }
                }
                break;
            }
            case 0x86: // ID_PHYSICS_TOUCHES
            {
                if (!_joined) return;
                _physics?.ApplyClientTouchesPacket(_peerId, msg, MapPeerToCanonicalId);
                break;
            }
            case 0x85:
            case 0x8a:
            case 0x8f:
            case 0x92:
            case 0xa2:
            case 0xa3:
            case 0xa4:
            case 0xa7:
                // not handled; the first of each kind is logged, since a client that gives up on a join may report why
                if (_seenIgnored.Add(id))
                    Log.Info($"[{_peer.EndPoint}] <- 0x{id:x2} ({msg.Length}B) {Convert.ToHexString(msg.AsSpan(1, Math.Min(msg.Length - 1, 96)))} \"{new string(msg.Skip(1).Take(96).Select(b => b is >= 32 and < 127 ? (char)b : (char)46).ToArray())}\"");
                break;
            case RakNetPeer.IdDisconnectionNotification:
            {
                Log.Info($"[{_peer.EndPoint}] Player {UserName ?? "?"} disconnected");
                OnDisconnected();
                break;
            }
            default:
            {
                Log.Info($"[{_peer.EndPoint}] <- unhandled app id=0x{id:x2} len={msg.Length}");
                break;
            }
        }
    }

    void HandleClientReplicData(byte[] msg)
    {
        if (msg.Length < 2) return;
        var r = new NetReader(msg, 1);
        try
        {
            while (r.Remaining > 0)
            {
                byte sub = r.ReadU8();
                if (sub == 0x00) break;

                if (sub == 0x01 && r.Remaining >= 1)
                {
                    var del = r.ReadRef(); // DeleteInstance from client
                    _runtime?.ClientDelete(_peerId, del);
                }
                else if (sub == 0x02 && r.Remaining >= 3)
                {
                    // NewInstance from client (e.g. the RightGrip weld it makes when equipping a tool)
                    var newRef = r.ReadRef();
                    ushort classId = r.ReadU16LE();
                    if (!_schema.TryGetById(classId, out var ncls))
                    {
                        Log.Warn($"[{_peer.EndPoint}] <- 0x83 NewInstance unknown classId={classId}");
                        break;
                    }
                    var props = new Dictionary<string, object?>(StringComparer.Ordinal);
                    for (int section = 0; section < 2; section++)
                    {
                        while (true)
                        {
                            byte li = r.ReadU8();
                            if (li == 0xFF) break;
                            var np = ncls.Props[li];
                            props[np.Name] = r.ReadTypedValue(np.Type);
                        }
                    }
                    var newParent = r.ReadRef();
                    _runtime?.ClientNewInstance(_peerId, newRef, ncls.Name, props, newParent);
                }
                else if (sub == 0x03 && r.Remaining >= 3)
                {
                    var target = r.ReadRef();
                    ushort propId = r.ReadU16LE();
                    _ = r.ReadU8(); // flag byte that precedes every 0x03 value
                    if (propId == _schema.ParentPropId)
                    {
                        var parentRef = r.ReadRef();
                        if (target.Item1 == 1)
                        {
                            if (parentRef.Item1 == 1 && parentRef.Item2 == _charId) _toolsInCharacter.Add(target.Item2);
                            else _toolsInCharacter.Remove(target.Item2);
                        }
                        _runtime?.ClientSetParent(_peerId, target, parentRef);
                        continue;
                    }
                    if (!_schema.TryGetProp(propId, out var sp))
                    {
                        Log.Warn($"[{_peer.EndPoint}] <- 0x83 Property unknown propId={propId} raw={Convert.ToHexString(msg)}");
                        break;
                    }
                    var pv = r.ReadTypedValue(sp.Type);
                    if (target.Item1 == 1 && target.Item2 == _humId && _humId != 0 && IsDeathUpdate(sp.Name, pv))
                    {
                        Log.Info($"[{_peer.EndPoint}] character died ({sp.Name}={pv})");
                        ScheduleRespawn();
                    }
                    _runtime?.ClientSetProp(_peerId, target, sp.Name, pv);
                }
                else if (sub == 0x04 && r.Remaining >= 4)
                {
                    uint markerId = r.ReadU32LE();
                    MarkerAcked = true;
                    Log.Info($"[{_peer.EndPoint}] *** CLIENT READ MARKER id={markerId} (Join complete!) ***");
                }
                else if (sub == 0x10 && r.Remaining >= 4)
                {
                    _ = r.ReadU32LE(); // Tag
                }
                else if (sub == 0x05 && r.Remaining >= 34)
                {
                    var pingData = r.ReadBytes(34);
                    // four more bytes often follow (0x03, the ping's own counter, 0): read as the next item they looked
                    // like a property update, and whatever came after the ping in this packet was thrown away
                    if (r.Remaining >= 4 && msg[r.Pos] != 0 && msg[r.Pos + 1] == pingData[2] && msg[r.Pos + 2] == pingData[3] && msg[r.Pos + 3] == 0)
                        _ = r.ReadBytes(4);
                    // Exact 49-byte 0x83 sub=0x06 PingBack matching 0.712 wire format
                    uint nowMs = (uint)Environment.TickCount64;
                    var w = new NetWriter(49);
                    w.WriteU8(0x83);
                    w.WriteU8(0x06);
                    w.WriteU8(0x01);
                    w.WriteBytes(pingData.Slice(1, 8));  // client timestamp 1 (u64)
                    w.WriteBytes(pingData.Slice(9, 4));  // client timestamp 2 (u32)
                    w.WriteU32LE(nowMs);
                    w.WriteU32LE(nowMs);
                    w.WriteU32LE(nowMs);
                    w.WriteU32LE(1);
                    w.WriteU32LE(0);
                    w.WriteU32LE(0);
                    w.WriteU64LE(0);
                    w.WriteU8(pingData[33]); // echo trailing ping flag
                    w.WriteU8(0x00);         // end of 0x83 packet
                    _ = _peer.SendReliableOrderedAsync(w.ToArray(), channel: 0);
                }
                else if (sub == 0x07 && r.Remaining >= 3)
                {
                    var (_, instId) = r.ReadRef();
                    ushort eventId = r.ReadU16LE();
                    if (!_schema.TryGetEvent(eventId, out var ev))
                    {
                        Log.Warn($"[{_peer.EndPoint}] <- 0x83 EventInvocation unknown eventId={eventId} inst=0x{instId:x}");
                        break;
                    }

                    var argVals = new object?[ev.Args.Count];
                    bool voiceEvent = ev.ClassName == "VoiceChatService";
                    for (int i = 0; i < ev.Args.Count; i++)
                        argVals[i] = voiceEvent && ev.Args[i].Type == PropType.String ? r.ReadStringLatin1() : r.ReadTypedValue(ev.Args[i].Type);

                    HandleClientEvent(instId, ev, argVals);
                }
                else
                {
                    // Unknown or unhandled sub-item; stop parsing this 0x83 packet
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[{_peer.EndPoint}] HandleClientReplicData parse error at pos={r.Pos}/{msg.Length}: {ex.Message} raw={Convert.ToHexString(msg)}");
        }
    }

    void HandleClientEvent(uint instId, SchemaEvent ev, object?[] args)
    {
        if (ev.ClassName == "VoiceChatService")
        {
            // Only from a player the website said may use voice, on the real service, with the declared shape.
            if (_voiceConnection is { } vc && Voice.Server is { } vb && _world.ServiceIds.TryGetValue("VoiceChatService", out var vsvc) && instId == vsvc
                && Voice.ByName.TryGetValue(ev.Name, out var vdef) && vdef.ClientToServer && Voice.ToJson(vdef, args) is { } vargs)
                vb.ClientEvent(vc, ev.Name, vargs);
            return;
        }
        if (ev.ClassName == "Animator" && ev.Name == "OnCombinedUpdate")
        {
            // only the Animator of this player's own character; everyone else has the same id for it (see Roster)
            if (_charRecord?.Any(i => i.Id == instId && i.ClassName == "Animator") != true) return;
            var typed = new (byte Type, object Val)[args.Length];
            for (int i = 0; i < args.Length; i++) typed[i] = (ev.Args[i].Type, args[i]!);
            _ = Roster.RelayAsync(this, BuildEventInvocationPacket(instId, ev.GlobalIndex, typed));
            return;
        }
        if (ev.ClassName == "ClickDetector" && ev.Name == "MouseActionReplicated")
        {
            _runtime?.ClientDetectorAction(_peerId, ((byte)1, instId), args.Length > 1 && args[1] is int action ? action switch
            {
                0 => "MouseClick", 1 => "MouseHoverEnter", 2 => "MouseHoverLeave", 3 => "RightMouseClick", _ => null
            } : null);
            return;
        }
        if (ev.ClassName == "Humanoid" && ev.Name is "ServerBreakJoints" or "ServerResetCharacter" or "ServerEquipTool")
        {
            if (instId != _humId || _humId == 0) return;   // only this player's own humanoid
            var tool = args.Length > 0 && args[0] is ValueTuple<byte, uint> tref ? tref : default;
            if (ev.Name != "ServerEquipTool")
            {
                Log.Info($"[{_peer.EndPoint}] character reset ({ev.Name})");
                ScheduleRespawn();
            }
            _runtime?.ClientHumanoid(_peerId, ((byte)1, instId), ev.Name, tool);
            return;
        }
        if (ev.ClassName == "Seat" && ev.Name is "RemoteCreateSeatWeld" or "RemoteDestroySeatWeld")
        {
            var humanoid = args.Length > 0 && args[0] is ValueTuple<byte, uint> href ? href : default;
            _runtime?.ClientSeat(_peerId, ((byte)1, instId), ev.Name == "RemoteCreateSeatWeld", humanoid);
            return;
        }
        if (ev.ClassName == "ProximityPrompt" && ev.Name.EndsWith("ActionReplicated", StringComparison.Ordinal))
        {
            _runtime?.ClientDetectorAction(_peerId, ((byte)1, instId), ev.Name switch
            {
                "TriggeredActionReplicated" => "Triggered", "TriggerEndedActionReplicated" => "TriggerEnded",
                "ButtonHoldBeganActionReplicated" => "PromptButtonHoldBegan", "ButtonHoldEndedActionReplicated" => "PromptButtonHoldEnded", _ => null
            });
            return;
        }
        if (ev.ClassName == "RemoteFunction" && ev.Name == "RemoteOnInvokeServer" && args.Length >= 3)
        {
            int invocationId = args[0] is int id ? id : 0;
            string rfName = _world.RemoteFunctionsById.GetValueOrDefault(instId, $"0x{instId:x}");
            if (_runtime is not null && rfName is not ("GetServerType" or "GetServerChannel" or "GetServerVersion"))
            {
                var tuple = args[^1] as object?[] ?? Array.Empty<object?>();
                _runtime.ClientRemoteInvoke(_peerId, ((byte)1, instId), invocationId, tuple);
                return;
            }
            (byte, object)[] replyTuple = rfName switch
            {
                "GetServerType" => [(PropType.String, "StandardServer")],
                "GetServerChannel" => [(PropType.String, "production")],
                "GetServerVersion" => [(PropType.String, "0.712.0.7120919")],
                _ => []
            };
            Log.Info($"[{_peer.EndPoint}] <- RemoteFunction.InvokeServer '{rfName}' (inv={invocationId}) -> reply ({replyTuple.Length} args)");
            SendEventInvocation(instId, _schema.Get("RemoteFunction").GlobalEventIdx("RemoteOnInvokeSuccess"),
                (PropType.Int, invocationId),
                (PropType.Tuple, replyTuple));
            return;
        }

        if (ev.ClassName == "Chat" && ev.Name == "ReconcileCommunicationAccessSignal")
        {
            if (_world.ServiceIds.TryGetValue("Chat", out uint chatRef) && _schema.TryGet("Chat", out var chatCls))
            {
                Log.Info($"[{_peer.EndPoint}] <- Chat.ReconcileCommunicationAccessSignal -> replying AllUsers");
                SendEventInvocation(chatRef, chatCls.GlobalEventIdx("ReconcileCommunicationAccessCompleted"),
                    (PropType.String, "AllUsers"));
            }
            return;
        }

        if (ev.ClassName == "TextChatService" &&
            (ev.Name == "ClientToServerMessageReplicateSignalV2" || ev.Name == "ClientToServerMessageReplicateSignalV3") &&
            args.Length >= 5)
        {
            if (_chat is not null)
            {
                _chat.HandleClientChatMessage(_peerId, _peer.EndPoint.ToString(), args);
                return;
            }

            // Fallback when ChatManager is not wired: use verified 0.712 arg order
            string text = ChatFilter.Apply(args[0] as string ?? "");
            string metadata = args[1] as string ?? "";
            string messageId = args[2] as string ?? "";
            uint textSourceId = _generalTextSourceId != 0
                ? _generalTextSourceId
                : (args[3] is ValueTuple<byte, uint> ts ? ts.Item2 : 0u);
            uint channelId = _world.RbxGeneralChannelId != 0
                ? _world.RbxGeneralChannelId
                : (args[4] is ValueTuple<byte, uint> ch ? ch.Item2 : 0u);
            long unixTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Log.Info($"[{_peer.EndPoint}] [CHAT] {UserName ?? "?"}: {text} (msgId={messageId}, ch=0x{channelId:x}, src=0x{textSourceId:x})");

            var pkt = BuildEventInvocationPacket(
                _world.ServiceIds["TextChatService"],
                _schema.Get("TextChatService").GlobalEventIdx("ServerToClientMessageReplicateSignal"),
                (PropType.String, text),
                (PropType.String, ""),        // prefixText
                (PropType.String, metadata),
                (PropType.String, messageId),
                (PropType.Ref, textSourceId), // textSource
                (PropType.Ref, channelId),    // textChannel
                (PropType.DateTime, unixTs * 1000),
                (PropType.Enum, ChatManager.StatusSuccess));

            if (_broadcast is not null)
                _ = _broadcast(pkt);
            else
                _ = _peer.SendReliableOrderedAsync(pkt, channel: 0);
            return;
        }

        if (ev.ClassName == "RemoteFunction" && ev.Name is "RemoteOnInvokeSuccess" or "RemoteOnInvokeError" && args.Length >= 2 && args[0] is int replyId)
        {
            bool ok = ev.Name == "RemoteOnInvokeSuccess";
            _runtime?.ClientInvokeReply(_peerId, replyId, ok, ok ? args[1] as object?[] ?? Array.Empty<object?>() : new object?[] { args[1] });
            return;
        }

        if (ev.ClassName is "RemoteEvent" or "UnreliableRemoteEvent")
        {
            string reName = _world.RemoteEventsById.GetValueOrDefault(instId, $"0x{instId:x}");
            if (DebugFlags.On("RYZON_LOG_REMOTES"))
                Log.Info($"[{_peer.EndPoint}] <- RemoteEvent '{reName}' ({ev.Name})");
            if (_runtime is not null)
            {
                var tuple = args.Length > 0 ? args[^1] as object?[] ?? Array.Empty<object?>() : Array.Empty<object?>();
                _runtime.ClientRemoteEvent(_peerId, ((byte)1, instId), tuple);
            }
        }
    }

    byte[] BuildEventInvocationPacket(uint instId, ushort globalEventId, params (byte Type, object Val)[] args)
    {
        var w = new NetWriter(128);
        w.WriteU8(0x83);
        w.WriteU8(0x07);
        w.WriteRef(instId);
        w.WriteU16LE(globalEventId);
        foreach (var (t, v) in args)
            WriteTypedValue(w, t, v);
        w.WriteU8(0x00);
        return w.ToArray();
    }

    void SendEventInvocation(uint instId, ushort globalEventId, params (byte Type, object Val)[] args)
    {
        var pkt = BuildEventInvocationPacket(instId, globalEventId, args);
        _ = _peer.SendReliableOrderedAsync(pkt, channel: 0);
    }

    async Task SendServerFlags93Async()
    {
        // Exact 0x93 format captured from Studio:
        // 93 00 <u16_le count> [u16_le klen, key, u16_le vlen, val]...
        (string K, string V)[] flags =
        [
            ("RCCChannelName", ""),
            ("StudioOpenWithStreaming", "false"),
            ("DebugAdaptivePVCompressor", "false"),
            ("IAS_InstancePointersHoldAcrossReplication3", "true"),
        ];
        var w = new NetWriter(256);
        w.WriteU8(0x93);
        w.WriteU8(0x00);
        w.WriteU16LE((ushort)flags.Length);
        foreach (var (k, v) in flags)
        {
            var kb = Encoding.UTF8.GetBytes(k);
            var vb = Encoding.UTF8.GetBytes(v);
            w.WriteU16LE((ushort)kb.Length); w.WriteBytes(kb);
            w.WriteU16LE((ushort)vb.Length); w.WriteBytes(vb);
        }
        Log.Info($"[{_peer.EndPoint}] -> 0x93 ServerFlags ({w.Length}B)");
        await _peer.SendReliableOrderedAsync(w.ToArray(), channel: 0);
    }

    async Task SendFullJoinAsync(JoinInfo info)
    {
        var flagsLookup = PlayerFlags.FetchAsync(info.UserId);   // overlaps the schema/globals sends
        // Voice eligibility, resolved while the join data is sent so the RCC switches VoiceChatService on in the
        // same packet as Tag(13). CoreVoiceManager's CrossExperienceVoiceDefaultChannel reads EnableDefaultVoice
        // during game.Loaded; sending the props afterwards leaves it off and the default channel never joins.
        var voiceEligibleTask = Voice.Server is { } voiceBridge && !_disconnected
            && _world.ServiceIds.ContainsKey("VoiceChatService")
            ? voiceBridge.EligibleAsync(info.UserId)
            : Task.FromResult(false);
        // 1. Send 0x97 NetworkSchemaDefinition v3
        Log.Info($"[{_peer.EndPoint}] -> 0x97 NetworkSchema ({_schema.Packet97.Length}B)");
        await _peer.SendReliableOrderedAsync(_schema.Packet97, channel: 0);

        // 2. Send 0x81 ID_SET_GLOBALS (flags + peerId + services)
        var pkt81 = BuildPacket81();
        Log.Info($"[{_peer.EndPoint}] -> 0x81 Globals ({pkt81.Length}B, peerId={_peerId})");
        await _peer.SendReliableOrderedAsync(pkt81, channel: 0);

        // 3. Send 0x84 Marker(1) before initial player + JoinData (matches Studio join flow)
        var marker = new NetWriter(8);
        marker.WriteU8(0x84);
        marker.WriteU32LE(1);
        Log.Info($"[{_peer.EndPoint}] -> 0x84 Marker(1)");
        await _peer.SendReliableOrderedAsync(marker.ToArray(), channel: 0);

        // 4. Send the initial Player containers + Tag(12) ReplicatedFirstFinished
        uint playerId = AllocDynamicId();
        uint playerGuiId = AllocDynamicId();
        uint playerScriptsId = AllocDynamicId();
        uint backpackId = AllocDynamicId();
        uint starterGearId = AllocDynamicId();
        var playerScriptInstances = CloneStarterScriptTree(
            playerScriptsId, "StarterPlayerScripts", _world.SystemInstances, _world.JoinDataInstances);
        bool hasStarterPack = _world.ServiceIds.TryGetValue("StarterPack", out uint starterPackId);
        var backpackCloneMap = new Dictionary<uint, uint>();
        _cloneMapSink = backpackCloneMap;
        List<WorldInstance> backpackItems = hasStarterPack
            ? CloneInstanceSubtrees(backpackId, [starterPackId], _world.ReplicatedInstances, _world.JoinDataInstances)
            : new List<WorldInstance>();
        _cloneMapSink = null;
        List<WorldInstance> starterGearItems = hasStarterPack
            ? CloneInstanceSubtrees(starterGearId, [starterPackId], _world.ReplicatedInstances, _world.JoinDataInstances)
            : new List<WorldInstance>();
        bool hasStarterGui = _world.ServiceIds.TryGetValue("StarterGui", out uint starterGuiId);
        List<WorldInstance> playerGuiItems = hasStarterGui
            ? CloneInstanceSubtrees(playerGuiId, [starterGuiId], _world.ReplicatedInstances, _world.JoinDataInstances)
            : new List<WorldInstance>();
        uint charId = AllocDynamicId();
        _joinInfo = info;
        _playerId = playerId;
        _backpackId = backpackId;
        var playerScriptTemplateIds = GetStarterScriptTemplateIds(
            _world.SystemInstances, _world.JoinDataInstances);
        HashSet<uint> starterPackTemplateIds = hasStarterPack
            ? GetSubtreeIds(
                _world.ReplicatedInstances.Concat(_world.JoinDataInstances)
                    .Where(instance => instance.ParentId == starterPackId)
                    .Select(instance => instance.Id),
                _world.ReplicatedInstances, _world.JoinDataInstances)
            : new HashSet<uint>();
        HashSet<uint> starterGuiTemplateIds = hasStarterGui
            ? GetSubtreeIds(
                _world.ReplicatedInstances.Concat(_world.JoinDataInstances)
                    .Where(instance => instance.ParentId == starterGuiId)
                    .Select(instance => instance.Id),
                _world.ReplicatedInstances, _world.JoinDataInstances)
            : new HashSet<uint>();
        var excludedTemplateIds = new HashSet<uint>(starterPackTemplateIds);
        excludedTemplateIds.UnionWith(starterGuiTemplateIds);
        var systemInstances = _world.SystemInstances
            .Where(instance => !playerScriptTemplateIds.Contains(instance.Id))
            .ToList();
        var placeScriptInstances = _world.JoinDataInstances
            .Where(instance => !playerScriptTemplateIds.Contains(instance.Id) &&
                !excludedTemplateIds.Contains(instance.Id))
            .ToList();
        if (await Task.WhenAny(flagsLookup, Task.Delay(1500)) != flagsLookup)
            Log.Warn($"[{_peer.EndPoint}] player flags lookup slow; joining without badges");
        // the name everyone sees (player list, chat, name tag, the others' copies) carries the Plus glyph
        info = info with { DisplayName = PlayerFlags.DecorateName(info.DisplayName, PlayerFlags.Get(info.UserId)) };
        _joinInfo = info;
        var pktPlayer = BuildInitialPlayerPacket(
            info, playerId, playerGuiId, playerScriptsId, charId,
            playerGuiItems.Count(instance => instance.ParentId == playerGuiId),
            playerScriptInstances.Count(instance => instance.ParentId == playerScriptsId));
        Log.Info($"[{_peer.EndPoint}] -> 0x83 Initial Player + Tag(12) ({pktPlayer.Length}B, playerRef=0x{playerId:x})");
        await _peer.SendReliableOrderedAsync(pktPlayer, channel: 0);

        HoldScripts(playerScriptInstances);
        HoldScripts(playerGuiItems);
        // 5. Send script sources and player-specific script trees, plus core remotes/configs, before Tag(13).
        await SendScriptSourcesJoinDataAsync();
        await SendInstancesJoinDataAsync(systemInstances, "system");
        // The place's LocalScript/ModuleScript trees arrive the same way, in flag=3 chunks, so their Source keys bind.
        // They go before the player scripts: those start as they arrive and index ReplicatedStorage's modules at once,
        // which in a large place were still on the way ("Library is not a valid member of ReplicatedStorage").
        await SendInstancesJoinDataAsync(placeScriptInstances, "place scripts");
        // The player's scripts and menus have to be complete when the game starts: sent afterwards, each script ran as
        // it arrived, before its own modules ("... is not a valid member of LocalScript"). What they index outside
        // themselves (sounds, shared folders) is in the chunks above.
        await SendInstancesJoinDataAsync(playerScriptInstances, "player scripts");
        await SendInstancesJoinDataAsync(playerGuiItems, "PlayerGui");
        bool joinDataWorld = DebugFlags.On("RYZON_JOINDATA_WORLD");
        if (joinDataWorld)
            await SendInstancesJoinDataAsync(
                _world.ReplicatedInstances.Where(instance => !excludedTemplateIds.Contains(instance.Id)).ToList(),
                "world");

        // 6. Send 0x83 Tag(13) GameLoaded + StarterGear + Backpack + TextSource + Lighting/Workspace/TextChatService props
        _generalTextSourceId = _world.RbxGeneralChannelId != 0 ? AllocDynamicId() : 0u;
        _systemTextSourceId = _world.RbxSystemChannelId != 0 ? AllocDynamicId() : 0u;
        bool voiceEligible = false;
        try { voiceEligible = await voiceEligibleTask.WaitAsync(TimeSpan.FromSeconds(2)); }
        catch (Exception e) { Log.Warn($"[{_peer.EndPoint}] voice eligibility lookup failed: {e.Message}"); }
        var pktLoaded = BuildPostJoinDataPacket(
            info, playerId, backpackId, starterGearId,
            backpackItems.Count(instance => instance.ParentId == backpackId),
            starterGearItems.Count(instance => instance.ParentId == starterGearId),
            voiceEligible);
        Log.Info($"[{_peer.EndPoint}] -> 0x83 Tag(13) GameLoaded + Containers ({pktLoaded.Length}B)");
        await _peer.SendReliableOrderedAsync(pktLoaded, channel: 0);

        if (_chat is not null)
        {
            await _chat.RegisterAsync(new ChatManager.Participant
            {
                PeerId = _peerId,
                UserId = info.UserId,
                UserName = info.UserName,
                DisplayName = info.DisplayName,
                PlayerId = playerId,
                GeneralTextSourceId = _generalTextSourceId,
                SystemTextSourceId = _systemTextSourceId,
                SendAsync = pkt => _peer.SendReliableOrderedAsync(pkt, channel: 0),
            });
        }

        // StarterPack & StarterGui are template services; each player receives private copies in Backpack, StarterGear, and PlayerGui.
        // Partition so any script (and descendants of scripts) go via JoinDataItemV2 flag=3/2 after their non-script ancestors exist.
        var playerOwnedCopies = backpackItems.Concat(starterGearItems).ToList();
        var scriptAndDescendantIds = GetSubtreeIds(
            playerOwnedCopies
                .Where(instance => instance.ClassName is "LocalScript" or "ModuleScript")
                .Select(instance => instance.Id),
            playerOwnedCopies);
        var playerOwnedScripts = playerOwnedCopies
            .Where(instance => scriptAndDescendantIds.Contains(instance.Id))
            .ToList();
        var playerOwnedInstances = playerOwnedCopies
            .Where(instance => !scriptAndDescendantIds.Contains(instance.Id))
            .ToList();
        await SendWorldAsNewInstancesAsync(
            excludedTemplateIds, playerOwnedInstances, !joinDataWorld);
        await SendInstancesJoinDataAsync(playerOwnedScripts, "StarterPack scripts");

        // 8. Send R6 Character in Workspace & assign Player.Character
        await SendR6CharacterAsync(info, charId);
        // Player.Character again now that the model exists: the client only hides the overhead name on (and binds the
        // camera to) its own character once this ref resolves, and the one in the first Player packet was still pending
        await _peer.SendReliableOrderedAsync(SetCharacterPacket(playerId, charId), channel: 0);
        Log.Info($"[{_peer.EndPoint}] -> 0x83 R6 Character spawned at {_world.SpawnPoint} (charRef=0x{charId:x})");
        var characterScriptInstances = CloneStarterScriptTree(
            charId, "StarterCharacterScripts", _world.SystemInstances, _world.JoinDataInstances);
        HoldScripts(characterScriptInstances);
        await SendInstancesJoinDataAsync(characterScriptInstances, "character scripts");
        try { await StartVoiceAsync(info, voiceEligible); }
        catch (Exception e) { Log.Warn($"[{_peer.EndPoint}] voice start failed: {e.Message}"); }

        if (_runtime is not null)
        {
            WorldInstance Container(uint id, string cls, uint parent, params (string, object)[] props)
            {
                var wi = new WorldInstance { Id = id, ClassName = cls, ParentId = parent };
                wi.Props["Name"] = cls;
                foreach (var (k, v) in props) wi.Props[k] = v;
                return wi;
            }
            var own = new List<WorldInstance>
            {
                Container(playerId, "Player", _world.ServiceIds["Players"], ("Name", info.UserName), ("UserId", info.UserId),
                    ("userId", info.UserId), ("DisplayName", info.DisplayName), ("Character", charId), ("Neutral", true),
                    ("AccountAgeReplicate", info.AccountAge),
                    ("HasVerifiedBadge", PlayerFlags.Get(info.UserId)?.Verified ?? false),
                    ("MembershipTypeReplicate", PlayerFlags.Get(info.UserId)?.MembershipType ?? 0)),
                Container(playerGuiId, "PlayerGui", playerId),
                Container(playerScriptsId, "PlayerScripts", playerId),
                Container(backpackId, "Backpack", playerId),
                Container(starterGearId, "StarterGear", playerId),
            };
            own.AddRange(playerScriptInstances);
            own.AddRange(playerGuiItems);
            own.AddRange(backpackItems);
            own.AddRange(starterGearItems);
            own.AddRange(_charRecord ?? new List<WorldInstance>());
            own.AddRange(characterScriptInstances);
            _runtime.PlayerJoined(new World.ServerLuau.PlayerJoinData
            {
                PeerId = _peerId,
                Rep = this,
                PlayerId = playerId,
                CharId = charId,
                HrpId = _hrpId,
                Instances = own,
                BackpackCloneMap = backpackCloneMap,
            });
        }

        if (_charPacket is not null)
            await Roster.EnterAsync(this, playerId, OtherPlayerPacket(info, playerId), charId, _charPacket, SetCharacterPacket);

        // 9. Optional visual probe: an inward-facing colored box around the spawn.
        if (DebugFlags.On("RYZON_DEBUG_BOX"))
        {
            await SendDebugBoxAsync();
            Log.Info($"[{_peer.EndPoint}] -> 0x83 debug box sent around {_world.SpawnPoint}");
        }
    }

    async Task SendDebugBoxAsync()
    {
        uint wsId = _world.ServiceIds["Workspace"];
        var sp = _world.SpawnPoint;
        var cls = _schema.Get("Part");
        const float D = 120f, S = 400f;

        var w = new NetWriter(2048);
        w.WriteU8(0x83);
        void Slab(string name, float x, float y, float z, float sx, float sy, float sz, byte r, byte g, byte b,
            IEnumerable<(string, object)>? extra = null)
        {
            var props = new List<(string, object)>
            {
                ("Anchored", true),
                ("CanCollide", false),
                ("CFrame", new CFrameVal(x, y, z)),
                ("Color3uint8", new Color3u8Val(r, g, b)),
                ("Material", 256),
                ("size", new Vec3Val(sx, sy, sz)),
                ("Name", name),
            };
            if (extra is not null) props.AddRange(extra);
            EmitNewInstance(w, AllocDynamicId(), cls, wsId, null, props);
        }


        // Variant tiles, 2 studs in front of the -Z wall, each carrying a different property set.
        var variants = new (byte R, byte G, byte B, (string, object)[] Props)[]
        {
            (255, 0, 0, []),
            (0, 255, 0, [("TopSurface", 0), ("BottomSurface", 0), ("FrontSurface", 0), ("BackSurface", 0),
                         ("LeftSurface", 0), ("RightSurface", 0)]),
            (0, 0, 255, [("Locked", true), ("Reflectance", 0f), ("Transparency", 0f)]),
            (255, 255, 0, [("Velocity", new Vec3Val(0, 0, 0)), ("RotVelocity", new Vec3Val(0, 0, 0))]),
            (255, 0, 255, [("TopSurface", 0), ("BottomSurface", 0), ("FrontSurface", 0), ("BackSurface", 0),
                           ("LeftSurface", 0), ("RightSurface", 0),
                           ("Locked", true), ("Reflectance", 0f), ("Transparency", 0f),
                           ("Velocity", new Vec3Val(0, 0, 0)), ("RotVelocity", new Vec3Val(0, 0, 0))]),
            (0, 255, 255, [("BrickColor", 28), ("shape", 1), ("formFactorRaw", 1), ("archivable", true),
                           ("TopSurface", 3), ("BottomSurface", 0)]),
        };
        for (int k = 0; k < variants.Length; k++)
        {
            var v = variants[k];
            Slab($"Variant{k}", sp.X - 75f + k * 30f, sp.Y, sp.Z - D + 2f, 20, 20, 0.5f, v.R, v.G, v.B, v.Props);
        }

        // walls last: tests whether later items in a packet are dropped
        Slab("ProbePX", sp.X + D, sp.Y, sp.Z, 2, S, S, 255, 0, 0);
        Slab("ProbeNX", sp.X - D, sp.Y, sp.Z, 2, S, S, 0, 255, 0);
        Slab("ProbePY", sp.X, sp.Y + D, sp.Z, S, 2, S, 0, 128, 255);
        Slab("ProbeNY", sp.X, sp.Y - D, sp.Z, S, 2, S, 255, 160, 0);
        Slab("ProbePZ", sp.X, sp.Y, sp.Z + D, S, S, 2, 255, 255, 0);
        Slab("ProbeNZ", sp.X, sp.Y, sp.Z - D, S, S, 2, 255, 0, 255);
        w.WriteU8(0x00);
        await _peer.SendReliableOrderedAsync(w.ToArray(), channel: 0);
    }

    byte[] BuildPacket81()
    {
        var w = new NetWriter(512);
        w.WriteU8(0x81);
        // 7 join booleans matching Studio capture: 00 01 01 01 01 00 01
        w.WriteBool(false);
        w.WriteBool(true);
        w.WriteBool(true);
        w.WriteBool(true);
        w.WriteBool(true);
        w.WriteBool(false);
        w.WriteBool(true);
        // Peer ID
        w.WriteU8(_peerId);

        // Services list
        var services = _world.ServiceIds.Where(kv => _schema.TryGet(kv.Key, out _)).ToList();
        w.WriteVarInt((ulong)services.Count);
        foreach (var (name, refId) in services)
        {
            var cls = _schema.Get(name);
            w.WriteRef(refId);
            w.WriteU16LE(cls.Id);
            bool replicated = name is not ("ReplicatedFirst" or "CSGDictionaryService" or "JointsService");
            w.WriteBool(replicated);
            w.WriteBool(true);
        }
        return w.ToArray();
    }

    byte[] BuildInitialPlayerPacket(
        JoinInfo info, uint playerId, uint playerGuiId, uint playerScriptsId, uint charId,
        int playerGuiChildCount, int playerScriptsChildCount)
    {
        var w = new NetWriter(512);
        w.WriteU8(0x83);

        // Player (0x02 NewInstance)
        var pCls = _schema.Get("Player");
        EmitNewInstance(w, playerId, pCls, _world.ServiceIds["Players"], null, [
            ("AccountAgeReplicate", info.AccountAge),
            ("AutoJumpEnabled", GetStarterPlayerBool("AutoJumpEnabled", true)),
            ("CameraMaxZoomDistance", GetStarterPlayerFloat("CameraMaxZoomDistance", 128f)),
            ("CameraMinZoomDistance", GetStarterPlayerFloat("CameraMinZoomDistance", 0.5f)),
            ("CanLoadCharacterAppearance", false),
            ("Character", charId),
            ("ChararacterRegionId", new Vec3Val(float.NaN, float.NaN, float.NaN)),
            ("ChatPrivacyMode", 0),
            ("DevEnableMouseLock", true),
            ("DisplayName", info.DisplayName),
            ("HasVerifiedBadge", PlayerFlags.Get(info.UserId)?.Verified ?? false),
            ("MembershipTypeReplicate", PlayerFlags.Get(info.UserId)?.MembershipType ?? 0),
            ("Neutral", true),
            ("UserId", info.UserId),
            ("userId", info.UserId),
            ("Name", info.UserName),
            ("numExpectedDirectChildren", 4),
        ]);

        // PlayerGui
        EmitNewInstance(w, playerGuiId, _schema.Get("PlayerGui"), playerId, null, [
            ("Name", "PlayerGui"),
            ("numExpectedDirectChildren", playerGuiChildCount),
        ]);

        // PlayerScripts is player-specific; StarterPlayerScripts are cloned here rather than left
        // under StarterPlayer, where LocalScripts do not start and the default camera never binds.
        EmitNewInstance(w, playerScriptsId, _schema.Get("PlayerScripts"), playerId, null, [
            ("Name", "PlayerScripts"),
            ("numExpectedDirectChildren", playerScriptsChildCount),
        ]);

        // Tag(12) = ReplicatedFirstFinished
        w.WriteU8(0x10);
        w.WriteU32LE(12);

        w.WriteU8(0x00); // end of 0x83 packet
        return w.ToArray();
    }

    List<WorldInstance> CloneStarterScriptTree(
        uint parentId, string rootClassName, params IEnumerable<WorldInstance>[] sourceGroups)
    {
        var instances = sourceGroups.SelectMany(group => group)
            .GroupBy(instance => instance.Id)
            .Select(group => group.First())
            .ToList();
        // As the engine does, the game's own scripts win: a place's PlayerModule, PlayerScriptsLoader, Animate, ...
        // replace the defaults of the same name, and the bundled 0.712 defaults (the first group, SystemInstances)
        // only fill in what the place does not provide. Place roots are therefore cloned first.
        var defaults = sourceGroups.Length > 1 ? sourceGroups[0].Select(instance => instance.Id).ToHashSet() : new HashSet<uint>();
        var rootIds = instances
            .Where(instance => instance.ClassName == rootClassName)
            .OrderBy(instance => defaults.Contains(instance.Id))
            .Select(instance => instance.Id)
            .ToList();
        return CloneInstanceSubtrees(parentId, rootIds, deduplicateTopLevelNames: true, sourceGroups);
    }

    List<WorldInstance> CloneInstanceSubtrees(
        uint targetParentId, IEnumerable<uint> sourceRootIds, params IEnumerable<WorldInstance>[] sourceGroups)
        => CloneInstanceSubtrees(targetParentId, sourceRootIds, deduplicateTopLevelNames: false, sourceGroups);

    List<WorldInstance> CloneInstanceSubtrees(
        uint targetParentId, IEnumerable<uint> sourceRootIds, bool deduplicateTopLevelNames, params IEnumerable<WorldInstance>[] sourceGroups)
    {
        var instances = sourceGroups.SelectMany(group => group)
            .GroupBy(instance => instance.Id)
            .Select(group => group.First())
            .ToDictionary(instance => instance.Id);
        var childrenByParent = instances.Values
            .GroupBy(instance => instance.ParentId)
            .ToDictionary(group => group.Key, group => group.OrderBy(instance => instance.Id).ToList());
        var clones = new List<WorldInstance>();
        var clonedIds = new Dictionary<uint, uint>();
        var sourceByCloneId = new Dictionary<uint, WorldInstance>();
        var seenTopNames = deduplicateTopLevelNames ? new HashSet<string>(StringComparer.Ordinal) : null;

        void CloneChildren(uint sourceParentId, uint cloneParentId, bool isTopLevel)
        {
            if (!childrenByParent.TryGetValue(sourceParentId, out var children))
                return;

            foreach (var source in children)
            {
                if (isTopLevel && seenTopNames is not null &&
                    source.Props.TryGetValue("Name", out var nameObj) && nameObj is string topName &&
                    !seenTopNames.Add(topName))
                {
                    continue;
                }
                uint cloneId = AllocDynamicId();
                var clone = new WorldInstance
                {
                    Id = cloneId,
                    ClassName = source.ClassName,
                    ParentId = cloneParentId,
                };
                foreach (var (name, value) in source.Props)
                    clone.Props[name] = value;
                clones.Add(clone);
                clonedIds[source.Id] = cloneId;
                sourceByCloneId[cloneId] = source;
                CloneChildren(source.Id, cloneId, isTopLevel: false);
            }
        }

        foreach (uint rootId in sourceRootIds.Distinct())
            CloneChildren(rootId, targetParentId, isTopLevel: true);
        if (_cloneMapSink is not null)
            foreach (var (src, dst) in clonedIds) _cloneMapSink[src] = dst;

        foreach (var clone in clones)
        {
            var source = sourceByCloneId[clone.Id];
            foreach (var property in source.Props)
            {
                if (property.Value is uint referencedId && clonedIds.TryGetValue(referencedId, out uint remappedId))
                    clone.Props[property.Key] = remappedId;
            }
        }

        return clones;
    }

    static HashSet<uint> GetStarterScriptTemplateIds(params IEnumerable<WorldInstance>[] sourceGroups)
    {
        var instances = sourceGroups.SelectMany(group => group)
            .GroupBy(instance => instance.Id)
            .Select(group => group.First())
            .ToList();
        return GetSubtreeIds(
            instances
                .Where(instance => instance.ClassName is "StarterPlayerScripts" or "StarterCharacterScripts")
                .Select(instance => instance.Id),
            sourceGroups);
    }

    static HashSet<uint> GetSubtreeIds(
        IEnumerable<uint> rootIds, params IEnumerable<WorldInstance>[] sourceGroups)
    {
        var instances = sourceGroups.SelectMany(group => group)
            .GroupBy(instance => instance.Id)
            .Select(group => group.First())
            .ToDictionary(instance => instance.Id);
        var childrenByParent = instances.Values
            .GroupBy(instance => instance.ParentId)
            .ToDictionary(group => group.Key, group => group.ToList());
        var subtreeIds = new HashSet<uint>();
        var pending = new Stack<uint>(rootIds);

        while (pending.Count > 0)
        {
            uint id = pending.Pop();
            if (!subtreeIds.Add(id) || !childrenByParent.TryGetValue(id, out var children))
                continue;
            foreach (var child in children)
                pending.Push(child.Id);
        }

        return subtreeIds;
    }

    byte[] BuildPostJoinDataPacket(
        JoinInfo info, uint playerId, uint backpackId, uint starterGearId,
        int backpackItemCount, int starterGearItemCount, bool voiceEligible)
    {
        var w = new NetWriter(1024);
        w.WriteU8(0x83);

        // TextChatService/Chat properties travel on their service instances in the system JoinData (flag=2).
        // Re-sending them here as 0x03 updates ahead of Tag(13) made the client drop the rest of this packet
        // (no game.Loaded, no Backpack), leaving the loading screen on "Joining server".
        if (DebugFlags.On("RYZON_TCS_PROP_UPDATES"))
        {
        // Configure TextChatService & Chat properties BEFORE Tag(13) so ExperienceChatMain sees
            // ChatVersion == TextChatService and CreateDefaultTextChannels == true when game.Loaded fires.
            if (_world.ServiceIds.TryGetValue("TextChatService", out uint tcsRef) && _schema.TryGet("TextChatService", out var tcsCls))
            {
                void SetTcs(string pn, object pv)
                {
                    if (!tcsCls.PropByName.TryGetValue(pn, out var sp)) return;
                    w.WriteU8(0x03);
                    w.WriteRef(tcsRef);
                    w.WriteU16LE(sp.GlobalIndex);
                    WriteTypedValue(w, sp.Type, pv);
                }
                SetTcs("ChatVersion", 1); // Enum.ChatVersion.TextChatService
                SetTcs("CreateDefaultTextChannels", true);
                SetTcs("CreateDefaultCommands", true);
                SetTcs("IsLegacyChatDisabled", false);
            }
            if (_world.ServiceIds.TryGetValue("Chat", out uint chatPropRef) && _schema.TryGet("Chat", out var chatPropCls))
            {
                void SetChat(string pn, object pv)
                {
                    if (!chatPropCls.PropByName.TryGetValue(pn, out var sp)) return;
                    w.WriteU8(0x03);
                    w.WriteRef(chatPropRef);
                    w.WriteU16LE(sp.GlobalIndex);
                    WriteTypedValue(w, sp.Type, pv);
                }
                SetChat("BubbleChatEnabled", true);
                SetChat("LoadDefaultChat", true);
            }

        }

        // Tag(13) = GameLoaded / JoinDataFinished -> fires game.Loaded and dismisses the loading screen!
        w.WriteU8(0x10);
        w.WriteU32LE(13);

        // Switch VoiceChatService on for eligible players in the SAME packet as Tag(13): CoreVoiceManager reads
        // these during game.Loaded. Property updates on the service travel after Tag(13) like Lighting's (the client
        // accepts 0x03 on a service with no JoinData instance here, but drops them ahead of Tag(13)). The two
        // *OnRcc gates go first; EnableDefaultVoice is the trigger and must be last so the client never sees it on
        // while the gates are still false ("Disabling voice chat due to RCC Response").
        if (voiceEligible && _world.ServiceIds.TryGetValue("VoiceChatService", out uint vcsRef)
            && _schema.TryGet("VoiceChatService", out var vcsCls))
        {
            foreach (var name in Voice.EnableProperties)
            {
                if (!vcsCls.PropByName.TryGetValue(name, out var vsp)) continue;
                w.WriteU8(0x03);
                w.WriteRef(vcsRef);
                w.WriteU16LE(vsp.GlobalIndex);
                w.WriteU8(0); // per-update flag byte before the value, as in every 0x03 update
                w.WriteBool(true);
            }
        }

        // StarterGear
        EmitNewInstance(w, starterGearId, _schema.Get("StarterGear"), playerId, null, [
            ("Name", "StarterGear"),
            ("numExpectedDirectChildren", starterGearItemCount),
        ]);

        // Backpack
        EmitNewInstance(w, backpackId, _schema.Get("Backpack"), playerId, null, [
            ("Name", "Backpack"),
            ("numExpectedDirectChildren", backpackItemCount),
        ]);

        // TextSource for this player under TextChatService/TextChannels/RBXGeneral and RBXSystem
        if (_schema.TryGet("TextSource", out var tsCls))
        {
            if (_world.RbxGeneralChannelId != 0 && _generalTextSourceId != 0)
            {
                EmitNewInstance(w, _generalTextSourceId, tsCls, _world.RbxGeneralChannelId, null, [
                    ("CanSend", true),
                    ("UserIdReplicated", info.UserId),
                    ("Name", info.UserName),
                ]);
            }
            if (_world.RbxSystemChannelId != 0 && _systemTextSourceId != 0)
            {
                EmitNewInstance(w, _systemTextSourceId, tsCls, _world.RbxSystemChannelId, null, [
                    ("CanSend", false),
                    ("UserIdReplicated", info.UserId),
                    ("Name", info.UserName),
                ]);
            }
        }

        // CoreGui & Chat unlock events (matches Studio pkt#2910 right after Tag(13)):
        // 1. AvatarChatService.OnClientFeatures(0) — unblocks StarterScript/TopBar GetClientFeaturesAsync()
        if (_world.ServiceIds.TryGetValue("AvatarChatService", out uint acsRef) && _schema.TryGet("AvatarChatService", out var acsCls))
        {
            w.WriteU8(0x07);
            w.WriteRef(acsRef);
            w.WriteU16LE(acsCls.GlobalEventIdx("OnClientFeatures"));
            WriteTypedValue(w, PropType.Int, 0);
        }

        // 2. Chat.ReconcileCommunicationAccessCompleted("AllUsers") — unblocks Chat / TextChatService UI
        if (_world.ServiceIds.TryGetValue("Chat", out uint chatRef) && _schema.TryGet("Chat", out var chatCls))
        {
            w.WriteU8(0x07);
            w.WriteRef(chatRef);
            w.WriteU16LE(chatCls.GlobalEventIdx("ReconcileCommunicationAccessCompleted"));
            WriteTypedValue(w, PropType.String, "AllUsers");
        }

        // 3. NewPlayerCanManageDetails.OnClientEvent(userId, true)
        if (_world.RemoteEventIdsByName.TryGetValue("NewPlayerCanManageDetails", out uint canManageRef) && _schema.TryGet("RemoteEvent", out var reCls))
        {
            w.WriteU8(0x07);
            w.WriteRef(canManageRef);
            w.WriteU16LE(reCls.GlobalEventIdx("OnClientEvent"));
            WriteTypedValue(w, PropType.Tuple, new (byte, object)[]
            {
                (PropType.String, info.UserId.ToString()),
                (PropType.Bool, true),
            });
        }

        // Apply Lighting service properties from place file (0x03 Property updates)
        if (_world.ServiceData.TryGetValue("Lighting", out var lighting) && _schema.TryGet("Lighting", out var lCls))
        {
            uint lRef = _world.ServiceIds["Lighting"];
            foreach (var (pn, pv) in lighting.Props)
            {
                if (pn is "Name" or "Archivable" || !lCls.PropByName.TryGetValue(pn, out var sp)) continue;
                var one = new NetWriter(64);
                try { WriteTypedValue(one, sp.Type, pv); }
                catch (Exception e) { Log.Warn($"Lighting.{pn} not sent: {e.Message}"); continue; }
                w.WriteU8(0x03);
                w.WriteRef(lRef);
                w.WriteU16LE(sp.GlobalIndex);
                w.WriteU8(0); // per-update flag byte the 0.712 client expects before the value
                w.WriteBytes(one.ToArray());
            }
        }

        // Workspace.Gravity & FallenPartsDestroyHeight from place file / PhysicsWorld
        if (_schema.TryGet("Workspace", out var wCls))
        {
            uint wsRef = _world.ServiceIds["Workspace"];
            float gravity = _physics?.Gravity ?? 196.2f;
            if (_physics is null && _world.ServiceData.TryGetValue("Workspace", out var wsData) &&
                wsData.Props.TryGetValue("Gravity", out var gObj))
            {
                gravity = Convert.ToSingle(gObj, System.Globalization.CultureInfo.InvariantCulture);
            }
            w.WriteU8(0x03);
            w.WriteRef(wsRef);
            w.WriteU16LE(wCls.GlobalPropIdx("Gravity"));
            w.WriteU8(0);
            w.WriteF32LE(gravity);

            if (wCls.PropByName.TryGetValue("FallenPartsDestroyHeight", out var fpProp))
            {
                float fallenHeight = _physics?.FallenPartsDestroyHeight ?? -500f;
                w.WriteU8(0x03);
                w.WriteRef(wsRef);
                w.WriteU16LE(fpProp.GlobalIndex);
                w.WriteU8(0);
                w.WriteF32LE(fallenHeight);
            }
        }

        w.WriteU8(0x00); // end of 0x83 packet
        return w.ToArray();
    }

    async Task SendScriptSourcesJoinDataAsync()
    {
        if (_world.ScriptSources.Count == 0) return;
        const int TargetUncompBytes = 48 * 1024;
        var chunk = new NetWriter(TargetUncompBytes + 4096);
        int entries = 0;
        int totalChunks = 0;

        async Task FlushAsync()
        {
            if (entries == 0) return;
            var raw = chunk.ToArray();
            var pkt = new NetWriter(raw.Length / 2 + 32);
            pkt.WriteU8(0x83);
            pkt.WriteU8(0x16); // JoinDataItemV2
            pkt.WriteU8(1);    // flag=1: SharedStrings / ProtectedString script sources
            pkt.WriteZstdBlock(raw, level: 3);
            pkt.WriteU8(0x00); // end of 0x83 packet (flag=1 has 1 trailing 0x00!)
            await _peer.SendReliableOrderedAsync(pkt.ToArray(), channel: 0);
            totalChunks++;
            chunk = new NetWriter(TargetUncompBytes + 4096);
            entries = 0;
        }

        // the client keeps one dictionary of these and drops the connection if a key arrives twice
        var sentKeys = new HashSet<string>();
        foreach (var entry in _world.ScriptSources)
        {
            if (!sentKeys.Add(Convert.ToHexString(entry.Key))) continue;
            chunk.WriteBytes(entry.Key);       // 16-byte lookup key
            chunk.WriteU8(entry.Type);         // 0 = plain source, else compiled bytecode
            chunk.WriteVarInt((ulong)entry.SourceBytes.Length);
            chunk.WriteBytes(entry.SourceBytes);
            entries++;
            if (chunk.Length >= TargetUncompBytes)
                await FlushAsync();
        }
        await FlushAsync();
        Log.Info($"[{_peer.EndPoint}] -> 0x83 JoinDataItemV2 flag=1 sent {_world.ScriptSources.Count} script sources in {totalChunks} chunks");
    }

    /// <summary>
    /// Streams the place as ordinary 0x02 NewInstance items inside 0x83 packets. The client renders instances sent
    /// this way (the RYZON_DEBUG_BOX slabs prove it), while the same instances sent as JoinDataItemV2 chunks are
    /// accepted but never show up, so this is the default world path (RYZON_JOINDATA_WORLD=1 restores the old one).
    /// Instances go in place order, so a parent always arrives before its children.
    /// </summary>
    async Task SendWorldAsNewInstancesAsync(
        HashSet<uint> excludedIds, List<WorldInstance> additionalInstances, bool includePlaceWorld)
    {
        const int TargetPacketBytes = 16 * 1024;
        var pkt = new NetWriter(TargetPacketBytes + 4096);
        pkt.WriteU8(0x83);
        int inPacket = 0, packets = 0, sent = 0, skipped = 0;

        async Task FlushAsync()
        {
            if (inPacket == 0) return;
            pkt.WriteU8(0x00); // end of 0x83 packet
            await _peer.SendReliableOrderedAsync(pkt.ToArray(), channel: 0);
            packets++;
            pkt = new NetWriter(TargetPacketBytes + 4096);
            pkt.WriteU8(0x83);
            inPacket = 0;
        }

        // Development probe: parent every part straight to Workspace, to tell "Model containers break the
        // subtree" apart from "the part properties themselves are rejected".
        bool flatten = DebugFlags.On("RYZON_DEBUG_FLATTEN");
        var remap = new Dictionary<uint, uint>();
        var additionalIds = additionalInstances.Select(instance => instance.Id).ToHashSet();
        uint wsId = _world.ServiceIds["Workspace"];
        List<WorldInstance> instancesToSend;
        lock (_world.ReplicatedInstances)
        {
            instancesToSend = (includePlaceWorld ? _world.ReplicatedInstances : Enumerable.Empty<WorldInstance>())
                .Where(instance => !excludedIds.Contains(instance.Id))
                .Concat(additionalInstances)
                .ToList();
        }

        // Pre-allocate remapped dynamic IDs so forward Ref properties (Model.PrimaryPart, Weld.Part0/1,
        // Motor6D.Part0/1, ObjectValue.Value, Beam.Attachment0/1, BillboardGui.Adornee) always resolve.
        foreach (var inst in instancesToSend)
        {
            if (!additionalIds.Contains(inst.Id) && !remap.ContainsKey(inst.Id))
            {
                uint mapped = AllocDynamicId();
                remap[inst.Id] = mapped;
                _canonicalToPeerId[inst.Id] = mapped;
                _peerToCanonicalId[mapped] = inst.Id;
            }
        }

        foreach (var inst in instancesToSend)
        {
            bool isAdditional = additionalIds.Contains(inst.Id);
            if (!_schema.TryGet(inst.ClassName, out var cls)) { skipped++; continue; }
            var one = new NetWriter(256);
            try
            {
                IEnumerable<(string, object)> props;
                if (!isAdditional && cls.PropByName.ContainsKey("CFrame") && cls.PropByName.ContainsKey("size"))
                {
                    // Preserve all schema-supported BasePart properties (shape, MeshId, TextureID, InitialSize,
                    // DoubleSided, Velocity, RotVelocity, surfaces, Reflectance, CastShadow, Disabled, Enabled, etc.)
                    // while ensuring required geometry/render defaults are present.
                    var list = new List<(string, object)>(inst.Props.Count + 4);
                    foreach (var kv in inst.Props)
                    {
                        if (kv.Key == "Archivable" && kv.Value is true) continue;
                        if (kv.Key is "NetworkOwnerV3" or "NetworkIsSleeping" or "NetworkOwnershipRule" or "PhysicsRepRootPart" or "ReplicationPV") continue;
                        if (!cls.PropByName.TryGetValue(kv.Key, out var sp)) continue;
                        object v = kv.Value;
                        if (kv.Key == "CFrame" && v is CFrameVal cf) v = OffsetProbe(cf);
                        else if (kv.Key == "size" && v is Vec3Val sz) v = ThickProbe(sz);
                        else if (v is uint refVal && sp.Type == PropType.Ref && remap.TryGetValue(refVal, out var mappedRef)) v = mappedRef;
                        list.Add((kv.Key, v));
                    }
                    if (!inst.Props.ContainsKey("Anchored")) list.Add(("Anchored", true));
                    if (!inst.Props.ContainsKey("CanCollide")) list.Add(("CanCollide", true));
                    if (!inst.Props.ContainsKey("CFrame")) list.Add(("CFrame", OffsetProbe(new CFrameVal(0, 0, 0))));
                    if (!inst.Props.ContainsKey("Color3uint8")) list.Add(("Color3uint8", new Color3u8Val(163, 162, 165)));
                    if (!inst.Props.ContainsKey("Material")) list.Add(("Material", 256));
                    if (!inst.Props.ContainsKey("size")) list.Add(("size", ThickProbe(new Vec3Val(4, 1, 2))));
                    if (!inst.Props.ContainsKey("Name")) list.Add(("Name", inst.ClassName));
                    props = list;
                }
                else
                {
                    props = inst.Props
                        .Where(kv => !(kv.Key == "Archivable" && kv.Value is true))
                        .Select(kv =>
                        {
                            object v = kv.Value;
                            if (!isAdditional && v is uint refVal && cls.PropByName.TryGetValue(kv.Key, out var sp) && sp.Type == PropType.Ref && remap.TryGetValue(refVal, out var mappedRef))
                                v = mappedRef;
                            return (kv.Key, v);
                        });
                }
                uint parent = !isAdditional && flatten && cls.PropByName.ContainsKey("CFrame") && cls.PropByName.ContainsKey("size") ? wsId : inst.ParentId;
                uint id = isAdditional ? inst.Id : remap[inst.Id];
                if (remap.TryGetValue(parent, out var mappedParent)) parent = mappedParent;
                IEnumerable<(string, object)>? preProps = !isAdditional && cls.PropByName.ContainsKey("NetworkOwnerV3")
                    ? [("NetworkOwnerV3", PhysicsWorld.ServerOwnerId)]
                    : null;
                EmitNewInstance(one, id, cls, parent, preProps, props);
            }
            catch (Exception ex)
            {
                skipped++;
                Log.Warn($"world instance {inst.ClassName} '{inst.Props.GetValueOrDefault("Name")}' skipped: {ex.Message}");
                continue;
            }
            pkt.WriteBytes(one.ToArray());
            inPacket++;
            sent++;
            if (pkt.Length >= TargetPacketBytes) await FlushAsync();
        }
        await FlushAsync();
        Log.Info($"[{_peer.EndPoint}] -> 0x83 world sent as {sent} NewInstance items in {packets} packets ({skipped} skipped)");
    }

    // Development probe (RYZON_DEBUG_THICK): every size component at least 2 studs, to test whether thin parts are dropped.
    static readonly bool ThickOn = DebugFlags.On("RYZON_DEBUG_THICK");
    // Development probe (RYZON_DEBUG_OFFSET): move the whole map 200 studs toward -Z and 20 down, to find the camera.
    static readonly bool OffsetOn = DebugFlags.On("RYZON_DEBUG_OFFSET");
    static CFrameVal OffsetProbe(CFrameVal c) => OffsetOn ? c with { Y = c.Y - 20, Z = c.Z - 200 } : c;
    static Vec3Val ThickProbe(Vec3Val v) =>
        ThickOn ? new Vec3Val(MathF.Max(v.X, 2), MathF.Max(v.Y, 2), MathF.Max(v.Z, 2)) : v;

    async Task SendInstancesJoinDataAsync(List<WorldInstance> instances, string label)
    {
        if (instances.Count == 0) return;
        const int TargetUncompBytes = 64 * 1024;
        var chunk = new NetWriter(TargetUncompBytes + 4096);
        int chunkCount = 0;
        int totalChunks = 0;
        int totalInstances = 0;
        // A real 0.712 server sends every LocalScript/ModuleScript/Script in flag=3 chunks (all 437 scripts in the
        // Studio relay capture), and everything else in flag=2. Scripts sent in a flag=2 chunk replicate as instances
        // but never get their source bound.
        byte chunkFlag = 2;

        async Task FlushChunkAsync()
        {
            if (chunkCount == 0) return;
            var raw = chunk.ToArray();
            var pkt = new NetWriter(raw.Length / 2 + 32);
            pkt.WriteU8(0x83);
            pkt.WriteU8(0x16); // JoinDataItemV2
            pkt.WriteU8(chunkFlag); // flag=2: instances, flag=3: scripts
            pkt.WriteZstdBlock(raw, level: 3);
            pkt.WriteU32LE((uint)chunkCount);
            pkt.WriteU8(0x00); // JoinDataItemV2 trailing byte (extra count = 0)
            pkt.WriteU8(0x00); // end of 0x83 packet
            await _peer.SendReliableOrderedAsync(pkt.ToArray(), channel: 0);
            totalChunks++;
            totalInstances += chunkCount;
            chunk = new NetWriter(TargetUncompBytes + 4096);
            chunkCount = 0;
        }

        foreach (var inst in instances)
        {
            if (!_schema.TryGet(inst.ClassName, out var cls)) continue;
            byte flag = inst.ClassName is "LocalScript" or "ModuleScript" or "Script" ? (byte)3 : (byte)2;
            if (flag != chunkFlag)
            {
                await FlushChunkAsync(); // keep instance order: parents always arrive before children
                chunkFlag = flag;
            }
            WriteJoinDataInstance(chunk, cls, inst);
            chunkCount++;
            if (chunk.Length >= TargetUncompBytes)
                await FlushChunkAsync();
        }
        await FlushChunkAsync();
        Log.Info($"[{_peer.EndPoint}] -> 0x83 JoinDataItemV2 ({label}) sent {totalInstances} instances in {totalChunks} chunks");
    }

    /// <summary>On Roblox a player's scripts start once the game has loaded, each with everything inside and around it
    /// there. Here the join stream arrives in pieces and each script would run as its own piece did, so they are sent
    /// switched off; the script runtime switches them all on in one packet after the world, the menus and the saved
    /// attributes have been sent. The two bridge scripts are what delivers those, and are not held.</summary>
    void HoldScripts(List<WorldInstance> instances)
    {
        if (_runtime is null) return;
        foreach (var script in instances.Where(i => i.ClassName == "LocalScript"))
        {
            // nor are the engine's own controls and sounds: they wait for their modules themselves, and without them the
            // player cannot move
            if (script.Props.GetValueOrDefault("Name") is "RyzonStateBridge" or "RyzonToolBridge" or "PlayerScriptsLoader" or "RbxCharacterSounds") continue;
            if (script.Props.GetValueOrDefault("Disabled") is true) continue;
            script.Props["Disabled"] = true;
            script.Props[World.ServerLuau.ScriptRuntime.HeldMark] = true;
        }
    }

    void WriteJoinDataInstance(NetWriter w, SchemaClass cls, WorldInstance inst)
    {
        w.WriteRef(inst.Id);
        w.WriteU16LE(cls.Id);

        // Emit properties in schema order (BaseParts get NetworkOwnerV3=2 Server/Auto if not set)
        bool isBasePart = cls.PropByName.ContainsKey("NetworkOwnerV3");
        foreach (var sp in cls.Props)
        {
            if (inst.Props.TryGetValue(sp.Name, out var val))
            {
                if (NetSchema.RefByBridge(cls.Name, sp.Type)) continue;
                if (sp.Name == "Archivable" && val is bool ab && ab) continue;
                w.WriteU8(sp.LocalIndex);
                WriteTypedValue(w, sp.Type, val);
            }
            else if (isBasePart && sp.Name == "NetworkOwnerV3")
            {
                w.WriteU8(sp.LocalIndex);
                w.WriteU8(2); // Server/Auto
            }
        }
        w.WriteU8(0xFF);
        w.WriteRef(inst.ParentId);
    }

    static bool IsDeathUpdate(string prop, object? value)
    {
        try
        {
            return prop switch
            {
                "Health_XML" => value is not null && Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture) <= 0,
                "NetworkHumanoidState" => value is not null && Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture) == 15, // Dead
                _ => false,
            };
        }
        catch { return false; }
    }

    async Task SendHumanoidHealthAsync(float health)
    {
        if (_humId == 0 || !_schema.TryGet("Humanoid", out var hum) || !hum.PropByName.TryGetValue("Health_XML", out var hp)) return;
        var w = new NetWriter(24);
        w.WriteU8(0x83);
        w.WriteU8(0x03);
        w.WriteRef(_humId);
        w.WriteU16LE(hp.GlobalIndex);
        w.WriteU8(0);
        WriteTypedValue(w, hp.Type, health);
        w.WriteU8(0x00);
        await _peer.SendReliableOrderedAsync(w.ToArray(), channel: 0);
    }

    /// <summary>True when <paramref name="humanoidId"/> is this player's current character humanoid.</summary>
    public bool IsOwnHumanoid(uint humanoidId) => humanoidId != 0 && humanoidId == _humId;

    /// <summary>Respawns the character after Players.RespawnTime (once per death).</summary>
    public void ScheduleRespawn()
    {
        if (_disconnected || _joinInfo is null || Interlocked.Exchange(ref _respawnPending, 1) == 1) return;
        float delay = 5f;
        if (_world.ServiceData.TryGetValue("Players", out var players) && players.Props.TryGetValue("RespawnTime", out var rt))
        {
            try { delay = Convert.ToSingle(rt, System.Globalization.CultureInfo.InvariantCulture); } catch { }
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(delay, 0f, 60f)));
                if (!_disconnected) await RespawnAsync();
            }
            catch (Exception ex) { Log.Warn($"[{_peer.EndPoint}] respawn failed: {ex.Message}"); }
            finally { Interlocked.Exchange(ref _respawnPending, 0); }
        });
    }

    async Task RespawnAsync()
    {
        var info = _joinInfo!;
        uint oldCharId = _charId;
        var w = new NetWriter(256);
        w.WriteU8(0x83);
        // tools held by the dead character go back to the Backpack, then the old character is removed
        var tools = _toolsInCharacter.ToArray();
        _toolsInCharacter.Clear();
        foreach (uint tool in tools)
        {
            w.WriteU8(0x03);
            w.WriteRef(tool);
            w.WriteU16LE(_schema.ParentPropId);
            w.WriteU8(0);
            w.WriteRef(_backpackId);
            _runtime?.ClientSetParent(_peerId, ((byte)1, tool), ((byte)1, _backpackId));
        }
        if (oldCharId != 0)
        {
            w.WriteU8(0x01);
            w.WriteRef(oldCharId);
        }
        w.WriteU8(0x00);
        _humId = 0;
        await _peer.SendReliableOrderedAsync(w.ToArray(), channel: 0);

        uint charId = AllocDynamicId();
        await SendR6CharacterAsync(info, charId);

        var pc = new NetWriter(32);
        pc.WriteU8(0x83);
        pc.WriteU8(0x03);
        pc.WriteRef(_playerId);
        pc.WriteU16LE(_schema.Get("Player").PropByName["Character"].GlobalIndex);
        pc.WriteU8(0);
        pc.WriteRef(charId);
        pc.WriteU8(0x00);
        await _peer.SendReliableOrderedAsync(pc.ToArray(), channel: 0);

        var characterScriptInstances = CloneStarterScriptTree(
            charId, "StarterCharacterScripts", _world.SystemInstances, _world.JoinDataInstances);
        HoldScripts(characterScriptInstances);
        await SendInstancesJoinDataAsync(characterScriptInstances, "character scripts");
        Log.Info($"[{_peer.EndPoint}] respawned character at {_world.SpawnPoint} (charRef=0x{charId:x}, {tools.Length} tools returned)");

        if (_runtime is not null)
        {
            var own = new List<WorldInstance>(_charRecord ?? new List<WorldInstance>());
            own.AddRange(characterScriptInstances);
            _runtime.CharacterRespawned(_peerId, oldCharId, charId, _hrpId, own);
        }
        // after the runtime knows the new character, so that the others' updates for it can follow
        await Roster.RespawnedAsync(this, charId, _charPacket!, DeletePacket, SetCharacterPacket);
    }

    async Task SendR6CharacterAsync(JoinInfo info, uint charId)
    {
        uint wsId = _world.ServiceIds["Workspace"];
        var sp = _world.SpawnPoint;
        float cx = sp.X, cy = sp.Y, cz = sp.Z;

        uint hrpId = AllocDynamicId();
        uint torsoId = AllocDynamicId();
        uint headId = AllocDynamicId();
        uint headMeshId = AllocDynamicId();
        uint faceDecalId = AllocDynamicId();
        uint lArmId = AllocDynamicId();
        uint rArmId = AllocDynamicId();
        uint lLegId = AllocDynamicId();
        uint rLegId = AllocDynamicId();
        uint humId = AllocDynamicId();
        uint animId = AllocDynamicId();
        uint bcId = AllocDynamicId();
        var look = await Appearance.LoadAsync(Appearance.Api, info.UserId);
        if (WantsR15(look) && R15Rig.Template is { } rig)
        {
            try
            {
                await SendR15CharacterAsync(info, charId, look, rig);
                return;
            }
            catch (Exception e) when (_charId != charId)   // nothing was sent: fall back to R6
            {
                Log.Warn($"[{_peer.EndPoint}] R15 character failed, sending R6: {e}");
            }
        }
        uint rootJointId = AllocDynamicId();
        uint neckId = AllocDynamicId();
        uint lShoulderId = AllocDynamicId();
        uint rShoulderId = AllocDynamicId();
        uint lHipId = AllocDynamicId();
        uint rHipId = AllocDynamicId();

        var w = new NetWriter(4096);
        w.WriteU8(0x83);
        var record = new List<WorldInstance>();
        void EmitRec(NetWriter wr, uint id, SchemaClass cls, uint parent,
            IEnumerable<(string Name, object Val)>? pre, IEnumerable<(string Name, object Val)> props)
        {
            var list = props.ToList();
            var wi = new WorldInstance { Id = id, ClassName = cls.Name, ParentId = parent };
            foreach (var (k, v) in list) wi.Props[k] = v;
            record.Add(wi);
            EmitNewInstance(wr, id, cls, parent, pre, list);
        }

        // Character Model
        var mCls = _schema.Get("Model");
        EmitRec(w, charId, mCls, wsId, null, [
            ("PrimaryPart", hrpId),
            ("Name", info.UserName)
        ]);

        // Helper for character R6 parts (owned by client _peerId so WASD/Jump/Camera work immediately!)
        var partCls = _schema.Get("Part");
        void EmitCharPart(uint id, string name, float px, float py, float pz, float sx, float sy, float sz,
            byte r, byte g, byte b, bool canCollide, float transparency = 0f, int topSurf = 0, int botSurf = 0)
        {
            var props = new List<(string, object)>
            {
                ("Anchored", false),
                ("BottomSurface", botSurf),
                ("CFrame", new CFrameVal(px, py, pz)),
                ("CanCollide", canCollide),
                ("Color3uint8", new Color3u8Val(r, g, b)),
                ("Material", 256),
                ("TopSurface", topSurf),
                ("size", new Vec3Val(sx, sy, sz)),
                ("Name", name),
            };
            if (transparency > 0f) props.Add(("Transparency", transparency));
            EmitRec(w, id, partCls, charId, [("NetworkOwnerV3", _peerId)], props);
        }

        // Classic R6 colors (bright yellow head/arms, bright blue torso, br. yellowish green legs)
        EmitCharPart(hrpId, "HumanoidRootPart", cx, cy, cz, 2f, 2f, 1f, 163, 162, 165, canCollide: false, transparency: 1f);
        EmitCharPart(torsoId, "Torso", cx, cy, cz, 2f, 2f, 1f, look.ColorOf("Torso").R, look.ColorOf("Torso").G, look.ColorOf("Torso").B, canCollide: true);
        EmitCharPart(headId, "Head", cx, cy + 1.5f, cz, 2f, 1f, 1f, look.ColorOf("Head").R, look.ColorOf("Head").G, look.ColorOf("Head").B, canCollide: true);
        EmitCharPart(lArmId, "Left Arm", cx - 1.5f, cy, cz, 1f, 2f, 1f, look.ColorOf("Left Arm").R, look.ColorOf("Left Arm").G, look.ColorOf("Left Arm").B, canCollide: false);
        EmitCharPart(rArmId, "Right Arm", cx + 1.5f, cy, cz, 1f, 2f, 1f, look.ColorOf("Right Arm").R, look.ColorOf("Right Arm").G, look.ColorOf("Right Arm").B, canCollide: false);
        EmitCharPart(lLegId, "Left Leg", cx - 0.5f, cy - 2f, cz, 1f, 2f, 1f, look.ColorOf("Left Leg").R, look.ColorOf("Left Leg").G, look.ColorOf("Left Leg").B, canCollide: false);
        EmitCharPart(rLegId, "Right Leg", cx + 0.5f, cy - 2f, cz, 1f, 2f, 1f, look.ColorOf("Right Leg").R, look.ColorOf("Right Leg").G, look.ColorOf("Right Leg").B, canCollide: false);

        // Head SpecialMesh (MeshType = 0 Head)
        EmitRec(w, headMeshId, _schema.Get("SpecialMesh"), headId, null, [
            ("MeshType", 0),
            ("Scale", new Vec3Val(1.25f, 1.25f, 1.25f)),
            ("Name", "Mesh"),
        ]);

        // Head Face Decal
        EmitRec(w, faceDecalId, _schema.Get("Decal"), headId, null, [
            ("TextureContent", look.Face ?? "rbxasset://textures/face.png"),
            ("Face", 5),
            ("Name", "face"),
        ]);

        // R6 Motor6D joints
        var m6Cls = _schema.Get("Motor6D");
        void EmitMotor(uint id, string name, uint parent, uint p0, uint p1, CFrameVal c0, CFrameVal c1)
        {
            EmitRec(w, id, m6Cls, parent, null, [
                ("C0", c0),
                ("C1", c1),
                ("Enabled", true),
                ("Part0", p0),
                ("Part1", p1),
                ("Name", name),
            ]);
        }

        // Standard R6 C0/C1 orientations:
        var r6Root = new CFrameVal(0, 0, 0, -1, 0, 0, 0, 0, 1, 0, 1, 0);
        EmitMotor(rootJointId, "RootJoint", hrpId, hrpId, torsoId, r6Root, r6Root);
        EmitMotor(neckId, "Neck", torsoId, torsoId, headId,
            new CFrameVal(0, 1, 0, -1, 0, 0, 0, 0, 1, 0, 1, 0),
            new CFrameVal(0, -0.5f, 0, -1, 0, 0, 0, 0, 1, 0, 1, 0));
        EmitMotor(rShoulderId, "Right Shoulder", torsoId, torsoId, rArmId,
            new CFrameVal(1f, 0.5f, 0f, 0, 0, 1, 0, 1, 0, -1, 0, 0),
            new CFrameVal(-0.5f, 0.5f, 0f, 0, 0, 1, 0, 1, 0, -1, 0, 0));
        EmitMotor(lShoulderId, "Left Shoulder", torsoId, torsoId, lArmId,
            new CFrameVal(-1f, 0.5f, 0f, 0, 0, -1, 0, 1, 0, 1, 0, 0),
            new CFrameVal(0.5f, 0.5f, 0f, 0, 0, -1, 0, 1, 0, 1, 0, 0));
        EmitMotor(rHipId, "Right Hip", torsoId, torsoId, rLegId,
            new CFrameVal(1f, -1f, 0f, 0, 0, 1, 0, 1, 0, -1, 0, 0),
            new CFrameVal(0.5f, 1f, 0f, 0, 0, 1, 0, 1, 0, -1, 0, 0));
        EmitMotor(lHipId, "Left Hip", torsoId, torsoId, lLegId,
            new CFrameVal(-1f, -1f, 0f, 0, 0, -1, 0, 1, 0, 1, 0, 0),
            new CFrameVal(-0.5f, 1f, 0f, 0, 0, -1, 0, 1, 0, 1, 0, 0));

        // Humanoid (R6)
        EmitRec(w, humId, _schema.Get("Humanoid"), charId, null, [
            ("AutoRotate", true),
            ("DisplayName", info.DisplayName),
            ("EvaluateStateMachine", true),
            ("Health_XML", 100f),
            ("HipHeight", 0f),
            ("JumpPower", GetStarterPlayerFloat("CharacterJumpPower", 50f)),
            ("MaxHealth", 100f),
            ("RigType", 0),
            ("UseJumpPower", GetStarterPlayerBool("CharacterUseJumpPower", true)),
            ("WalkSpeed", GetStarterPlayerFloat("CharacterWalkSpeed", 16f)),
            ("Name", "Humanoid"),
        ]);

        // Animator under Humanoid
        EmitRec(w, animId, _schema.Get("Animator"), humId, null, [("Name", "Animator")]);

        // BodyColors
        Color3Val Tint(string part) { var c = look.ColorOf(part); return new Color3Val(c.R / 255f, c.G / 255f, c.B / 255f); }
        EmitRec(w, bcId, _schema.Get("BodyColors"), charId, null, [
            ("HeadColor3", Tint("Head")),
            ("LeftArmColor3", Tint("Left Arm")),
            ("LeftLegColor3", Tint("Left Leg")),
            ("RightArmColor3", Tint("Right Arm")),
            ("RightLegColor3", Tint("Right Leg")),
            ("TorsoColor3", Tint("Torso")),
            ("Name", "Body Colors"),
        ]);

        if (look.Shirt is not null)
            EmitRec(w, AllocDynamicId(), _schema.Get("Shirt"), charId, null, [("ShirtTemplate", look.Shirt), ("Name", "Shirt")]);
        if (look.Pants is not null)
            EmitRec(w, AllocDynamicId(), _schema.Get("Pants"), charId, null, [("PantsTemplate", look.Pants), ("Name", "Pants")]);
        if (look.TShirt is not null)
            EmitRec(w, AllocDynamicId(), _schema.Get("ShirtGraphic"), charId, null, [("Graphic", look.TShirt), ("Name", "Shirt Graphic")]);

        // Accessories: each handle is welded to the body part that carries the attachment of the same name
        var bodyAt = new Dictionary<string, (uint Id, Vector3 At)>
        {
            ["Head"] = (headId, new(cx, cy + 1.5f, cz)), ["Torso"] = (torsoId, new(cx, cy, cz)),
            ["Left Arm"] = (lArmId, new(cx - 1.5f, cy, cz)), ["Right Arm"] = (rArmId, new(cx + 1.5f, cy, cz)),
            ["Left Leg"] = (lLegId, new(cx - 0.5f, cy - 2f, cz)), ["Right Leg"] = (rLegId, new(cx + 0.5f, cy - 2f, cz)),
        };
        foreach (var accessory in look.Accessories)
        {
            var handle = accessory.Children.FirstOrDefault(c => c.ClassName is "Part" or "MeshPart" && c.Props.GetValueOrDefault("Name") as string == "Handle");
            if (handle is null) continue;
            var attachment = handle.Children.FirstOrDefault(c => c.ClassName == "Attachment"
                && c.Props.GetValueOrDefault("Name") is string n && Appearance.Sockets.ContainsKey(n));
            var socket = attachment is null ? ("Head", 0f, 0.5f, 0f) : Appearance.Sockets[(string)attachment.Props["Name"]];
            var body = bodyAt[socket.Item1];
            var c1 = new CFrameVal(socket.Item2, socket.Item3, socket.Item4);
            var c0 = attachment?.Props.GetValueOrDefault("CFrame") as CFrameVal
                ?? accessory.Props.GetValueOrDefault("AttachmentPoint") as CFrameVal ?? new CFrameVal(0, 0, 0);
            // the handle starts where the weld will hold it: body * C1 * inverse(C0)
            // inverse(C0) moves by -(transposed rotation * position)
            var back = new Vector3(c0.R00 * c0.X + c0.R10 * c0.Y + c0.R20 * c0.Z, c0.R01 * c0.X + c0.R11 * c0.Y + c0.R21 * c0.Z, c0.R02 * c0.X + c0.R12 * c0.Y + c0.R22 * c0.Z);
            var at = body.At + new Vector3(c1.X, c1.Y, c1.Z) - back;
            var held = new CFrameVal(at.X, at.Y, at.Z, c0.R00, c0.R10, c0.R20, c0.R01, c0.R11, c0.R21, c0.R02, c0.R12, c0.R22);

            uint accId = AllocDynamicId(), handleId = AllocDynamicId();
            var accProps = new List<(string, object)> { ("Name", accessory.Props.GetValueOrDefault("Name") as string ?? "Accessory") };
            if (accessory.Props.GetValueOrDefault("AttachmentPoint") is CFrameVal point) accProps.Add(("AttachmentPoint", point));
            EmitRec(w, accId, _schema.Get("Accessory"), charId, null, accProps);

            var handleProps = new List<(string, object)>
            {
                ("Name", "Handle"), ("Anchored", false), ("CanCollide", false), ("Massless", true), ("CFrame", held),
            };
            Copy(handle, handleProps, "size", "Color3uint8", "Material", "Transparency", "Reflectance", "shape", "MeshId", "TextureID", "InitialSize");
            EmitRec(w, handleId, _schema.Get(handle.ClassName), accId, [("NetworkOwnerV3", _peerId)], handleProps);
            foreach (var child in handle.Children)
            {
                if (child.ClassName == "SpecialMesh")
                {
                    var meshProps = new List<(string, object)> { ("Name", "Mesh") };
                    Copy(child, meshProps, "MeshType", "MeshId", "TextureId", "Offset", "Scale", "VertexColor");
                    EmitRec(w, AllocDynamicId(), _schema.Get("SpecialMesh"), handleId, null, meshProps);
                }
                else if (child.ClassName == "Attachment" && child.Props.GetValueOrDefault("CFrame") is CFrameVal where)
                    EmitRec(w, AllocDynamicId(), _schema.Get("Attachment"), handleId, null,
                        [("CFrame", where), ("Name", child.Props.GetValueOrDefault("Name") as string ?? "Attachment")]);
            }
            EmitRec(w, AllocDynamicId(), _schema.Get("Weld"), handleId, null, [
                ("C0", c0), ("C1", c1), ("Enabled", true), ("Part0", handleId), ("Part1", body.Id), ("Name", "AccessoryWeld"),
            ]);
        }
        static void Copy(WorldInstance from, List<(string, object)> to, params string[] names)
        {
            foreach (var name in names)
                if (from.Props.TryGetValue(name, out var value) && value is not null)
                    to.Add((name, value is string s && (name.EndsWith("Id", StringComparison.Ordinal) || name == "TextureID") ? Appearance.Normalise(s) : value));
        }

        w.WriteU8(0x00); // end of 0x83 packet
        _charPacket = w.ToArray();
        await _peer.SendReliableOrderedAsync(_charPacket, channel: 0);

        _hrpId = hrpId;
        _humId = humId;
        _charId = charId;
        _charRecord = record;
        _physics?.RegisterCharacter(_peerId, hrpId, new Vector3(cx, cy, cz));
        _physicsReady = true;
    }

    /// <summary>StarterPlayer.GameSettingsAvatar as the place saved it: 0 R6, 1 R15, otherwise the player's own choice.</summary>
    bool WantsR15(Appearance look)
    {
        int setting = _world.ServiceData.TryGetValue("StarterPlayer", out var sp) && sp.Props.TryGetValue("GameSettingsAvatar", out var v)
            ? Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture) : 2;
        if (DebugFlags.On("RYZON_FORCE_R6") || !R15Rig.EnabledHere) return false;
        return setting switch { 0 => false, 1 => true, _ => look.R15 };
    }

    /// <summary>An R15 character built from the engine's default R15 model: its parts, joints and attachments, coloured,
    /// dressed and wearing the player's accessories, which are welded to the body attachment of the same name.</summary>
    async Task SendR15CharacterAsync(JoinInfo info, uint charId, Appearance look, WorldInstance rig)
    {
        uint wsId = _world.ServiceIds["Workspace"];
        var sp = _world.SpawnPoint;
        rig = R15Look.Dress(rig, look);
        var hrpTemplate = rig.Children.First(c => c.Props.GetValueOrDefault("Name") as string == "HumanoidRootPart");
        var hrpAt = hrpTemplate.Props.GetValueOrDefault("CFrame") as CFrameVal ?? new CFrameVal(0, 0, 0);
        // the template stands with its root at hrpAt; move it so the root is at the spawn point
        float dx = sp.X - hrpAt.X, dy = sp.Y - hrpAt.Y, dz = sp.Z - hrpAt.Z;

        var ids = new Dictionary<WorldInstance, uint>();
        var byReferent = new Dictionary<string, uint>(StringComparer.Ordinal);
        void Assign(WorldInstance x)
        {
            ids[x] = x == rig ? charId : AllocDynamicId();
            if (!string.IsNullOrEmpty(x.Referent)) byReferent[x.Referent] = ids[x];
            foreach (var c in x.Children) Assign(c);
        }
        Assign(rig);

        var w = new NetWriter(16384);
        w.WriteU8(0x83);
        var record = new List<WorldInstance>();
        void EmitRec(uint id, SchemaClass cls, uint parent, IEnumerable<(string Name, object Val)>? pre, List<(string Name, object Val)> props)
        {
            var wi = new WorldInstance { Id = id, ClassName = cls.Name, ParentId = parent };
            foreach (var (k, v) in props) wi.Props[k] = v;
            record.Add(wi);
            EmitNewInstance(w, id, cls, parent, pre, props);
        }

        uint hrpId = ids[hrpTemplate], humId = 0;
        var parts = new Dictionary<string, (uint Id, CFrameVal At)>(StringComparer.Ordinal);
        var attachments = new Dictionary<string, (uint Part, CFrameVal Local)>(StringComparer.Ordinal);
        bool hasAnimator = false;

        void Emit(WorldInstance x, uint parent, WorldInstance? owner)
        {
            if (!_schema.TryGet(x.ClassName, out var cls)) return;
            string name = x.Props.GetValueOrDefault("Name") as string ?? x.ClassName;
            var props = new List<(string Name, object Val)>();
            foreach (var (k, v) in x.Props)
            {
                if (v is null || k == "Name") continue;
                object value = v;
                if (v is PendingRef pr)
                {
                    if (!byReferent.TryGetValue(pr.Referent, out var target)) continue;
                    value = target;
                }
                else if (v is string s && k is "MeshId" or "TextureID" or "TextureId") value = Appearance.Normalise(s);
                props.Add((k, value));
            }
            void Set(string key, object value) { props.RemoveAll(p => p.Name == key); props.Add((key, value)); }
            Set("Name", name);
            IEnumerable<(string, object)>? pre = null;
            bool isPart = x.ClassName is "Part" or "MeshPart";
            if (isPart && x.Props.GetValueOrDefault("CFrame") is CFrameVal at)
            {
                var moved = at with { X = at.X + dx, Y = at.Y + dy, Z = at.Z + dz };
                Set("CFrame", moved);
                Set("Anchored", false);
                if (name != "HumanoidRootPart")
                {
                    var c = look.ColorOf(R15Rig.ColorSlot(name));
                    Set("Color3uint8", c);
                }
                else Set("Transparency", 1f);
                pre = [("NetworkOwnerV3", _peerId)];
                parts[name] = (ids[x], moved);
            }
            if (x.ClassName == "Attachment" && x.Props.GetValueOrDefault("CFrame") is CFrameVal local && owner is not null
                && owner.ClassName is "Part" or "MeshPart" && !(name.EndsWith("RigAttachment", StringComparison.Ordinal)))
                attachments.TryAdd(name, (ids[owner], local));
            if (x.ClassName == "Decal" && name == "face") Set("TextureContent", look.Face ?? (x.Props.GetValueOrDefault("Texture") as string ?? "rbxasset://textures/face.png"));
            if (x.ClassName == "Humanoid")
            {
                humId = ids[x];
                Set("DisplayName", info.DisplayName);
                Set("RigType", 1);
                Set("Health_XML", 100f);
                Set("MaxHealth", 100f);
                Set("JumpPower", GetStarterPlayerFloat("CharacterJumpPower", 50f));
                Set("UseJumpPower", GetStarterPlayerBool("CharacterUseJumpPower", true));
                Set("WalkSpeed", GetStarterPlayerFloat("CharacterWalkSpeed", 16f));
            }
            if (x.ClassName == "Animator") hasAnimator = true;
            if (x == rig) { props.Clear(); props.Add(("Name", info.UserName)); props.Add(("PrimaryPart", hrpId)); }
            EmitRec(ids[x], cls, parent, pre, props);
            foreach (var child in x.Children)
                if (child.ClassName != "Vector3Value") Emit(child, ids[x], x);
        }
        // in template order: a joint may name a part sent later in this packet, as the model's PrimaryPart does
        Emit(rig, wsId, null);
        if (humId != 0 && !hasAnimator) EmitRec(AllocDynamicId(), _schema.Get("Animator"), humId, null, [("Name", "Animator")]);

        Color3Val Tint(string part) { var c = look.ColorOf(part); return new Color3Val(c.R / 255f, c.G / 255f, c.B / 255f); }
        EmitRec(AllocDynamicId(), _schema.Get("BodyColors"), charId, null, [
            ("HeadColor3", Tint("Head")), ("LeftArmColor3", Tint("Left Arm")), ("LeftLegColor3", Tint("Left Leg")),
            ("RightArmColor3", Tint("Right Arm")), ("RightLegColor3", Tint("Right Leg")), ("TorsoColor3", Tint("Torso")),
            ("Name", "Body Colors"),
        ]);
        if (look.Shirt is not null) EmitRec(AllocDynamicId(), _schema.Get("Shirt"), charId, null, [("ShirtTemplate", look.Shirt), ("Name", "Shirt")]);
        if (look.Pants is not null) EmitRec(AllocDynamicId(), _schema.Get("Pants"), charId, null, [("PantsTemplate", look.Pants), ("Name", "Pants")]);
        if (look.TShirt is not null) EmitRec(AllocDynamicId(), _schema.Get("ShirtGraphic"), charId, null, [("Graphic", look.TShirt), ("Name", "Shirt Graphic")]);

        foreach (var accessory in look.Accessories)
        {
            var handle = accessory.Children.FirstOrDefault(c => c.ClassName is "Part" or "MeshPart" && c.Props.GetValueOrDefault("Name") as string == "Handle");
            if (handle is null || !_schema.TryGet(handle.ClassName, out var handleCls)) continue;
            var own = handle.Children.FirstOrDefault(c => c.ClassName == "Attachment" && c.Props.GetValueOrDefault("Name") is string n && attachments.ContainsKey(n));
            CFrameVal c0, c1; uint bodyId; CFrameVal bodyAt;
            if (own is not null)
            {
                var (partId, local) = attachments[(string)own.Props["Name"]];
                bodyId = partId;
                bodyAt = parts.Values.First(p => p.Id == partId).At;
                c0 = own.Props.GetValueOrDefault("CFrame") as CFrameVal ?? new CFrameVal(0, 0, 0);
                c1 = local;
            }
            else
            {
                // a legacy hat: AttachmentPoint against the top of the head
                if (!parts.TryGetValue("Head", out var head)) continue;
                bodyId = head.Id; bodyAt = head.At;
                c0 = accessory.Props.GetValueOrDefault("AttachmentPoint") as CFrameVal ?? new CFrameVal(0, 0, 0);
                c1 = new CFrameVal(0, 0.5f, 0);
            }
            // what is worn on a body part is scaled as that part is
            var factor = R15Look.Factor(look, parts.FirstOrDefault(p => p.Value.Id == bodyId).Key);
            CFrameVal Scaled(CFrameVal c) => c with { X = c.X * factor.X, Y = c.Y * factor.Y, Z = c.Z * factor.Z };
            c0 = Scaled(c0);
            var held = R15Rig.Mul(R15Rig.Mul(bodyAt, c1), R15Rig.Inverse(c0));

            uint accId = AllocDynamicId(), handleId = AllocDynamicId();
            var accProps = new List<(string, object)> { ("Name", accessory.Props.GetValueOrDefault("Name") as string ?? "Accessory") };
            if (accessory.Props.GetValueOrDefault("AttachmentPoint") is CFrameVal point) accProps.Add(("AttachmentPoint", point));
            EmitRec(accId, _schema.Get("Accessory"), charId, null, accProps);
            var handleProps = new List<(string, object)> { ("Name", "Handle"), ("Anchored", false), ("CanCollide", false), ("Massless", true), ("CFrame", held) };
            foreach (var key in new[] { "size", "Color3uint8", "Material", "Transparency", "Reflectance", "shape", "MeshId", "TextureID", "InitialSize" })
                if (handle.Props.TryGetValue(key, out var value) && value is not null)
                    handleProps.Add((key, value is string s && key is "MeshId" or "TextureID" ? Appearance.Normalise(s)
                        : value is Vec3Val v && key == "size" ? new Vec3Val(v.X * factor.X, v.Y * factor.Y, v.Z * factor.Z) : value));
            EmitRec(handleId, handleCls, accId, [("NetworkOwnerV3", _peerId)], handleProps);
            foreach (var child in handle.Children)
            {
                if (child.ClassName == "SurfaceAppearance")
                {
                    var look3d = new List<(string, object)> { ("Name", "SurfaceAppearance") };
                    foreach (var key in new[] { "AlphaMode", "ColorMap", "MetalnessMap", "NormalMap", "RoughnessMap" })
                        if (child.Props.TryGetValue(key, out var value) && value is not null && value is not "")
                            look3d.Add((key, value is string s ? Appearance.Normalise(s) : value));
                    EmitRec(AllocDynamicId(), _schema.Get("SurfaceAppearance"), handleId, null, look3d);
                }
                else if (child.ClassName == "SpecialMesh")
                {
                    var meshProps = new List<(string, object)> { ("Name", "Mesh") };
                    foreach (var key in new[] { "MeshType", "MeshId", "TextureId", "Offset", "Scale", "VertexColor" })
                        if (child.Props.TryGetValue(key, out var value) && value is not null)
                            meshProps.Add((key, value is string s && key is "MeshId" or "TextureId" ? Appearance.Normalise(s)
                                : value is Vec3Val v && key is "Offset" or "Scale" ? new Vec3Val(v.X * factor.X, v.Y * factor.Y, v.Z * factor.Z) : value));
                    EmitRec(AllocDynamicId(), _schema.Get("SpecialMesh"), handleId, null, meshProps);
                }
                else if (child.ClassName == "Attachment" && child.Props.GetValueOrDefault("CFrame") is CFrameVal where)
                    EmitRec(AllocDynamicId(), _schema.Get("Attachment"), handleId, null, [("CFrame", Scaled(where)), ("Name", child.Props.GetValueOrDefault("Name") as string ?? "Attachment")]);
            }
            EmitRec(AllocDynamicId(), _schema.Get("Weld"), handleId, null, [("C0", c0), ("C1", c1), ("Enabled", true), ("Part0", handleId), ("Part1", bodyId), ("Name", "AccessoryWeld")]);
        }

        w.WriteU8(0x00);
        _charPacket = w.ToArray();
        await _peer.SendReliableOrderedAsync(_charPacket, channel: 0);
        Log.Info($"[{_peer.EndPoint}] -> 0x83 R15 character ({record.Count} instances, {look.Accessories.Count} accessories)");

        _hrpId = hrpId;
        _humId = humId;
        _charId = charId;
        _charRecord = record;
        _physics?.RegisterCharacter(_peerId, hrpId, new Vector3(sp.X, sp.Y, sp.Z));
        _physicsReady = true;
    }

    string? _voiceConnection;
    readonly HashSet<byte> _seenIgnored = new();

    /// <summary>Puts the player in this server's voice room when the website said they may use voice. The
    /// VoiceChatService switches themselves are sent with Tag(13) (see BuildPostJoinDataPacket); here we only
    /// register the member so a later VoiceChatClientVoiceCapability can open the relay room.</summary>
    async Task StartVoiceAsync(JoinInfo info, bool voiceEligible)
    {
        if (!voiceEligible || Voice.Server is not { } vb || _disconnected) return;
        _voiceConnection = vb.Join(info.UserId, this);
        if (_disconnected && Interlocked.Exchange(ref _voiceConnection, null) is { } late) vb.Leave(late);
        Log.Info($"[{_peer.EndPoint}] voice enabled for {info.UserName}");
        await Task.CompletedTask;
    }

    /// <summary>Where this player is heard from: the character as its owner last reported it; none while dead.</summary>
    public Vector3? VoicePosition() =>
        _disconnected || _humId == 0 || Volatile.Read(ref _respawnPending) != 0 ? null : _physics?.GetPeerCharacterPosition(_peerId);

    public void SendVoiceEvent(Voice.EventDef def, (byte Type, object Val)[] args)
    {
        if (_disconnected || !_world.ServiceIds.TryGetValue("VoiceChatService", out var svc) || !_schema.TryGet("VoiceChatService", out var cls)
            || !cls.EventByName.TryGetValue(def.Name, out var ev)) return;
        SendEventInvocation(svc, ev.GlobalIndex, args);
    }

    public void SendBadgeAwarded(string message, long userId, long badgeId)
    {
        if (!_world.ServiceIds.TryGetValue("BadgeService", out var svc) || !_schema.TryGet("BadgeService", out var cls)
            || !cls.EventByName.TryGetValue("BadgeAwarded", out var ev)) return;
        SendEventInvocation(svc, ev.GlobalIndex, (PropType.String, message), (PropType.Int64, userId), (PropType.Int64, badgeId));
    }

    float GetStarterPlayerFloat(string name, float fallback)
    {
        if (!_world.ServiceData.TryGetValue("StarterPlayer", out var service) ||
            !service.Props.TryGetValue(name, out var value))
            return fallback;
        return Convert.ToSingle(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    bool GetStarterPlayerBool(string name, bool fallback)
    {
        if (!_world.ServiceData.TryGetValue("StarterPlayer", out var service) ||
            !service.Props.TryGetValue(name, out var value))
            return fallback;
        return Convert.ToBoolean(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    internal static void EmitNewInstance(
        NetWriter w, uint id, SchemaClass cls, uint parentId,
        IEnumerable<(string Name, object Val)>? preProps,
        IEnumerable<(string Name, object Val)> props)
    {
        w.WriteU8(0x02);
        w.WriteRef(id);
        w.WriteU16LE(cls.Id);
        if (preProps is not null)
        {
            foreach (var (sp, val) in ResolveSorted(cls, preProps))
            {
                w.WriteU8(sp.LocalIndex);
                WriteTypedValue(w, sp.Type, val);
            }
        }
        w.WriteU8(0xFF);
        foreach (var (sp, val) in ResolveSorted(cls, props))
        {
            if (NetSchema.RefByBridge(cls.Name, sp.Type)) continue;
            w.WriteU8(sp.LocalIndex);
            WriteTypedValue(w, sp.Type, val);
        }
        w.WriteU8(0xFF);
        w.WriteRef(parentId);
    }

    static List<(SchemaProp Prop, object Val)> ResolveSorted(SchemaClass cls, IEnumerable<(string Name, object Val)> items)
    {
        var list = new List<(SchemaProp, object)>();
        foreach (var (name, val) in items)
        {
            if (cls.PropByName.TryGetValue(name, out var sp))
                list.Add((sp, val));
        }
        list.Sort((a, b) => a.Item1.LocalIndex.CompareTo(b.Item1.LocalIndex));
        return list;
    }

    static void WriteProp(NetWriter w, SchemaClass cls, string name, object value)
    {
        if (!cls.PropByName.TryGetValue(name, out var sp)) return;
        w.WriteU8(sp.LocalIndex);
        WriteTypedValue(w, sp.Type, value);
    }

    internal static void WriteTypedValue(NetWriter w, byte propType, object val)
    {
        switch (propType)
        {
            case PropType.Bool:
                w.WriteBool(val is bool b ? b : Convert.ToBoolean(val));
                break;
            case PropType.Int:
                w.WriteZigZag32(val is int i ? i : Convert.ToInt32(val));
                break;
            case PropType.Int64:
                w.WriteZigZag64(val is long l ? l : Convert.ToInt64(val));
                break;
            case PropType.Float:
                w.WriteF32LE(val is float f ? f : Convert.ToSingle(val));
                break;
            case PropType.Double:
                w.WriteF64LE(val is double d ? d : Convert.ToDouble(val));
                break;
            case PropType.Enum:
                w.WriteVarInt((ulong)(uint)(val is int ei ? ei : Convert.ToInt32(val)));
                break;
            case PropType.String:
                w.WriteString(val as string ?? "");
                break;
            case PropType.ProtectedString:
            case PropType.ProtectedStringBytecode:
                if (val is byte[] psKey && psKey.Length == 16)
                    w.WriteBytes(psKey);
                else
                    w.WriteBytes(new byte[16]);
                break;
            case PropType.CachedName:
                w.WriteCachedName(val as string ?? "");
                break;
            case PropType.ContentId:
                w.WriteContentId(val as string ?? "");
                break;
            case PropType.Content:
                w.WriteContent(val as string ?? "");
                break;
            case PropType.BrickColor:
                w.WriteVarInt((ulong)(uint)(val is int bci ? bci : Convert.ToInt32(val)));
                break;
            case PropType.Color3:
                if (val is Color3Val c3) w.WriteColor3(c3.R, c3.G, c3.B);
                else w.WriteColor3(0, 0, 0);
                break;
            case PropType.Color3uint8:
                if (val is Color3u8Val c8) w.WriteColor3uint8(c8.R, c8.G, c8.B);
                else w.WriteColor3uint8(163, 162, 165);
                break;
            case PropType.Vector2:
                if (val is Vec2Val v2) w.WriteVector2(v2.X, v2.Y);
                else if (val is Vec3Val v23) w.WriteVector2(v23.X, v23.Y);
                else w.WriteVector2(0, 0);
                break;
            case PropType.Vector3:
                if (val is Vec3Val v3) w.WriteVector3(v3.X, v3.Y, v3.Z);
                else w.WriteVector3(0, 0, 0);
                break;
            case PropType.UDim:
                if (val is UDimVal ud) w.WriteUDim(ud.Scale, ud.Offset);
                else w.WriteUDim(0, 0);
                break;
            case PropType.UDim2:
                if (val is UDim2Val ud2) w.WriteUDim2(ud2.XS, ud2.XO, ud2.YS, ud2.YO);
                else w.WriteUDim2(0, 0, 0, 0);
                break;
            case PropType.NumberRange:
                if (val is NumberRangeVal nr) w.WriteNumberRange(nr.Min, nr.Max);
                else w.WriteNumberRange(0, 0);
                break;
            case PropType.Rect2D:
                if (val is Rect2DVal r2) w.WriteRect2D(r2.MinX, r2.MinY, r2.MaxX, r2.MaxY);
                else w.WriteRect2D(0, 0, 0, 0);
                break;
            case PropType.CFrame:
                if (val is CFrameVal cf)
                    w.WriteCFrame(cf.X, cf.Y, cf.Z, cf.R00, cf.R01, cf.R02, cf.R10, cf.R11, cf.R12, cf.R20, cf.R21, cf.R22);
                else
                    w.WriteIdentityCFrame(0, 0, 0);
                break;
            case PropType.Ref:
                w.WriteRef(val is uint u ? u : 0u);
                break;
            case PropType.Tuple:
                if (val is (byte, object)[] tupleItems)
                {
                    w.WriteVarInt((ulong)tupleItems.Length);
                    foreach (var (it, iv) in tupleItems)
                    {
                        w.WriteU8(it);
                        WriteTypedValue(w, it, iv);
                    }
                }
                else
                {
                    w.WriteVarInt(0);
                }
                break;
            case PropType.DateTime:
                w.WriteU64LE((ulong)(val is long ms ? ms : Convert.ToInt64(val)));
                break;
            case PropType.NetworkOwnerV3:
                w.WriteU8(val is byte ob ? ob : (byte)Convert.ToInt32(val));
                break;
            default:
                throw new NotSupportedException($"Unsupported propType {propType}");
        }
    }
}
