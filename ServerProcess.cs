using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace TabulaImperi;

internal enum Phase { Starting, Online, Stopping, Stopped, Failed }
internal enum LogLevel { Info, Warning, Error }
internal sealed record LogLine(long Number, string Text, LogLevel Level)
{
    internal bool Warning => Level != LogLevel.Info;
}
internal sealed record Sample(DateTime Time, double Cpu, long Memory);

internal sealed class ServerProcess : IDisposable
{
    private readonly object gate = new();
    private readonly Queue<LogLine> log = new();
    private readonly Queue<Sample> samples = new();
    private readonly Queue<DateTime> delays = new();
    private readonly HashSet<string> players = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> levels = new(StringComparer.OrdinalIgnoreCase);
    private string gameVersion = "";
    private bool needsEula;
    internal string GameVersion { get { lock (gate) return gameVersion; } }
    internal bool NeedsEula { get { lock (gate) return needsEula; } }
    internal int? Experience(string player) { lock (gate) return levels.TryGetValue(player, out var value) ? value : null; }
    private long sequence;
    private int logSize;
    private Phase phase = Phase.Starting;
    private TimeSpan previousCpu;
    private long previousTick;
    private bool notified;
    private DateTime? highSince;
    private Sample[]? snapshot;
    internal int HeapLimitMb { get; }
    internal int PlayerCount { get { lock (gate) return players.Count; } }
    private readonly SemaphoreSlim commands = new(1, 1);
    private readonly Process process;
    private bool disposed;

    internal Server Server { get; }
    internal int PortAtStart { get; }
    private IDisposable? lease;

    internal void Attach(IDisposable value)
    {
        lock (gate)
        {
            if (Active) lease = value;
            else value.Dispose();
        }
    }
    internal DateTime Started { get; } = DateTime.Now;
    internal Phase State { get { lock (gate) return phase; } }
    internal bool Active => State is Phase.Starting or Phase.Online or Phase.Stopping;

    internal static async Task<ServerProcess> Start(Server server, LaunchReview review)
    {
        if (!Directory.Exists(server.Folder) || !File.Exists(server.Jar))
            throw new IOException(T("Check the folder and JAR paths in Configuration.", "Controlla i percorsi della cartella e del JAR in Configurazione."));
        var required = await DetectJava(server);
        server.DetectedJava = required;
        await Task.Run(() => review.VerifyInstalled(server));
        var executable = string.IsNullOrWhiteSpace(server.Java) ? "java.exe" : server.Java;
        if (required > 0) executable = await FindJava(executable, required, server.Java == null);
        else executable = await FindJava(executable, 0, server.Java == null);
        return new ServerProcess(server, executable);
    }

    private static async Task<string> FindJava(string executable, int required, bool automatic)
    {
        var candidates = new List<string> { executable };
        if (automatic)
        {
            if (Environment.GetEnvironmentVariable("JAVA_HOME") is { Length: > 0 } home)
                candidates.Add(Path.Combine(home, "bin", "java.exe"));
            foreach (var vendor in new[] { "Eclipse Adoptium", "Java", "Microsoft", "Amazon Corretto", "BellSoft", "Zulu" })
            {
                var location = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), vendor);
                if (!Directory.Exists(location)) continue;
                candidates.AddRange(Directory.EnumerateDirectories(location).Select(folder => Path.Combine(folder, "bin", "java.exe")).Where(File.Exists));
            }
        }
        foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try { if (await JavaVersion(candidate) is var version && version > 0 && version >= required) return candidate; }
            catch (Exception error) when (error is IOException or System.ComponentModel.Win32Exception or OperationCanceledException) { }
        }
        throw new IOException(required > 0 ? T("Java {0} or later is required. Install a compatible version or select java.exe.", "Serve Java {0} o successivo. Installa un Java compatibile o seleziona java.exe.", required)
            : T("Java was not found. Install Java or select java.exe.", "Java non è stato trovato. Installa Java o seleziona java.exe."));
    }

    private static async Task<int> JavaVersion(string executable)
    {
        var test = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, RedirectStandardOutput = true };
        test.ArgumentList.Add("-version");
        using var java = Process.Start(test) ?? throw new IOException(T("Java is unavailable.", "Java non disponibile."));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var stderr = java.StandardError.ReadToEndAsync(timeout.Token);
        var stdout = java.StandardOutput.ReadToEndAsync(timeout.Token);
        try { await java.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!java.HasExited) java.Kill(true);
            throw new IOException(T("Java did not respond within ten seconds.", "Java non ha risposto entro dieci secondi."));
        }
        var text = await stderr + "\n" + await stdout;
        var found = Regex.Match(text, "version \"(?:1\\.)?(\\d+)");
        return java.ExitCode == 0 && int.TryParse(found.Groups[1].Value, out var version) ? version : 0;
    }

    private ServerProcess(Server server, string executable)
    {
        Server = server;
        PortAtStart = Storage.Port(server);
        var psi = new ProcessStartInfo(executable)
        {
            WorkingDirectory = server.Folder, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        var memory = HeapLimitMb = RamLimit(server);
        Record(T("Java heap · initial {0} MiB · maximum {1} MiB. Process RAM includes native memory.",
            "Heap Java · iniziale {0} MiB · massimo {1} MiB. La RAM del processo include la memoria nativa.", Math.Min(1024, memory), memory));
        foreach (var arg in new[] { $"-Xms{Math.Min(1024, memory)}M", $"-Xmx{memory}M", "-jar", server.Jar, "nogui" })
            psi.ArgumentList.Add(arg);
        process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => { if (e.Data is { } line) Record(line); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is { } line) Record(line, true); };
        process.Exited += (_, _) => _ = Finish();
        try
        {
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }
        catch
        {
            try { if (!process.HasExited) process.Kill(true); }
            catch (InvalidOperationException) { }
            process.Dispose();
            throw;
        }
    }

    private async Task Finish()
    {
        await Task.Yield();
        try
        {
            await process.WaitForExitAsync();
            var code = process.ExitCode;
            Record(T("The Java process exited with code {0}.", "Processo Java terminato (codice {0}).", code), code != 0);
            lock (gate)
            {
                phase = code == 0 || phase == Phase.Stopping ? Phase.Stopped : Phase.Failed;
                players.Clear();
                levels.Clear();
                lease?.Dispose();
                lease = null;
            }
        }
        catch (InvalidOperationException) { }
    }

    internal static bool ValidPlayer(string name) => Regex.IsMatch(name, @"\A[A-Za-z0-9_]{1,16}\z");

    private void Record(string line, bool error = false)
    {
        if (line.Length > 8192) line = line[..8192];
        lock (gate)
        {
            var levelMatch = Regex.Match(line, @"\[(?:[^\[\]]+/)?(INFO|WARN|WARNING|ERROR|FATAL)\s*\]", RegexOptions.IgnoreCase);
            var level = levelMatch.Groups[1].Value.ToUpperInvariant() switch
            {
                "WARN" or "WARNING" => LogLevel.Warning,
                "ERROR" or "FATAL" => LogLevel.Error,
                "INFO" => LogLevel.Info,
                _ => error ? LogLevel.Error : LogLevel.Info
            };
            if (line.Contains("Can't keep up!", StringComparison.Ordinal) && !line.Contains("]: <"))
            {
                if (delays.Count >= 512) delays.Dequeue();
                delays.Enqueue(DateTime.Now);
                level = LogLevel.Warning;
            }
            if (phase == Phase.Starting && Regex.IsMatch(line, @"\b(?:agree to|accept) the EULA\b", RegexOptions.IgnoreCase)
                && !line.Contains("]: <")) needsEula = true;
            if (phase == Phase.Starting && Regex.Match(line, @"(?:Starting minecraft server version|Loading Minecraft)\s+([A-Za-z0-9._-]+)",
                RegexOptions.IgnoreCase) is { Success: true } version) gameVersion = version.Groups[1].Value;
            if (phase == Phase.Starting && line.Contains("Done (") && line.Contains("For help")) phase = Phase.Online;
            var left = line.Contains(" the game", StringComparison.Ordinal) ? Regex.Match(line, @"(?:^|\s)([A-Za-z0-9_]{1,16}) (joined|left) the game\s*$") : Match.Empty;
            if (left.Success)
            {
                if (left.Groups[2].Value == "joined") players.Add(left.Groups[1].Value);
                else { players.Remove(left.Groups[1].Value); levels.Remove(left.Groups[1].Value); }
            }
            var list = line.Contains("players online:", StringComparison.Ordinal) ? Regex.Match(line, @"There are (\d+) .*?players online:\s*(.*)$") : Match.Empty;
            if (list.Success && int.TryParse(list.Groups[1].Value, out var count))
            {
                var names = list.Groups[2].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (names.Length == count && names.All(ValidPlayer))
                {
                    players.Clear();
                    players.UnionWith(names);
                }
            }
            var xp = line.Contains(" experience level", StringComparison.Ordinal) ? Regex.Match(line, @"(?:^|\]: )([A-Za-z0-9_]{1,16}) has (\d+) experience levels?\.?$") : Match.Empty;
            if (xp.Success && players.Contains(xp.Groups[1].Value) && int.TryParse(xp.Groups[2].Value, out var experience))
                levels[xp.Groups[1].Value] = experience;
            log.Enqueue(new(++sequence, line, level));
            logSize += line.Length;
            while (logSize > 1_000_000 || log.Count > 2500) logSize -= log.Dequeue().Text.Length;
        }
    }

    internal LogLine[] Logs(long after = 0)
    {
        lock (gate)
        {
            if (after >= sequence || log.Count == 0) return [];
            if (after < log.Peek().Number) return log.ToArray();
            return log.Where(line => line.Number > after).ToArray();
        }
    }
    internal string[] Players() { lock (gate) return players.Order().ToArray(); }
    private bool CpuHigh(DateTime now) => Active && highSince is { } start && now - start >= TimeSpan.FromSeconds(28);

    internal (Sample[] Samples, int Delays, bool CpuHigh) ReadMetrics()
    {
        lock (gate) return (snapshot ??= samples.ToArray(), delays.Count, CpuHigh(DateTime.Now));
    }

    internal bool PollMetrics()
    {
        lock (gate)
        {
            var now = DateTime.Now;
            if (Active)
            {
                try
                {
                    process.Refresh();
                    var tick = Stopwatch.GetTimestamp();
                    var cpu = process.TotalProcessorTime;
                    if (previousTick != 0)
                    {
                        var percent = (cpu - previousCpu).TotalSeconds / Stopwatch.GetElapsedTime(previousTick, tick).TotalSeconds;
                        var point = new Sample(now, Math.Clamp(100 * percent / Environment.ProcessorCount, 0, 100), process.WorkingSet64);
                        samples.Enqueue(point);
                        snapshot = null;
                        highSince = point.Cpu >= 85 ? highSince ?? now : null;
                    }
                    previousTick = tick;
                    previousCpu = cpu;
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
            var cutoff = now.AddMinutes(-10);
            while (samples.TryPeek(out var old) && (old.Time < cutoff || samples.Count > 301))
            {
                samples.Dequeue();
                snapshot = null;
            }
            while (delays.TryPeek(out var delay) && delay < cutoff) delays.Dequeue();
            var alert = CpuHigh(now) || delays.Count >= 3;
            var notify = alert && !notified;
            notified = alert;
            return notify;
        }
    }

    internal async Task Send(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Contains('\n') || text.Contains('\r'))
            throw new InvalidOperationException(T("Enter a single-line command.", "Inserisci un comando su una sola riga."));
        await commands.WaitAsync();
        try
        {
            if (State is not (Phase.Starting or Phase.Online)) throw new InvalidOperationException(T("The server is not accepting commands.", "Il server non accetta comandi."));
            await process.StandardInput.WriteLineAsync(text);
            await process.StandardInput.FlushAsync();
        }
        finally { commands.Release(); }
    }

    internal async Task Stop()
    {
        lock (gate)
        {
            if (phase is not (Phase.Starting or Phase.Online)) return;
            phase = Phase.Stopping;
        }
        await commands.WaitAsync();
        try
        {
            await process.StandardInput.WriteLineAsync("stop");
            await process.StandardInput.FlushAsync();
        }
        catch
        {
            lock (gate) if (phase == Phase.Stopping) phase = Phase.Online;
            throw;
        }
        finally { commands.Release(); }
    }

    internal void Kill()
    {
        lock (gate) if (Active)
        {
            process.Kill(true);
            phase = Phase.Stopping;
        }
    }

    internal static (int Minimum, int Default, int Maximum) RamRange(int gib) =>
        (2, gib >= 16 ? 4 : 2, gib <= 4 ? 3 : gib - 2);
    private static readonly Lazy<int> PhysicalGiB = new(() =>
        (int)Math.Ceiling(new Microsoft.VisualBasic.Devices.ComputerInfo().TotalPhysicalMemory / 1073741824d));
    internal static (int Minimum, int Default, int Maximum) RamRange() => RamRange(PhysicalGiB.Value);
    internal static int RamLimit(Server server)
    {
        var range = RamRange();
        return Math.Clamp(server.RamMb, range.Minimum * 1024, range.Maximum * 1024);
    }

    private static readonly HttpClient Mojang = new(new HttpClientHandler { AllowAutoRedirect = false, CheckCertificateRevocationList = true })
        { Timeout = TimeSpan.FromSeconds(7), MaxResponseContentBufferSize = 8_388_608 };
    internal static async Task<int> DetectJava(Server server)
    {
        var version = server.Version();
        var main = await Task.Run(() => RequiredJava(server.Jar));
        if (server.Software == "Fabric" && version.Length > 0)
        {
            foreach (var relative in new[] { $".fabric/server/{version}-server.jar", $"versions/{version}/server-{version}.jar" })
            {
                var path = Storage.Within(server.Folder, Path.Combine(server.Folder, relative));
                if (File.Exists(path)) return Math.Max(main, await Task.Run(() => RequiredJava(path)));
            }
            try
            {
                using var manifest = JsonDocument.Parse(await Mojang.GetStringAsync("https://piston-meta.mojang.com/mc/game/version_manifest_v2.json"));
                foreach (var entry in manifest.RootElement.GetProperty("versions").EnumerateArray())
                {
                    if (entry.GetProperty("id").GetString() != version) continue;
                    if (Uri.TryCreate(entry.GetProperty("url").GetString(), UriKind.Absolute, out var uri)
                        && uri.Scheme == "https" && uri.Host == "piston-meta.mojang.com" && uri.IsDefaultPort)
                    {
                        using var info = JsonDocument.Parse(await Mojang.GetStringAsync(uri));
                        if (info.RootElement.TryGetProperty("javaVersion", out var java))
                            return Math.Max(main, java.GetProperty("majorVersion").GetInt32());
                    }
                    break;
                }
            }
            catch (Exception error) when (error is HttpRequestException or JsonException or OperationCanceledException) { }
        }
        return main;
    }

    private static int RequiredJava(string path)
    {
        using var jar = ZipFile.OpenRead(path);
        var required = Math.Max(MainVersion(jar), ClassVersion(jar.GetEntry("net/minecraft/server/Main.class")));
        var bundled = jar.Entries.FirstOrDefault(e => e.FullName.StartsWith("META-INF/versions/") && e.Name.EndsWith(".jar"));
        if (bundled is { Length: <= 157286400 })
        {
            var temp = Path.Combine(Path.GetTempPath(), $"tabula-java-{Guid.NewGuid():N}.jar");
            using var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose);
            using var content = bundled.Open();
            var buffer = new byte[65536];
            for (int count; (count = content.Read(buffer)) > 0;)
            {
                if (file.Length + count > 157286400) throw new InvalidDataException(T("The embedded JAR is too large.", "JAR interno troppo grande."));
                file.Write(buffer, 0, count);
            }
            file.Position = 0;
            using var nested = new ZipArchive(file, ZipArchiveMode.Read, true);
            required = Math.Max(required, Math.Max(MainVersion(nested), ClassVersion(nested.GetEntry("net/minecraft/server/Main.class"))));
        }
        return required;
    }

    private static int MainVersion(ZipArchive jar)
    {
        if (jar.GetEntry("META-INF/MANIFEST.MF") is not { Length: <= 65536 } manifest) return 0;
        using var reader = new StreamReader(manifest.Open());
        var main = reader.ReadToEnd().Replace("\r\n ", "").Replace("\n ", "").Split('\n')
            .FirstOrDefault(line => line.StartsWith("Main-Class:", StringComparison.OrdinalIgnoreCase));
        return main is null ? 0 : ClassVersion(jar.GetEntry(main[11..].Trim().Replace('.', '/') + ".class"));
    }

    private static int ClassVersion(ZipArchiveEntry? entry)
    {
        if (entry is null) return 0;
        using var file = entry.Open();
        Span<byte> header = stackalloc byte[8];
        file.ReadExactly(header);
        return BinaryPrimitives.ReadUInt32BigEndian(header) == 0xcafebabe ? Math.Max(0, BinaryPrimitives.ReadUInt16BigEndian(header[6..]) - 44) : 0;
    }

    public void Dispose()
    {
        if (disposed || Active) return;
        disposed = true;
        process.Dispose();
        commands.Dispose();
        lease?.Dispose();
    }
}
