using System.Diagnostics;
using System.Reflection;

namespace Impulsum16;

// The same exe started with --server runs the FUT server, so no second file is needed.
static class ServerHost
{
    public static void Run(string[] args)
    {
        string home = Environment.GetEnvironmentVariable("IMPULSUM_HOME") ?? AppContext.BaseDirectory;
        var log = TextWriter.Synchronized(new StreamWriter(Path.Combine(home, "server.log"), false) { AutoFlush = true });
        Console.SetOut(log); Console.SetError(log);
        // close with the launcher, so no server is left holding the ports
        if (args.Length > 1 && int.TryParse(args[1], out var pid))
            new Thread(() => { try { Process.GetProcessById(pid).WaitForExit(); } catch { } Environment.Exit(0); }) { IsBackground = true }.Start();
        try
        {
            var main = Assembly.Load("LocalFUT16").EntryPoint!;
            main.Invoke(null, new object?[] { Array.Empty<string>() });
        }
        catch (Exception e) { Console.WriteLine(e); Environment.Exit(1); }
    }

    // unpack game data (not code, not certs) into AppData, once per build
    public static void Unpack(string home)
    {
        Directory.CreateDirectory(home);
        string stampFile = Path.Combine(home, "build.txt");
        string stamp = File.GetLastWriteTimeUtc(Environment.ProcessPath!).Ticks.ToString();
        if (File.Exists(stampFile) && File.ReadAllText(stampFile) == stamp) return;
        var asm = typeof(ServerHost).Assembly;
        foreach (var name in asm.GetManifestResourceNames())
        {
            if (!name.StartsWith("data/")) continue;
            string dest = Path.Combine(home, name.Substring(5).Replace('\\', '/'));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using var src = asm.GetManifestResourceStream(name)!;
            using var dst = File.Create(dest);
            src.CopyTo(dst);
        }
        File.WriteAllText(stampFile, stamp);
    }
}
