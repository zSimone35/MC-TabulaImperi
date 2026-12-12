using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TabulaImperi;

public partial class Workspace
{
    private static UIElement Heading(string title, string? subtitle = null, UIElement? action = null)
    {
        var grid = GridOf([-1, 0]);
        var stack = Stack(Text(title, 23, "Ink", true));
        if (subtitle != null)
        {
            var detail = Wrap(subtitle);
            detail.Margin = new Thickness(0, 4, 12, 0);
            stack.Children.Add(detail);
        }
        Put(grid, stack);
        if (action != null) Put(grid, action, 0, 1);
        grid.Margin = new Thickness(0, 0, 0, 12);
        return grid;
    }

    private void Library()
    {
        var layout = Stack();
        body.Children.Add(Scroll(layout));
        var hero = new Grid { Height = 260, ClipToBounds = true };
        hero.Background = new LinearGradientBrush(new GradientStopCollection
        {
            new(System.Windows.Media.Color.FromRgb(10, 14, 23), 0),
            new(System.Windows.Media.Color.FromRgb(17, 26, 42), .56),
            new(System.Windows.Media.Color.FromRgb(42, 34, 41), 1)
        }, new Point(0, .60), new Point(1, .15));
        hero.Children.Add(new Image
        {
            Source = Logo.Value, Width = 214, Height = 214, Opacity = .52,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 78, 0), IsHitTestVisible = false
        });
        var caption = Stack(Text(T("MINECRAFT JAVA  /  LOCAL SERVERS", "MINECRAFT JAVA  /  SERVER LOCALI"), 11, "Accent", true),
            Text(T("My servers", "I miei server"), 45, "Ink", true),
            Wrap(settings.Servers.Count == 0 ? T("Create a server with the setup wizard\nor import one from a ZIP archive.", "Crea un server con la procedura guidata\noppure importa un server da un archivio ZIP.") :
                T("Open each server's console, players and files\nfrom the library.", "Accedi alla console, ai giocatori e ai file\ndi ciascun server dalla libreria."), 15));
        caption.Margin = new Thickness(30, 0, 15, 0);
        caption.VerticalAlignment = VerticalAlignment.Center;
        ((FrameworkElement)caption.Children[1]).Margin = new Thickness(0, 7, 0, 4);
        var actions = Row(Button(T("New server", "Nuovo server"), () => NewServer(), "Primary", "E710"),
            Button(T("Import ZIP", "Importa ZIP"), () => GuardAsync(ImportArchive), null, "E8B5"));
        actions.Margin = new Thickness(0, 20, 0, 0);
        caption.Children.Add(actions);
        hero.Children.Add(caption);
        var heroFrame = Panel(hero, 0);
        heroFrame.SizeChanged += (_, _) => hero.Clip = new RectangleGeometry(new Rect(0, 0, hero.ActualWidth, hero.ActualHeight), 9, 9);
        layout.Children.Add(heroFrame);
        var library = Stack();
        library.Margin = new Thickness(0, 20, 0, 0);
        layout.Children.Add(library);
        library.Children.Add(Heading(T("Library", "Libreria"), settings.Servers.Count switch
        {
            0 => T("No servers registered", "Nessun server registrato"), 1 => T("1 server registered", "1 server registrato"), _ => T("{0} servers registered", "{0} server registrati", settings.Servers.Count)
        }));
        var statuses = new List<(Server Server, TextBlock Location)>();
        foreach (var server in settings.Servers)
        {
            var row = GridOf([49, -1, 167, 0]);
            var tile = ServerBadge(server, 36);
            tile.HorizontalAlignment = HorizontalAlignment.Left;
            tile.VerticalAlignment = VerticalAlignment.Center;
            Put(row, tile);
            var location = Text(server.Folder, 12, "Muted");
            location.ToolTip = server.Folder;
            statuses.Add((server, location));
            var labels = Stack(Text(server.Name, 15, "Ink", true), location);
            labels.VerticalAlignment = VerticalAlignment.Center;
            Put(row, labels, 0, 1);
            var badge = Text(ServerSubtitle(server), 12, "Muted", true);
            badge.VerticalAlignment = VerticalAlignment.Center;
            Put(row, badge, 0, 2);
            Put(row, Glyph("E76C", 14, "Accent"), 0, 3);
            var button = Button(server.Name, () => Select(server));
            button.Content = row;
            button.Background = Brush(settings.Glass ? "Surface" : "SolidSurface");
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(14, 11, 14, 11);
            button.Margin = new Thickness(0, 0, 0, 7);
            library.Children.Add(button);
        }
        var nextFolderCheck = DateTime.MinValue;
        refreshLive = () =>
        {
            if (DateTime.UtcNow < nextFolderCheck) return;
            nextFolderCheck = DateTime.UtcNow.AddSeconds(5);
            foreach (var (server, location) in statuses)
            {
                var available = ServerFolderAvailable(server);
                var text = available ? server.Folder : T("Path unavailable · select to restore", "Percorso non disponibile · seleziona per ripristinare");
                if (location.Text == text) continue;
                location.Text = text;
                location.Foreground = Brush(available ? "Muted" : "DangerInk");
            }
        };
        refreshLive();
    }

    private void SaveRegistration(Server server)
    {
        if (settings.Servers.Any(item => string.Equals(Path.TrimEndingDirectorySeparator(item.Folder),
            server.Folder, StringComparison.OrdinalIgnoreCase)))
            throw new IOException(T("This folder is already registered.", "Questa cartella è già registrata."));
        settings.Servers.Add(server);
        try { Save(); }
        catch { settings.Servers.Remove(server); throw; }
    }

    private void CompleteRegistration(Server server, string message)
    {
        ResetFiles();
        ResetCatalog();
        selected = server;
        page = Page.Overview;
        Notify(message);
        Guard(() => UpdateDefaultIcon(server));
        Render();
    }

    private static string ValidateJar(string directory, string jar)
    {
        if (!Path.IsPathFullyQualified(directory.Trim()) || !Directory.Exists(directory.Trim())) throw new IOException(T("Choose an existing folder.", "Scegli una cartella esistente."));
        if (!Path.IsPathFullyQualified(jar.Trim()) || !File.Exists(jar.Trim()) ||
            !Path.GetExtension(jar.Trim()).Equals(".jar", StringComparison.OrdinalIgnoreCase)) throw new IOException(T("Choose an existing JAR.", "Scegli un JAR esistente."));
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory.Trim()));
    }

    private static string? FindJar(string folder)
    {
        var jars = Directory.EnumerateFiles(folder, "*.jar").ToArray();
        if (jars.Length == 1) return jars[0];
        var launchers = jars.Where(path => Path.GetFileName(path).StartsWith("fabric-server", StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(path).StartsWith("paper-", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(path) == "server.jar").ToArray();
        return launchers.Length == 1 ? launchers[0] : null;
    }

    private static string DetectSoftware(string jar)
    {
        var detected = ServerDownloads.LauncherSoftware(ServerDownloads.VerifyLauncher(jar));
        var name = Path.GetFileName(jar);
        return detected ?? Storage.Software.Skip(1).FirstOrDefault(kind => name.Contains(kind, StringComparison.OrdinalIgnoreCase)) ?? "Altro";
    }

    private void Overview()
    {
        var server = selected!;
        var tiles = GridOf([-1, -1, -1, -1]);
        var port = Storage.Port(server);
        var metrics = new[] { Text("—", 26, "Ink", true), Text("—", 26, "Ink", true),
            Text("0", 26, "Ink", true), Text(port.ToString(), 26, "Ink", true) };
        var names = new[] { T("Java CPU", "CPU Java"), T("Process RAM", "RAM processo"), T("Players online", "Giocatori online"), T("Local port", "Porta locale") };
        var icons = new[] { "E950", "E964", "E716", "E774" };
        for (var index = 0; index < names.Length; index++)
        {
            var title = Row(Glyph(icons[index], 14), Text(names[index], 12, "Muted", true));
            metrics[index].Margin = new Thickness(0, 7, 0, 0);
            var card = Panel(Stack(title, metrics[index]), 13);
            if (index > 0) card.Margin = new Thickness(8, 0, 0, 0);
            Put(tiles, card, 0, index);
        }

        var chart = new MetricChart();
        metrics[0].Foreground = MetricChart.CpuColor;
        metrics[1].Foreground = MetricChart.RamColor;
        var limit = ServerProcess.RamLimit(server);
        var heap = Text("", 12, "Ink", true);
        var timeLabel = Text("", 12, "Muted");
        var footer = GridOf([-1, 0]);
        Put(footer, timeLabel);
        Put(footer, heap, 0, 1);
        var chartPanel = Panel(Stack(Heading(T("Performance", "Prestazioni"), action: chart.Legend()), chart, footer));
        chart.ToolTip = T("CPU is Java’s share of total CPU capacity. RAM is the Java process working set, including memory outside the heap.",
            "La CPU è la quota totale usata da Java. La RAM è la memoria fisica del processo Java, inclusa quella esterna all’heap.");
        var alerts = Wrap(T("No active warnings.", "Nessun avviso attivo."), 13);
        var alertPanel = Panel(Stack(Heading(T("Warnings", "Avvisi")), alerts));
        var access = Wrap("", 13, "Ink");
        access.Margin = new Thickness(0, 5, 0, 0);
        var nextRead = DateTime.MinValue;
        var local = Text(LocalAddress(server), 15, "Ink", true);
        local.VerticalAlignment = VerticalAlignment.Center;
        var addressNote = Wrap("");
        var actions = Row(Button(T("Review access", "Verifica accessi"), () => Navigate(Page.Properties), "Quiet"),
            Button(T("Copy address", "Copia indirizzo"), () => CopyLocalAddress(server), null, "E8C8"));
        var connection = Panel(Stack(Heading(T("Local address", "Indirizzo locale"), null, actions),
            local, addressNote, access), 13);
        connection.Margin = new Thickness(0, 10, 0, 0);
        var bottom = GridOf([-2, -1]);
        Put(bottom, chartPanel);
        alertPanel.Margin = new Thickness(9, 0, 0, 0);
        Put(bottom, alertPanel, 0, 1);
        bottom.Margin = new Thickness(0, 10, 0, 12);
        var quick = Row(Button(T("Open console", "Apri console"), () => Navigate(Page.Console), null, "E756"),
            Button(T("View players", "Vai ai giocatori"), () => Navigate(Page.Players), null, "E716"),
            Button(T("Open files", "Apri file"), () => Navigate(Page.Files), null, "E8B7"));
        body.Children.Add(Scroll(Stack(Heading(T("Overview", "Panoramica")), tiles, connection, bottom, quick)));
        var configPath = Path.Combine(server.Folder, "server.properties");
        var lastWrite = DateTime.MinValue;
        Phase? lastPhase = null;
        var lastCount = -1;
        refreshLive = () =>
        {
            var live = Current;
            var phase = live?.State ?? Phase.Stopped;
            var active = live?.Active == true;
            var info = live?.ReadMetrics();
            var points = info?.Samples ?? Array.Empty<Sample>();
            var count = live?.PlayerCount ?? 0;
            if (count != lastCount) metrics[2].Text = (lastCount = count).ToString();
            var changed = chart.Update(points, active);
            if (changed || phase != lastPhase)
            {
                var latest = active ? points.LastOrDefault() : null;
                metrics[0].Text = latest == null ? "—" : latest.Cpu.ToString("0.0", AppCulture) + "%";
                metrics[1].Text = latest == null ? "—" : Storage.Size(latest.Memory);
                var mb = active ? live!.HeapLimitMb : limit;
                heap.Text = T("Max Java heap · {0:0.##} GiB", "Heap Java max · {0:0.##} GiB", mb / 1024d);
                timeLabel.Text = points.Length == 0 ? T("Waiting for samples", "In attesa di campioni") :
                    active ? T("Local time · up to 10 min", "Ora locale · fino a 10 min") : T("Last session · local time", "Ultima sessione · ora locale");
            }
            var stamp = File.GetLastWriteTimeUtc(configPath);
            if (phase == lastPhase && stamp == lastWrite && DateTime.UtcNow < nextRead) return;
            lastPhase = phase;
            lastWrite = stamp;
            nextRead = DateTime.UtcNow.AddSeconds(3);
            var configuredPort = Storage.Port(server);
            metrics[3].Text = configuredPort.ToString();
            local.Text = LocalAddress(server, configuredPort);
            addressNote.Text = live is { Active: true } && live.PortAtStart != configuredPort
                ? T("Port currently in use: {0}. The new port takes effect on the next start.", "Porta attualmente in uso: {0}. La nuova porta sarà usata al prossimo avvio.", live.PortAtStart) : "";
            addressNote.Visibility = addressNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            var issues = new List<string>();
            var configured = ServerAccess.Read(server);
            access.Text = "server.properties   ·   " + configured.Summary;
            if (limit != server.RamMb)
                issues.Add(T("The saved heap limit is outside this PC’s range. Java will use up to {0} MiB.",
                    "Il limite salvato è fuori dall’intervallo del PC. Java userà al massimo {0} MiB.", limit));
            if (configured.Online == false) issues.Add(T("Account verification is off. Protect direct connections against impersonation.",
                "Verifica account disattivata. Proteggi gli accessi diretti dal furto di identità."));
            if (configured.Rcon == true) issues.Add(T("RCON allows remote commands. Restrict access to a trusted network.",
                "RCON consente comandi remoti. Limita l’accesso a una rete fidata."));
            if (configured.Online == null || configured.Rcon == null || configured.Whitelist == null)
                issues.Add(T("Some access settings are missing or unreadable. Check server.properties.",
                    "Alcune impostazioni di accesso mancano o sono illeggibili. Verifica server.properties."));
            if (!Directory.Exists(server.Folder) || !File.Exists(server.Jar)) issues.Add(T("Fix the launcher path in Configuration.", "Percorso di avvio da correggere in Configurazione."));
            if (live?.State == Phase.Failed) issues.Add(T("Startup failed. See the console for details.", "Avvio fallito. Consulta la console per i dettagli."));
            if (server.Version().Length == 0) issues.Add(T("The Minecraft version will appear after the first start.", "La versione Minecraft apparirà dopo il primo avvio."));
            if (info?.Delays >= 3) issues.Add(T("{0} delays recorded in the last ten minutes.", "{0} ritardi registrati negli ultimi dieci minuti.", info.Value.Delays));
            if (info?.CpuHigh == true) issues.Add(T("Java CPU usage above 85% for about 30 seconds.", "CPU Java sopra l’85% per circa 30 secondi."));
            alerts.Text = issues.Count == 0 ? T("No active warnings.", "Nessun avviso attivo.") : string.Join("\n\n", issues);
            alerts.Foreground = Brush(issues.Count == 0 ? "Muted" : "Accent");
        };
        refreshLive();
    }

    private static TextBox Field(string accessible, string value = "", double width = double.NaN)
    {
        var box = new TextBox { Text = value, Width = width };
        AutomationProperties.SetName(box, accessible);
        return box;
    }

    private static UIElement Labeled(string label, FrameworkElement control)
    {
        var text = Text(label, 12, "Muted", true);
        text.Margin = new Thickness(0, 0, 0, 5);
        var stack = Stack(text, control);
        stack.Margin = new Thickness(0, 0, 0, 12);
        return stack;
    }
    private static Grid InputWith(UIElement input, params FrameworkElement[] actions)
    {
        var grid = GridOf([-1, .. actions.Select(_ => 0d)]);
        Put(grid, input);
        for (int i = 0; i < actions.Length; i++)
        {
            actions[i].Margin = new Thickness(7, 0, 0, 0);
            Put(grid, actions[i], 0, i + 1);
        }
        return grid;
    }

    private void NetworkPage()
    {
        var server = selected!;
        var local = Field(T("Local address", "Indirizzo locale"), LocalAddress(server));
        local.IsReadOnly = true;
        var address = Field(T("Public address", "Indirizzo pubblico"), server.PublicAddress);
        var section = Stack(Heading(T("Connection", "Connessione"), T("Use the local address on your PC and the public address to invite other players.", "Usa l’indirizzo locale sul tuo PC e quello pubblico per invitare altri giocatori.")),
            Labeled(T("Local address", "Indirizzo locale"), InputWith(local, Button(T("Copy", "Copia"), () => CopyLocalAddress(server)))),
            Labeled(T("Public address", "Indirizzo pubblico"), address),
            Row(Button(T("Save address", "Salva indirizzo"), () => Guard(() =>
            {
                var previous = server.PublicAddress;
                server.PublicAddress = address.Text.Trim();
                try { Save(); } catch { server.PublicAddress = previous; throw; }
                Notify(T("Public address saved.", "Indirizzo pubblico salvato."));
            }), "Primary"),
            Button(T("Copy address", "Copia indirizzo"), () => Guard(() =>
            {
                if (server.PublicAddress.Length == 0) throw new IOException(T("Save the public address first.", "Salva prima l’indirizzo pubblico."));
                Clipboard.SetText(server.PublicAddress);
            })),
            Button(T("Open playit.gg", "Apri playit.gg"), () => Guard(() => Launch("https://playit.gg")), "Quiet")));
        section.Children.Add(new Border { Height = 12 });
        section.Children.Add(Wrap(T("Saving an address does not test internet access. Check account verification and the whitelist before sharing it. Start the playit.gg agent separately.", "Salvare un indirizzo non verifica la raggiungibilità da Internet. Controlla la verifica account e la whitelist prima di condividerlo. Avvia separatamente l’agente playit.gg.")));
        var panel = Panel(section, 18);
        panel.MaxWidth = 720;
        panel.HorizontalAlignment = HorizontalAlignment.Left;
        panel.VerticalAlignment = VerticalAlignment.Top;
        body.Children.Add(Scroll(panel));
        refreshLive = () => { var current = LocalAddress(server); if (local.Text != current) local.Text = current; };
    }

    private static string LocalAddress(Server server, int? port = null)
    {
        var host = "127.0.0.1";
        if (System.Net.IPAddress.TryParse(Storage.Property(server, "server.properties", "server-ip"), out var bind)
            && !bind.Equals(System.Net.IPAddress.Any) && !bind.Equals(System.Net.IPAddress.IPv6Any))
            host = bind.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? $"[{bind}]" : bind.ToString();
        return $"{host}:{port ?? Storage.Port(server)}";
    }

    private void CopyLocalAddress(Server server) => Guard(() =>
    {
        var address = LocalAddress(server);
        Clipboard.SetText(address);
        Notify(T("Address copied · {0}", "Indirizzo copiato · {0}", address));
    });

    private void ServerSettings()
    {
        var server = selected!;
        var name = Field(T("Name", "Nome"), server.Name);
        var folder = Field(T("Folder", "Cartella"), server.Folder);
        var jar = Field(T("Launcher JAR", "JAR di avvio"), server.Jar);
        var range = ServerProcess.RamRange();
        var ram = SliderFor(T("Server RAM", "RAM del server"), range.Minimum, range.Maximum, ServerProcess.RamLimit(server) / 1024d);
        var ramValue = Text($"{ram.Value:0.##} GiB", 16, "Accent", true);
        ramValue.VerticalAlignment = VerticalAlignment.Center;
        ramValue.Margin = new Thickness(12, 0, 0, 0);
        ram.ValueChanged += (_, _) => ramValue.Text = $"{ram.Value:0.##} GiB";
        var java = Field("Java", server.Java ?? "");
        var detected = Wrap(server.Version() is { Length: > 0 } version ? $"Minecraft {version}" : T("Minecraft version will be detected on the first start.", "Versione Minecraft in attesa del primo avvio."));
        var software = SoftwareSelector(Storage.Software, server.Software);
        var directories = Labeled(T("Server folder", "Cartella del server"), InputWith(folder, Button(T("Browse…", "Scegli…"), () =>
        {
            if (FolderPicker(T("Choose the server folder", "Scegli cartella server"), folder.Text) is { } value) folder.Text = value;
        })));
        var jars = Labeled(T("Launcher JAR", "JAR di avvio"), InputWith(jar, Button(T("Browse…", "Scegli…"), () =>
        {
            if (FilePicker(T("Choose launcher JAR", "Scegli JAR di avvio"), T("Java archive (*.jar)|*.jar", "Archivio Java (*.jar)|*.jar"), folder.Text) is { } value) jar.Text = value;
        })));
        var javaInput = Labeled(T("Custom Java", "Java personalizzato"), InputWith(java, Button(T("Browse…", "Scegli…"), () =>
        {
            if (FilePicker(T("Choose java.exe", "Scegli java.exe"), "Java (java.exe)|java.exe") is { } value) java.Text = value;
        }), Button(T("Use system Java", "Usa Java di sistema"), () => java.Clear())));
        var save = Button(T("Save configuration", "Salva configurazione"), () => { }, "Primary");
        save.Click += (_, _) => Guard(() =>
        {
            if (!save.IsHitTestVisible) return;
            if (Locked(server) || catalogMutation || fileMutation) throw new IOException(T("Stop the server and wait for any active operations to finish.", "Ferma il server e attendi le operazioni in corso."));
            var root = ValidateJar(folder.Text, jar.Text);
            if (name.Text.Trim().Length == 0 || software.SelectedValue is not string kind) throw new IOException(T("Enter a name and select the server software.", "Completa nome e software."));
            if (settings.Servers.Any(item => item != server && string.Equals(item.Folder, root, StringComparison.OrdinalIgnoreCase)))
                throw new IOException(T("This folder is already registered.", "Questa cartella è già registrata."));
            var newJar = Path.GetFullPath(jar.Text.Trim());
            if (server.PendingAddons.Count > 0 && (server.Folder != root || server.Jar != newJar || server.Software != kind))
                throw new IOException(T("Start the server to apply queued mods before changing the paths or software.", "Avvia il server per applicare le mod in attesa prima di cambiarne i percorsi o il software."));
            if (java.Text.Trim().Length > 0 && !File.Exists(java.Text.Trim())) throw new IOException(T("The java.exe path does not exist.", "Il percorso di java.exe non esiste."));
            var previous = (server.Name, server.Folder, server.Jar, server.Software, server.Java, server.JavaRequired,
                server.RamMb, server.Unrestricted, server.GameVersion, server.LiveVersion, server.DetectedJava, server.DetectedVersionJar,
                server.Installation, server.CustomInstallation, server.DownloadedLauncherSha256);
            (server.Name, server.Folder, server.Jar, server.Software, server.Java, server.JavaRequired,
                server.RamMb, server.Unrestricted, server.GameVersion, server.LiveVersion, server.DetectedJava, server.DetectedVersionJar) =
                (name.Text.Trim(), root, newJar, kind, java.Text.Trim().Length == 0 ? null : Path.GetFullPath(java.Text.Trim()),
                    null, (int)Math.Round(ram.Value * 1024), false, server.Jar == newJar ? server.GameVersion : "", server.Jar == newJar ? server.LiveVersion : "",
                    server.Jar == newJar ? server.DetectedJava : 0, server.Jar == newJar ? server.DetectedVersionJar : "");
            if (!string.Equals(previous.Jar, newJar, StringComparison.OrdinalIgnoreCase))
            {
                server.DownloadedLauncherSha256 = null;
                server.Installation = null;
                server.CustomInstallation = false;
                server.Installation = ServerDownloads.Recall(server);
                server.CustomInstallation = server.Installation == null;
            }
            try { Save(); }
            catch
            {
                (server.Name, server.Folder, server.Jar, server.Software, server.Java, server.JavaRequired,
                    server.RamMb, server.Unrestricted, server.GameVersion, server.LiveVersion, server.DetectedJava, server.DetectedVersionJar,
                    server.Installation, server.CustomInstallation, server.DownloadedLauncherSha256) = previous;
                throw;
            }
            ResetFiles();
            ResetCatalog();
            Notify(T("Configuration saved.", "Configurazione salvata."));
            ShowSaved(save, () => { if (save.IsLoaded && selected == server && page == Page.ServerSettings) Render(); });
        });
        var ramRow = GridOf([-1, 88]);
        Put(ramRow, ram);
        Put(ramRow, ramValue, 0, 1);
        var tabs = Row(Button(T("Startup and panel", "Avvio e pannello"), () => { }, "Primary"),
            Button(T("Minecraft properties", "Proprietà Minecraft"), () => Guard(() => Navigate(Page.Properties)), null, "E9D9"));
        tabs.Margin = new Thickness(0, 0, 0, 14);
        var softwareHelp = Wrap(T("This choice updates the panel label and catalog filters. To change the server software, select its launcher JAR above.", "Questa scelta aggiorna l’etichetta del pannello e i filtri del catalogo. Per cambiare il software di avvio, seleziona il suo JAR qui sopra."), 12);
        var form = Stack(tabs, Heading(T("Configuration", "Configurazione")), ServerIconPicker(server),
            Labeled(T("Name", "Nome"), name), directories, jars, Labeled(T("Server software", "Tipo di software"), Stack(software, softwareHelp)),
            Labeled(T("Maximum Java heap (-Xmx)", "Heap Java massimo (-Xmx)"), Stack(ramRow,
                Wrap(T("Java starts with a 1 GiB heap and grows as needed. Process RAM includes other memory. Save and restart to apply changes.",
                    "Java parte con 1 GiB di heap e cresce secondo necessità. La RAM del processo include anche altra memoria. Salva e riavvia per applicare le modifiche."), 12))),
            javaInput, detected, Row(save));
        var surface = Panel(form, 18);
        surface.HorizontalAlignment = HorizontalAlignment.Left;
        surface.Width = 680;
        body.Children.Add(Scroll(surface));
        refreshLive = () =>
        {
            save.IsEnabled = !Locked(server) && !catalogMutation && !fileMutation;
            var details = server.Version() is { Length: > 0 } detectedGame ? $"Minecraft {detectedGame}" : T("Minecraft version will be detected on the first start.", "Versione Minecraft in attesa del primo avvio.");
            detected.Text = server.DetectedJava > 0 ? T("{0}   ·   Java {1}+ detected", "{0}   ·   Java {1}+ rilevato", details, server.DetectedJava) : details;
        };
        refreshLive();
    }

    private void Preferences()
    {
        var language = new ComboBox { ItemsSource = new[] { "English", "Italiano" }, SelectedIndex = IsItalian ? 1 : 0 };
        var languageLabel = T("Language", "Lingua");
        AutomationProperties.SetName(language, languageLabel);
        var glass = new CheckBox { Content = T("Show wallpaper through panels", "Mostra lo sfondo attraverso i pannelli"), IsChecked = settings.Glass };
        var wallpaperNames = WallpaperNames;
        var backgrounds = new ComboBox { ItemsSource = wallpaperNames, SelectedIndex = Math.Clamp(settings.Wallpaper, 0, wallpaperNames.Length - 1) };
        AutomationProperties.SetName(backgrounds, T("Wallpaper", "Sfondo"));
        var intensity = SliderFor(T("Wallpaper visibility", "Visibilità dello sfondo"), 20, 85, settings.WallpaperStrength, 5);
        var size = SliderFor(T("Console text size", "Dimensione testo console"), 11, 20, settings.ConsoleFont);
        var interval = SliderFor(T("Refresh interval", "Intervallo aggiornamento"), 1, 5, settings.RefreshSeconds);
        var follow = new CheckBox { Content = T("Follow new lines automatically", "Segui automaticamente le nuove righe"), IsChecked = settings.FollowConsole };
        var skins = new CheckBox { Content = T("Load skins from Mojang", "Carica le skin da Mojang"), IsChecked = settings.OnlineSkins };
        var matching = new CheckBox { Content = T("Identify JARs on Modrinth", "Riconosci i JAR su Modrinth"), IsChecked = settings.MatchAddons };
        var privacy = Heading(PrivacyTitle);
        var diagnostics = new CheckBox { Content = T("Log interface activity", "Registra le attività dell’interfaccia"), IsChecked = settings.DiagnosticsEnabled };
        var preview = new Image { Source = Wallpaper(), Height = 122, Stretch = Stretch.UniformToFill, ClipToBounds = true };
        var sizeField = (StackPanel)Labeled(T("Console text size · {0:0}", "Dimensione testo console · {0:0}", size.Value), size);
        var refreshField = (StackPanel)Labeled(T("Refresh data · every {0:0} s", "Aggiornamento dati · ogni {0:0} s", interval.Value), interval);
        var client = Stack(Heading(T("App settings", "Impostazioni del client"), T("Panel appearance, console and data refresh.", "Aspetto del pannello, console e aggiornamento dei dati.")),
            Labeled(languageLabel, language), Labeled(T("Wallpaper intensity", "Intensità dello sfondo"), intensity), Labeled(T("Appearance", "Aspetto"), glass), Labeled(T("Wallpaper", "Sfondo"), backgrounds),
            new Border { Child = preview, Margin = new Thickness(0, 0, 0, 14), ClipToBounds = true },
            new Border { BorderBrush = Brush("Line"), BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 1, 0, 13) },
            sizeField, Labeled(T("Console behavior", "Comportamento console"), follow), refreshField,
            privacy,
            Labeled(T("Player avatars", "Avatar giocatori"), Stack(skins, Wrap(SkinInfo, 12))),
            Labeled(T("Mod and plugin updates", "Aggiornamenti mod e plugin"), Stack(matching, Wrap(AddonInfo, 12))),
            Labeled(T("Interface logs", "Log interfaccia"), Stack(diagnostics,
                Wrap(T("Dates, screens, actions, shortcuts and errors stay on this PC in up to two files of about 2 MB each.",
                    "Date, schermate, azioni, scorciatoie ed errori restano sul PC in due file da circa 2 MB ciascuno."), 12))),
            Wrap(@"%LOCALAPPDATA%\TabulaImperiV2\diagnostica", 12, "Ink"),
            Wrap(T("Remove file paths, addresses, player names and secrets before sharing logs.",
                "Prima di condividere i log, rimuovi percorsi, indirizzi, nomi dei giocatori e credenziali."), 12));
        backgrounds.SelectionChanged += (_, _) =>
        {
            preview.Source = Wallpaper(backgrounds.SelectedIndex);
            Preview();
        };
        void Preview() => ApplyWallpaper(glass.IsChecked == true, backgrounds.SelectedIndex, (int)intensity.Value);
        intensity.ValueChanged += (_, _) => Preview();
        glass.Click += (_, _) => Preview();
        size.ValueChanged += (_, _) => ((TextBlock)sizeField.Children[0]).Text = T("Console text size · {0:0}", "Dimensione testo console · {0:0}", size.Value);
        interval.ValueChanged += (_, _) => ((TextBlock)refreshField.Children[0]).Text = T("Refresh data · every {0:0} s", "Aggiornamento dati · ogni {0:0} s", interval.Value);
        var actions = Row(Button(T("Save preferences", "Salva preferenze"), () => Guard(() =>
        {
            settings.ConsoleFont = (int)size.Value;
            settings.Wallpaper = backgrounds.SelectedIndex;
            settings.WallpaperStrength = (int)intensity.Value;
            settings.Glass = glass.IsChecked == true;
            settings.RefreshSeconds = (int)interval.Value;
            settings.FollowConsole = follow.IsChecked == true;
            var oldDiagnostics = settings.DiagnosticsEnabled;
            var oldPrivacy = (settings.OnlineSkins, settings.MatchAddons);
            settings.OnlineSkins = skins.IsChecked == true;
            settings.MatchAddons = matching.IsChecked == true;
            var oldLanguage = settings.Language;
            settings.Language = language.SelectedIndex == 1 ? Italian : English;
            settings.DiagnosticsEnabled = diagnostics.IsChecked == true;
            try { Save(); }
            catch
            {
                (settings.OnlineSkins, settings.MatchAddons) = oldPrivacy;
                settings.DiagnosticsEnabled = oldDiagnostics;
                settings.Language = oldLanguage;
                throw;
            }
            if (!settings.OnlineSkins && oldPrivacy.OnlineSkins)
            {
                skinRequests.Cancel();
                skinRequests.Dispose();
                skinRequests = new();
                skinCache.Clear();
            }
            if (settings.MatchAddons != oldPrivacy.MatchAddons) ResetCatalog();
            if (settings.Language != oldLanguage)
            {
                UseLanguage(settings.Language);
                UpdateTrayLabels();
                HideNotice();
            }
            timer.Interval = TimeSpan.FromSeconds(settings.RefreshSeconds);
            Notify(T("App preferences saved.", "Preferenze del client salvate."));
            Render();
        }), "Primary"), Button(T("Open data folder", "Apri cartella dati"), () => Guard(() =>
            {
                Directory.CreateDirectory(Storage.DirectoryPath);
                OpenFolder(Storage.DirectoryPath);
            })), Button(T("Interface logs", "Log interfaccia"), () => Guard(() =>
            {
                Directory.CreateDirectory(UiJournal.DirectoryPath);
                OpenFolder(UiJournal.DirectoryPath);
            })));
        actions.Margin = new Thickness(0, 10, 0, 0);
        var layout = GridOf([], -1, 0);
        var scroll = Scroll(client);
        Put(layout, scroll);
        if (scrollToPrivacy)
        {
            scrollToPrivacy = false;
            scroll.Loaded += (_, _) => scroll.ScrollToEnd();
        }
        Put(layout, actions, 1);
        var panel = Panel(layout, 18);
        panel.HorizontalAlignment = HorizontalAlignment.Left;
        panel.Width = 620;
        body.Children.Add(panel);
    }
}
