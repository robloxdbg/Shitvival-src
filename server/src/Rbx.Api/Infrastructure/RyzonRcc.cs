namespace Rbx.Api.Infrastructure;

/// <summary>
/// The only game server the API starts: RyzonRCC, the C# server in the repository's <c>RyzonRCC</c> folder.
/// Its folder comes from <c>Rcc:Root</c>, or else from the checkout the API runs from; the executable is always
/// that project's Release build, and the server key the join script hands out is always that project's own.
/// </summary>
public static class RyzonRcc
{
    public const string ExeName = "RyzonRCCService.exe";
    static readonly string BuildDir = Path.Combine("bin", "Release", "net8.0");

    /// <summary>The RyzonRCC project folder, or null when none is found.</summary>
    public static string? Root(IConfiguration config)
    {
        var configured = config["Rcc:Root"];
        if (!string.IsNullOrWhiteSpace(configured))
            return IsProject(configured) ? Path.GetFullPath(configured) : null;
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "RyzonRCC");
                if (IsProject(candidate)) return candidate;
            }
        }
        return null;
    }

    /// <summary>RyzonRCCService.exe of the RyzonRCC build, or null when it has not been built.</summary>
    public static string? Executable(IConfiguration config)
    {
        var root = Root(config);
        if (root is null) return null;
        var exe = Path.Combine(root, BuildDir, ExeName);
        // a .NET apphost sits next to its managed assembly: anything without RyzonRCCService.dll is not RyzonRCC
        return File.Exists(exe) && File.Exists(Path.ChangeExtension(exe, ".dll")) ? exe : null;
    }

    /// <summary>The RyzonRCC server's public key (keys\server.pub), or null when it has not been made yet.</summary>
    public static string? PublicKeyFile(IConfiguration config)
    {
        var root = Root(config);
        var file = root is null ? null : Path.Combine(root, "keys", "server.pub");
        return file is not null && File.Exists(file) ? file : null;
    }

    /// <summary>Where the API looks, for error messages.</summary>
    public static string Describe(IConfiguration config) =>
        Root(config) is { } root ? Path.Combine(root, BuildDir, ExeName)
        : string.IsNullOrWhiteSpace(config["Rcc:Root"]) ? "RyzonRCC (no RyzonRCC folder above the API)"
        : $"{config["Rcc:Root"]} (Rcc:Root is not a RyzonRCC project folder)";

    static bool IsProject(string dir) => File.Exists(Path.Combine(dir, "RyzonRCC.csproj"));
}
