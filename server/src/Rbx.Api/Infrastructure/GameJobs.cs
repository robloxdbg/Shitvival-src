using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;

namespace Rbx.Api.Infrastructure;

public class GameJob
{
    public Guid Id { get; init; }
    public long PlaceId { get; init; }
    public int Port { get; init; }
    
    public long? PrivateId { get; init; }
    public Process? Process { get; init; }
    /// <summary>Owned by the arbiter: it keeps running when the website restarts.</summary>
    public bool Arbitrated { get; init; }
    public DateTime Started { get; init; } = DateTime.UtcNow;
    public DateTime LastBeat { get; set; }
    
    public DateTime LastBusy { get; set; } = DateTime.UtcNow;
    public long[] Players { get; set; } = [];
}







public class GameJobs(IConfiguration config, ILogger<GameJobs> log) : BackgroundService
{
    TimeSpan IdleLimit => TimeSpan.FromMinutes(Math.Max(1, config.GetValue("Rcc:IdleMinutes", 3)));
    int MaxJobs => Math.Clamp(config.GetValue("Rcc:MaxJobs", 6), 1, 40);
    readonly object _gate = new();
    readonly List<GameJob> _jobs = [];
    
    readonly HashSet<string> _broken = [];
    readonly Dictionary<Guid, string> _files = [];

    public static bool Listening(int port) => IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(l => l.Port == port);

    
    public IReadOnlyList<GameJob> For(long placeId)
    {
        lock (_gate)
        {
            foreach (var dead in _jobs.Where(j => j.Process is { HasExited: true }).ToList())
            {
                if (dead.LastBeat == default && dead.Process!.ExitTime - dead.Process.StartTime < TimeSpan.FromSeconds(30) && _files.TryGetValue(dead.Id, out var file))
                    _broken.Add(file);
                _jobs.Remove(dead);
            }
            return _jobs.Where(j => j.PlaceId == placeId && j.PrivateId is null).ToList();
        }
    }

    public int Playing(long placeId) => For(placeId).Sum(j => j.Players.Length);

    /// <summary>Players in every running server (public and private), by place.</summary>
    public Dictionary<long, int> PlayersByPlace()
    {
        lock (_gate)
        {
            For(0);   // drops servers that have exited
            return _jobs.GroupBy(j => j.PlaceId).ToDictionary(g => g.Key, g => g.Sum(j => j.Players.Length));
        }
    }

    public GameJob? Private(long privateId)
    {
        lock (_gate) { For(0); return _jobs.FirstOrDefault(j => j.PrivateId == privateId); }
    }

    
    public IReadOnlyList<GameJob> All(long placeId)
    {
        lock (_gate) return For(placeId).Concat(_jobs.Where(j => j.PlaceId == placeId && j.PrivateId is not null)).ToList();
    }

    
    
    public GameJob? Join(long placeId, int maxPlayers, string? placeFile, Guid? wanted, string dataStores, long? privateId = null)
    {
        lock (_gate)
        {
            if (privateId is { } room)
            {
                var own = Private(room) ?? (placeFile is not null && !_broken.Contains(placeFile) ? Start(placeId, placeFile, room, dataStores) : null);
                if (own is not null) own.LastBusy = DateTime.UtcNow;
                return own is not null && own.Players.Length >= maxPlayers ? null : own;
            }
            var live = For(placeId);
            var job = wanted is { } id ? live.FirstOrDefault(j => j.Id == id)
                : live.FirstOrDefault(j => j.Players.Length < maxPlayers);
            if (job is null && wanted is null && placeFile is not null && !_broken.Contains(placeFile))
                job = Start(placeId, placeFile, null, dataStores);
            if (job is not null) job.LastBusy = DateTime.UtcNow;
            return job;
        }
    }

    GameJob? Start(long placeId, string placeFile, long? privateId = null, string? dataStores = null)
    {
        // every job runs RyzonRCC, nothing else
        var exe = RyzonRcc.Executable(config);
        if (exe is null)
        {
            log.LogError("no game server for place {Place}: RyzonRCC is not built at {Exe}", placeId, RyzonRcc.Describe(config));
            return null;
        }
        if (!File.Exists(placeFile)) return null;
        if (_jobs.Count >= MaxJobs) return null;
        var first = config.GetValue("Rcc:FirstJobPort", 53640);
        var port = Enumerable.Range(first, MaxJobs + 10).FirstOrDefault(p => _jobs.All(j => j.Port != p) && !Listening(p));
        if (port == 0) return null;
        var start = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { $"-gameport:{port}", $"-controlport:{port + 11500}", $"-placeid:{placeId}", $"-place:{placeFile}", $"-logdir:logs\\jobs\\{placeId}" })
            start.ArgumentList.Add(a);
        
        if (dataStores is not null) start.Environment["RYZON_DATASTORE_DIR"] = dataStores;
        if (StartWithArbiter(placeId, placeFile, port, privateId, dataStores) is { } arbitrated) return arbitrated;
        try
        {
            var job = new GameJob { Id = Guid.NewGuid(), PlaceId = placeId, Port = port, Process = Process.Start(start), PrivateId = privateId };
            _jobs.Add(job); _files[job.Id] = placeFile;
            log.LogInformation("job {Job} started for place {Place} on port {Port}", job.Id, placeId, port);
            return job;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            log.LogError(e, "could not start a job for place {Place}", placeId);
            return null;
        }
    }

    
    public (long PlaceId, long[] Joined, long[] Stayed, TimeSpan Since)? Beat(int port, long[] players)
    {
        lock (_gate)
        {
            var job = _jobs.FirstOrDefault(j => j.Port == port);
            if (job is null) return null;
            var now = DateTime.UtcNow;
            var since = job.LastBeat == default || now - job.LastBeat > TimeSpan.FromMinutes(1) ? TimeSpan.Zero : now - job.LastBeat;
            var joined = players.Except(job.Players).ToArray();
            var stayed = players.Intersect(job.Players).ToArray();
            job.Players = players; job.LastBeat = now;
            if (players.Length > 0) job.LastBusy = now;
            return (job.PlaceId, joined, stayed, since);
        }
    }

    
    /// <summary>The running job listening on this game port, if any.</summary>
    public GameJob? ByPort(int port)
    {
        lock (_gate) return _jobs.FirstOrDefault(j => j.Port == port);
    }

    public bool Leave(long userId)
    {
        lock (_gate)
        {
            var left = false;
            foreach (var job in _jobs.Where(j => j.Players.Contains(userId)))
            {
                job.Players = job.Players.Where(p => p != userId).ToArray();
                left = true;
            }
            return left;
        }
    }

    public bool Shutdown(long placeId, Guid id)
    {
        lock (_gate)
        {
            var job = _jobs.FirstOrDefault(j => j.Id == id && j.PlaceId == placeId);
            if (job is null) return false;
            Kill(job); _jobs.Remove(job);
            return true;
        }
    }

    void Kill(GameJob job)
    {
        try
        {
            if (job.Process is not { HasExited: false } process) return;
            if (job.Arbitrated && Arbiter(HttpMethod.Delete, $"jobs/{job.Id}") is { IsSuccessStatusCode: true }) return;
            // ask first, so the game's scripts can save; kill only if it has not exited in time
            if (OperatingSystem.IsWindows() && EventWaitHandle.TryOpenExisting($"RyzonRCC-stop-{process.Id}", out var stop))
            {
                using (stop) stop.Set();
                _ = Task.Run(async () =>
                {
                    using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    try { await process.WaitForExitAsync(limit.Token); }
                    catch (OperationCanceledException) { ForceKill(job); }
                    catch (InvalidOperationException) { }
                });
                return;
            }
            ForceKill(job);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { log.LogWarning(e, "stopping job {Job}", job.Id); }
    }

    void ForceKill(GameJob job)
    {
        try { if (job.Process is { HasExited: false }) job.Process.Kill(true); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { log.LogWarning(e, "stopping job {Job}", job.Id); }
    }

    // ---- the RCC arbiter (RccArbiter): Rcc:Arbiter is its address; without it the website runs the servers itself ----

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };
    sealed record ArbiterJob(Guid Id, long PlaceId, int Port, long? PrivateId, string PlaceFile, int Pid);

    HttpResponseMessage? Arbiter(HttpMethod method, string path, object? body = null)
    {
        if (config["Rcc:Arbiter"] is not { Length: > 0 } url || config["Rcc:ArbiterTokenFile"] is not { Length: > 0 } file) return null;
        try
        {
            using var request = new HttpRequestMessage(method, url.TrimEnd('/') + "/" + path);
            request.Headers.Add("X-Arbiter-Token", File.ReadAllText(file).Trim());
            if (body is not null) request.Content = System.Net.Http.Json.JsonContent.Create(body);
            return Http.Send(request);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            log.LogWarning("the RCC arbiter did not answer: {Error}", e.Message);
            return null;
        }
    }

    static T? Body<T>(HttpResponseMessage response) =>
        System.Text.Json.JsonSerializer.Deserialize<T>(response.Content.ReadAsStream(), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));

    GameJob? Track(ArbiterJob found)
    {
        try
        {
            var process = Process.GetProcessById(found.Pid);
            _ = process.Handle;   // held now, so that its exit can still be read later
            var job = new GameJob { Id = found.Id, PlaceId = found.PlaceId, Port = found.Port, PrivateId = found.PrivateId, Process = process, Arbitrated = true };
            _jobs.Add(job); _files[job.Id] = found.PlaceFile;
            return job;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    GameJob? StartWithArbiter(long placeId, string placeFile, int port, long? privateId, string? dataStores)
    {
        using var response = Arbiter(HttpMethod.Post, "jobs", new
        {
            id = Guid.NewGuid(), placeId, port, privateId, placeFile = Path.GetFullPath(placeFile),
            dataStores = dataStores is null ? null : Path.GetFullPath(dataStores),
        });
        if (response is not { IsSuccessStatusCode: true } || Body<ArbiterJob>(response) is not { } started) return null;
        var job = Track(started);
        if (job is not null) log.LogInformation("job {Job} started by the arbiter for place {Place} on port {Port}", job.Id, placeId, port);
        return job;
    }

    /// <summary>Takes back the servers that kept running while the website was down.</summary>
    void Adopt()
    {
        using var response = Arbiter(HttpMethod.Get, "jobs");
        if (response is not { IsSuccessStatusCode: true } || Body<ArbiterJob[]>(response) is not { } running) return;
        lock (_gate)
            foreach (var found in running)
                if (_jobs.All(j => j.Id != found.Id) && Track(found) is { } job)
                    log.LogInformation("job {Job} for place {Place} on port {Port} is still running", job.Id, job.PlaceId, job.Port);
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        Adopt();
        return base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(20), stop);
                lock (_gate)
                    
                    foreach (var job in _jobs.Where(j => j.Process is { HasExited: false } && DateTime.UtcNow - j.LastBusy > IdleLimit).ToList())
                    {
                        Kill(job); _jobs.Remove(job);
                    }
            }
        }
        catch (OperationCanceledException) { }
        finally { lock (_gate) foreach (var job in _jobs.Where(j => !j.Arbitrated)) Kill(job); }
    }
}
