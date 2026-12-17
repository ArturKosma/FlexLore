using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FlexLore;

/// <summary>One JSON line printed by <c>lore -j</c>: {"tagName": ..., "data": ...}.</summary>
sealed class LoreEvent
{
    public string Tag;
    public JsonElement Data;
}

sealed class LoreResult
{
    public int ExitCode;
    public readonly List<LoreEvent> Events = new();
    public string Error = "";
    public bool Ok => ExitCode == 0;

    public JsonElement? First(string tag)
    {
        foreach (var e in Events)
            if (e.Tag == tag) return e.Data;
        return null;
    }
}

/// <summary>A changed path reported by <c>lore status --scan</c>.</summary>
sealed class Change
{
    public string Path = "", Action = "", Type = "", FromPath = "";
    public long Size;
    public bool Staged, Conflict;

    public bool IsDirectory => Type == "directory";

    /// <summary>The kind of change, as AppIcon.ChangeKinds names it: new, changed, deleted, moved, copied or conflict.</summary>
    // Lore reports a modified file as action "keep" with its dirty flag set.
    public string Kind => Conflict ? "conflict" : Action switch
    {
        "add" => "new",
        "delete" => "deleted",
        "move" => "moved",
        "copy" => "copied",
        _ => "changed",
    };

    public string Status => Conflict ? "Conflict" : Action switch
    {
        "add" => "New",
        "delete" => "Deleted",
        "move" => "Moved",
        "copy" => "Copied",
        _ => "Changed",
    };
}

sealed class RepoState
{
    public string BranchName = "";
    public long Revision, RemoteRevision;
    public bool RemoteAvailable, RemoteAhead, LocalAhead;
    public readonly List<Change> Changes = new();
}

/// <summary>One revision of a file, from <c>lore file history</c>.</summary>
sealed class FileRevision
{
    public string Signature = "", Action = "", Address = "", FromPath = "";
    public long Number, Size;
    public DateTime? Date;
    public string Message = "";

    // The address is "<content hash>-<context>"; `lore file info` reports the on-disk file's hash as localHash.
    public string ContentHash => Address.Split('-')[0];

    /// <summary>The kind of change this revision made, as AppIcon.ChangeKinds names it; "" for a whole-project revision.</summary>
    public string Kind => Action switch
    {
        "add" => "new",
        "delete" => "deleted",
        "move" => "moved",
        "copy" => "copied",
        "" => "",
        _ => "changed",
    };
}

sealed class RepoInfo
{
    public string Name = "", RemoteUrl = "";
}

/// <summary>Runs the lore CLI and reads its JSON output.</summary>
static class Lore
{
    public static readonly string Exe = FindTool("lore.exe") ?? "lore.exe";

    /// <summary>A Lore program (lore.exe, loreserver.exe) in %USERPROFILE%\bin or on PATH; null if neither has it.</summary>
    public static string FindTool(string name)
    {
        // Epic's install script puts lore.exe and loreserver.exe in %USERPROFILE%\bin.
        string installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "bin", name);
        if (File.Exists(installed)) return installed;
        foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                string candidate = Path.Combine(dir.Trim(), name);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    /// <summary>The folder holding <c>.lore</c> at or above <paramref name="path"/>, or null.</summary>
    public static string FindRepositoryRoot(string path)
    {
        string dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
        while (!string.IsNullOrEmpty(dir))
        {
            if (Directory.Exists(Path.Combine(dir, ".lore"))) return dir;
            dir = Path.GetDirectoryName(dir);
        }
        return null;
    }

    public static string RepoKey(string root) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root.ToLowerInvariant())))[..16];

    /// <summary>Repository-relative path with forward slashes; "." for the root itself.</summary>
    public static string Rel(string root, string full)
    {
        string rel = Path.GetRelativePath(root, full);
        return rel == "." ? "." : rel.Replace('\\', '/');
    }

    public static string Full(string root, string rel) =>
        rel == "." ? root : Path.GetFullPath(Path.Combine(root, rel.Replace('/', '\\')));

    /// <summary>The repository-relative folder of a relative path ("." at the top).</summary>
    public static string ParentRel(string rel)
    {
        int slash = rel.LastIndexOf('/');
        return slash < 0 ? "." : rel[..slash];
    }

    static ProcessStartInfo StartInfo(string root, IEnumerable<string> args, bool json)
    {
        var psi = new ProcessStartInfo(Exe)
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add(json ? "-j" : "-P");
        psi.ArgumentList.Add("--non-interactive");
        foreach (string a in args) psi.ArgumentList.Add(a);
        return psi;
    }

    /// <summary>Runs <c>lore -j args</c> and collects its JSON events.</summary>
    public static LoreResult Run(string root, params string[] args)
    {
        string serverProblem = LoreServer.EnsureRunning(root);
        var result = new LoreResult();
        using var p = Process.Start(StartInfo(root, args, json: true));
        Task<string> stderr = p.StandardError.ReadToEndAsync();
        string line;
        while ((line = p.StandardOutput.ReadLine()) != null)
        {
            line = line.Trim();
            if (!line.StartsWith('{')) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var ev = new LoreEvent
                {
                    Tag = doc.RootElement.Str("tagName"),
                    Data = doc.RootElement.TryGetProperty("data", out var d) ? d.Clone() : default,
                };
                result.Events.Add(ev);
                if (ev.Tag == "complete" && ev.Data.ValueKind == JsonValueKind.Object && ev.Data.TryGetProperty("error", out var err))
                    result.Error = err.Str("message");
            }
            catch (JsonException) { }
        }
        p.WaitForExit();
        result.ExitCode = p.ExitCode;
        if (!result.Ok && result.Error.Length == 0) result.Error = stderr.Result.Trim();
        if (!result.Ok && result.Error.Length == 0) result.Error = $"lore exited with code {result.ExitCode}.";
        if (!result.Ok && serverProblem != null) result.Error = serverProblem + "\n" + result.Error;
        return result;
    }

    static readonly Regex Ansi = new(@"\x1B\[[0-9;?]*[ -/]*[@-~]", RegexOptions.Compiled);

    /// <summary>Runs <c>lore -P args</c>, passing each output line to <paramref name="onLine"/> as it arrives.</summary>
    public static int RunStreaming(string root, IEnumerable<string> args, Action<string> onLine)
    {
        string serverProblem = LoreServer.EnsureRunning(root, onLine);
        if (serverProblem != null) onLine(serverProblem);
        using var p = new Process { StartInfo = StartInfo(root, args, json: false) };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) onLine(Ansi.Replace(e.Data, "")); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) onLine(Ansi.Replace(e.Data, "")); };
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        p.WaitForExit();
        return p.ExitCode;
    }

    /// <summary><c>lore status</c> for <paramref name="scope"/> (a relative path, "." for everything).</summary>
    public static RepoState Status(string root, string scope, bool scan, out string error)
    {
        var args = new List<string> { "status" };
        if (scan) args.Add("--scan");
        args.Add(scope);
        var r = Run(root, args.ToArray());
        error = r.Ok ? null : r.Error;

        var state = new RepoState();
        foreach (var ev in r.Events)
        {
            var d = ev.Data;
            if (ev.Tag == "repositoryStatusRevision")
            {
                state.BranchName = d.Str("branchName");
                state.Revision = d.Num("revisionNumber");
                state.RemoteRevision = d.Num("revisionRemoteNumber");
                state.RemoteAvailable = d.Flag("remoteAvailable");
                state.RemoteAhead = d.Flag("isRemoteAhead");
                state.LocalAhead = d.Flag("isLocalAhead");
            }
            else if (ev.Tag == "repositoryStatusFile")
            {
                state.Changes.Add(new Change
                {
                    Path = d.Str("path"),
                    Action = d.Str("action"),
                    Type = d.Str("type"),
                    FromPath = d.Str("fromPath"),
                    Size = d.Num("size"),
                    Staged = d.Flag("flagStaged"),
                    Conflict = d.Flag("flagConflict"),
                });
            }
        }
        return state;
    }

    /// <summary>Every revision that touched <paramref name="rel"/>, newest first.</summary>
    public static List<FileRevision> FileHistory(string root, string rel, out string error)
    {
        var r = Run(root, "file", "history", rel, "100000");
        error = r.Ok ? null : r.Error;
        return ParseHistory(r, "fileHistory");
    }

    /// <summary>Every revision of the repository, newest first.</summary>
    public static List<FileRevision> RepositoryHistory(string root, out string error)
    {
        var r = Run(root, "history", "100000");
        error = r.Ok ? null : r.Error;
        return ParseHistory(r, "revisionHistoryEntry");
    }

    static List<FileRevision> ParseHistory(LoreResult r, string entryTag)
    {
        var list = new List<FileRevision>();
        FileRevision current = null;
        foreach (var ev in r.Events)
        {
            if (ev.Tag == entryTag)
            {
                var d = ev.Data;
                current = new FileRevision
                {
                    Signature = d.Str("revision"),
                    Number = d.Num("revisionNumber"),
                    Address = d.Str("address"),
                    Size = d.Num("size"),
                    Action = d.Str("action"),
                    FromPath = d.Str("fromPath"),
                };
                list.Add(current);
            }
            else if (ev.Tag == "metadata" && current != null && ev.Data.TryGetProperty("value", out var v))
            {
                // Each revision is followed by its metadata: branch, timestamp (ms since 1970) and message.
                switch (ev.Data.Str("key"))
                {
                    case "timestamp":
                        long ms = v.Num("data");
                        if (ms > 0) current.Date = DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime;
                        break;
                    case "message":
                        current.Message = v.Str("data");
                        break;
                }
            }
        }
        return list;
    }

    /// <summary>The on-disk content hash of <paramref name="rel"/> ("" when unknown).</summary>
    public static string LocalHash(string root, string rel)
    {
        var info = Run(root, "file", "info", rel).First("fileInfo");
        return info.HasValue ? info.Value.Str("localHash") : "";
    }

    /// <summary>Writes revision <paramref name="signature"/> of <paramref name="rel"/> to <paramref name="output"/>.</summary>
    public static LoreResult WriteRevision(string root, string rel, string signature, string output) =>
        Run(root, "file", "write", "--path", rel, "--revision", signature, "--output", output);

    /// <summary>Discards local changes to <paramref name="rel"/>, restoring the current revision.</summary>
    public static LoreResult Reset(string root, string rel) => Run(root, "file", "reset", rel);

    public static RepoInfo Info(string root)
    {
        var d = Run(root, "repository", "info").First("repositoryData");
        var info = new RepoInfo();
        if (d.HasValue)
        {
            info.Name = d.Value.Str("name");
            info.RemoteUrl = d.Value.Str("remoteUrl");
        }
        if (info.Name.Length == 0) info.Name = Path.GetFileName(root.TrimEnd('\\'));
        return info;
    }
}

static class Json
{
    public static string Str(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            ? (v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString())
            : "";

    public static long Num(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) &&
        v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n) ? n : 0;

    public static bool Flag(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) &&
        (v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n) && n != 0));
}

static class Fmt
{
    public static string Size(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} B" : $"{value:0.#} {units[unit]}";
    }

    /// <summary>Short date and time in the Windows format, as Explorer shows them.</summary>
    public static string Date(DateTime? date) => date?.ToString("g") ?? "";
}
