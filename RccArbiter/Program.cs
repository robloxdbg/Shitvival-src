// The RCC arbiter: owns the game server processes, so that restarting the website does not end the games people are
// playing. The website asks it to start and stop servers and takes the running ones back after a restart.
//
// Loopback only, and every call carries the token in ARBITER_TOKEN_FILE. The caller never chooses what runs: the
// executable is ARBITER_EXE, and place and data store paths must lie inside ARBITER_UPLOADS.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

string Required(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v
    ? v : throw new InvalidOperationException(name + " is not set");

var exe = Path.GetFullPath(Required("ARBITER_EXE"));
var uploads = Path.GetFullPath(Required("ARBITER_UPLOADS")).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
var tokenFile = Required("ARBITER_TOKEN_FILE");
var url = Environment.GetEnvironmentVariable("ARBITER_URL") is { Length: > 0 } u ? u : "http://127.0.0.1:12100";
if (!new Uri(url).IsLoopback) throw new InvalidOperationException("the arbiter only listens on loopback");

if (!File.Exists(tokenFile)) File.WriteAllText(tokenFile, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
var token = Encoding.ASCII.GetBytes(File.ReadAllText(tokenFile).Trim());

var jobs = new ConcurrentDictionary<Guid, (JobInfo Info, Process Process)>();
var stateFile = Path.Combine(AppContext.BaseDirectory, "jobs.json");
var save = new object();

void Save()
{
    lock (save) File.WriteAllText(stateFile, JsonSerializer.Serialize(jobs.Values.Select(j => j.Info).ToArray()));
}

// servers that outlived a previous arbiter are taken back, if the process id still belongs to the same program
if (File.Exists(stateFile))
    foreach (var info in JsonSerializer.Deserialize<JobInfo[]>(File.ReadAllText(stateFile)) ?? [])
    {
        try
        {
            var p = Process.GetProcessById(info.Pid);
            if (string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)) jobs[info.Id] = (info, p);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

bool Inside(string path) => Path.GetFullPath(path).StartsWith(uploads, StringComparison.OrdinalIgnoreCase);

void Forget()
{
    var dead = jobs.Where(j => j.Value.Process.HasExited).Select(j => j.Key).ToList();
    foreach (var id in dead) jobs.TryRemove(id, out _);
    if (dead.Count > 0) Save();
}

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls(url);
var app = builder.Build();

app.Use(async (context, next) =>
{
    var given = Encoding.ASCII.GetBytes(context.Request.Headers["X-Arbiter-Token"].ToString());
    if (!CryptographicOperations.FixedTimeEquals(given, token)) { context.Response.StatusCode = 401; return; }
    await next();
});

app.MapGet("/jobs", () => { Forget(); return jobs.Values.Select(j => j.Info).ToArray(); });

app.MapPost("/jobs", (StartRequest r) =>
{
    Forget();
    if (r.Port is < 1024 or > 65000 || r.PlaceId <= 0 || !Inside(r.PlaceFile) || !File.Exists(r.PlaceFile)
        || r.DataStores is not null && !Inside(r.DataStores))
        return Results.BadRequest();
    if (jobs.Values.Any(j => j.Info.Port == r.Port)) return Results.Conflict();
    var start = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false, CreateNoWindow = true };
    foreach (var a in new[] { $"-gameport:{r.Port}", $"-controlport:{r.Port + 11500}", $"-placeid:{r.PlaceId}", $"-place:{r.PlaceFile}", $"-logdir:logs\\jobs\\{r.PlaceId}" })
        start.ArgumentList.Add(a);
    if (r.DataStores is not null) start.Environment["RYZON_DATASTORE_DIR"] = r.DataStores;
    var process = Process.Start(start)!;
    var info = new JobInfo(r.Id, r.PlaceId, r.Port, r.PrivateId, r.PlaceFile, process.Id);
    jobs[r.Id] = (info, process);
    Save();
    app.Logger.LogInformation("job {Job} started for place {Place} on port {Port}", r.Id, r.PlaceId, r.Port);
    return Results.Ok(info);
});

// asks the server to stop, so the game's scripts can save; kills it only if it has not exited in time
app.MapDelete("/jobs/{id:guid}", (Guid id) =>
{
    if (!jobs.TryRemove(id, out var job)) return Results.NotFound();
    Save();
    _ = Task.Run(async () =>
    {
        var asked = false;
        if (OperatingSystem.IsWindows() && EventWaitHandle.TryOpenExisting($"RyzonRCC-stop-{job.Info.Pid}", out var stop))
            using (stop) asked = stop.Set();
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(asked ? 10 : 0));
            await job.Process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException) { if (!job.Process.HasExited) job.Process.Kill(true); }
        app.Logger.LogInformation("job {Job} stopped", id);
    });
    return Results.Ok();
});

app.Run();

record StartRequest(Guid Id, long PlaceId, int Port, long? PrivateId, string PlaceFile, string? DataStores);
record JobInfo(Guid Id, long PlaceId, int Port, long? PrivateId, string PlaceFile, int Pid);
