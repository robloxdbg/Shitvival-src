using System.Text;

namespace RyzonRCC;

/// <summary>Writes to the console and to &lt;logdir&gt;/rcc-&lt;port&gt;.log.</summary>
public static class Log
{
    static readonly object Gate = new();
    static StreamWriter? _file;

    public static void Open(string dir, int port)
    {
        Directory.CreateDirectory(dir);
        _file = new StreamWriter(Path.Combine(dir, $"rcc-{port}.log"), append: false, Encoding.UTF8) { AutoFlush = true };
    }

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message) => Write("ERR ", message);

    static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} {level} {message}";
        lock (Gate)
        {
            Console.WriteLine(line);
            _file?.WriteLine(line);
        }
    }

    /// <summary>Hex dump of the first <paramref name="max"/> bytes.</summary>
    public static string Hex(ReadOnlySpan<byte> data, int max = 96)
    {
        var n = Math.Min(data.Length, max);
        var sb = new StringBuilder(n * 3 + 16);
        for (var i = 0; i < n; i++) { if (i > 0) sb.Append(' '); sb.Append(data[i].ToString("x2")); }
        if (data.Length > n) sb.Append($" ... ({data.Length} bytes)");
        return sb.ToString();
    }
}
