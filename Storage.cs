using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Runtime.CompilerServices;

namespace TabulaImperi;

internal sealed class Settings
{
    public List<Server> Servers { get; set; } = [];
    public bool Glass { get; set; } = true;
    public int Wallpaper { get; set; }
    public int WallpaperStrength { get; set; } = 56;
    public int ConsoleFont { get; set; } = 13;
    public bool FollowConsole { get; set; } = true;
    public int RefreshSeconds { get; set; } = 1;
    public bool OnlineSkins { get; set; } = true;
    public bool MatchAddons { get; set; } = true;
    public bool SkinNoticeDismissed { get; set; }
    public bool AddonNoticeDismissed { get; set; }
    public bool DiagnosticsEnabled { get; set; } = true;
    public string? Language { get; set; }
}

internal sealed class Server
{
    public string Name { get; set; } = "";
    public string Folder { get; set; } = "";
    public string Jar { get; set; } = "";
    public string Software { get; set; } = "Vanilla";
    public string? Java { get; set; }
    public int? JavaRequired { get; set; }
    public int RamMb { get; set; } = ServerProcess.RamRange().Default * 1024;
    public bool Unrestricted { get; set; }
    public string PublicAddress { get; set; } = "";
    public string GameVersion { get; set; } = "";
    public string DetectedVersionJar { get; set; } = "";
    public ServerRecipe? Installation { get; set; }
    public string? DownloadedLauncherSha256 { get; set; }
    public string? ApprovedLaunchSha256 { get; set; }
    public bool CustomInstallation { get; set; }
    public List<AddonLink> AddonLinks { get; set; } = [];
    public List<PendingAddon> PendingAddons { get; set; } = [];
    [JsonIgnore] public string LiveVersion { get; set; } = "";
    [JsonIgnore] public int DetectedJava { get; set; }
    private (string Path, long Size, DateTime Write, string Version) inspected;
    [JsonIgnore]
    public string? AddonFolder => Software switch
    {
        "Paper" or "Spigot" => "plugins",
        "Forge" or "NeoForge" or "Fabric" => "mods",
        _ => null
    };

    public string Version()
    {
        if (LiveVersion.Length != 0) return LiveVersion;
        try
        {
            var file = new FileInfo(Jar);
            if (file.Exists && (inspected.Path != Jar || inspected.Write != file.LastWriteTimeUtc || inspected.Size != file.Length))
                inspected = (Jar, file.Length, file.LastWriteTimeUtc, InspectVersion(Jar));
            if (file.Exists && inspected.Version.Length != 0) return inspected.Version;
            if (file.Exists && DetectedVersionJar == JarStamp(file)) return GameVersion;
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidDataException or UnauthorizedAccessException or JsonException) { }
        return GuessVersion(Jar);
    }

    internal static string GuessVersion(string path) =>
        Regex.Match(Path.GetFileName(path), @"(?i)(?:^|[_.-])(?:mc[_.-])?((?:1|2\d)\.\d{1,2}(?:\.\d{1,2})?)(?=$|[^0-9])").Groups[1].Value;

    internal static string JarStamp(FileInfo jar) => $"{jar.FullName}|{jar.Length}|{jar.LastWriteTimeUtc.Ticks}";

    private static string InspectVersion(string path)
    {
        using var jar = ZipFile.OpenRead(path);
        return InspectVersion(jar);
    }

    internal static string InspectVersion(ZipArchive jar)
    {
        string Entry(string name)
        {
            if (jar.GetEntry(name) is not { Length: <= 65536 } entry) return "";
            using var stream = new StreamReader(entry.Open());
            return stream.ReadToEnd();
        }
        var metadata = Regex.Match(Entry("install.properties"), @"(?m)^game-version\s*=\s*([A-Za-z0-9._-]+)").Groups[1].Value;
        if (metadata.Length > 0) return metadata;
        var versionJson = Entry("version.json");
        if (versionJson.Length != 0)
        {
            using var json = JsonDocument.Parse(versionJson);
            if (json.RootElement.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String) return id.GetString() ?? "";
        }
        var bundled = Entry("META-INF/versions.list").Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return bundled?.Split('\t').Skip(1).FirstOrDefault()?.Trim() ?? "";
    }
}

internal sealed record AddonProject(string Provider, string Id, string Name, string Description, string Icon, string Latest = "");
internal sealed record AddonLink(string File, string Sha1, AddonProject Project, string Version, string ReleaseId = "", string? Sha512 = null);
internal sealed record PendingAddon(AddonLink Link, string Stage, string? OldFile, string? OldSha1, bool Enabled,
    string? Batch = null, string[]? RequiredProjects = null);
internal sealed record ZipItem(string Path, bool Directory, long Bytes)
{
    public string Label => Directory ? Path + "/" : $"{Path}  ·  {Storage.Size(Bytes)}";
    internal bool Addon => !Directory && Path.Split('/').SkipLast(1).Any(part =>
        part.Equals("mods", StringComparison.OrdinalIgnoreCase) || part.Equals("plugins", StringComparison.OrdinalIgnoreCase))
        && (Path.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) || Path.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase));
}
internal sealed record ZipLauncher(string Path, string Folder, string Software, string Version);
internal sealed record ZipInspection(string Path, long Length, DateTime Write, ZipItem[] Items, long ExtractedBytes,
    ZipLauncher[] Launchers, ZipLauncher Main, string[] Mods, string[] Packs, string[] ConfigFiles,
    Dictionary<string, string> ServerOptions);

internal static class Storage
{
    internal static readonly string Legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TabulaImperi");
    internal static readonly string DirectoryPath = Legacy + "V2";
    private static readonly string SettingsPath = Path.Combine(DirectoryPath, "settings.json");
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };
    internal static readonly string[] Software = ["Vanilla", "Paper", "Spigot", "Fabric", "NeoForge", "Forge", "Altro"];
    internal static readonly UTF8Encoding Utf8 = new(false, true);
    private sealed class PropertyCache
    {
        internal string Path = "";
        internal long Length;
        internal DateTime Stamp;
        internal Dictionary<string, string> Fields = [];
    }
    private static readonly ConditionalWeakTable<Server, PropertyCache> PropertyCaches = new();

    internal static Settings Load()
    {
        if (File.Exists(SettingsPath)) return Parse(File.ReadAllText(SettingsPath));
        var old = Path.Combine(Legacy, "settings.json");
        if (!File.Exists(old)) return new Settings();
        return Parse(File.ReadAllText(old));
    }

    internal static Settings Parse(string json) =>
        JsonSerializer.Deserialize<Settings>(json, Json) ?? throw new InvalidDataException(T("Settings file is empty.", "Impostazioni vuote."));

    internal static void Save(Settings settings)
    {
        Directory.CreateDirectory(DirectoryPath);
        Write(SettingsPath, JsonSerializer.SerializeToUtf8Bytes(settings, Json));
    }

    internal static void Write(string path, byte[] bytes)
    {
        var temp = Path.Combine(Path.GetDirectoryName(path)!, $".tabula-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                file.Write(bytes);
                file.Flush(true);
            }
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    internal static string Within(string root, string path)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var relative = Path.GetRelativePath(root, path);
        var components = relative.Split(Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(relative) || components[0] == "..")
            throw new IOException(T("The path is outside the server folder.", "Percorso fuori dalla cartella del server."));
        var current = Path.GetPathRoot(root)!;
        foreach (var component in root[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)
                     .Concat(components.Where(part => part != ".")))
        {
            current = Path.Combine(current, component);
            try
            {
                if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException(T("You cannot browse links or junctions.", "I collegamenti e le giunzioni non sono navigabili."));
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return path;
    }

    internal static string FileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.EndsWith(' ') || name.EndsWith('.')
            || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[1-9¹²³]|LPT[1-9¹²³])(\.|$)", RegexOptions.IgnoreCase))
            throw new IOException(T("Invalid Windows file name.", "Nome non valido per Windows."));
        return name;
    }

    private const long ZipLimit = 32L * 1024 * 1024 * 1024;
    private const int ZipEntryLimit = 200_000;

    internal static ZipInspection InspectZip(string path, IProgress<int>? progress = null, CancellationToken token = default)
    {
        using var archive = ZipFile.OpenRead(path);
        var metadata = new FileInfo(path);
        if (archive.Entries.Count > ZipEntryLimit) throw new IOException(T("The archive contains too many items.", "L’archivio contiene troppi elementi."));
        var items = new List<ZipItem>();
        var paths = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        long length = 0;
        var last = -1;
        foreach (var entry in archive.Entries)
        {
            token.ThrowIfCancellationRequested();
            var item = ReadZipItem(entry);
            if (!paths.TryAdd(item.Path, item.Directory) && (!item.Directory || !paths[item.Path]))
                throw new IOException(T("The archive contains multiple items with the same path: {0}", "L’archivio contiene più elementi con lo stesso percorso: {0}", item.Path));
            length += item.Bytes;
            if (length > ZipLimit) throw new IOException(T("The uncompressed ZIP exceeds 32 GiB.", "Lo ZIP supera 32 GiB estratti."));
            items.Add(item);
            Report(85 * items.Count / Math.Max(1, archive.Entries.Count));
        }
        foreach (var item in items)
        {
            token.ThrowIfCancellationRequested();
            for (var index = item.Path.IndexOf('/'); index >= 0; index = item.Path.IndexOf('/', index + 1))
                if (paths.TryGetValue(item.Path[..index], out var directory) && !directory)
                    throw new IOException(T("The path {0} contains a file where a folder is expected.", "Il percorso {0} contiene un file al posto di una cartella.", item.Path));
        }
        var candidates = items.Where(item => !item.Directory && !item.Addon && item.Path.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) &&
            !item.Path.Split('/').SkipLast(1).Any(part => part.Equals("libraries", StringComparison.OrdinalIgnoreCase)
                || part.Equals("versions", StringComparison.OrdinalIgnoreCase) || part.StartsWith('.')))
            .OrderBy(item => item.Path.Count(ch => ch == '/')).ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase).Take(20).ToArray();
        var archiveFiles = archive.Entries.Where(entry => !entry.FullName.EndsWith('/') && !entry.FullName.EndsWith('\\'))
            .ToDictionary(entry => entry.FullName.Replace('\\', '/'), StringComparer.OrdinalIgnoreCase);
        var properties = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var launchers = new List<ZipLauncher>();
        for (var index = 0; index < candidates.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var candidate = candidates[index];
            if (candidate.Bytes is <= 0 or > 100_663_296) continue;
            try
            {
                var folder = ZipParent(candidate.Path);
                var serverRoot = folder;
                var configRoot = folder;
                var validProperties = false;
                while (true)
                {
                    if (Options(configRoot).Keys.Any(key => key is "server-port" or "level-name" or "motd" or "white-list"))
                    {
                        serverRoot = configRoot;
                        validProperties = true;
                        break;
                    }
                    if (configRoot.Length == 0) break;
                    configRoot = ZipParent(configRoot);
                }
                using var input = archiveFiles[candidate.Path].Open();
                using var bytes = new MemoryStream();
                var buffer = new byte[128 * 1024];
                for (int count; (count = input.Read(buffer)) > 0;)
                {
                    token.ThrowIfCancellationRequested();
                    if (bytes.Length + count > candidate.Bytes) throw new InvalidDataException(T("Invalid JAR size.", "Dimensione JAR non valida."));
                    bytes.Write(buffer, 0, count);
                }
                bytes.Position = 0;
                using var jar = new ZipArchive(bytes);
                var main = ServerDownloads.MainClass(jar);
                if (main.Length == 0 || jar.GetEntry(main.Replace('.', '/') + ".class") == null) continue;
                var version = Server.InspectVersion(jar);
                var kind = ServerDownloads.LauncherSoftware(main);
                if (kind == null && validProperties && version.Length > 0)
                {
                    if (jar.GetEntry("install.properties") != null && Path.GetFileName(candidate.Path)
                        .StartsWith("fabric-server", StringComparison.OrdinalIgnoreCase)) kind = "Fabric";
                    else if (jar.Entries.Any(entry => entry.FullName.StartsWith("net/minecraft/server/", StringComparison.Ordinal))) kind = "Altro";
                }
                if (kind != null) launchers.Add(new(candidate.Path, serverRoot, kind,
                    version.Length > 0 ? version : Server.GuessVersion(candidate.Path)));
            }
            catch (Exception error) when (error is InvalidDataException or IOException or JsonException or NotSupportedException) { }
            finally { Report(85 + 14 * (index + 1) / Math.Max(1, candidates.Length)); }
        }
        var suggested = launchers.FirstOrDefault(item =>
            Path.GetFileName(item.Path).StartsWith("fabric-server", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(item.Path).StartsWith("paper-", StringComparison.OrdinalIgnoreCase)) ?? launchers.FirstOrDefault();
        if (suggested == null) throw new IOException(T("Unsupported ZIP. The archive must contain an executable Minecraft server launcher JAR.", "ZIP non supportato. L’archivio deve contenere il JAR di avvio eseguibile di un server Minecraft."));
        var prefix = suggested.Folder.Length == 0 ? "" : suggested.Folder + "/";
        var serverFiles = items.Where(item => item.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(item => (Item: item, Relative: item.Path[prefix.Length..])).Where(pair => pair.Relative.Length > 0).ToArray();
        var mods = serverFiles.Where(pair => pair.Item.Addon).Select(pair =>
            Path.GetFileName(pair.Relative).Replace(".jar.disabled", T(" (disabled)", " (disattivata)"), StringComparison.OrdinalIgnoreCase)
                .Replace(".jar", "", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var packs = serverFiles.Select(pair => pair.Relative.Split('/')).Select(parts =>
            {
                var index = Array.FindIndex(parts, path => path.Equals("datapacks", StringComparison.OrdinalIgnoreCase) ||
                    path.Equals("resourcepacks", StringComparison.OrdinalIgnoreCase) || path.Equals("server-resource-packs", StringComparison.OrdinalIgnoreCase));
                return index >= 0 && index + 1 < parts.Length ? parts[index + 1] : "";
            }).Where(pack => pack.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var serverOptions = Options(suggested.Folder);
        if (!string.IsNullOrWhiteSpace(serverOptions.GetValueOrDefault("resource-pack"))) packs.Add(T("Resource pack configured", "Pacchetto risorse configurato"));
        var configurations = serverFiles.Where(pair => !pair.Item.Directory &&
            (pair.Relative.StartsWith("config/", StringComparison.OrdinalIgnoreCase) || pair.Relative is "server.properties" or "bukkit.yml" or "spigot.yml"
                or "paper.yml" or "whitelist.json" or "ops.json" or "eula.txt"))
            .Select(pair => pair.Relative).ToArray();
        Report(100);
        return new(path, metadata.Length, metadata.LastWriteTimeUtc, items.OrderBy(item => item.Path, StringComparer.OrdinalIgnoreCase).ToArray(),
            length, launchers.ToArray(), suggested, mods, packs.ToArray(), configurations, serverOptions);

        Dictionary<string, string> Options(string folder)
        {
            if (properties.TryGetValue(folder, out var fields)) return fields;
            fields = [];
            var key = folder.Length == 0 ? "server.properties" : folder + "/server.properties";
            if (archiveFiles.TryGetValue(key, out var entry) && entry.Length is > 0 and <= 2_097_152)
            {
                using var input = entry.Open();
                var bytes = new byte[(int)entry.Length];
                input.ReadExactly(bytes);
                try { fields = ServerProperties.Read(Utf8.GetString(bytes)); }
                catch (DecoderFallbackException) { }
            }
            properties[folder] = fields;
            return fields;
        }

        void Report(int percent)
        {
            if (percent == last) return;
            last = percent;
            progress?.Report(percent);
        }
    }

    private static string ZipParent(string path) => path.LastIndexOf('/') is var last && last >= 0 ? path[..last] : "";

    private static ZipItem ReadZipItem(ZipArchiveEntry entry)
    {
        var name = entry.FullName.Replace('\\', '/');
        var directory = name.EndsWith('/');
        var segments = (directory ? name[..^1] : name).Split('/');
        if ((entry.ExternalAttributes >> 16 & 0xF000) == 0xA000) throw new IOException(T("The ZIP contains a link.", "Collegamento nello ZIP."));
        return new(string.Join('/', segments.Select(FileName)), directory, directory ? 0 : entry.Length);
    }

    internal static string Extract(string path, string destination, ZipInspection? inspection = null,
        IProgress<int>? progress = null, CancellationToken token = default)
    {
        var target = Path.Combine(destination, FileName(Path.GetFileNameWithoutExtension(path)));
        if (Path.Exists(target)) throw new IOException(T("A folder with the same name as the archive already exists.", "Esiste già una cartella con il nome dell’archivio."));
        var staging = Path.Combine(destination, $".tabula-import-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            using var archive = ZipFile.OpenRead(path);
            if (inspection != null)
            {
                var metadata = new FileInfo(path);
                if (inspection.Path != path || metadata.Length != inspection.Length || metadata.LastWriteTimeUtc != inspection.Write)
                    throw new IOException(T("The ZIP changed after the preview. Open it again.", "Lo ZIP è cambiato dopo l’anteprima. Aprilo di nuovo."));
            }
            if (archive.Entries.Count > ZipEntryLimit) throw new IOException(T("The archive contains too many items.", "L’archivio contiene troppi elementi."));
            long total = 0;
            var buffer = new byte[128 * 1024];
            var last = -1;
            foreach (var entry in archive.Entries)
            {
                token.ThrowIfCancellationRequested();
                var item = ReadZipItem(entry);
                var output = Path.Combine(staging, item.Path);
                if (item.Directory)
                {
                    Directory.CreateDirectory(output);
                    continue;
                }
                if (entry.Length > ZipLimit - total) throw new IOException(T("The uncompressed ZIP exceeds 32 GiB.", "Lo ZIP supera 32 GiB estratti."));
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                using var input = entry.Open();
                using var file = new FileStream(output, FileMode.CreateNew, FileAccess.Write);
                long copied = 0;
                for (int count; (count = input.Read(buffer)) > 0;)
                {
                    token.ThrowIfCancellationRequested();
                    copied += count;
                    if (copied > entry.Length) throw new IOException(T("Invalid ZIP size.", "Dimensione ZIP non valida."));
                    file.Write(buffer, 0, count);
                    if (inspection is { ExtractedBytes: > 0 } && progress != null)
                    {
                        var percent = (int)Math.Min(99, 100 * (total + copied) / inspection.ExtractedBytes);
                        if (percent != last) { last = percent; progress.Report(percent); }
                    }
                }
                if (copied != entry.Length) throw new IOException(T("Invalid ZIP size.", "Dimensione ZIP non valida."));
                total += copied;
            }
            token.ThrowIfCancellationRequested();
            Directory.Move(staging, target);
            progress?.Report(100);
            return target;
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
    }

    internal static string? Property(Server server, string file, string key)
    {
        try
        {
            var path = Within(server.Folder, Path.Combine(server.Folder, file));
            if (!File.Exists(path)) return null;
            if (file == "server.properties")
            {
                var cache = PropertyCaches.GetOrCreateValue(server);
                lock (cache)
                {
                    var info = new FileInfo(path);
                    if (cache.Path != path || cache.Length != info.Length || cache.Stamp != info.LastWriteTimeUtc)
                    {
                        cache.Fields = ServerProperties.Read(ReadText(path));
                        cache.Path = path;
                        cache.Length = info.Length;
                        cache.Stamp = info.LastWriteTimeUtc;
                    }
                    return cache.Fields.GetValueOrDefault(key);
                }
            }
            return ReadText(path).Split('\n').Select(line => line.Split('=', 2, StringSplitOptions.TrimEntries))
                .LastOrDefault(fields => fields.Length == 2 && fields[0] == key)?[1];
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (DecoderFallbackException) { }
        catch (InvalidDataException) { }
        return null;
    }

    internal static int Port(Server server) =>
        ushort.TryParse(Property(server, "server.properties", "server-port"), out var port) && port > 0 ? port : 25565;

    internal static void AcceptEula(Server server)
    {
        var file = Within(server.Folder, Path.Combine(server.Folder, "eula.txt"));
        var text = File.Exists(file) ? ReadText(file) : "# https://www.minecraft.net/eula";
        const string key = @"(?m)^[ \t]*eula[ \t]*=[^\r\n]*";
        var content = Regex.IsMatch(text, key) ? Regex.Replace(text, key, "eula=true") : text.TrimEnd() + "\r\neula=true\r\n";
        Write(file, Utf8.GetBytes(content));
    }

    internal static string ReadText(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length > 2_097_152) throw new IOException(T("The editor supports UTF-8 files up to 2 MiB.", "L’editor supporta file UTF-8 fino a 2 MiB."));
        var bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);
        var text = Utf8.GetString(bytes).TrimStart('\uFEFF');
        if (text.Contains('\0')) throw new InvalidDataException(T("Binary file.", "File binario."));
        return text;
    }

    internal static string Backup(string path)
    {
        var name = Convert.ToHexString(SHA256.HashData(Utf8.GetBytes(path.ToUpperInvariant())));
        return Path.Combine(DirectoryPath, "backups", name + ".bak");
    }

    internal static FileStream LockServer(string folder)
    {
        if (!Directory.Exists(folder)) throw new IOException(T("The server folder does not exist.", "La cartella del server non esiste."));
        var locks = Path.Combine(DirectoryPath, "locks");
        Directory.CreateDirectory(locks);
        var path = Path.TrimEndingDirectorySeparator(Within(folder, folder)).ToUpperInvariant();
        var key = Convert.ToHexString(SHA256.HashData(Utf8.GetBytes(path)));
        try { return new FileStream(Path.Combine(locks, key), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException error) { throw new IOException(T("This server is already open in another Tabula Imperi 2 session.", "Il server è già aperto in un’altra sessione di Tabula Imperi 2."), error); }
    }

    internal static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.0", AppCulture) + " GiB",
        >= 1L << 20 => (bytes / (double)(1L << 20)).ToString("0.0", AppCulture) + " MiB",
        >= 1L << 10 => (bytes / 1024d).ToString("0.0", AppCulture) + " KiB",
        _ => bytes.ToString(CultureInfo.CurrentCulture) + " B"
    };
}
