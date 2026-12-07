namespace RyzonRCC.Protocol;

/// <summary>
/// Temporary development switches. A flag is on when the environment variable of the same name is
/// "1" or when a file named <c>&lt;name&gt;.flag</c> sits next to the executable. The file form is
/// handy because job processes are started by the website and do not inherit a shell's environment.
/// </summary>
public static class DebugFlags
{
    public static bool On(string name)
    {
        if (Environment.GetEnvironmentVariable(name) == "1") return true;
        try
        {
            return File.Exists(Path.Combine(AppContext.BaseDirectory, name + ".flag"));
        }
        catch
        {
            return false;
        }
    }
}
