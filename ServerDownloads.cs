using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TabulaImperi;

internal sealed record ServerRecipe(string Software, string Version, string Loader = "", string Installer = "", int Build = 0);
internal sealed record ServerDownload(ServerRecipe Recipe, Uri Url, string File, string Hash, HashAlgorithmName Algorithm);

internal static class ServerDownloads
{
    private const string Manifest = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
    private const string Fabric = "https://meta.fabricmc.net/v2/versions";
    private const string Paper = "https://fill.papermc.io/v3/projects/paper";
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, CheckCertificateRevocationList = true })
        { Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = 12 * 1024 * 1024 };

    static ServerDownloads() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("MC-TabulaImperi/2.0 (desktop Minecraft server manager)");
    internal static bool Supported(string kind) => kind is "Vanilla" or "Fabric" or "Paper";
    private static bool ValidId(string value) => Regex.IsMatch(value, @"\A[A-Za-z0-9._+-]{1,60}\z");

    internal static async Task<string[]> Versions(CancellationToken token)
    {
        using var manifest = await Json(Manifest, token);
        return manifest.RootElement.GetProperty("versions").EnumerateArray().Where(entry => entry.GetProperty("type").GetString() == "release")
            .Select(entry => entry.GetProperty("id").GetString()).OfType<string>().Where(ValidId).ToArray();
    }

    internal static ServerRecipe? Recall(Server server)
    {
        if (server.CustomInstallation) return null;
        if (server.Installation is { } saved && Supported(saved.Software) && ValidId(saved.Version)) return saved;
        var filename = Path.GetFileName(server.Jar);
        var fabric = Regex.Match(filename, @"^fabric-server-mc[.-](?<game>.+?)-loader[.-](?<loader>.+?)-launcher[.-](?<installer>.+?)\.jar$", RegexOptions.IgnoreCase);
        if (fabric.Success)
            return new("Fabric", fabric.Groups["game"].Value, fabric.Groups["loader"].Value, fabric.Groups["installer"].Value);
        var paper = Regex.Match(filename, @"^paper-(?<game>.+)-(?<build>\d+)\.jar$", RegexOptions.IgnoreCase);
        if (paper.Success && int.TryParse(paper.Groups["build"].Value, out var build)) return new("Paper", paper.Groups["game"].Value, Build: build);
        var version = server.Version();
        if (version.Length == 0) version = server.GameVersion;
        return Supported(server.Software) && ValidId(version) ? new(server.Software, version) : null;
    }

    internal static async Task<ServerDownload> Resolve(ServerRecipe recipe, CancellationToken token)
    {
        if (!ValidId(recipe.Version)) throw new IOException(T("Invalid Minecraft version.", "Versione Minecraft non valida."));
        var version = Uri.EscapeDataString(recipe.Version);
        switch (recipe.Software)
        {
            case "Vanilla":
                using (var manifest = await Json(Manifest, token))
                {
                    var item = manifest.RootElement.GetProperty("versions").EnumerateArray()
                        .FirstOrDefault(entry => entry.GetProperty("id").GetString() == recipe.Version);
                    if (item.ValueKind == JsonValueKind.Undefined) throw new IOException(T("Minecraft does not publish this version.", "Minecraft non pubblica questa versione."));
                    var infoUrl = Trusted(item.GetProperty("url").GetString(), "piston-meta.mojang.com", "launchermeta.mojang.com");
                    using var info = await Json(infoUrl.AbsoluteUri, token);
                    if (!info.RootElement.TryGetProperty("downloads", out var downloads) || !downloads.TryGetProperty("server", out var file))
                        throw new IOException(T("Mojang does not distribute a server JAR for this version.", "Mojang non distribuisce un JAR server per questa versione."));
                    return new(recipe, Trusted(file.GetProperty("url").GetString(), "piston-data.mojang.com", "launcher.mojang.com"),
                        $"vanilla-{recipe.Version}.jar", file.GetProperty("sha1").GetString() ?? "", HashAlgorithmName.SHA1);
                }
            case "Fabric":
                var loader = recipe.Loader;
                var installer = recipe.Installer;
                if (loader.Length == 0)
                {
                    using var index = await Json($"{Fabric}/loader/{version}", token);
                    var entry = index.RootElement.EnumerateArray().Select(value => value.GetProperty("loader"))
                        .FirstOrDefault(value => value.GetProperty("stable").GetBoolean());
                    if (entry.ValueKind == JsonValueKind.Undefined) throw new IOException(T("Fabric has no stable loader for Minecraft {0}.", "Fabric non ha un loader stabile per Minecraft {0}.", recipe.Version));
                    loader = entry.GetProperty("version").GetString() ?? "";
                }
                if (installer.Length == 0)
                {
                    using var index = await Json($"{Fabric}/installer", token);
                    var entry = index.RootElement.EnumerateArray().FirstOrDefault(value => value.GetProperty("stable").GetBoolean());
                    if (entry.ValueKind == JsonValueKind.Undefined) throw new IOException(T("No stable Fabric Installer is available.", "Installer Fabric stabile non disponibile."));
                    installer = entry.GetProperty("version").GetString() ?? "";
                }
                if (!ValidId(loader) || !ValidId(installer)) throw new IOException(T("Invalid Fabric Loader or Installer version.", "Versione di loader o installer Fabric non valida."));
                return new(recipe with { Loader = loader, Installer = installer },
                    new Uri($"{Fabric}/loader/{version}/{Uri.EscapeDataString(loader)}/{Uri.EscapeDataString(installer)}/server/jar"),
                    $"fabric-server-mc.{recipe.Version}-loader.{loader}-launcher.{installer}.jar", "", HashAlgorithmName.SHA256);
            case "Paper":
                using (var index = await Json($"{Paper}/versions/{version}/builds", token))
                {
                    var entry = index.RootElement.EnumerateArray()
                        .Where(value => recipe.Build > 0 ? value.GetProperty("id").GetInt32() == recipe.Build :
                            value.GetProperty("channel").GetString() == "STABLE")
                        .OrderByDescending(value => value.GetProperty("id").GetInt32()).FirstOrDefault();
                    if (entry.ValueKind == JsonValueKind.Undefined)
                        throw new IOException(recipe.Build > 0 ? T("Paper build {0} is unavailable.", "La build Paper {0} non è disponibile.", recipe.Build) :
                            T("Paper has not published a stable build for Minecraft {0} yet.", "Paper non pubblica ancora una build stabile per Minecraft {0}.", recipe.Version));
                    var file = entry.GetProperty("downloads").GetProperty("server:default");
                    return new(recipe with { Build = entry.GetProperty("id").GetInt32() },
                        Trusted(file.GetProperty("url").GetString(), "fill-data.papermc.io"),
                        Storage.FileName(file.GetProperty("name").GetString() ?? ""),
                        file.GetProperty("checksums").GetProperty("sha256").GetString() ?? "", HashAlgorithmName.SHA256);
                }
            default:
                throw new IOException(T("Choose a custom launcher JAR for this server software.", "Per questo software seleziona un JAR di avvio personalizzato."));
        }
    }

    internal static async Task<string> Fetch(ServerDownload download, string target, IProgress<int> progress, CancellationToken token, HttpClient? client = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(4));
        token = timeout.Token;
        using var response = await (client ?? Http).GetAsync(download.Url, HttpCompletionOption.ResponseHeadersRead, token);
        if (!response.IsSuccessStatusCode) throw new IOException(T("The JAR provider returned error {0}.", "Il fornitore del JAR ha risposto con errore {0}.", (int)response.StatusCode));
        const long limit = 512L * 1024 * 1024;
        var size = response.Content.Headers.ContentLength;
        if (size > limit) throw new IOException(T("The JAR exceeds 512 MiB.", "Il JAR supera 512 MiB."));
        await using var input = await response.Content.ReadAsStreamAsync(token);
        using var hash = IncrementalHash.CreateHash(download.Algorithm);
        using var fingerprint = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, FileOptions.Asynchronous))
        {
            var buffer = new byte[131072];
            long written = 0;
            var last = -1;
            for (int count; (count = await input.ReadAsync(buffer, token)) > 0;)
            {
                written += count;
                if (written > limit) throw new IOException(T("The JAR exceeds 512 MiB.", "Il JAR supera 512 MiB."));
                await output.WriteAsync(buffer.AsMemory(0, count), token);
                hash.AppendData(buffer, 0, count);
                fingerprint.AppendData(buffer, 0, count);
                var percent = size is > 0 ? (int)Math.Min(99, 100 * written / size.Value) : 0;
                if (percent != last) { last = percent; progress.Report(percent); }
            }
            if (size is > 0 && written != size) throw new IOException(T("The JAR download is incomplete.", "Il download del JAR è incompleto."));
        }
        try
        {
            ValidateChecksum(download, Convert.ToHexString(hash.GetHashAndReset()));
            VerifyLauncher(target);
            progress.Report(100);
            return Convert.ToHexString(fingerprint.GetHashAndReset());
        }
        catch { File.Delete(target); throw; }
    }

    internal static void ValidateChecksum(ServerDownload download, string actual)
    {
        if (download.Recipe.Software == "Fabric" && download.Hash.Length == 0) return;
        if (download.Hash.Length == 0 || !actual.Equals(download.Hash, StringComparison.OrdinalIgnoreCase))
            throw new IOException(T("The downloaded JAR does not match the published checksum.", "Il JAR scaricato non corrisponde al checksum pubblicato."));
    }

    internal static string VerifyLauncher(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var main = MainClass(zip);
        if (main.Length == 0 || zip.GetEntry(main.Replace('.', '/') + ".class") == null)
            throw new IOException(T("Choose an executable JAR with a main class. Install scripts require a prepared launcher.", "Scegli un JAR eseguibile con una classe di avvio. Gli script di installazione richiedono un launcher già preparato."));
        return main;
    }

    internal static string MainClass(ZipArchive zip)
    {
        if (zip.GetEntry("META-INF/MANIFEST.MF") is not { Length: > 0 and <= 65_536 } entry) return "";
        using var input = new StreamReader(entry.Open());
        var manifest = input.ReadToEnd().Replace("\r\n ", "").Replace("\n ", "");
        var name = Regex.Match(manifest, @"(?im)^Main-Class:[ \t]*([A-Za-z0-9_.$]+)[ \t]*\r?$").Groups[1].Value;
        return name;
    }

    internal static string? LauncherSoftware(string main) => main switch
    {
        var value when value.StartsWith("net.fabricmc.", StringComparison.Ordinal) => "Fabric",
        var value when value.StartsWith("io.papermc.", StringComparison.Ordinal) || value.StartsWith("com.destroystokyo.paper.", StringComparison.Ordinal) => "Paper",
        var value when value.StartsWith("org.bukkit.craftbukkit.", StringComparison.Ordinal) => "Spigot",
        var value when value.StartsWith("net.neoforged.", StringComparison.Ordinal) => "NeoForge",
        var value when value.StartsWith("net.minecraftforge.", StringComparison.Ordinal) => "Forge",
        var value when value.StartsWith("net.minecraft.server.", StringComparison.Ordinal) || value.StartsWith("net.minecraft.bundler.", StringComparison.Ordinal) => "Vanilla",
        _ => null
    };

    private static async Task<JsonDocument> Json(string url, CancellationToken token)
    {
        using var response = await Http.GetAsync(url, token);
        if (!response.IsSuccessStatusCode) throw new IOException(T("The server catalog returned error {0}.", "Il catalogo dei server ha risposto con errore {0}.", (int)response.StatusCode));
        return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
    }

    private static Uri Trusted(string? url, params string[] hosts)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !uri.IsDefaultPort ||
            uri.UserInfo.Length != 0 || !hosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
            throw new IOException(T("Unrecognized download address.", "Indirizzo del download non riconosciuto."));
        return uri;
    }
}
