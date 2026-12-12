using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TabulaImperi;

internal sealed record AddonDependency(string Project, string Version, string File);
internal sealed record Release(string File, string Version, string Url, string Sha1, string Sha512, AddonDependency[] Required, string Id);
internal sealed record InstalledAddon(string Path, bool Enabled, string Name, string Version, string Description, byte[]? Icon, AddonProject? Project,
    string ReleaseId = "");
internal sealed record CatalogFilter(string Category = "", string Sort = "relevance", string Side = "", bool OpenSource = false);
internal sealed record PlannedAddon(AddonProject Project, Release Release, InstalledAddon? Old, bool Dependency);

internal static class Catalog
{
    private const string Modrinth = "https://api.modrinth.com/v2";
    internal const int PageSize = 24;
    private const long MaxJar = 128L * 1024 * 1024;
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, CheckCertificateRevocationList = true })
        { Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = 8 * 1024 * 1024 };

    static Catalog() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("TabulaImperi/2.0");

    private static string Query(params (string Name, string Value)[] items) =>
        string.Join("&", items.Select(item => $"{item.Name}={Uri.EscapeDataString(item.Value)}"));
    private static string Loader(Server server) => server.Software.ToLowerInvariant();
    private static bool ValidId(string id) => Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{1,80}\z");
    private static string Value(JsonElement element, string key)
    {
        var value = Property(element, key);
        return value.ValueKind switch { JsonValueKind.String => value.GetString() ?? "", JsonValueKind.Number => value.GetRawText(), _ => "" };
    }
    private static JsonElement Property(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value) ? value : default;
    private static IEnumerable<JsonElement> Array(JsonElement element) =>
        element.ValueKind == JsonValueKind.Array ? element.EnumerateArray() : [];
    private static bool Has(JsonElement element, string name, string value) =>
        Array(Property(element, name)).Any(item => item.ValueKind == JsonValueKind.String && item.GetString() == value);

    private static async Task<JsonDocument> Get(string path, CancellationToken token)
    {
        using var response = await Http.GetAsync(path, token);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException(T("The catalog returned error {0}.", "Il catalogo ha risposto con errore {0}.", (int)response.StatusCode));
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        return await JsonDocument.ParseAsync(stream, cancellationToken: token);
    }

    internal static async Task<AddonProject[]> Search(Server server, string game, string query, CancellationToken token, int offset = 0,
        CatalogFilter? filter = null)
    {
        if (game.Length == 0) throw new IOException(T("Start the server to detect the Minecraft version.", "Avvia il server per rilevare la versione Minecraft."));
        filter ??= new();
        List<string[]> groups =
        [
            [server.AddonFolder == "mods" ? "project_type:mod" : "project_type:plugin"],
            [$"versions:{game}"], [$"categories:{Loader(server)}"],
            filter.Side.Length == 0 ? ["server_side:required", "server_side:optional"] : [$"server_side:{filter.Side}"]
        ];
        if (filter.Category.Length > 0) groups.Add([$"categories:{filter.Category}"]);
        if (filter.OpenSource) groups.Add(["open_source:true"]);
        var facets = JsonSerializer.Serialize(groups);
        using var json = await Get($"{Modrinth}/search?{Query(("query", query), ("facets", facets), ("limit", PageSize.ToString()),
            ("offset", offset.ToString()), ("index", filter.Sort))}", token);
        return Array(Property(json.RootElement, "hits")).Select(value =>
            new AddonProject("Modrinth", Value(value, "project_id"), Value(value, "title"), "", Value(value, "icon_url"), Value(value, "latest_version")))
            .Where(project => ValidId(project.Id)).ToArray();
    }

    internal static async Task<string[]> Categories(Server server, CancellationToken token)
    {
        using var json = await Get($"{Modrinth}/tag/category", token);
        var type = server.AddonFolder == "mods" ? "mod" : "plugin";
        return Array(json.RootElement).Where(entry => Value(entry, "project_type") == type && Value(entry, "header") == "categories")
            .Select(entry => Value(entry, "name")).Where(name => name.Length > 0).Distinct().Order().ToArray();
    }

    internal static async Task<Dictionary<string, int>> DependencyHints(Server server, string game, AddonProject[] projects, CancellationToken token)
    {
        var ids = projects.Select(item => item.Latest).Where(ValidId).Distinct().ToArray();
        if (ids.Length == 0) return [];
        using var json = await Get($"{Modrinth}/versions?{Query(("ids", JsonSerializer.Serialize(ids)))}", token);
        return Array(json.RootElement).Where(entry => ValidId(Value(entry, "project_id")))
            .Select(entry => (Id: Value(entry, "project_id"), Release: ModrinthRelease(entry, Loader(server), game)))
            .Where(item => item.Release != null).GroupBy(item => item.Id)
            .ToDictionary(group => group.Key, group => group.Max(item => item.Release!.Required.Length));
    }

    internal static async Task<AddonProject> Project(string id, CancellationToken token)
    {
        if (!ValidId(id)) throw new IOException(T("The project ID is missing or invalid.", "Identificativo del progetto assente o non valido."));
        using var json = await Get($"{Modrinth}/project/{id}", token);
        var data = json.RootElement;
        return new("Modrinth", Value(data, "id"), Value(data, "title"), Value(data, "description"), Value(data, "icon_url"));
    }

    internal static async Task<(AddonProject Project, string Version)> Identify(string path, CancellationToken token)
    {
        var hash = await Task.Run(() => Hash(path), token);
        using var release = await Get($"{Modrinth}/version_file/{hash}?algorithm=sha1", token);
        var id = Value(release.RootElement, "project_id");
        if (!ValidId(id)) throw new IOException(T("Modrinth did not recognize this JAR.", "JAR non riconosciuto da Modrinth."));
        return (await Project(id, token), Value(release.RootElement, "version_number"));
    }

    internal static async Task<Release[]> Versions(Server server, AddonProject project, string game, CancellationToken token)
    {
        if (project.Provider != "Modrinth" || !ValidId(project.Id)) throw new IOException(T("Invalid Modrinth project.", "Progetto Modrinth non valido."));
        if (game.Length == 0) throw new IOException(T("Start the server to detect the Minecraft version.", "Avvia il server per rilevare la versione Minecraft."));
        var loader = Loader(server);
        var query = Query(("loaders", JsonSerializer.Serialize(new[] { loader })), ("game_versions", JsonSerializer.Serialize(new[] { game })));
        using var json = await Get($"{Modrinth}/project/{project.Id}/version?{query}", token);
        return Array(json.RootElement).OrderByDescending(item => Value(item, "date_published"), StringComparer.Ordinal)
            .Select(release => ModrinthRelease(release, loader, game)).OfType<Release>().ToArray();
    }

    private static Release? ModrinthRelease(JsonElement release, string loader, string game)
    {
        if (!Has(release, "game_versions", game) || !Has(release, "loaders", loader)) return null;
        var files = Array(Property(release, "files")).Where(item => JarName(Value(item, "filename"))).ToArray();
        if (files.Length == 0) return null;
        var file = files.FirstOrDefault(item => Property(item, "primary").ValueKind == JsonValueKind.True);
        if (file.ValueKind == JsonValueKind.Undefined) file = files[0];
        var hashes = Property(file, "hashes");
        var dependencies = Array(Property(release, "dependencies")).Where(item => Value(item, "dependency_type") == "required")
            .Select(item => new AddonDependency(Value(item, "project_id"), Value(item, "version_id"), Value(item, "file_name"))).Distinct().ToArray();
        return new(Value(file, "filename"), Value(release, "version_number"), Value(file, "url"),
            Value(hashes, "sha1"), Value(hashes, "sha512"), dependencies, Value(release, "id"));
    }

    internal static async Task<PlannedAddon[]> Plan(Server server, string game, AddonProject project, Release release,
        InstalledAddon? old, InstalledAddon[] installed, PendingAddon[] queued, CancellationToken token)
    {
        var ordered = new List<PlannedAddon>();
        var chosen = new Dictionary<string, Release>(StringComparer.Ordinal);
        var projects = new Dictionary<string, AddonProject>(StringComparer.Ordinal) { [project.Id] = project };
        var loader = Loader(server);
        await Add(project, release, old, false);
        return ordered.ToArray();

        async Task Add(AddonProject item, Release version, InstalledAddon? previous, bool dependency)
        {
            token.ThrowIfCancellationRequested();
            if (chosen.Count >= 60) throw new IOException(T("The dependency chain exceeds 60 projects.", "La catena di dipendenze supera 60 progetti."));
            chosen.Add(item.Id, version);
            foreach (var need in version.Required)
            {
                var id = need.Project;
                Release? exact = null;
                if (need.Version.Length > 0)
                {
                    if (!ValidId(need.Version)) throw new IOException(T("Invalid dependency version for {0}.", "Versione di dipendenza non valida per {0}.", item.Name));
                    using var response = await Get($"{Modrinth}/version/{need.Version}", token);
                    var exactProject = Value(response.RootElement, "project_id");
                    if (id.Length > 0 && id != exactProject) throw new IOException(T("Inconsistent dependency for {0}.", "Dipendenza incoerente per {0}.", item.Name));
                    id = exactProject;
                    exact = ModrinthRelease(response.RootElement, loader, game)
                        ?? throw new IOException(T("A version required by {0} is incompatible with Minecraft {1} and {2}.", "Una versione richiesta da {0} non è compatibile con Minecraft {1} e {2}.", item.Name, game, server.Software));
                }
                if (!ValidId(id))
                {
                    if (need.File.Length > 0 && installed.Any(entry => entry.Enabled &&
                        BaseName(entry.Path).Equals(need.File, StringComparison.OrdinalIgnoreCase))) continue;
                    throw new IOException(T("A required dependency of {0} has no downloadable project{1}.", "Dipendenza obbligatoria di {0} priva di un progetto scaricabile{1}.", item.Name, (need.File.Length > 0 ? $" ({need.File})" : "")));
                }
                if (chosen.TryGetValue(id, out var planned))
                {
                    if (exact != null && planned.Id != exact.Id) throw new IOException(T("The dependencies of {0} require incompatible versions.", "Le dipendenze di {0} richiedono versioni incompatibili.", item.Name));
                    continue;
                }
                var pending = queued.FirstOrDefault(entry => entry.Link.Project.Id == id && entry.Link.Project.Provider == "Modrinth");
                if (pending != null)
                {
                    if (pending.Enabled && (exact == null || pending.Link.ReleaseId == exact.Id || pending.Link.Sha1 == exact.Sha1)) continue;
                    throw new IOException(T("A dependency of {0} has an incompatible change queued.", "La dipendenza di {0} ha una modifica in coda incompatibile.", item.Name));
                }
                var candidates = installed.Where(entry => entry.Project?.Id == id && entry.Project.Provider == "Modrinth").ToArray();
                if (candidates.Length > 1) throw new IOException(T("More than one JAR is present for the same dependency of {0}.", "Sono presenti più JAR per la stessa dipendenza di {0}.", item.Name));
                var current = candidates.SingleOrDefault();
                if (current?.Enabled == true && (exact == null || current.ReleaseId == exact.Id ||
                    (exact.Sha1.Length != 0 && (await Task.Run(() => Hash(current.Path), token)).Equals(exact.Sha1, StringComparison.OrdinalIgnoreCase)))) continue;
                if (!projects.TryGetValue(id, out var required)) projects[id] = required = await Project(id, token);
                var compatible = exact ?? (await Versions(server, required, game, token)).FirstOrDefault(candidate => candidate.Url.Length > 0);
                if (compatible is not { Url.Length: > 0 }) throw new IOException(T("No downloadable JAR for dependency {0}.", "Nessun JAR scaricabile per la dipendenza {0}.", required.Name));
                await Add(required, compatible, current, true);
            }
            ordered.Add(new(item, version, previous, dependency));
        }
    }

    internal static async Task<InstalledAddon[]> ResolveInstalled(InstalledAddon[] items, CancellationToken token, HttpClient? client = null)
    {
        var result = items.ToDictionary(item => item.Path, StringComparer.OrdinalIgnoreCase);
        var unknown = await Task.Run(() => items.Where(item => item.Project?.Provider != "Modrinth")
            .Select(item => (Addon: item, Hash: Hash(item.Path))).ToArray(), token);
        foreach (var batch in unknown.Chunk(60))
        {
            using var json = await QueryHashes(client ?? Http, "version_files", new { hashes = batch.Select(item => item.Hash), algorithm = "sha1" }, token);
            foreach (var (addon, hash) in batch)
            {
                var match = Property(json.RootElement, hash);
                var id = Value(match, "project_id");
                if (ValidId(id)) result[addon.Path] = addon with
                {
                    Project = new("Modrinth", id, addon.Name, "", ""),
                    Version = Value(match, "version_number"),
                    ReleaseId = Value(match, "id")
                };
            }
        }
        return items.Select(item => result[item.Path]).ToArray();
    }

    internal static async Task<(InstalledAddon Item, Release Release)[]> Updates(Server server, InstalledAddon[] items, CancellationToken token, HttpClient? client = null)
    {
        var version = server.Version();
        if (version.Length == 0) return [];
        var matched = await Task.Run(() => items.Where(item => item.Project?.Provider == "Modrinth")
            .Select(item => (Addon: item, Hash: Hash(item.Path))).ToArray(), token);
        var updates = new List<(InstalledAddon, Release)>();
        foreach (var batch in matched.Chunk(60))
        {
            var loader = Loader(server);
            using var json = await QueryHashes(client ?? Http, "version_files/update", new
            {
                hashes = batch.Select(item => item.Hash), algorithm = "sha1", loaders = new[] { loader }, game_versions = new[] { version }
            }, token);
            foreach (var (item, hash) in batch)
            {
                var choice = Property(json.RootElement, hash);
                if (Value(choice, "project_id") == item.Project!.Id && ModrinthRelease(choice, loader, version) is { Url.Length: > 0 } release
                    && !release.Sha1.Equals(hash, StringComparison.OrdinalIgnoreCase) && release.Version != item.Version)
                    updates.Add((item, release));
            }
        }
        return updates.ToArray();
    }

    private static async Task<JsonDocument> QueryHashes(HttpClient client, string route, object body, CancellationToken token)
    {
        using var content = new StringContent(JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json");
        using var response = await client.PostAsync($"{Modrinth}/{route}", content, token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        return await JsonDocument.ParseAsync(stream, cancellationToken: token);
    }

    internal static string Hash(string path)
    {
        using var file = System.IO.File.OpenRead(path);
        return Convert.ToHexString(SHA1.HashData(file)).ToLowerInvariant();
    }

    private static bool JarName(string name) =>
        name.Length is > 4 and < 240 && name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
    private static string AddonDirectory(Server server) =>
        Storage.Within(server.Folder, Path.Combine(server.Folder, server.AddonFolder ?? throw new IOException(T("This server software has no compatible catalog.", "Software senza catalogo compatibile."))));

    private static string[] Descriptors(Server server) => server.Software switch
    {
        "Fabric" => ["fabric.mod.json"], "Forge" => ["META-INF/mods.toml"],
        "NeoForge" => ["META-INF/neoforge.mods.toml", "META-INF/mods.toml"], _ => ["paper-plugin.yml", "plugin.yml"]
    };

    internal static InstalledAddon[] Scan(Server server, AddonLink[] links)
    {
        var directory = AddonDirectory(server);
        if (!Directory.Exists(directory)) return [];
        var result = new List<InstalledAddon>();
        foreach (var path in Directory.EnumerateFiles(directory))
        {
            var enabled = !path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
            var basename = Path.GetFileName(enabled ? path : path[..^9]);
            if (!JarName(basename)) continue;
            try
            {
                if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) continue;
                var name = Path.GetFileNameWithoutExtension(basename);
                var version = "";
                var description = "";
                byte[]? icon = null;
                try
                {
                    using var jar = ZipFile.OpenRead(path);
                    var descriptor = Descriptors(server).Select(jar.GetEntry).FirstOrDefault(e => e != null);
                    if (ReadEntry(descriptor, 65536) is { } content)
                    {
                        if (descriptor!.Name == "fabric.mod.json")
                        {
                            using var json = JsonDocument.Parse(content);
                            var manifest = json.RootElement;
                            name = Value(manifest, "name") is { Length: > 0 } title ? title : name;
                            version = Value(manifest, "version");
                            description = Value(manifest, "description");
                            var visual = Property(manifest, "icon");
                            var location = visual.ValueKind == JsonValueKind.Object ? visual.EnumerateObject().FirstOrDefault().Value : visual;
                            if (location.ValueKind == JsonValueKind.String)
                                icon = ReadEntry(jar.GetEntry(location.GetString()!), 512 * 1024);
                        }
                        else
                        {
                            // shortcut: most metadata uses single-line fields, use a full parser if multiline metadata becomes important.
                            var text = Storage.Utf8.GetString(content);
                            var toml = descriptor.Name.EndsWith(".toml");
                            string Read(string label) => Regex.Match(text, $@"(?m)^\s*{label}\s*{(toml ? "=" : ":")}\s*([^\r\n]+)")
                                .Groups[1].Value.Trim().Trim('\'', '"');
                            name = Read(toml ? "displayName" : "name") is { Length: > 0 } title ? title : name;
                            version = Read("version");
                            description = Read("description");
                            if (toml && Read("logoFile") is { Length: > 0 } logo) icon = ReadEntry(jar.GetEntry(logo), 512 * 1024);
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or System.Text.DecoderFallbackException) { }
                var link = links.FirstOrDefault(item => item.File.Equals(basename, StringComparison.OrdinalIgnoreCase));
                if (link != null && !Hash(path).Equals(link.Sha1, StringComparison.OrdinalIgnoreCase)) link = null;
                result.Add(new(path, enabled, name, link?.Version ?? version,
                    description.Length == 0 ? link?.Project.Description ?? "" : description, icon, link?.Project, link?.ReleaseId ?? ""));
            }
            catch (FileNotFoundException) { }
        }
        return result.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private static byte[]? ReadEntry(ZipArchiveEntry? entry, int limit)
    {
        if (entry == null || entry.Length > limit) return null;
        using var file = entry.Open();
        var content = new byte[(int)entry.Length];
        file.ReadExactly(content);
        return content;
    }

    internal static async Task<byte[]?> Icon(string url, CancellationToken token)
    {
        try
        {
            using var result = new MemoryStream();
            await Download(url, result, 512 * 1024, token);
            return result.ToArray();
        }
        catch (Exception error) when (error is IOException or HttpRequestException or OperationCanceledException) { return null; }
    }

    private static bool TrustedUrl(string url, out Uri? uri) =>
        Uri.TryCreate(url, UriKind.Absolute, out uri) && uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0
         && uri.Host == "cdn.modrinth.com";

    private static async Task Download(string url, Stream target, long limit, CancellationToken token)
    {
        if (!TrustedUrl(url, out var uri)) throw new IOException(T("The catalog download address is not allowed.", "Indirizzo di download del catalogo non autorizzato."));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        token = timeout.Token;
        using var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > limit) throw new IOException(T("The download exceeds the size limit.", "Il download supera il limite consentito."));
        await using var file = await response.Content.ReadAsStreamAsync(token);
        var buffer = new byte[65536];
        long length = 0;
        for (int count; (count = await file.ReadAsync(buffer, token)) > 0;)
        {
            length += count;
            if (length > limit) throw new IOException(T("The download exceeds the size limit.", "Il download supera il limite consentito."));
            await target.WriteAsync(buffer.AsMemory(0, count), token);
        }
    }

    internal static void Toggle(Server server, InstalledAddon addon)
    {
        var source = Storage.Within(AddonDirectory(server), addon.Path);
        var destination = addon.Enabled ? source + ".disabled" : source[..^9];
        File.Move(source, destination);
    }

    internal static string BaseName(string path) => Path.GetFileName(path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase) ? path[..^9] : path);

    internal static async Task Install(Server server, AddonProject project, Release release, InstalledAddon? old,
        Action<AddonLink> persist, CancellationToken token, Action<PendingAddon>? queue = null, bool enable = false)
    {
        if (!JarName(release.File)) throw new IOException(T("Invalid JAR name.", "Nome del JAR non valido."));
        Storage.FileName(release.File);
        if (release.Sha512.Length != 128 || !release.Sha512.All(Uri.IsHexDigit))
            throw new IOException(T("Modrinth did not supply a valid SHA-512 checksum. Download canceled.", "Modrinth non ha fornito un checksum SHA-512 valido. Download annullato."));
        if (release.Url.Length == 0) throw new IOException(T("Download the JAR from the author's website and import it into the folder using the file manager.", "Scarica il JAR dal sito dell’autore e importalo nella cartella dal file manager."));
        var directory = AddonDirectory(server);
        Directory.CreateDirectory(directory);
        var staging = Storage.Within(server.Folder, Path.Combine(server.Folder, ".tabula-pending-addons"));
        Directory.CreateDirectory(staging);
        var name = Guid.NewGuid().ToString("N") + ".pending";
        var temp = Path.Combine(staging, name);
        var staged = false;
        try
        {
            await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
                await Download(release.Url, file, MaxJar, token);
            var hash = await Task.Run(() =>
            {
                var sha1 = Hash(temp);
                using var stream = File.OpenRead(temp);
                if (release.Sha1.Length > 0 && !sha1.Equals(release.Sha1, StringComparison.OrdinalIgnoreCase) ||
                    !Convert.ToHexString(SHA512.HashData(stream)).Equals(release.Sha512, StringComparison.OrdinalIgnoreCase))
                    throw new IOException(T("The downloaded file does not match the catalog hash.", "Il file scaricato non corrisponde all’hash del catalogo."));
                stream.Position = 0;
                using var archive = new ZipArchive(stream);
                if (!Descriptors(server).Any(name => archive.GetEntry(name) != null))
                    throw new IOException(T("The JAR lacks the descriptor required by the server.", "Il JAR non contiene il descrittore richiesto dal server."));
                return sha1;
            }, token);
            var link = new AddonLink(release.File, hash, project, release.Version, release.Id, release.Sha512);
            var original = old == null ? null : Storage.Within(directory, old.Path);
            var plan = new PendingAddon(link, name, original == null ? null : Path.GetFileName(original),
                original == null ? null : Hash(original), enable || old?.Enabled != false);
            ValidateTarget(server, plan);
            if (queue != null)
            {
                queue(plan);
                staged = true;
            }
            else Apply(server, plan, () => persist(link));
        }
        finally { if (!staged) File.Delete(temp); }
    }

    private static (string Target, string? Original) ValidateTarget(Server server, PendingAddon plan)
    {
        var directory = AddonDirectory(server);
        var name = Storage.FileName(plan.Link.File);
        var suffix = plan.Enabled ? "" : ".disabled";
        var target = Storage.Within(directory, Path.Combine(directory, name + suffix));
        var sibling = Path.Combine(directory, name + (plan.Enabled ? ".disabled" : ""));
        var original = plan.OldFile == null ? null : Storage.Within(directory, Path.Combine(directory, Storage.FileName(plan.OldFile)));
        if ((Path.Exists(target) && !string.Equals(target, original, StringComparison.OrdinalIgnoreCase)) ||
            (Path.Exists(sibling) && !string.Equals(sibling, original, StringComparison.OrdinalIgnoreCase)))
            throw new IOException(T("Another JAR with this name already exists.", "Esiste già un altro JAR con questo nome."));
        return (target, original);
    }

    internal static string VerifiedStage(Server server, PendingAddon plan)
    {
        var staging = Storage.Within(server.Folder, Path.Combine(server.Folder, ".tabula-pending-addons"));
        var temp = Storage.Within(staging, Path.Combine(staging, Storage.FileName(plan.Stage)));
        if (plan.Link.Sha512 is not { Length: 128 } expected)
            throw new IOException(T("Cancel this older queued download and download it again to verify SHA-512.", "Annulla questo vecchio download in coda e scaricalo di nuovo per verificare lo SHA-512."));
        using var stream = File.OpenRead(temp);
        if (!Convert.ToHexString(SHA512.HashData(stream)).Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new IOException(T("The queued JAR has been modified.", "Il JAR in attesa è stato modificato."));
        return temp;
    }

    internal static void Apply(Server server, PendingAddon plan, Action persist)
    {
        var (target, original) = ValidateTarget(server, plan);
        var temp = VerifiedStage(server, plan);
        var staging = Path.GetDirectoryName(temp)!;
        var rollback = Path.Combine(staging, $".tabula-prev-{Guid.NewGuid():N}");
        bool moved = false, installed = false;
        try
        {
            if (original != null)
            {
                if (Hash(original) != plan.OldSha1) throw new IOException(T("The JAR {0} changed after the update was prepared.", "Il JAR {0} è cambiato dopo la preparazione dell’aggiornamento.", plan.OldFile));
                var backups = Storage.Within(server.Folder, Path.Combine(server.Folder, ".tabula-addon-backups"));
                Directory.CreateDirectory(backups);
                var backup = Storage.Within(backups, Path.Combine(backups, plan.OldSha1 + ".jar"));
                if (!File.Exists(backup)) File.Copy(original, backup);
                File.Move(original, rollback);
                moved = true;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(temp, target);
            installed = true;
            persist();
        }
        catch
        {
            if (installed) File.Move(target, temp);
            if (moved) File.Move(rollback, original!);
            throw;
        }
        if (moved) File.Delete(rollback);
    }
}
