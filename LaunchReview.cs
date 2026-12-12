using System.Security.Cryptography;
using System.Text;

namespace TabulaImperi;

internal sealed record LaunchReview(string Fingerprint, bool NeedsApproval, string[] Addons)
{
    internal static LaunchReview Inspect(Server server)
    {
        static string Hash(string path)
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream));
        }

        // Model the enabled files after the queue, without moving anything before consent.
        var files = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var subfolder in new[] { "mods", "plugins", Path.Combine("plugins", "update") })
        {
            var directory = Storage.Within(server.Folder, Path.Combine(server.Folder, subfolder));
            if (!Directory.Exists(directory)) continue;
            foreach (var path in Directory.EnumerateFiles(directory, "*.jar"))
                files.Add(Path.Combine(subfolder, Path.GetFileName(path)), Storage.Within(directory, path));
        }
        foreach (var pending in server.PendingAddons)
        {
            var folder = server.AddonFolder ?? throw new IOException(T("Check the add-on folder.", "Controlla la cartella degli addon."));
            var stage = Catalog.VerifiedStage(server, pending);
            if (pending.OldFile != null) files.Remove(Path.Combine(folder, Storage.FileName(pending.OldFile)));
            if (pending.Enabled) files[Path.Combine(folder, Storage.FileName(pending.Link.File))] = stage;
        }

        var launcher = Hash(server.Jar);
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Append(string key, string value) =>
            digest.AppendData(Encoding.UTF8.GetBytes($"{key.ToUpperInvariant()}\0{value}\0"));
        Append(server.Folder, "server");
        Append(server.Jar, launcher);
        if (server.Java is { Length: > 0 } java) Append(java, Hash(java));
        foreach (var (name, path) in files) Append(name, Hash(path));
        var fingerprint = Convert.ToHexString(digest.GetHashAndReset());
        var originalDownload = server.ApprovedLaunchSha256 == null && server.DownloadedLauncherSha256 == launcher
            && files.Count == 0 && string.IsNullOrEmpty(server.Java);
        return new(fingerprint, !originalDownload && server.ApprovedLaunchSha256 != fingerprint, files.Keys.ToArray());
    }

    internal void VerifyInstalled(Server server)
    {
        if (server.PendingAddons.Count != 0 || Inspect(server).Fingerprint != Fingerprint)
            throw new IOException(T("Launch files changed during startup. Check them and try again.",
                "I file di avvio sono cambiati durante la preparazione. Controllali e riprova."));
    }
}
