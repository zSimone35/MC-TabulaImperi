using System.Diagnostics;
using System.IO.Compression;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace TabulaImperi;

public partial class Workspace
{
    internal static async Task Verify(string output)
    {
        var root = Path.Combine(Path.GetTempPath(), $"tabula-verifica-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        ServerProcess? live = null;
        Workspace? window = null;
        var results = new List<string>();
        try
        {
            VerifyLanguage(output);
            await VerifySecurity(root, output);
            results.Add("OK · Consenso per contenuto, privacy indipendente, verifica download e protezione della configurazione.");
            results.Add("OK · Lingua predefinita, scelta iniziale e cambio dalle impostazioni.");
            var idleJournalPath = Path.Combine(root, "ui-chiusura");
            var idle = new Workspace(new Settings { Language = Italian })
            {
                ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000,
                journal = new UiJournal(idleJournalPath)
            };
            var closed = false;
            idle.Closed += (_, _) => closed = true;
            idle.Show();
            Click(idle.WindowButtons, "Chiudi");
            Require(closed && File.ReadAllText(Path.Combine(idleJournalPath, "interfaccia.jsonl")).Contains("\"azione\":\"Chiusura\""),
                "chiusura dal pulsante X con la diagnostica attiva");
            results.Add("OK · Pulsante X con server fermo e diagnostica attiva.");

            var folder = Path.Combine(root, "Aster");
            Directory.CreateDirectory(folder);
            foreach (var name in new[] { "world", "mods", "logs", "config", "backups" })
                Directory.CreateDirectory(Path.Combine(folder, name));
            var config = Path.Combine(folder, "server.properties");
            File.WriteAllText(config, "server-port=25570\nlevel-name=world\nmotd=Aster\nwhite-list=true\n");
            File.WriteAllText(Path.Combine(folder, "ops.json"), """[{"name":"Stella"}]""");
            File.WriteAllText(Path.Combine(folder, "eula.txt"), "eula=true");
            File.WriteAllText(Path.Combine(folder, "whitelist.json"), """[{"name":"Stella"}]""");
            var jar = Path.Combine(folder, "launcher.jar");
            File.WriteAllText(Path.Combine(root, "Smoke.java"), """
                import java.io.*;
                import java.nio.file.*;
                public class Smoke {
                    public static void main(String[] args) throws Exception {
                        System.out.println("HeapMaxMiB=" + (Runtime.getRuntime().maxMemory() >> 20));
                        var eula = Path.of("eula.txt");
                        if (!Files.exists(eula)) Files.writeString(eula, "eula=false\n");
                        if (!Files.readString(eula).contains("eula=true")) {
                            System.out.println("[Server thread/INFO]: You need to agree to the EULA in order to run the server.");
                            return;
                        }
                        System.out.println("[Server thread/INFO]: Starting minecraft server version 1.21.1");
                        System.out.println("[Server thread/INFO]: Done (0.1s)! For help, type \"help\"");
                        System.out.println("[Server thread/INFO]: Stella joined the game");
                        System.out.println("[Server thread/WARN]: Avviso di prova");
                        System.err.println("[Server thread/ERROR]: Errore di prova");
                        try (var reader = new BufferedReader(new InputStreamReader(System.in))) {
                            for (String line; (line = reader.readLine()) != null;) {
                                if (line.equals("list")) System.out.println("[Server thread/INFO]: There are 1 of a max of 20 players online: Stella");
                                else if (line.equals("experience query Stella levels")) System.out.println("[Server thread/INFO]: Stella has 7 experience levels");
                                else if (line.equals("fill")) {
                                    for (int i = 0; i < 160; i++) System.out.println("[Server thread/INFO]: Riga di prova " + i);
                                }
                                else if (line.equals("stop")) return;
                                else System.out.println("Ricevuto " + line);
                            }
                        }
                    }
                }
                """);
            await RunProgram(root, "javac.exe", "Smoke.java");
            await RunProgram(root, "jar.exe", "--create", "--file", jar, "--main-class", "Smoke", "Smoke.class");
            File.WriteAllText(Path.Combine(root, "install.properties"), "fabric-loader-version=0.20.1\ngame-version=1.21.1\n");
            await RunProgram(root, "jar.exe", "--update", "--file", jar, "install.properties");
            var server = new Server { Name = "Aster", Folder = folder, Jar = jar, Software = "Fabric", RamMb = 512 };
            var oldSettings = Storage.Parse("""
                {"servers":[{"name":"V1","folder":"C:\\Server","jar":"C:\\Server\\paper.jar","software":"Paper",
                "java":null,"java_required":21,"java_verified":null,"ram_mb":4096,"unrestricted":false,"public_address":"aster.example",
                "game_version":"1.21.1","addon_links":[{"file":"p.jar","sha1":"hash","version":"2",
                "project":{"provider":"Modrinth","id":"p","name":"Plugin","description":"","icon":""}}]}]}
                """);
            Require(oldSettings.Servers.Single() is { RamMb: 4096, JavaRequired: 21, AddonLinks.Count: 1, AddonFolder: "plugins" }, "lettura impostazioni e associazioni V1");
            results.Add("OK · Lettura dei campi e delle associazioni del formato V1.");
            Require(Storage.Port(server) == 25570 && server.Version() == "1.21.1", "Configurazione Minecraft");
            Require(ServerProcess.RamRange(2) == (2, 2, 3) && ServerProcess.RamRange(4) == (2, 2, 3)
                && ServerProcess.RamRange(8) == (2, 2, 6) && ServerProcess.RamRange(16) == (2, 4, 14)
                && ServerProcess.RamRange(32) == (2, 4, 30) && ServerProcess.RamLimit(server) == 2048, "fasce automatiche della RAM");
            server.RamMb = 4096;
            live = await ServerProcess.Start(server, LaunchReview.Inspect(server));
            await WaitFor(() => live.State == Phase.Online && live.Players().Contains("Stella"), "avvio Java e roster");
            await live.Send("list");
            var heap = int.Parse(live.Logs().Single(line => line.Text.StartsWith("HeapMaxMiB=")).Text.Split('=')[1]);
            Require(live.HeapLimitMb == Math.Min(4096, ServerProcess.RamRange().Maximum * 1024)
                && Math.Abs(heap - live.HeapLimitMb) <= live.HeapLimitMb * .05, "limite heap effettivo della JVM");
            results.Add($"OK · Richiesti 4096 MiB, -Xmx{live.HeapLimitMb}m, massimo misurato da Java {heap} MiB.");
            await live.Send("say verifica");
            await live.Send("experience query Stella levels");
            await WaitFor(() => live.Logs().Any(line => line.Text.Contains("Ricevuto say verifica")), "invio comando");
            await WaitFor(() => live.Experience("Stella") == 7 && live.Logs().Any(line => line.Level == LogLevel.Error), "XP e livelli console");
            Require(live.GameVersion == "1.21.1" && live.Logs().Any(line => line.Level == LogLevel.Warning), "versione runtime e avviso console");
            live.PollMetrics();
            await Task.Delay(150);
            live.PollMetrics();
            Require(live.ReadMetrics().Samples.Length != 0 && ReferenceEquals(live.ReadMetrics().Samples, live.ReadMetrics().Samples), "campionamento di CPU e memoria");
            await live.Stop();
            await WaitFor(() => live.State == Phase.Stopped && live.Players().Length == 0, "arresto ordinato");
            live.Dispose();
            live = await ServerProcess.Start(server, LaunchReview.Inspect(server));
            await WaitFor(() => live.State == Phase.Online, "secondo avvio");
            live.Kill();
            await WaitFor(() => !live.Active, "arresto forzato");
            live.Dispose();
            live = null;
            results.Add("OK · Java, controllo versione, avvio, roster, comandi, metriche, stop e arresto forzato.");

            var zipPath = Path.Combine(root, "import.zip");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            using (var content = new StreamWriter(zip.CreateEntry("config/server.properties").Open())) content.Write("server-port=25571");
            Require(File.Exists(Path.Combine(Storage.Extract(zipPath, root), "config", "server.properties")), "importazione ZIP");
            var badZip = Path.Combine(root, "percorso.zip");
            using (var zip = ZipFile.Open(badZip, ZipArchiveMode.Create)) zip.CreateEntry("../uscita.txt");
            RequiresIo(() => Storage.Extract(badZip, root), "rifiuto percorso esterno nello ZIP");
            RequiresIo(() => Storage.Within(folder, Path.Combine(root, "import")), "blocco percorsi esterni");
            var item = ReadEntry(config)!;
            var copy = Path.Combine(folder, "copia.properties");
            CopyEntry(item, copy);
            Require(File.ReadAllText(copy) == File.ReadAllText(config), "copia file verificata");
            var renamed = Path.Combine(folder, "rinominato.properties");
            MoveEntry(ReadEntry(copy)!, renamed);
            Require(File.Exists(renamed) && !File.Exists(copy), "rinomina del file");
            File.Delete(renamed);
            results.Add("OK · Importazione ZIP, confinamento percorsi, copia e rinomina nel file manager.");

            var modPath = Path.Combine(folder, "mods", "aster-tools.jar");
            using (var zip = ZipFile.Open(modPath, ZipArchiveMode.Create))
            using (var metadata = new StreamWriter(zip.CreateEntry("fabric.mod.json").Open()))
                metadata.Write("""{"id":"aster-tools","name":"Aster Tools","version":"1.0","description":"Strumenti per il server."}""");
            var add = Catalog.Scan(server, []).Single();
            Require(add.Name == "Aster Tools" && add.Enabled, "lettura dei metadati JAR");
            Catalog.Toggle(server, add);
            var off = Catalog.Scan(server, []).Single();
            Require(!off.Enabled && off.Path.EndsWith(".disabled"), "disattivazione JAR");
            Catalog.Toggle(server, off);
            results.Add("OK · Metadati Fabric, attivazione e disattivazione JAR.");

            var secondServer = new Server { Name = "Valle", Folder = folder, Jar = jar, Software = "Vanilla" };
            var journalPath = Path.Combine(root, "ui");
            window = new Workspace(new Settings { Servers = [server, secondServer], Language = Italian })
            {
                ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000,
                journal = new UiJournal(journalPath)
            };
            window.Show();
            await Task.Delay(170);
            Capture(window.Canvas, Path.Combine(output, "01-libreria.png"));
            Click(window.PageHost, "Aster");
            Require(window.page == Page.Overview, "apertura server dalla libreria");
            Capture(window.Canvas, Path.Combine(output, "02-panoramica.png"));
            Require(window.power?.Style == window.FindResource("StartPower") && window.forcePower?.Visibility == Visibility.Collapsed
                && Descendants<Button>(window.PageHost).Any(button => AutomationProperties.GetName(button) == "Apri cartella del server"),
                "testata, pulsante verde, cartella e arresto forzato nascosto");
            Click(window.Sidebar, "File");
            await WaitFor(() => Descendants<ListBox>(window.PageHost).FirstOrDefault()?.Items.Count == 10, "contenuto del file manager");
            var listing = Descendants<ListBox>(window.PageHost).First();
            listing.SelectedItem = listing.Items.OfType<FileEntry>().Single(entry => entry.Name == "server.properties");
            Capture(window.Canvas, Path.Combine(output, "03-file.png"));
            Click(window.PageHost, "Apri / anteprima");
            var editor = Descendants<TextBox>(window.ModalOverlay).Single();
            Require(editor.Text.Contains("motd=Aster"), "apertura dell’editor dai dettagli");
            Capture(window.Canvas, Path.Combine(output, "04-editor.png"));
            editor.Text = editor.Text.Replace("motd=Aster", "motd=Aster V2");
            Click(window.ModalOverlay, "Salva");
            Require(File.ReadAllText(config).Contains("motd=Aster V2"), "salvataggio editor");
            Click(window.PageHost, "Apri / anteprima");
            Click(window.ModalOverlay, "Ripristina backup");
            Require(Descendants<TextBox>(window.ModalOverlay).Single().Text.Contains("motd=Aster\n"), "ripristino editor");
            Click(window.ModalOverlay, "Salva");
            Click(window.Sidebar, "Console");
            Require(window.page == Page.Console, "nav console");
            Click(window.Sidebar, "Giocatori");
            Require(window.page == Page.Players, "nav giocatori");
            Click(window.Sidebar, "Mod e plugin");
            await WaitFor(() => Descendants<TextBlock>(window.PageHost).Any(text => text.Text == "Aster Tools"), "scheda mod");
            Capture(window.Canvas, Path.Combine(output, "05-mod.png"));
            Click(window.PageHost, "Azioni per Aster Tools");
            var menu = Descendants<Button>(window.PageHost).Single(button => AutomationProperties.GetName(button) == "Azioni per Aster Tools").ContextMenu;
            Require(menu.IsOpen && menu.Items.OfType<MenuItem>().Any(item => (string)item.Header == "Mostra nei File"), "menu azioni del JAR");
            Require(Descendants<Button>(window.PageHost).Any(button => AutomationProperties.GetName(button) == "Cambia versione di Aster Tools"),
                "matita di cambio versione");
            var toggle = Descendants<ToggleButton>(window.PageHost).Single(button => AutomationProperties.GetName(button) == "Disattiva Aster Tools");
            Require(toggle.IsChecked == true, "stato dello switch del JAR");
            menu.ApplyTemplate();
            Require(menu.Template.FindName("MenuSurface", menu) is Border, "tema menu a comparsa");
            if (menu.ActualWidth > 0) Capture(menu, Path.Combine(output, "13-menu.png"));
            menu.IsOpen = false;
            toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await WaitFor(() => File.Exists(modPath + ".disabled") && !window.catalogMutation &&
                Descendants<ToggleButton>(window.PageHost).Any(button => AutomationProperties.GetName(button) == "Attiva Aster Tools"), "disattivazione dallo switch");
            Descendants<ToggleButton>(window.PageHost).Single(button => AutomationProperties.GetName(button) == "Attiva Aster Tools")
                .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await WaitFor(() => File.Exists(modPath) && !window.catalogMutation, "attivazione dallo switch");
            Click(window.Sidebar, "I miei server");
            Require(!Descendants<Button>(window.Sidebar).Any(button => AutomationProperties.GetName(button) is "Cambia server" or "Giocatori"), "libreria senza voce di gestione");
            Click(window.PageHost, "Valle");
            Require(window.selected == secondServer && window.page == Page.Overview, "cambio server dalla libreria");
            window.Select(server);
            Click(window.Sidebar, "Connessione");
            Click(window.Sidebar, "Configurazione");
            window.PageHost.UpdateLayout();
            var ram = Descendants<Slider>(window.PageHost).Single();
            Require(ram.Minimum == 2 && !Descendants<TextBox>(window.PageHost).Any(field =>
                AutomationProperties.GetName(field) is "Versione Java minima" or "Versione Minecraft"), "slider e rilevamento automatico");
            Capture(window.Canvas, Path.Combine(output, "07-configurazione.png"));
            if (ram.Maximum >= 4)
            {
                ram.Value = 4;
                Click(window.PageHost, "Salva configurazione");
                Require(server.RamMb == 4096 && ServerProcess.RamLimit(server) == 4096, "slider RAM 4 GiB e limite al riavvio");
            }
            Click(window.PageHost, "Proprietà Minecraft");
            window.PageHost.UpdateLayout();
            var portField = Descendants<TextBox>(window.PageHost).Single(field => AutomationProperties.GetName(field) == "Porta locale");
            var motdField = Descendants<RichTextBox>(window.PageHost).Single();
            motdField.Document = MotdDocument("Benvenuto");
            var message = motdField.Document.Blocks.OfType<Paragraph>().Single().Inlines.OfType<Run>().Single();
            motdField.Selection.Select(message.ContentStart, message.ContentEnd);
            Click(window.PageHost, "Rosso");
            portField.Text = "25572";
            Capture(window.Canvas, Path.Combine(output, "16-proprieta.png"));
            var saveProperties = Descendants<Button>(window.PageHost).Single(button => AutomationProperties.GetName(button) == "Salva proprietà");
            Click(window.PageHost, "Salva proprietà");
            Require(Equals(saveProperties.Content, "Salvato") && saveProperties.Background is RadialGradientBrush, "animazione radiale del salvataggio");
            await Task.Delay(455);
            Capture(window.Canvas, Path.Combine(output, "19-salvato.png"));
            await WaitFor(() => Equals(saveProperties.Content, "Salva proprietà") && saveProperties.IsHitTestVisible, "ripristino del pulsante di salvataggio");
            Require(Storage.Port(server) == 25572 && Storage.Property(server, "server.properties", "motd") == "§cBenvenuto" &&
                File.ReadAllText(config).Contains(@"motd=\u00a7cBenvenuto"), "scrittura MOTD colorato e porta da editor");
            Click(window.Sidebar, "Panoramica");
            window.PageHost.UpdateLayout();
            Require(Descendants<TextBlock>(window.PageHost).Any(label => label.Text == "127.0.0.1:25572"), "indirizzo nella panoramica");
            var changedProperties = File.ReadAllText(config).Replace("server-port=25572", "server-port=25573");
            File.WriteAllText(config, "# commento\nunknown-key=preservata\n" + changedProperties);
            window.Tick();
            Require(Descendants<TextBlock>(window.PageHost).Any(label => label.Text == "127.0.0.1:25573" ||
                label.Text == "25573"), "porta della panoramica aggiornata da modifica esterna");
            Click(window.Sidebar, "Connessione");
            window.PageHost.UpdateLayout();
            Require(Descendants<TextBox>(window.PageHost).Any(field => field.Text == "127.0.0.1:25573"), "indirizzo locale nella connessione");
            Require(ServerProperties.Patch("# nota\r\nextra=1\r\nserver-port: 23\r\n", new Dictionary<string, string> { ["server-port"] = "24" })
                == "# nota\r\nextra=1\r\nserver-port=24\r\n", "preservazione dei campi properties esterni");

            var archive = Path.Combine(root, "archivio-server.zip");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(jar, "server/fabric-server.jar");
                zip.CreateEntryFromFile(modPath, "server/mods/aster-tools.jar");
                zip.CreateEntryFromFile(config, "server/server.properties");
                using (var pack = new StreamWriter(zip.CreateEntry("server/world/datapacks/demo/pack.mcmeta").Open())) pack.Write("{}");
                using var notes = new StreamWriter(zip.CreateEntry("note.txt").Open());
                notes.Write("Contenuto dell’archivio");
            }
            window.Navigate(Page.Library);
            var opening = window.OpenArchivePreview(archive);
            window.ModalOverlay.UpdateLayout();
            Require(Descendants<ProgressBar>(window.ModalOverlay).Any(bar => AutomationProperties.GetName(bar) == "Analisi dello ZIP"),
                "progresso analisi ZIP");
            await opening;
            window.ModalOverlay.UpdateLayout();
            var zipList = Descendants<ListBox>(window.ModalOverlay).Single();
            var zipLabels = Descendants<TextBlock>(window.ModalOverlay).Select(label => label.Text).ToArray();
            Require(zipList.Items.OfType<ZipItem>().Any(item => item.Path == "note.txt")
                && zipList.Items.OfType<ZipItem>().Any(item => item.Path == "server/mods/aster-tools.jar") &&
                new[] { "Versione Minecraft", "1.21.1", "Fabric · fabric-server.jar", "Mod e plugin · 1", "Pacchetti · 1",
                    "File di configurazione · 1", "Impostazioni del server" }.All(zipLabels.Contains) &&
                zipLabels.Any(label => label.Contains("Porta · 25573")), "riepilogo raggruppato e contenuto completo prima dei campi");
            Require(!Descendants<TextBox>(window.ModalOverlay).Any(field => AutomationProperties.GetName(field) == "Cartella di destinazione"),
                "la destinazione è successiva all’anteprima");
            Capture(window.Canvas, Path.Combine(output, "17-importazione.png"));
            var target = Path.Combine(root, "importato");
            Require(!Directory.EnumerateDirectories(root, ".tabula-preview-*").Any() && !Directory.Exists(target), "anteprima senza estrazione");
            Click(window.ModalOverlay, "Annulla");
            Require(window.closeModal == null && !Directory.Exists(target), "annullamento dell’anteprima");
            await window.OpenArchivePreview(zipPath);
            Require(Descendants<TextBlock>(window.ModalOverlay).Any(label => label.Text.Contains("ZIP non supportato")), "avviso per uno ZIP senza server");
            Click(window.ModalOverlay, "Annulla");
            var otherZip = Path.Combine(root, "altro-java.zip");
            using (var zip = ZipFile.Open(otherZip, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(jar, "applicazione.jar");
                zip.CreateEntryFromFile(config, "server.properties");
            }
            RequiresIo(() => Storage.InspectZip(otherZip), "rifiuto di un archivio Java generico con properties");
            var brokenZip = Path.Combine(root, "danneggiato.zip");
            File.WriteAllText(brokenZip, "archivio non leggibile");
            await window.OpenArchivePreview(brokenZip);
            Require(Descendants<TextBlock>(window.ModalOverlay).Any(label => label.Text.Contains("archivio è danneggiato")), "avviso per uno ZIP illeggibile");
            Click(window.ModalOverlay, "Annulla");
            window.HideNotice();
            await window.OpenArchivePreview(archive);
            Click(window.ModalOverlay, "Avanti");
            await WaitFor(() => Descendants<TextBox>(window.ModalOverlay).Any(field => AutomationProperties.GetName(field) == "Cartella di destinazione"),
                "Avanti apre la configurazione");
            Descendants<TextBox>(window.ModalOverlay).Single(field => AutomationProperties.GetName(field) == "Nome del server").Text = "Importato dal test";
            Descendants<TextBox>(window.ModalOverlay).Single(field => AutomationProperties.GetName(field) == "Cartella di destinazione").Text = target;
            Click(window.ModalOverlay, "Indietro");
            Click(window.ModalOverlay, "Avanti");
            await WaitFor(() => Descendants<TextBox>(window.ModalOverlay).Any(field =>
                AutomationProperties.GetName(field) == "Nome del server" && field.Text == "Importato dal test"), "Indietro preserva la configurazione");
            Capture(window.Canvas, Path.Combine(output, "20-configura-importazione.png"));
            Click(window.ModalOverlay, "Importa server");
            Require(window.importing && Descendants<ProgressBar>(window.ModalOverlay).Any(bar => bar.Visibility == Visibility.Visible),
                "progresso estrazione ZIP");
            await WaitFor(() => !window.importing, "completamento dell’estrazione");
            Require(File.Exists(Path.Combine(target, "note.txt")) && File.Exists(window.selected!.Jar)
                && window.selected.Name == "Importato dal test" && !Directory.EnumerateDirectories(root, ".tabula-preview-*").Any(), "conferma dell’archivio completo");
            window.Select(server);
            results.Add("OK · Switch mod, navigazione dalla libreria, editor MOTD, porta aggiornata e importazione con anteprima e annullamento.");
            window.WriteServerIcon(server, ServerIconPng(new BitmapImage(ArtUri("logo.png"))));
            var icon = BitmapFrame.Create(new Uri(Path.Combine(folder, "server-icon.png")), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Require(icon.PixelWidth == 64 && icon.PixelHeight == 64, "conversione icona server");
            var customIcon = PresetIcon(1);
            window.WriteServerIcon(server, customIcon);
            UpdateDefaultIcon(server);
            Require(File.ReadAllBytes(Path.Combine(folder, "server-icon.png")).SequenceEqual(customIcon), "conservazione icona personalizzata");
            window.WriteServerIcon(server, DefaultIcon.Value);
            Click(window.Sidebar, "Impostazioni app");
            window.PageHost.UpdateLayout();
            Require(Descendants<TextBlock>(window.PageHost).Any(label => label.Text == "Privacy e diagnostica"), "informativa sulla diagnostica locale");
            var wallpaper = Descendants<ComboBox>(window.PageHost).Single(box => AutomationProperties.GetName(box) == "Sfondo");
            Require(wallpaper.Items.Count == 3, "tre sfondi selezionabili");
            await WaitFor(() => wallpaper.IsLoaded, "caricamento selettore sfondi");
            wallpaper.IsDropDownOpen = true;
            await WaitFor(() => wallpaper.Template.FindName("PART_Popup", wallpaper) is Popup { IsOpen: true }, "popup selettore sfondi");
            wallpaper.IsDropDownOpen = false;
            wallpaper.SelectedIndex = 2;
            Click(window.PageHost, "Salva preferenze");
            Capture(window.Canvas, Path.Combine(output, "08-preferenze.png"));
            Click(window.Sidebar, "I miei server");
            Click(window.PageHost, "Aster");
            Click(window.Sidebar, "File");
            window.Width = 1030;
            window.Height = 660;
            await Task.Delay(150);
            Capture(window.Canvas, Path.Combine(output, "06-file-1030.png"));
            results.Add("OK · Navigazione, menu popup, editor, slider RAM, metadati JAR, icona PNG 64×64 e tre sfondi.");

            var eula = Path.Combine(folder, "eula.txt");
            File.WriteAllText(eula, "# commento da preservare\neula=false\n");
            window.Width = 1400;
            window.Height = 870;
            window.Navigate(Page.Console);
            await window.StartServer(server);
            Require(window.closeModal != null && window.runtime?.Active != true, "conferma prima di Java");
            Capture(window.Canvas, Path.Combine(output, "security-launch.png"));
            Click(window.ModalOverlay, "Annulla");
            Require(server.ApprovedLaunchSha256 == null && window.runtime?.Active != true, "annullamento senza autorizzazione");
            await window.StartServer(server);
            Click(window.ModalOverlay, "Autorizza e avvia");
            await WaitFor(() => window.runtime is { Active: false, NeedsEula: true }, "primo avvio in attesa EULA");
            window.Tick();
            Require(window.closeModal != null && File.ReadAllText(eula).Contains("eula=false"), "consenso richiesto prima di scrivere");
            Capture(window.Canvas, Path.Combine(output, "09-eula.png"));
            Click(window.ModalOverlay, "No");
            Require(File.ReadAllText(eula).Contains("eula=false") && window.runtime?.Active != true, "rifiuto EULA non modifica il file");
            await window.StartServer(server);
            await WaitFor(() => window.runtime is { Active: false, NeedsEula: true }, "secondo tentativo dopo il rifiuto");
            window.Tick();
            Click(window.ModalOverlay, "Sì, accetto e avvia");
            await WaitFor(() => window.runtime is { State: Phase.Online }, "riavvio automatico dopo EULA");
            window.Tick();
            Require(File.ReadAllText(eula).Contains("# commento da preservare\neula=true"), "scrittura EULA mirata");
            Require(window.power?.Style == window.FindResource("StopPower") && window.forcePower?.Visibility == Visibility.Visible, "testata online");
            await WaitFor(() =>
            {
                window.Tick();
                var viewer = Descendants<RichTextBox>(window.PageHost).Single();
                return viewer.Document.Blocks.OfType<Paragraph>().Single().Inlines.OfType<Run>()
                    .Any(run => run.Text.Contains("Avviso di prova") && run.Foreground == Brush("WarningInk"));
            }, "colore dell’avviso");
            Capture(window.Canvas, Path.Combine(output, "10-console.png"));
            Click(window.Sidebar, "Giocatori");
            await WaitFor(() =>
            {
                window.Tick();
                return Descendants<TextBlock>(window.PageHost).Any(label => label.Text == "Livello XP 7");
            }, "livello XP nella pagina giocatori");
            Click(window.PageHost, "Azioni per Stella");
            var playerMenu = Descendants<Button>(window.PageHost).Single(button => AutomationProperties.GetName(button) == "Azioni per Stella").ContextMenu;
            Require(playerMenu.Items.OfType<MenuItem>().Any(entry => (string)entry.Header == "Rimuovi dalla whitelist…"), "rilevamento whitelist nelle azioni");
            playerMenu.IsOpen = false;
            Capture(window.Canvas, Path.Combine(output, "11-giocatori.png"));
            Click(window.PageHost, "Aggiungi alla whitelist");
            Descendants<TextBox>(window.ModalOverlay).Single().Text = "NuovoGiocatore";
            Click(window.ModalOverlay, "Aggiungi");
            await WaitFor(() => window.runtime!.Logs().Any(line => line.Text == "Ricevuto whitelist add NuovoGiocatore"), "invio comando whitelist add");
            Click(window.PageHost, "Azioni per Stella");
            playerMenu = Descendants<Button>(window.PageHost).Single(button => AutomationProperties.GetName(button) == "Azioni per Stella").ContextMenu;
            playerMenu.Items.OfType<MenuItem>().Single(entry => (string)entry.Header == "Rimuovi dalla whitelist…")
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            playerMenu.IsOpen = false;
            Click(window.ModalOverlay, "Rimuovi dalla whitelist");
            await WaitFor(() => window.runtime!.Logs().Any(line => line.Text == "Ricevuto whitelist remove Stella"), "invio comando whitelist remove");
            results.Add("OK · EULA rifiutata e accettata con riavvio, stati dei pulsanti, console colorata, XP e menu whitelist.");

            var runningBeforeEdit = window.runtime;
            var modConfig = Path.Combine(folder, "config", "aster-tools.toml");
            File.WriteAllText(modConfig, "enabled = true\n");
            window.ShowInFiles(modConfig);
            await WaitFor(() => Descendants<Button>(window.PageHost).Any(button =>
                AutomationProperties.GetName(button) == "Apri / anteprima"), "selezione della configurazione mod negli elenchi");
            Click(window.PageHost, "Apri / anteprima");
            var configEditor = Descendants<TextBox>(window.ModalOverlay).Single();
            Require(!configEditor.IsReadOnly, "editor di configurazione scrivibile a server acceso");
            configEditor.Text = "enabled = false\n";
            Click(window.ModalOverlay, "Salva");
            Require(window.closeModal == null && File.ReadAllText(modConfig) == "enabled = false\n" &&
                File.ReadAllText(Path.Combine(folder, "backups", "aster-tools.toml.bak")) == "enabled = true\n",
                "salvataggio e backup della configurazione mod mentre il server è online");
            Click(window.PageHost, "Apri / anteprima");
            configEditor = Descendants<TextBox>(window.ModalOverlay).Single();
            var openedConfig = configEditor.Text;
            configEditor.Text = "enabled = true\n";
            const string externalConfig = "enabled = false\n# aggiornato dalla mod\n";
            File.WriteAllText(modConfig, externalConfig);
            Click(window.ModalOverlay, "Salva");
            Require(window.closeModal != null && File.ReadAllText(modConfig) == externalConfig &&
                Descendants<TextBlock>(window.ModalOverlay).Any(label => label.Text.Contains("Il file è cambiato sul disco")),
                "salvataggio rifiutato quando il file cambia sul disco dopo l’apertura");
            configEditor.Text = openedConfig;
            Click(window.ModalOverlay, "Annulla");
            Click(window.Sidebar, "Configurazione");
            Click(window.PageHost, "Proprietà Minecraft");
            window.PageHost.UpdateLayout();
            Descendants<TextBox>(window.PageHost).Single(field => AutomationProperties.GetName(field) == "Porta locale").Text = "25574";
            Click(window.PageHost, "Salva proprietà");
            Require(Storage.Port(server) == 25574, "salvataggio delle proprietà grafiche a server acceso");
            Click(window.PageHost, "Apri editor del file");
            configEditor = Descendants<TextBox>(window.ModalOverlay).Single();
            Require(!configEditor.IsReadOnly, "editor di server.properties scrivibile a server acceso");
            configEditor.Text = configEditor.Text.Replace("server-port=25574", "server-port=25575");
            Click(window.ModalOverlay, "Salva");
            Require(window.closeModal == null && Storage.Port(server) == 25575 && window.runtime == runningBeforeEdit &&
                window.runtime is { State: Phase.Online }, "server.properties salvato con lo stesso server ancora online");
            results.Add("OK · Configurazioni di mod e server.properties salvate mentre Java resta online, con backup e rilevamento delle modifiche esterne.");

            try
            {
                using var token = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var hits = await Catalog.Search(server, "1.21.1", "Fabric API", token.Token);
                var project = hits.First(hit => hit.Name.Equals("Fabric API", StringComparison.OrdinalIgnoreCase));
                var releases = (await Catalog.Versions(server, project, "1.21.1", token.Token)).Where(release => release.Url.Length > 0).Take(2).ToArray();
                Click(window.Sidebar, "Mod e plugin");
                Click(window.PageHost, "Catalogo");
                await WaitFor(() => Descendants<Button>(window.PageHost).Any(button => AutomationProperties.GetName(button) == "Installa"),
                    "catalogo popolato senza premere Cerca");
                var searchBox = Descendants<TextBox>(window.PageHost).Single();
                searchBox.Text = "Fabric API";
                Click(window.PageHost, "Cerca");
                await WaitFor(() => Descendants<TextBlock>(window.PageHost).Any(label => label.Text == "Fabric API"), "ricerca del catalogo");
                var fabricCard = Descendants<Border>(window.PageHost).First(panel => panel.Child is Grid grid &&
                    grid.Children.OfType<StackPanel>().Any(stack => stack.Children.OfType<TextBlock>().Any(label => label.Text == "Fabric API")));
                Click(fabricCard, "Installa");
                await WaitFor(() => server.PendingAddons.Count == 1, "installazione durante il funzionamento in coda");
                Require(window.page == Page.Addons && window.browsing && window.catalogSearch == "Fabric API"
                    && !File.Exists(Path.Combine(folder, "mods", releases[0].File)), "ricerca conservata e JAR ancora isolato");
                await WaitFor(() => !window.catalogMutation, "completamento verifica della coda");
                Capture(window.Canvas, Path.Combine(output, "12-catalogo.png"));
                await window.runtime!.Stop();
                await WaitFor(() => window.runtime is { Active: false }, "arresto prima di applicare le mod");
                await window.StartServer(server);
                Click(window.ModalOverlay, "Annulla");
                Require(server.PendingAddons.Count == 1 && !File.Exists(Path.Combine(folder, "mods", releases[0].File)), "annullamento conserva la coda");
                await window.StartServer(server);
                Click(window.ModalOverlay, "Autorizza e avvia");
                await WaitFor(() => window.runtime is { State: Phase.Online }, "riavvio del server con il JAR applicato");
                Require(server.PendingAddons.Count == 0 && File.Exists(Path.Combine(folder, "mods", releases[0].File)),
                    "JAR applicato al successivo avvio");
                var previous = Catalog.Scan(server, server.AddonLinks.ToArray()).Single(installed => installed.Project?.Id == project.Id);
                var hash = Catalog.Hash(previous.Path);
                await window.runtime!.Stop();
                await WaitFor(() => window.runtime is { Active: false }, "arresto per prova sostituzione");
                await Catalog.Install(server, project, releases[1], previous, link => server.AddonLinks = [link], token.Token);
                Require(File.Exists(Path.Combine(folder, ".tabula-addon-backups", hash + ".jar")) &&
                    Catalog.Scan(server, server.AddonLinks.ToArray()).Any(installed => installed.Project?.Id == project.Id
                        && installed.Version == releases[1].Version), "sostituzione e backup Modrinth");
                var local = Catalog.Scan(server, server.AddonLinks.ToArray());
                var manual = await Catalog.ResolveInstalled(Catalog.Scan(server, []), token.Token);
                Require(manual.Any(installed => installed.Project?.Id == project.Id), "riconoscimento del JAR importato senza associazione");
                Require((await Catalog.Updates(server, local, token.Token)).Any(update => update.Item.Project?.Id == project.Id), "rilevamento aggiornamento");
                Click(window.PageHost, "Installati");
                await WaitFor(() => Descendants<Button>(window.PageHost).Any(button =>
                    AutomationProperties.GetName(button) == "Controlla aggiornamenti" && button.IsEnabled), "lettura installati prima degli aggiornamenti");
                Click(window.PageHost, "Controlla aggiornamenti");
                await WaitFor(() => Descendants<Button>(window.PageHost).Any(button =>
                    AutomationProperties.GetName(button) == "Aggiorna tutti" && button.Visibility == Visibility.Visible), "comandi di aggiornamento singolo e di gruppo");
                Capture(window.Canvas, Path.Combine(output, "14-aggiornamenti.png"));
                Require(Descendants<Button>(window.PageHost).Any(button =>
                    AutomationProperties.GetName(button) == "Scarica l’aggiornamento di Fabric API"), "icona download prima dello switch");
                Click(window.PageHost, "Aggiorna tutti");
                await WaitFor(() => !window.catalogMutation && server.AddonLinks.Any(link => link.Version == releases[0].Version), "applicazione aggiornamenti da Installati");
                Require(!window.browsing && window.page == Page.Addons, "permanenza negli Installati");
                Click(window.PageHost, "Catalogo");
                await WaitFor(() => Descendants<TextBlock>(window.PageHost).Any(label => label.Text == "Installata"), "mod riconosciuta nel catalogo");
                Require(window.catalogSearch == "Fabric API", "ricerca conservata tornando al catalogo");
                Capture(window.Canvas, Path.Combine(output, "15-installata.png"));
                results.Add("OK · Catalogo automatico, ricerca conservata, coda e riavvio, backup, badge Installata e aggiornamento di gruppo da Installati.");
            }
            catch (Exception error) { throw new InvalidOperationException("Verifica Modrinth incompleta.", error); }

            var puzzlesFolder = Path.Combine(root, "Puzzle");
            Directory.CreateDirectory(puzzlesFolder);
            var puzzlesJar = Path.Combine(puzzlesFolder, "fabric-server-mc.26.3.jar");
            using (var zip = ZipFile.Open(puzzlesJar, ZipArchiveMode.Create))
            using (var meta = new StreamWriter(zip.CreateEntry("install.properties").Open()))
                meta.Write("game-version=26.3\n");
            var puzzlesServer = new Server { Name = "Puzzle", Folder = puzzlesFolder, Jar = puzzlesJar, Software = "Fabric" };
            window.settings.MatchAddons = false;
            window.Select(puzzlesServer, Page.Addons);
            Click(window.PageHost, "Catalogo");
            await WaitFor(() => Descendants<Button>(window.PageHost).Any(button => AutomationProperties.GetName(button) == "Cerca" && button.IsEnabled), "catalogo Fabric 26.3");
            Click(window.PageHost, "Filtri");
            await WaitFor(() => window.closeModal != null, "filtri disponibili");
            window.ModalOverlay.UpdateLayout();
            Descendants<ComboBox>(window.ModalOverlay).Single(combo => AutomationProperties.GetName(combo) == "Ordinamento catalogo").SelectedIndex = 1;
            Click(window.ModalOverlay, "Applica");
            await WaitFor(() => Descendants<Button>(window.PageHost).Any(button => AutomationProperties.GetName(button) == "Filtri" && Equals(button.Content, "Filtri (1)")), "contatore filtri");
            Descendants<TextBox>(window.PageHost).Single().Text = "Puzzles Lib";
            await WaitFor(() => Descendants<Button>(window.PageHost).Any(button => AutomationProperties.GetName(button) == "Cerca" && button.IsEnabled), "pronto a cercare con filtri");
            Click(window.PageHost, "Cerca");
            await WaitFor(() => Descendants<TextBlock>(window.PageHost).Any(label => label.Text == "Puzzles Lib"), "ricerca Puzzles Lib");
            var puzzleCard = Descendants<Border>(window.PageHost).First(panel => panel.Child is Grid grid &&
                grid.Children.OfType<StackPanel>().Any(stack => stack.Children.OfType<TextBlock>().Any(label => label.Text == "Puzzles Lib")));
            Click(puzzleCard, "Installa");
            await WaitFor(() => Descendants<TextBlock>(window.ModalOverlay).Any(label => label.Text == "Forge Config API Port"), "risoluzione dipendenze di Puzzles Lib");
            Require(Descendants<TextBlock>(window.ModalOverlay).Any(label => label.Text == "Fabric API") && !Directory.Exists(Path.Combine(puzzlesFolder, "mods")),
                "anteprima delle due dipendenze prima dei download");
            Capture(window.Canvas, Path.Combine(output, "18-dipendenze.png"));
            Click(window.ModalOverlay, "Installa con dipendenze");
            await WaitFor(() => !window.catalogMutation && puzzlesServer.AddonLinks.Count == 3, "installazione dei tre JAR reali", 25);
            Require(Catalog.Scan(puzzlesServer, puzzlesServer.AddonLinks.ToArray()).Length == 3,
                "Puzzles Lib, Fabric API e Forge Config API Port installati");
            results.Add("OK · Filtri Modrinth e Puzzles Lib Fabric 26.3 con conferma e installazione delle due dipendenze reali.");
            Click(window.PageHost, "Installati");
            var installedPuzzle = Catalog.Scan(puzzlesServer, puzzlesServer.AddonLinks.ToArray()).Single(addon => addon.Name == "Puzzles Lib");
            await WaitFor(() => Descendants<Button>(window.PageHost).Any(button =>
                AutomationProperties.GetName(button) == $"Elimina {installedPuzzle.Name}" && button.IsEnabled), "cestino del JAR installato");
            Click(window.PageHost, $"Elimina {installedPuzzle.Name}");
            Require(File.Exists(installedPuzzle.Path), "nessuna eliminazione prima della conferma");
            Click(window.ModalOverlay, "Elimina definitivamente");
            await WaitFor(() => !window.catalogMutation && !File.Exists(installedPuzzle.Path), "eliminazione definitiva del JAR");
            results.Add("OK · Rimozione del JAR da Installati dopo conferma.");

            window.settings.MatchAddons = true;
            await VerifyServerFlows(window, root, output);
            results.Add("OK · Creazione guidata, download reali Vanilla, Fabric e Paper, recupero Fabric con la stessa build e conferme di eliminazione.");

            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
            {
                var publicHead = await FetchSkin("jeb_").WaitAsync(timeout.Token);
                Require(publicHead is { PixelWidth: 8, PixelHeight: 8 }, "volto della skin Mojang");
                var defaults = await LoadDefaultHeads().WaitAsync(timeout.Token);
                Require(defaults.Length == 5 && defaults.All(head => head.PixelWidth == 8 && head.PixelHeight == 8) &&
                    DefaultSkinIndex("Giocatore") == DefaultSkinIndex("giocatore"), "cinque volti 2D di ripiego stabili");
            }
            window.Select(server);
            window.Navigate(Page.Console);
            await window.StartServer(server);
            if (window.closeModal != null) Click(window.ModalOverlay, "Autorizza e avvia");
            await WaitFor(() => window.runtime is { State: Phase.Online }, "server di verifica in esecuzione per il tray");
            Require(Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "MC-TabulaImperi", "nome del processo Windows");
            var console = Descendants<RichTextBox>(window.PageHost).Single();
            await window.runtime!.Send("fill");
            await WaitFor(() =>
            {
                window.Tick();
                return console.ExtentHeight - console.ViewportHeight > 30 && console.VerticalOffset > 30;
            }, "console segue automaticamente le nuove righe");
            var follow = Descendants<ToggleButton>(window.PageHost).Single(button => AutomationProperties.GetName(button) == "Segui console");
            follow.IsChecked = false;
            follow.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            console.ScrollToHome();
            await WaitFor(() => console.VerticalOffset < 10, "lettura dell’inizio con il seguito disattivato");
            await window.runtime.Send("fill");
            await WaitFor(() =>
            {
                window.Tick();
                return new TextRange(console.Document.ContentStart, console.Document.ContentEnd).Text.Split("Riga di prova 159").Length >= 3;
            }, "secondo blocco raggiunge la console");
            Require(console.VerticalOffset < 10, "il seguito disattivato conserva la posizione");
            Click(window.PageHost, "Vai in fondo");
            await WaitFor(() => console.ExtentHeight - console.ViewportHeight - console.VerticalOffset < 10, "salto in fondo dalla toolbar");
            results.Add("OK · ZIP in due passaggi con avanzamento, animazione Salvato, controllo aggiornamenti, seguito console e nome del processo.");
            Click(window.WindowButtons, "Chiudi");
            Require(!window.IsVisible && window.runtime?.Active == true && window.tray?.Icon != null, "finestra nascosta, server online e icona tray");
            var trayMenu = window.tray!.ContextMenuStrip!;
            Require(trayMenu.Items.Cast<System.Windows.Forms.ToolStripItem>().Any(item => item.Text == "Configurazione"), "menu rapido tray");
            trayMenu.Items.Cast<System.Windows.Forms.ToolStripItem>().Single(item => item.Text == "Chiudi tutto").PerformClick();
            await WaitFor(() => window.runtime is { State: Phase.Stopped } && window.exitAfterStop, "arresto ordinato da Chiudi tutto");
            window.Tick();
            Require(File.ReadAllText(Path.Combine(journalPath, "interfaccia.jsonl")).Contains("Chiudi tutto"), "log locale delle azioni UI");
            window = null;
            results.Add("OK · Volto della skin Mojang, tray con server attivo, chiusura ordinata e log locale delle azioni.");
            File.WriteAllLines(Path.Combine(output, "verifica.txt"), results);
        }
        finally
        {
            if (live?.Active == true)
            {
                live.Kill();
                await WaitFor(() => !live.Active, "chiusura del processo di prova");
            }
            live?.Dispose();
            if (window?.runtime is { Active: true } testRun)
            {
                testRun.Kill();
                await WaitFor(() => !testRun.Active, "chiusura del server usato dai controlli UI");
            }
            if (window != null)
            {
                window.closeModal = null;
                window.Close();
            }
            Directory.Delete(root, true);
        }
    }

    private static async Task VerifyServerFlows(Workspace window, string root, string output)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await Task.WhenAll(CheckProvider("Vanilla", "1.21.1"), CheckProvider("Paper", "1.21.11"));
        window.HideNotice();
        window.Navigate(Page.Library);
        Capture(window.Canvas, Path.Combine(output, "21-libreria.png"));
        Click(window.PageHost, "Nuovo server");
        Input("Nome del nuovo server").Text = "Server guidato";
        Capture(window.Canvas, Path.Combine(output, "22-nuovo-server.png"));
        Click(window.ModalOverlay, "Avanti");
        await WaitFor(() => SelectBox("Versione del nuovo server")?.Items.Contains("26.3") == true, "caricamento versioni Minecraft", 30);
        SelectBox("Versione del nuovo server")!.SelectedItem = "26.3";
        Click(window.ModalOverlay, "Avanti");
        await WaitFor(() => SelectBox("Software del nuovo server") != null, "passaggio al software");
        SelectBox("Software del nuovo server")!.SelectedValue = "Fabric";
        Capture(window.Canvas, Path.Combine(output, "23-software.png"));
        Click(window.ModalOverlay, "Avanti");
        await WaitFor(() => Fields("Cartella del nuovo server").Any(), "passaggio alla cartella");
        var target = Path.Combine(root, "guidato");
        Input("Cartella del nuovo server").Text = target;
        Click(window.ModalOverlay, "Crea server");
        await WaitFor(() => window.settings.Servers.Any(item => item.Name == "Server guidato") && !window.importing, "creazione del server Fabric", 50);
        var created = window.settings.Servers.Single(item => item.Name == "Server guidato");
        var recipe = created.Installation;
        Require(created.Folder == target && File.Exists(created.Jar) && File.Exists(Path.Combine(target, "server-icon.png")) &&
            Directory.Exists(Path.Combine(target, "mods")) && recipe is { Software: "Fabric", Version: "26.3", Loader.Length: > 0, Installer.Length: > 0 },
            "JAR ufficiale, cartella mod, icona e versione Fabric salvata");
        window.HideNotice();
        Directory.Move(target, Path.Combine(root, "cartella-originale"));
        Click(window.Canvas, "Apri cartella del server");
        Require(Descendants<TextBlock>(window.ModalOverlay).Any(label => label.Text == "Cartella del server non trovata"), "avviso da cartella in testata");
        Click(window.ModalOverlay, "Annulla");
        window.Navigate(Page.Library);
        window.PageHost.UpdateLayout();
        Require(Descendants<TextBlock>(window.PageHost).Any(label => label.Text.StartsWith("Percorso non disponibile")), "percorso mancante evidenziato in libreria");
        Capture(window.Canvas, Path.Combine(output, "24-cartella-non-disponibile.png"));
        Click(window.PageHost, created.Name);
        Require(window.page == Page.Library && !Descendants<Button>(window.Sidebar).Any(button => AutomationProperties.GetName(button) == "Configurazione") &&
            Descendants<Button>(window.ModalOverlay).Any(button =>
            AutomationProperties.GetName(button) == "Scarica il JAR"), "libreria bloccata sul recupero del server mancante");
        Capture(window.Canvas, Path.Combine(output, "25-recupero.png"));
        Click(window.ModalOverlay, "Annulla");
        var restored = Directory.CreateDirectory(Path.Combine(root, "ripristinato")).FullName;
        await window.RestoreDownloadedServer(created, restored, ServerDownloads.Recall(created)!, new Progress<int>(), timeout.Token);
        Require(created.Folder == restored && File.Exists(created.Jar) && created.Installation == recipe &&
            Directory.Exists(Path.Combine(restored, "mods")), "ripristino della stessa versione, loader e installer Fabric");
        window.Select(created);
        Click(window.Canvas, "Elimina server");
        Capture(window.Canvas, Path.Combine(output, "26-eliminazione.png"));
        Click(window.ModalOverlay, "Mantieni cartella");
        Require(!window.settings.Servers.Contains(created) && File.Exists(created.Jar), "rimozione dalla libreria senza cancellare i file");
        window.SaveRegistration(created);
        window.Select(created);
        Click(window.Canvas, "Elimina server");
        Click(window.ModalOverlay, "Elimina anche la cartella");
        await WaitFor(() => !window.fileMutation && !Directory.Exists(restored) && !window.settings.Servers.Contains(created), "eliminazione della cartella e della registrazione");
        window.HideNotice();
        Click(window.PageHost, "Nuovo server");
        Input("Nome del nuovo server").Text = "Server con JAR personalizzato";
        Click(window.ModalOverlay, "Avanti");
        await WaitFor(() => SelectBox("Versione del nuovo server")?.Items.Count > 1, "versioni per il percorso personalizzato", 30);
        SelectBox("Versione del nuovo server")!.SelectedIndex = 0;
        Click(window.ModalOverlay, "Avanti");
        await WaitFor(() => SelectBox("Software del nuovo server")?.SelectedValue is "Personalizzato", "scelta del JAR personalizzato");
        var source = Path.Combine(root, "file-mio.jar");
        File.Move(Path.Combine(root, "download-Paper.jar"), source);
        Input("Percorso del JAR personalizzato").Text = source;
        Click(window.ModalOverlay, "Avanti");
        await WaitFor(() => Fields("Cartella del nuovo server").Any(), "cartella per JAR personalizzato");
        Input("Cartella del nuovo server").Text = Path.Combine(root, "personalizzato");
        Click(window.ModalOverlay, "Crea server");
        await WaitFor(() => window.selected?.Name == "Server con JAR personalizzato" && !window.importing, "creazione da JAR personalizzato", 25);
        Require(window.selected is { Software: "Paper", CustomInstallation: true } custom && File.Exists(custom.Jar) && File.Exists(source),
            "copia del JAR personalizzato e rilevamento del software da manifest con un nome arbitrario");
        window.HideNotice();

        IEnumerable<TextBox> Fields(string label) => Descendants<TextBox>(window.ModalOverlay).Where(field => AutomationProperties.GetName(field) == label);
        TextBox Input(string label) => Fields(label).Single();
        ComboBox? SelectBox(string label) => Descendants<ComboBox>(window.ModalOverlay).FirstOrDefault(box => AutomationProperties.GetName(box) == label);
        async Task CheckProvider(string software, string version)
        {
            var download = await ServerDownloads.Resolve(new ServerRecipe(software, version), timeout.Token);
            var file = Path.Combine(root, $"download-{software}.jar");
            await ServerDownloads.Fetch(download, file, new Progress<int>(), timeout.Token);
            Require(download.Recipe.Software == software && download.Recipe.Version == version && File.Exists(file), $"download reale {software}");
        }
    }

    private static void VerifyLanguage(string output)
    {
        var settings = Storage.Parse("""{"console_font":14}""");
        bool UnexpectedPrompt() => throw new InvalidOperationException("Richiesta di lingua inattesa.");
        Require(InitialLanguage(settings.Language, "fr", UnexpectedPrompt) == English, "inglese predefinito e lettura delle vecchie impostazioni");

        foreach (var language in new[] { English, Italian })
        {
            Exception? dialogError = null;
            Application.Current.Dispatcher.InvokeAsync(() =>
            {
                Window? prompt = null;
                try
                {
                    prompt = Application.Current.Windows.OfType<Window>().Single();
                    Require(prompt.WindowStartupLocation == WindowStartupLocation.CenterScreen, "finestra di scelta centrata");
                    if (language == Italian) Capture(prompt, Path.Combine(output, "00-scelta-lingua.png"));
                    Click(prompt, language == Italian ? "Passa all’italiano" : "Keep English");
                }
                catch (Exception error) { dialogError = error; }
                finally { if (prompt?.IsVisible == true) prompt.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            var chosen = InitialLanguage(null, Italian, ChooseStartupLanguage);
            if (dialogError != null) throw dialogError;
            Require(chosen == language, "scelta al primo avvio su Windows in italiano");
            var saved = Storage.Parse($$"""{"language":"{{chosen}}"}""");
            Require(InitialLanguage(saved.Language, Italian, UnexpectedPrompt) == chosen, "preferenza salvata senza nuova richiesta");
        }

        var preferences = new Workspace(settings)
        {
            ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
        };
        try
        {
            preferences.Show();
            Click(preferences.Sidebar, "App settings");
            Change("Language", "Save preferences", 1);
            Require(settings.Language == Italian && AutomationProperties.GetName(preferences.Wordmark) == "I miei server", "passaggio immediato all’italiano");
            Change("Lingua", "Salva preferenze", 0);
            Require(settings.Language == English && AutomationProperties.GetName(preferences.Wordmark) == "My servers", "ritorno immediato all’inglese");
            Capture(preferences.Canvas, Path.Combine(output, "00-impostazioni-inglese.png"));
        }
        finally { preferences.Close(); }

        void Change(string label, string save, int index)
        {
            preferences.PageHost.UpdateLayout();
            var selector = Descendants<ComboBox>(preferences.PageHost).Single(box => AutomationProperties.GetName(box) == label);
            selector.SelectedIndex = index;
            Click(preferences.PageHost, save);
        }
    }

    private static void Capture(FrameworkElement view, string path)
    {
        view.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(path);
        encoder.Save(output);
    }
    private static IEnumerable<T> Descendants<T>(DependencyObject source) where T : DependencyObject
    {
        if (source is T result) yield return result;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(source); index++)
        {
            foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(source, index))) yield return child;
        }
    }
    private static void Click(DependencyObject source, string name)
    {
        if (source is FrameworkElement element) element.UpdateLayout();
        var target = Descendants<Button>(source).FirstOrDefault(button => AutomationProperties.GetName(button) == name)
            ?? throw new InvalidOperationException($"Controllo non trovato · {name}");
        target.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }
    private static void Require(bool good, string description)
    {
        if (!good) throw new InvalidOperationException("Verifica fallita · " + description);
    }
    private static void RequiresIo(Action action, string description)
    {
        try { action(); }
        catch (IOException) { return; }
        Require(false, description);
    }
    private static async Task WaitFor(Func<bool> check, string description, int seconds = 8)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        try { while (!check()) await Task.Delay(75, timeout.Token); }
        catch (OperationCanceledException) { Require(false, description); }
    }
    private static async Task RunProgram(string root, string program, params string[] arguments)
    {
        var info = new ProcessStartInfo(program) { WorkingDirectory = root, CreateNoWindow = true,
            UseShellExecute = false, RedirectStandardError = true };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("JDK non disponibile.");
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Require(process.ExitCode == 0, await error);
    }
}
