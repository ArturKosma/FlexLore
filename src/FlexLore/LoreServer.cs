using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace FlexLore;

/// <summary>
/// Starts the Lore server before a lore command when the repository's server is on this PC and isn't up,
/// at sign-in (<c>--start-server</c>), and stops it (<c>--stop-server</c>).
/// It runs as <c>loreserver.exe --config &lt;LORE_CONFIG_PATH&gt;</c> in the background, with a console
/// but no window, and outlives FlexLore. Stopping sends it Ctrl+C, as when it was stopped by hand.
/// </summary>
static class LoreServer
{
    // The port the server listens on when its config names none, and so the one lore:// means without a port.
    const int DefaultPort = 41337;

    // The store can be on a slow disk (30 seconds to open its port has been seen), so a starting server gets a while.
    static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(2);
    // A server that fails to start (a bad config) closes at once; this long with no process means it did.
    static readonly TimeSpan ExitGrace = TimeSpan.FromSeconds(5);

    static readonly object gate = new();
    static readonly Dictionary<string, int> ports = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Why the server could not be started, or null. A failed start is not tried again by this FlexLore.</summary>
    public static string Failure { get; private set; }

    /// <summary>
    /// Starts the server for <paramref name="root"/> if it belongs on this PC and nothing listens on its port yet,
    /// and waits until it does. Returns <see cref="Failure"/>. <paramref name="onLine"/> hears what it does.
    /// </summary>
    public static string EnsureRunning(string root, Action<string> onLine = null)
    {
        int port = LocalPort(root);
        if (port == 0 || IsListening(port)) return null;
        lock (gate)
        {
            if (IsListening(port)) return Failure = null;
            if (Failure != null) return Failure;
            // Several FlexLore windows can start at once: one starts the server, the others wait for it here.
            using var mutex = new Mutex(false, "FlexLore-server-" + port);
            bool owned;
            try
            {
                owned = mutex.WaitOne(StartTimeout + ExitGrace);
            }
            catch (AbandonedMutexException)
            {
                owned = true; // a FlexLore that held it was closed
            }
            try
            {
                if (IsListening(port)) return null;
                Failure = Start(port, onLine);
                return Failure;
            }
            finally
            {
                if (owned) mutex.ReleaseMutex();
            }
        }
    }

    /// <summary>True when the repository's server is on this PC and down, so the next lore command will first start it.</summary>
    public static bool WillStart(string root)
    {
        int port = LocalPort(root);
        return port != 0 && Failure == null && !IsListening(port);
    }

    /// <summary>The port of the repository's server if it is on this PC, else 0.</summary>
    static int LocalPort(string root)
    {
        lock (ports)
        {
            if (!ports.TryGetValue(root, out int port)) ports[root] = port = ReadLocalPort(root);
            return port;
        }
    }

    static readonly Regex RemoteUrl = new(@"^\s*remote_url\s*=\s*""([^""]*)""", RegexOptions.Multiline);

    // `lore repository info` needs the server itself, so the address comes from the repository's own config.
    static int ReadLocalPort(string root)
    {
        string config;
        try
        {
            config = File.ReadAllText(Path.Combine(root, ".lore", "config.toml"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
        var m = RemoteUrl.Match(config);
        // IsLoopback: localhost, 127.x.x.x or [::1]. A server on another PC is not FlexLore's to start.
        if (!m.Success || !Uri.TryCreate(m.Groups[1].Value, UriKind.Absolute, out var uri) || !uri.IsLoopback) return 0;
        return uri.Port > 0 ? uri.Port : DefaultPort;
    }

    // Lore talks gRPC over TCP; reading the listener table doesn't knock on the server like a connection would.
    static bool IsListening(int port) =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port);

    static bool ProcessRunning()
    {
        var found = Process.GetProcessesByName("loreserver");
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    /// <summary>For sign-in: starts the server in the background unless it runs already, without waiting for it. Returns why not, or null.</summary>
    public static string StartInBackground() => ProcessRunning() ? null : Launch();

    static string Start(int port, Action<string> onLine)
    {
        if (ProcessRunning())
        {
            // Already starting (at sign-in, by hand or by another program): just wait for it.
            onLine?.Invoke("Waiting for the Lore server to start…");
        }
        else
        {
            onLine?.Invoke("Starting the Lore server…");
            string problem = Launch();
            if (problem != null) return problem;
        }

        var clock = Stopwatch.StartNew();
        bool seen = false;
        while (clock.Elapsed < StartTimeout)
        {
            Thread.Sleep(250);
            if (IsListening(port))
            {
                onLine?.Invoke("The Lore server is up.");
                return null;
            }
            if (ProcessRunning()) seen = true;
            else if (seen || clock.Elapsed > ExitGrace)
                return "The Lore server closed right after starting. Start it by hand to see why.";
        }
        return $"The Lore server started but didn't open port {port} within {StartTimeout.TotalSeconds:0} seconds.";
    }

    /// <summary>Starts loreserver.exe in the background and returns at once. Returns why it couldn't, or null.</summary>
    static string Launch()
    {
        string exe = Lore.FindTool("loreserver.exe");
        if (exe == null)
            return @"The Lore server isn't running, and FlexLore can't find loreserver.exe in %USERPROFILE%\bin or on PATH to start it.";
        string config = Environment.GetEnvironmentVariable("LORE_CONFIG_PATH");
        // Explorer may have started FlexLore before the variable was set, so look at the saved one too.
        if (string.IsNullOrWhiteSpace(config)) config = Environment.GetEnvironmentVariable("LORE_CONFIG_PATH", EnvironmentVariableTarget.User);
        if (string.IsNullOrWhiteSpace(config))
            return "The Lore server isn't running. To have FlexLore start it, set LORE_CONFIG_PATH to the server's config folder.";
        config = Environment.ExpandEnvironmentVariables(config.Trim().Trim('"'));
        if (!Directory.Exists(config))
            return $"The Lore server isn't running, and its config folder (LORE_CONFIG_PATH) doesn't exist:\n{config}";

        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = config,
            UseShellExecute = false,
            // A console of its own but no window: nothing shows, and Stop can still send it Ctrl+C.
            // Its output isn't redirected, so the server never writes into a pipe that closes with FlexLore.
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("--config");
        psi.ArgumentList.Add(config);
        try
        {
            using var server = Process.Start(psi);
        }
        catch (Exception ex)
        {
            return "FlexLore couldn't start the Lore server: " + ex.Message;
        }
        return null;
    }

    // How long a stopping server gets to save its store and close.
    static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Stops every running Lore server the way Ctrl+C in its window did, so it saves its store before closing.
    /// Returns false, with the reason in <paramref name="message"/>, if one could not be stopped.
    /// </summary>
    public static bool Stop(out string message)
    {
        var servers = Process.GetProcessesByName("loreserver");
        if (servers.Length == 0)
        {
            message = "The Lore server isn't running.";
            return true;
        }
        try
        {
            foreach (var server in servers)
            {
                // Ctrl+C goes to everything on a console, so join the server's (FlexLore has none of its own)
                // and ignore the signal here.
                FreeConsole();
                if (!AttachConsole((uint)server.Id))
                {
                    message = $"Can't reach the Lore server (process {server.Id}) to stop it: Windows error {Marshal.GetLastWin32Error()}.";
                    return false;
                }
                SetConsoleCtrlHandler(IntPtr.Zero, true);
                bool sent = GenerateConsoleCtrlEvent(CtrlCEvent, 0);
                int error = Marshal.GetLastWin32Error();
                Thread.Sleep(100); // let the signal reach the server before leaving its console
                FreeConsole();
                if (!sent)
                {
                    message = $"Can't send Ctrl+C to the Lore server: Windows error {error}.";
                    return false;
                }
                if (!server.WaitForExit(StopTimeout))
                {
                    message = $"The Lore server didn't stop within {StopTimeout.TotalSeconds:0} seconds. It is still running.";
                    return false;
                }
            }
        }
        finally
        {
            foreach (var server in servers) server.Dispose();
        }
        message = "The Lore server stopped.";
        return true;
    }

    const uint CtrlCEvent = 0;

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool AttachConsole(uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool FreeConsole();

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetConsoleCtrlHandler(IntPtr handler, bool add);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GenerateConsoleCtrlEvent(uint ctrlEvent, uint processGroupId);
}
