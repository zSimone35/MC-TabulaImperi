using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;

namespace TabulaImperi;

public partial class Workspace
{
    private sealed class SampleService : HttpMessageHandler
    {
        internal int Skins, Matches;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri!.Host == "api.mojang.com") Interlocked.Increment(ref Skins);
            if (request.RequestUri.Host == "api.modrinth.com") Interlocked.Increment(ref Matches);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
        }
    }

    private static async Task VerifySecurity(string root, string output)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "Review")).FullName;
        var jar = Path.Combine(folder, "paper-1.21.1-1.jar");
        var server = new Server { Name = "Review", Folder = folder, Jar = jar, Software = "Paper", Installation = new("Paper", "1.21.1") };
        File.WriteAllText(jar, "sample");
        Require(LaunchReview.Inspect(server).NeedsApproval, "nome e ricetta non provano la provenienza");
        server.DownloadedLauncherSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(jar)));
        Require(!LaunchReview.Inspect(server).NeedsApproval, "download originale senza addon");
        server.ApprovedLaunchSha256 = LaunchReview.Inspect(server).Fingerprint;
        var originalTime = File.GetLastWriteTimeUtc(jar);
        File.WriteAllText(jar, "change");
        File.SetLastWriteTimeUtc(jar, originalTime);
        Require(LaunchReview.Inspect(server).NeedsApproval, "launcher cambiato a parità di data e dimensione");
        var plugins = Directory.CreateDirectory(Path.Combine(folder, "plugins")).FullName;
        var addon = Path.Combine(plugins, "sample.jar");
        File.WriteAllText(addon + ".disabled", "sample");
        server.ApprovedLaunchSha256 = LaunchReview.Inspect(server).Fingerprint;
        File.Move(addon + ".disabled", addon);
        Require(LaunchReview.Inspect(server).NeedsApproval, "attivazione addon");
        var approved = LaunchReview.Inspect(server);
        server.ApprovedLaunchSha256 = approved.Fingerprint;
        var config = Path.Combine(folder, "server.properties");
        File.WriteAllText(config, "online-mode=false\nwhite-list=true\nenable-rcon=true\nrcon.password=sample-placeholder\n");
        Require(!LaunchReview.Inspect(server).NeedsApproval, "configurazione senza nuova conferma");
        File.WriteAllText(addon, "change");
        RequiresIo(() => approved.VerifyInstalled(server), "addon sostituito dopo la conferma");

        var stage = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, ".tabula-pending-addons")).FullName, "test.pending");
        File.WriteAllText(stage, "queued");
        var project = new AddonProject("Modrinth", "id", "sample", "", "");
        var link = new AddonLink("queued.jar", Catalog.Hash(stage), project, "1",
            Sha512: Convert.ToHexString(SHA512.HashData(File.ReadAllBytes(stage))));
        var plan = new PendingAddon(link, Path.GetFileName(stage), null, null, true);
        File.WriteAllText(stage, "change");
        RequiresIo(() => Catalog.Apply(server, plan, () => { }), "rifiuto SHA-512 diverso in coda");
        Require(!File.Exists(Path.Combine(plugins, link.File)), "file modificato escluso dalla cartella attiva");
        try
        {
            await Catalog.Install(server, project, new("sample.jar", "1", "", link.Sha1, "", [], "id"), null, _ => { }, default);
            Require(false, "rifiuto download con solo SHA-1");
        }
        catch (IOException error) when (error.Message.Contains("SHA-512")) { }

        var service = new SampleService();
        using var client = new HttpClient(service);
        var target = Path.Combine(folder, "download.jar");
        var download = new ServerDownload(server.Installation, new Uri("https://example.invalid/server.jar"),
            "download.jar", new string('0', 64), HashAlgorithmName.SHA256);
        try
        {
            await ServerDownloads.Fetch(download, target, new Progress<int>(), default, client);
            Require(false, "rifiuto checksum diverso");
        }
        catch (IOException error) when (error.Message.Contains("checksum")) { }
        Require(!File.Exists(target), "rimozione download non valido");
        await VerifyPrivacy(server, config, output, service, client);
    }

    private static async Task VerifyPrivacy(Server server, string config, string output, SampleService service, HttpClient client)
    {
        var preferences = Storage.Parse("{}");
        Require(preferences.OnlineSkins && preferences.MatchAddons, "funzioni automatiche iniziali");
        preferences.Servers.Add(server);
        preferences.Language = English;
        var window = new Workspace(preferences, client)
        {
            ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
        };
        try
        {
            window.Show();
            var before = File.ReadAllText(config);
            Require(ServerAccess.Read(server) == new ServerAccess(false, true, true), "stati di accesso dal file");
            window.Select(server);
            Capture(window.Canvas, Path.Combine(output, "security-overview.png"));
            Click(window.PageHost, "Review access");
            window.PageHost.UpdateLayout();
            Require(!Descendants<TextBlock>(window.PageHost).Any(t => t.Text.Contains("sample-placeholder"))
                && !Descendants<TextBox>(window.PageHost).Any(t => t.Text.Contains("sample-placeholder"))
                && File.ReadAllText(config) == before, "password RCON assente e configurazione invariata");
            File.WriteAllBytes(config, [0]);
            window.Navigate(Page.Overview);
            Require(ServerAccess.Read(server) == default, "configurazione illeggibile");
            window.Navigate(Page.Properties);
            Require(File.ReadAllBytes(config).SequenceEqual(new byte[] { 0 }), "nessuna sovrascrittura");
            File.WriteAllText(config, before);
            File.WriteAllText(Path.Combine(server.Folder, "ops.json"), """[{"name":"SampleOne"}]""");
            File.WriteAllText(Path.Combine(server.Folder, "whitelist.json"), """[{"name":"SampleTwo"}]""");
            window.Navigate(Page.Players);
            await WaitFor(() => service.Skins == 2, "richieste per OP e whitelist");
            Click(window.PageHost, PrivacyTitle);
            await Task.Delay(150);
            Capture(window.Canvas, Path.Combine(output, "security-privacy.png"));
            SetOptions(false, true);
            window.Select(server, Page.Players);
            window.PageHost.UpdateLayout();
            Require(service.Skins == 2 && window.skinCache.Count == 0 &&
                Descendants<Image>(window.PageHost).Any(image => image.Width == 24 && image.Source != null), "solo avatar locali");
            window.Navigate(Page.Addons);
            await WaitFor(() => service.Matches == 1, "riconoscimento automatico indipendente");
            Click(window.PageHost, PrivacyTitle);
            SetOptions(true, false);
            window.Select(server, Page.Addons);
            await WaitFor(() => Descendants<TextBlock>(window.PageHost).Any(t => t.Text == "sample"), "lista locale senza rete");
            await window.MatchInstalled(Catalog.Scan(server, []), default);
            Require(service.Matches == 1, "nessuna nuova impronta inviata");
            window.Navigate(Page.Players);
            await WaitFor(() => service.Skins == 4, "riattivazione indipendente");
        }
        finally { window.Close(); }

        void SetOptions(bool skins, bool match)
        {
            window.PageHost.UpdateLayout();
            var boxes = Descendants<CheckBox>(window.PageHost).ToArray();
            boxes.Single(box => Equals(box.Content, "Load skins from Mojang")).IsChecked = skins;
            boxes.Single(box => Equals(box.Content, "Identify JARs on Modrinth")).IsChecked = match;
            Click(window.PageHost, "Save preferences");
            Require(preferences.OnlineSkins == skins && preferences.MatchAddons == match, "salvataggio privacy");
        }
    }
}
