using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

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

/// <summary>How far a running lore command is with the bytes it has to read, send or write.</summary>
readonly record struct LoreProgress(long Done, long Total);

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

    static ProcessStartInfo StartInfo(string root, IEnumerable<string> args)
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
        psi.ArgumentList.Add("-j");
        psi.ArgumentList.Add("--non-interactive");
        foreach (string a in args) psi.ArgumentList.Add(a);
        return psi;
    }

    /// <summary>The event on one line of <c>lore -j</c> output; null if the line isn't one.</summary>
    static LoreEvent ParseEvent(string line)
    {
        line = line.Trim();
        if (!line.StartsWith('{')) return null;
        try
        {
            using var doc = JsonDocument.Parse(line);
            return new LoreEvent
            {
                Tag = doc.RootElement.Str("tagName"),
                Data = doc.RootElement.TryGetProperty("data", out var d) ? d.Clone() : default,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The error message in lore's closing "complete" event; "" for any other event and on success.</summary>
    static string ErrorOf(LoreEvent ev) =>
        ev.Tag == "complete" && ev.Data.ValueKind == JsonValueKind.Object && ev.Data.TryGetProperty("error", out var err)
            ? err.Str("message")
            : "";

    /// <summary>Runs <c>lore -j args</c> and collects its JSON events.</summary>
    public static LoreResult Run(string root, params string[] args)
    {
        string serverProblem = LoreServer.EnsureRunning(root);
        var result = new LoreResult();
        using var p = Process.Start(StartInfo(root, args));
        Task<string> stderr = p.StandardError.ReadToEndAsync();
        string line;
        while ((line = p.StandardOutput.ReadLine()) != null)
        {
            var ev = ParseEvent(line);
            if (ev == null) continue;
            result.Events.Add(ev);
            if (ev.Tag == "complete") result.Error = ErrorOf(ev);
        }
        p.WaitForExit();
        result.ExitCode = p.ExitCode;
        if (!result.Ok && result.Error.Length == 0) result.Error = stderr.Result.Trim();
        if (!result.Ok && result.Error.Length == 0) result.Error = $"lore exited with code {result.ExitCode}.";
        if (!result.Ok && serverProblem != null) result.Error = serverProblem + "\n" + result.Error;
        return result;
    }

    /// <summary>
    /// Runs <c>lore -j args</c>, passing on what it says as lines of text and how far it is as it goes.
    /// Both are called from background threads.
    /// </summary>
    public static int RunStreaming(string root, IEnumerable<string> args, Action<string> onLine, Action<LoreProgress> onProgress)
    {
        string serverProblem = LoreServer.EnsureRunning(root, onLine);
        if (serverProblem != null) onLine(serverProblem);
        using var p = new Process { StartInfo = StartInfo(root, args) };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) onLine(e.Data); };
        p.Start();
        p.BeginErrorReadLine();

        bool errorShown = false;
        long movedBefore = -1;
        string line;
        while ((line = p.StandardOutput.ReadLine()) != null)
        {
            var ev = ParseEvent(line);
            if (ev == null)
            {
                onLine(line);
                continue;
            }
            if (ProgressOf(ev) is LoreProgress progress)
            {
                bool commit = ev.Tag.StartsWith("revisionCommit"), sync = ev.Tag.StartsWith("revisionSync");
                if (commit || sync)
                {
                    // Lore counts a file once all of it is done, and works on many at a time, so with a few big
                    // files its count stands still for long. What the process has read from the files (a commit)
                    // or written to them (a sync) moves steadily.
                    long moved = BytesMoved(p, written: sync);
                    if (movedBefore < 0) movedBefore = moved;
                    progress = progress with { Done = Math.Min(Math.Max(progress.Done, moved - movedBefore), progress.Total) };
                }
                onProgress(progress);
            }
            foreach (string text in Describe(ev)) onLine(text);
            if (ev.Tag == "log" && ev.Data.Str("level") == "error") errorShown = true;
            if (!errorShown && ErrorOf(ev) is { Length: > 0 } error) onLine("[Error] " + error);
        }
        p.WaitForExit();
        return p.ExitCode;
    }

    /// <summary>The bytes done and to do in a commit, push or sync event; null if it has none, or the total isn't known yet.</summary>
    static LoreProgress? ProgressOf(LoreEvent ev)
    {
        var d = ev.Data;
        LoreProgress progress;
        switch (ev.Tag)
        {
            case "revisionCommitProgress" or "revisionCommitEnd":
                if (!d.TryGetProperty("count", out d)) return null;
                progress = new(d.Num("bytesTransferred"), d.Num("bytesTotal"));
                break;
            case "branchPushFragmentProgress":
                progress = new(d.Num("bytesTransferred"), d.Num("bytesTotal"));
                break;
            case "revisionSyncProgress":
                progress = new(d.Num("bytesUpdate"), d.Num("bytesUpdateTotal"));
                break;
            default:
                return null;
        }
        // While lore is still finding files the total grows, and the bar would jump back.
        bool totalKnown = !d.TryGetProperty("discoveryComplete", out _) || d.Flag("discoveryComplete");
        return totalKnown && progress.Total > 0 ? progress : null;
    }

    /// <summary>What an event says, in words, for the Details box. Events that add nothing there give no lines.</summary>
    static IEnumerable<string> Describe(LoreEvent ev)
    {
        var d = ev.Data;
        switch (ev.Tag)
        {
            case "log":
                string level = d.Str("level");
                string prefix = level == "error" ? "[Error] " : level == "warn" ? "[Warning] " : "";
                return (prefix + d.Str("message")).Split('\n');
            case "fileStageEnd" when d.TryGetProperty("count", out var c):
                return new[]
                {
                    $"Staged {c.Num("fileAddCount") + c.Num("fileModifyCount") + c.Num("fileDeleteCount") + c.Num("fileMoveCount")} files " +
                    $"({c.Num("fileModifyCount")} modified, {c.Num("fileAddCount")} added, {c.Num("fileDeleteCount")} deleted, {c.Num("fileMoveCount")} moved)",
                };
            case "revisionCommitProgress" or "revisionCommitEnd" when d.TryGetProperty("count", out var c):
                return new[] { $"Committed {c.Num("fileCount")}/{c.Num("fileTotal")} files, {Fmt.Size(c.Num("bytesTransferred"))} of {Fmt.Size(c.Num("bytesTotal"))}" };
            case "revisionCommitRevision":
                return new[] { $"Revision {d.Num("revisionNumber")}: {d.Str("revision")}" };
            case "branchPushFragmentProgress" when d.Num("count") > 0:
                return new[] { $"Sent {d.Num("complete")}/{d.Num("count")} pieces, {Fmt.Size(d.Num("bytesTransferred"))} of {Fmt.Size(d.Num("bytesTotal"))}" };
            case "branchPushRevisionPushEnd":
                return new[] { $"Pushed revision {d.Num("newRemoteRevisionNumber")}: {d.Str("newRemoteRevision")}" };
            case "revisionSyncTarget":
                return new[] { $"On branch {d.Str("branchName")}, revision {d.Num("sourceRevisionNumber")}. The server has revision {d.Num("targetRevisionNumber")}." };
            case "revisionSyncProgress":
                return new[]
                {
                    $"Updated {d.Num("fileUpdate")}/{d.Num("fileUpdateTotal")} files, {Fmt.Size(d.Num("bytesUpdate"))} of {Fmt.Size(d.Num("bytesUpdateTotal"))}, " +
                    $"deleted {d.Num("fileDelete")}/{d.Num("fileDeleteTotal")}",
                };
            default:
                return Array.Empty<string>();
        }
    }

    /// <summary>Everything a running process has read, or written, so far; 0 if Windows won't say.</summary>
    static long BytesMoved(Process p, bool written)
    {
        try
        {
            if (!GetProcessIoCounters(p.Handle, out var counters)) return 0;
            return (long)(written ? counters.WriteTransferCount : counters.ReadTransferCount);
        }
        catch (InvalidOperationException)
        {
            return 0; // it has just ended
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct IoCounters
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetProcessIoCounters(IntPtr process, out IoCounters counters);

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
