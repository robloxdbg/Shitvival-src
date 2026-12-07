using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace RyzonRCC.Protocol;

/// <summary>
/// Native proximity voice: the 0.712 client's own VoiceChatService signalling, carried to the private voice relay
/// (server/voice/relay.mjs) that does WebRTC/TURN. Ported from the C++ RCC's NativeVoice/VoiceBridge.
///
/// Event names and argument types are the 0.712 client's (names present in RobloxPlayerBeta.exe, argument shapes from
/// its RTTI and the 0.735 decomp). The newer V2 and compressed-SDP forms are absent from 0.712 or need SDP compression
/// the relay does not do, so they are not declared.
///
/// Who may talk is never the client's claim: eligibility (opt-in, age, site switch) and blocks come from the website's
/// loopback voice-state endpoint, re-read every 3 s; three failed reads take everyone out of the room.
/// </summary>
public static class Voice
{
    public enum Kind { String, BinaryUserIds, Bool, Int32, Int64, MuteState, ControlPath, StringTuple }

    public sealed record EventDef(string Name, bool ClientToServer, Kind[] Args);

    public static readonly EventDef[] Events =
    [
        new("VoiceChatClientVoiceCapability", true, []),
        new("VoiceChatClientVoiceCapabilityWithConfig", true, [Kind.Int64]),
        new("ClientRetryJoinWithConfig", true, [Kind.Int64]),
        new("UpdateTurnAuthInfoRequest", true, []),
        new("PublishingHandshakeInitiated", true, [Kind.String, Kind.MuteState, Kind.String]),
        new("PublishingHandshakeInitiatedWithBothSdp", true, [Kind.String, Kind.String, Kind.MuteState, Kind.String, Kind.Int32]),
        new("SubscriptionHandshakeAcked", true, [Kind.Int64, Kind.String, Kind.BinaryUserIds, Kind.String]),
        new("PublishStateChange", true, [Kind.MuteState, Kind.String]),
        new("SubscribeStateChange", true, [Kind.MuteState, Kind.BinaryUserIds, Kind.String]),
        new("RelayCandidatesGathered", true, [Kind.ControlPath, Kind.String, Kind.Bool, Kind.String, Kind.String, Kind.Int32]),
        new("JoinedVoice", false, [Kind.String, Kind.Int64, Kind.String, Kind.String]),
        new("ReJoinedVoice", false, [Kind.String, Kind.Int64, Kind.String, Kind.String]),
        new("UserTurnAuth", false, [Kind.String, Kind.String, Kind.String, Kind.Int32, Kind.StringTuple]),
        new("PublishingHandshakeAcked", false, [Kind.String, Kind.String]),
        new("PublishingHandshakeCompleted", false, [Kind.String]),
        new("SubscriptionHandshakeInitiated", false, [Kind.String, Kind.String, Kind.Bool, Kind.String, Kind.Int64]),
        new("SubscriptionHandshakeCompleted", false, [Kind.String, Kind.Int64]),
        new("VoiceChatSubscriptionInitialBatchEmpty", false, [Kind.String]),
        new("VoiceChatplayerMuteStatusChangedEvent", false, [Kind.Int64, Kind.Bool, Kind.String]),
        new("VoiceSetupFailed", false, [Kind.ControlPath, Kind.String, Kind.String]),
    ];

    /// <summary>Server-set VoiceChatService properties that switch the client's voice on (sent only to eligible players).
    /// Order matters: the place/universe gates first, EnableDefaultVoice last so the client's default-channel
    /// trigger never fires while a gate is still false.</summary>
    public static readonly string[] EnableProperties =
        ["UseNewControlPaths", "VoiceChatEnabledForUniverseOnRcc", "VoiceChatEnabledForPlaceOnRcc", "EnableDefaultVoice"];

    public static readonly Dictionary<string, EventDef> ByName = Events.ToDictionary(e => e.Name);

    public static (byte Type, string? EnumName) SchemaType(Kind k) => k switch
    {
        Kind.String or Kind.BinaryUserIds => (PropType.String, null),
        Kind.Bool => (PropType.Bool, null),
        Kind.Int32 => (PropType.Int, null),
        Kind.Int64 => (PropType.Int64, null),
        Kind.MuteState => (PropType.Enum, "MuteState"),
        Kind.ControlPath => (PropType.Enum, "VoiceControlPath"),
        Kind.StringTuple => (PropType.Tuple, null),
        _ => throw new ArgumentOutOfRangeException(nameof(k)),
    };

    const int MaxString = 100_000;

    /// <summary>Client event arguments (as the reader decoded them; voice strings are Latin-1 so bytes survive) to the
    /// relay's JSON. Null when they break the schema's limits.</summary>
    public static JsonArray? ToJson(EventDef def, object?[] args)
    {
        if (args.Length != def.Args.Length) return null;
        var a = new JsonArray();
        for (int i = 0; i < args.Length; i++)
        {
            switch (def.Args[i])
            {
                case Kind.String:
                    if (args[i] is not string s || s.Length > MaxString) return null;
                    a.Add(s);
                    break;
                case Kind.BinaryUserIds:
                    if (args[i] is not string ids || ids.Length % 8 != 0 || ids.Length > 8000) return null;
                    a.Add(new JsonObject { ["base64"] = Convert.ToBase64String(Encoding.Latin1.GetBytes(ids)) });
                    break;
                case Kind.Bool:
                    if (args[i] is not bool b) return null;
                    a.Add(b);
                    break;
                case Kind.Int32:
                    if (args[i] is not int n) return null;
                    a.Add(n);
                    break;
                case Kind.Int64:
                    if (args[i] is not long l || Math.Abs(l) > 9007199254740991L) return null;
                    a.Add(l);
                    break;
                case Kind.MuteState or Kind.ControlPath:
                    if (args[i] is not int e || e is < 0 or > 1) return null;
                    a.Add(e);
                    break;
                default: return null;
            }
        }
        return a;
    }

    /// <summary>Relay JSON to typed event arguments for a server-to-client event; throws when it does not fit.</summary>
    public static (byte Type, object Val)[] FromJson(EventDef def, JsonArray args)
    {
        if (def.ClientToServer || args.Count != def.Args.Length) throw new FormatException("voice event shape");
        var result = new (byte, object)[args.Count];
        for (int i = 0; i < args.Count; i++)
        {
            var v = args[i] ?? throw new FormatException("voice null argument");
            result[i] = def.Args[i] switch
            {
                Kind.String => (PropType.String, Limit(v.GetValue<string>())),
                Kind.Bool => (PropType.Bool, v.GetValue<bool>()),
                Kind.Int32 => (PropType.Int, checked((int)Integer(v))),
                Kind.Int64 => (PropType.Int64, Integer(v)),
                Kind.MuteState or Kind.ControlPath => (PropType.Enum, Integer(v) is var e and >= 0 and <= 1 ? (int)e : throw new FormatException("voice enum")),
                Kind.StringTuple => (PropType.Tuple, v.AsArray().Count <= 16
                    ? v.AsArray().Select(u => ((byte)PropType.String, (object)(u!.GetValue<string>() is { Length: <= 2048 } t ? t : throw new FormatException("voice URL")))).ToArray()
                    : throw new FormatException("voice URL tuple")),
                _ => throw new FormatException("voice argument kind"),
            };
        }
        return result;
    }

    static string Limit(string s) => s.Length <= MaxString ? s : throw new FormatException("voice string limit");

    static long Integer(JsonNode v)
    {
        var d = v.GetValue<double>();
        if (!double.IsFinite(d) || Math.Floor(d) != d || Math.Abs(d) > 9007199254740991d) throw new FormatException("voice integer");
        return (long)d;
    }

    // ---- the relay bridge --------------------------------------------------------------------------------------------

    public static Bridge? Server { get; private set; }

    /// <summary>Starts the bridge when a relay key is configured (RYZON_VOICE_CONTROL_KEY, or the file in
    /// RYZON_VOICE_KEY_FILE / C:\ryzon-local\voice\voice-key.txt). RYZON_VOICE=0 turns voice off.</summary>
    public static void Start(string api)
    {
        if (Environment.GetEnvironmentVariable("RYZON_VOICE") == "0") return;
        var key = Environment.GetEnvironmentVariable("RYZON_VOICE_CONTROL_KEY");
        if (string.IsNullOrWhiteSpace(key))
        {
            var file = Environment.GetEnvironmentVariable("RYZON_VOICE_KEY_FILE") ?? @"C:\ryzon-local\voice\voice-key.txt";
            try { if (File.Exists(file)) key = File.ReadAllText(file).Trim(); } catch { key = null; }
        }
        if (key is null || key.Length < 32) { Log.Info("Voice: no relay key; native voice off"); return; }
        var url = (Environment.GetEnvironmentVariable("RYZON_VOICE_CONTROL_URL") ?? "http://127.0.0.1:5210").TrimEnd('/');
        Server = new Bridge(url, key, api.TrimEnd('/') + "/_h/gamejoin/v1/voice-state");
        Log.Info($"Voice: native proximity voice bridge to {url}");
    }

    public sealed class Bridge
    {
        sealed class Member
        {
            public required Replicator Rep;
            public long UserId;
            public bool Joined, Revoked;
            public long[] Blocked = [];
            public string Position = "null", SentPosition = "null";
            public DateTime WindowStart;
            public int EventsInWindow;
        }

        abstract record Command(string Connection);
        sealed record Add(string Connection, long UserId, Replicator Rep) : Command(Connection);
        sealed record Remove(string Connection) : Command(Connection);
        sealed record Event(string Connection, string Name, JsonArray Args) : Command(Connection);

        readonly string _url, _stateUrl;
        readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(5) };
        readonly HttpClient _site = new() { Timeout = TimeSpan.FromSeconds(5) };
        readonly string _room = "job-" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        readonly BlockingCollection<Command> _commands = new(new ConcurrentQueue<Command>(), 4096);
        readonly Dictionary<string, Member> _members = new(); // worker thread only
        bool _roomOpen;
        int _stateFailures;
        int _nextConnection;

        public Bridge(string url, string key, string stateUrl)
        {
            _url = url;
            _stateUrl = stateUrl;
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
            new Thread(Run) { IsBackground = true, Name = "voice-bridge" }.Start();
        }

        /// <summary>The website's answer for one player, for the join (blocking; called off the game loop).</summary>
        public async Task<bool> EligibleAsync(long userId)
        {
            try
            {
                var players = await StateAsync([userId]);
                return players.TryGetValue(userId, out var p) && p.Enabled;
            }
            catch (Exception e) { Log.Warn($"Voice: eligibility check failed: {e.Message}"); return false; }
        }

        public string Join(long userId, Replicator rep)
        {
            var connection = "c" + Interlocked.Increment(ref _nextConnection);
            _commands.Add(new Add(connection, userId, rep));
            return connection;
        }

        /// <summary>Never dropped: a departed player must leave the room.</summary>
        public void Leave(string connection) => _commands.Add(new Remove(connection));

        public void ClientEvent(string connection, string name, JsonArray args) => _commands.TryAdd(new Event(connection, name, args));

        async Task<Dictionary<long, (bool Enabled, long[] Blocked)>> StateAsync(IEnumerable<long> ids)
        {
            using var res = await _site.PostAsync(_stateUrl, new StringContent(new JsonObject { ["players"] = new JsonArray(ids.Select(i => (JsonNode)i).ToArray()) }.ToJsonString(), Encoding.UTF8, "application/json"));
            res.EnsureSuccessStatusCode();
            var players = JsonNode.Parse(await res.Content.ReadAsStringAsync())?["players"]?.AsArray() ?? throw new FormatException("no players in the voice state answer");
            var map = new Dictionary<long, (bool, long[])>();
            foreach (var p in players)
            {
                if (p?["userId"] is not { } id) continue;
                var blocked = p["blocked"] is JsonArray b ? b.Take(1000).Select(x => x!.GetValue<long>()).ToArray() : [];
                map[id.GetValue<long>()] = (p["enabled"]?.GetValue<bool>() == true, blocked);
            }
            return map;
        }

        string Call(HttpMethod method, string path, string body)
        {
            using var req = new HttpRequestMessage(method, _url + path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            using var res = _http.Send(req);
            var text = new StreamReader(res.Content.ReadAsStream()).ReadToEnd();
            if (!res.IsSuccessStatusCode) throw new HttpRequestException($"relay {method} answered {(int)res.StatusCode}");
            return text;
        }

        bool EnsureRoom()
        {
            if (_roomOpen) return true;
            try { Call(HttpMethod.Post, $"/rooms/{_room}", "{}"); _roomOpen = true; }
            catch (Exception e) { Log.Warn($"Voice: could not open the relay room: {e.Message}"); }
            return _roomOpen;
        }

        void Collect(string response)
        {
            if (JsonNode.Parse(response)?["events"] is not JsonArray events) return;
            foreach (var item in events)
            {
                var connection = item?["participantId"]?.GetValue<string>();
                var name = item?["event"]?.GetValue<string>();
                if (connection is null || name is null || item!["args"] is not JsonArray args) continue;
                if (!_members.TryGetValue(connection, out var m) || !m.Joined) continue;
                try
                {
                    if (!ByName.TryGetValue(name, out var def)) throw new FormatException("unknown voice event");
                    m.Rep.SendVoiceEvent(def, FromJson(def, args));
                }
                catch (Exception)
                {
                    // Arguments are not logged: they hold SDP and TURN credentials.
                    Log.Warn($"Voice: dropped a relay event ({name}) that does not match the native schema");
                }
            }
        }

        static string Ids(IEnumerable<long> ids) => "[" + string.Join(',', ids) + "]";

        void JoinRoom(string connection, Member m)
        {
            if (m.Joined || m.Revoked || !EnsureRoom()) return;
            m.SentPosition = m.Position;
            Call(HttpMethod.Post, $"/rooms/{_room}/participants/{connection}",
                $"{{\"userId\":{m.UserId},\"authorized\":true,\"consented\":true,\"position\":{m.Position},\"muted\":true,\"blocked\":{Ids(m.Blocked)}}}");
            m.Joined = true;
            Log.Info($"Voice: user {m.UserId} joined the voice room");
        }

        void LeaveRoom(string connection, Member m)
        {
            if (!m.Joined) return;
            m.Joined = false;
            try { Call(HttpMethod.Delete, $"/rooms/{_room}/participants/{connection}", "{}"); }
            catch (Exception e)
            {
                // Closing the whole room is the safe answer when one member cannot be removed.
                Log.Warn($"Voice: leave failed, closing the room: {e.Message}");
                try { Call(HttpMethod.Delete, $"/rooms/{_room}", "{}"); } catch { }
                _roomOpen = false;
                foreach (var other in _members.Values) other.Joined = false;
            }
        }

        void Handle(Command command)
        {
            switch (command)
            {
                case Add a:
                    _members[a.Connection] = new Member { Rep = a.Rep, UserId = a.UserId };
                    RefreshState();
                    return;
                case Remove r:
                    if (_members.Remove(r.Connection, out var gone)) LeaveRoom(r.Connection, gone);
                    return;
                case Event e:
                    if (!_members.TryGetValue(e.Connection, out var m)) return;
                    var now = DateTime.UtcNow;
                    if (now - m.WindowStart >= TimeSpan.FromSeconds(10)) { m.WindowStart = now; m.EventsInWindow = 0; }
                    if (++m.EventsInWindow > 100 || m.Revoked) return;
                    if (e.Name.StartsWith("VoiceChatClientVoiceCapability", StringComparison.Ordinal))
                    {
                        RefreshState(); // consent and blocks as they are now, before the player can be heard
                        if (_stateFailures != 0) return;
                        JoinRoom(e.Connection, m);
                    }
                    if (!m.Joined) return;
                    var body = new JsonObject { ["event"] = e.Name, ["args"] = e.Args };
                    Collect(Call(HttpMethod.Post, $"/rooms/{_room}/native/participants/{e.Connection}/events", body.ToJsonString()));
                    return;
            }
        }

        void RefreshState()
        {
            if (_members.Count == 0) return;
            try
            {
                var state = StateAsync(_members.Values.Select(m => m.UserId).Distinct()).GetAwaiter().GetResult();
                foreach (var (connection, m) in _members)
                {
                    var (enabled, blocked) = state.GetValueOrDefault(m.UserId);
                    if (!enabled)
                    {
                        if (!m.Revoked) Log.Info($"Voice: user {m.UserId} is not eligible (opted out, age or voice off)");
                        m.Revoked = true;
                        LeaveRoom(connection, m);
                        continue;
                    }
                    if (m.Joined && !m.Blocked.SequenceEqual(blocked))
                        Call(HttpMethod.Patch, $"/rooms/{_room}/participants/{connection}", $"{{\"blocked\":{Ids(blocked)}}}");
                    m.Blocked = blocked;
                }
                _stateFailures = 0;
            }
            catch (Exception e)
            {
                Log.Warn($"Voice: could not refresh consent and blocks: {e.Message}");
                // Without current consent and blocks nobody keeps talking.
                if (++_stateFailures >= 3)
                    foreach (var (connection, m) in _members) LeaveRoom(connection, m);
            }
        }

        void SendPositions(bool send)
        {
            foreach (var (connection, m) in _members)
            {
                var p = m.Rep.VoicePosition();
                // The relay's cutoff is 80 studs, so whole studs are precise enough. Dead or unknown = silent.
                m.Position = p is { } v && float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z) && Math.Abs(v.X) < 1e6 && Math.Abs(v.Y) < 1e6 && Math.Abs(v.Z) < 1e6
                    ? $"[{(long)Math.Round(v.X)},{(long)Math.Round(v.Y)},{(long)Math.Round(v.Z)}]" : "null";
                if (!send || !m.Joined || m.Position == m.SentPosition) continue;
                Call(HttpMethod.Patch, $"/rooms/{_room}/participants/{connection}", $"{{\"position\":{m.Position}}}");
                m.SentPosition = m.Position;
            }
        }

        void Guard(Action work)
        {
            try { work(); }
            catch (Exception e) { Log.Warn($"Voice: relay request failed: {e.Message}"); }
        }

        void Run()
        {
            var lastTick = DateTime.UtcNow; var lastState = lastTick; var lastRenew = lastTick; var lastPositions = lastTick;
            while (true)
            {
                if (_commands.TryTake(out var first, 100))
                {
                    Guard(() => Handle(first));
                    while (_commands.TryTake(out var more)) Guard(() => Handle(more));
                }
                var now = DateTime.UtcNow;
                bool active = _members.Values.Any(m => m.Joined);
                if (now - lastState >= TimeSpan.FromSeconds(3)) { lastState = now; Guard(RefreshState); }
                if (now - lastPositions >= TimeSpan.FromMilliseconds(200)) { lastPositions = now; Guard(() => SendPositions(active)); }
                if (active && now - lastTick >= TimeSpan.FromMilliseconds(500))
                {
                    lastTick = now;
                    Guard(() => Collect(Call(HttpMethod.Post, $"/rooms/{_room}/native/tick", "{}")));
                }
                if (_roomOpen && now - lastRenew >= TimeSpan.FromSeconds(60))
                {
                    lastRenew = now;
                    try { Call(HttpMethod.Patch, $"/rooms/{_room}", "{}"); }
                    catch (Exception e)
                    {
                        Log.Warn($"Voice: relay room lost: {e.Message}");
                        _roomOpen = false;
                        foreach (var m in _members.Values) m.Joined = false;
                    }
                }
            }
        }
    }
}
