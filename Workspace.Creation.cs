using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace TabulaImperi;

public partial class Workspace
{
    private sealed class NewServerDraft
    {
        internal string Name = "";
        internal string Version = "";
        internal string Software = "Vanilla";
        internal string CustomJar = "";
        internal string Destination = "";
        internal string[]? Versions;
    }

    private void NewServer(NewServerDraft? draft = null, int step = 0)
    {
        draft ??= new();
        var customVersion = T("Detect version from custom JAR", "Versione rilevata dal JAR personalizzato");
        const string customSoftware = "Personalizzato";
        var headings = new[] { T("Name", "Nome"), T("Version", "Versione"), "Software", T("Folder", "Cartella") };
        var layout = Stack(NewServerSteps(headings, step));
        var state = Wrap("");
        var bar = ImportBar(T("Server installation progress", "Avanzamento installazione del server"));
        bar.Visibility = Visibility.Collapsed;
        var fields = Stack();
        layout.Children.Add(fields);
        layout.Children.Add(state);
        layout.Children.Add(bar);
        var left = false;
        CancellationTokenSource? operation = null;
        var back = Button(T("Back", "Indietro"), () =>
        {
            if (operation != null) return;
            closeModal?.Invoke();
            NewServer(draft, step - 1);
        }, "Quiet");
        back.Visibility = step > 0 ? Visibility.Visible : Visibility.Collapsed;
        var version = new ComboBox();
        var software = new ComboBox();
        var custom = Field(T("Custom JAR path", "Percorso del JAR personalizzato"), draft.CustomJar);
        var name = Field(T("New server name", "Nome del nuovo server"), draft.Name);
        var directory = Field(T("New server folder", "Cartella del nuovo server"), draft.Destination);

        switch (step)
        {
            case 0:
                fields.Children.Add(Heading(T("Name your server", "Dai un nome al server")));
                fields.Children.Add(Labeled(T("Library name", "Nome nella libreria"), name));
                break;
            case 1:
                fields.Children.Add(Heading(T("Choose a Minecraft version", "Scegli una versione di Minecraft")));
                AutomationProperties.SetName(version, T("New server version", "Versione del nuovo server"));
                fields.Children.Add(Labeled(T("Version", "Versione"), version));
                break;
            case 2:
                fields.Children.Add(Heading(T("Choose the server software", "Scegli il software del server")));
                var kinds = draft.Version.Length > 0 ? new[] { "Vanilla", "Fabric", "Paper", customSoftware } : [customSoftware];
                software = SoftwareSelector(kinds, kinds.Contains(draft.Software) ? draft.Software : kinds[0]);
                AutomationProperties.SetName(software, T("New server software", "Software del nuovo server"));
                var pick = Button(T("Import JAR…", "Importa JAR…"), () =>
                {
                    if (FilePicker(T("Choose a launcher JAR", "Scegli un JAR di avvio"), T("Java archive (*.jar)|*.jar", "Archivio Java (*.jar)|*.jar")) is { } path) custom.Text = path;
                }, null, "E8E5");
                fields.Children.Add(Labeled("Software", software));
                var guide = Wrap("");
                fields.Children.Add(guide);
                var customInput = (FrameworkElement)Labeled(T("Launcher JAR", "JAR di avvio"), InputWith(custom, pick));
                customInput.Margin = new Thickness(0, 9, 0, 4);
                fields.Children.Add(customInput);
                software.SelectionChanged += (_, _) => Describe();
                Describe();
                void Describe()
                {
                    customInput.Visibility = software.SelectedValue as string == customSoftware ? Visibility.Visible : Visibility.Collapsed;
                    guide.Text = (string)software.SelectedValue switch
                    {
                        "Fabric" => T("Fabric mods · Official launcher over HTTPS. No provider checksum is available.", "Mod Fabric · Launcher ufficiale via HTTPS, senza checksum del fornitore."),
                        "Paper" => T("Plugins · Latest stable Paper build over HTTPS, checked against Paper’s SHA-256.", "Plugin · Ultima build stabile via HTTPS, verificata con lo SHA-256 di Paper."),
                        "Vanilla" => T("Official server over HTTPS, checked against Mojang’s SHA-1.", "Server ufficiale via HTTPS, verificato con lo SHA-1 di Mojang."),
                        _ => T("Choose an executable server JAR prepared for direct startup.", "Seleziona un JAR server eseguibile già preparato per l’avvio diretto.")
                    };
                }
                break;
            case 3:
                fields.Children.Add(Heading(T("Choose where to create the server", "Scegli dove creare il server")));
                if (directory.Text.Length == 0)
                {
                    var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                    if (!Directory.Exists(documents)) documents = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    directory.Text = Path.Combine(documents, draft.Name);
                }
                var browse = Button(T("Choose location…", "Scegli posizione…"), () => Guard(() =>
                {
                    if (FolderPicker(T("Where to create the server folder", "Dove creare la cartella del server"), Path.GetDirectoryName(directory.Text)) is { } parent)
                        directory.Text = Path.Combine(parent, draft.Name);
                }), null, "E838");
                fields.Children.Add(Labeled(T("New server folder", "Nuova cartella del server"), InputWith(directory, browse)));
                fields.Children.Add(Labeled(T("Summary", "Riepilogo"), Wrap($"{draft.Name} · {SoftwareLabel(draft.Software)}" +
                    (draft.Version.Length > 0 ? $" · Minecraft {draft.Version}" : ""))));
                break;
        }

        Modal(T("New server", "Nuovo server"), layout, step == 3 ? T("Create server", "Crea server") : T("Next", "Avanti"), () =>
        {
            if (operation != null) return false;
            switch (step)
            {
                case 0:
                    var prior = draft.Name;
                    draft.Name = Storage.FileName(name.Text.Trim());
                    if (prior.Length > 0 && draft.Destination.Length > 0 && Path.GetFileName(draft.Destination) == prior)
                        draft.Destination = Path.Combine(Path.GetDirectoryName(draft.Destination)!, draft.Name);
                    break;
                case 1:
                    if (version.SelectedItem is not string choice) throw new IOException(T("Choose a Minecraft version.", "Scegli una versione Minecraft."));
                    draft.Version = choice == customVersion ? "" : choice;
                    break;
                case 2:
                    draft.Software = (string)software.SelectedValue;
                    draft.CustomJar = custom.Text.Trim();
                    if (draft.Software == customSoftware)
                    {
                        if (!Path.IsPathFullyQualified(draft.CustomJar) || !File.Exists(draft.CustomJar) ||
                            !Path.GetExtension(draft.CustomJar).Equals(".jar", StringComparison.OrdinalIgnoreCase))
                            throw new IOException(T("Select the custom launcher JAR.", "Seleziona il JAR di avvio personalizzato."));
                        ServerDownloads.VerifyLauncher(draft.CustomJar);
                    }
                    break;
                case 3:
                    draft.Destination = directory.Text.Trim();
                    var target = NewServerTarget(draft.Destination);
                    GuardAsync(() => Install(target));
                    return false;
            }
            Dispatcher.InvokeAsync(() => NewServer(draft, step + 1));
            return true;
        }, width: 660, extra: [back], canClose: () =>
        {
            if (step == 3 && operation != null)
            {
                operation.Cancel();
                state.Text = T("Canceling installation…", "Annullamento dell’installazione…");
                return false;
            }
            left = true;
            operation?.Cancel();
            return true;
        });
        if (step == 0) name.Focus();
        if (step == 1) GuardAsync(LoadVersions);

        async Task LoadVersions()
        {
            if (draft.Versions == null)
            {
                using var pending = new CancellationTokenSource();
                operation = pending;
                bar.Visibility = Visibility.Visible;
                state.Text = T("Loading Minecraft versions…", "Caricamento delle versioni Minecraft…");
                try { draft.Versions = await ServerDownloads.Versions(pending.Token); }
                catch (OperationCanceledException) when (pending.IsCancellationRequested) { return; }
                catch (Exception error)
                {
                    if (left) return;
                    state.Text = T("The Minecraft catalog is unavailable. You can continue with a custom JAR. {0}", "Catalogo Minecraft non disponibile. Puoi procedere con un JAR personalizzato. {0}", error.Message);
                    state.Foreground = Brush("DangerInk");
                }
                finally { operation = null; bar.Visibility = Visibility.Collapsed; }
            }
            if (left) return;
            version.ItemsSource = draft.Versions is { Length: > 0 } releases ? new[] { customVersion }.Concat(releases).ToArray() : [customVersion];
            version.SelectedItem = draft.Versions?.Contains(draft.Version) == true ? draft.Version :
                draft.Versions?.FirstOrDefault() ?? customVersion;
            if (draft.Versions != null) state.Text = "";
        }

        async Task Install(string target)
        {
            var parent = Path.GetDirectoryName(target)!;
            var temp = Storage.Within(parent, Path.Combine(parent, $".tabula-create-{Guid.NewGuid():N}"));
            using var cancel = new CancellationTokenSource();
            operation = cancel;
            importing = true;
            fields.IsEnabled = back.IsEnabled = false;
            Server? created = null;
            var cancelled = false;
            try
            {
                bar.IsIndeterminate = true;
                bar.Visibility = Visibility.Visible;
                state.Foreground = Brush("Muted");
                state.Text = T("Preparing launcher files…", "Preparazione dei file di avvio…");
                Directory.CreateDirectory(temp);
                var progress = new Progress<int>(value =>
                {
                    bar.IsIndeterminate = false;
                    bar.Value = value;
                    state.Text = value == 100 ? T("Registering server…", "Registrazione del server…") : T("Downloading JAR · {0}%", "Download del JAR · {0}%", value);
                });
                ServerDownload? download = null;
                if (draft.Software != customSoftware)
                    download = await ServerDownloads.Resolve(new(draft.Software, draft.Version), cancel.Token);
                var file = download?.File ?? Storage.FileName(Path.GetFileName(draft.CustomJar));
                var copiedJar = Path.Combine(temp, file);
                string? fingerprint = null;
                if (download != null) fingerprint = await ServerDownloads.Fetch(download, copiedJar, progress, cancel.Token);
                else await Task.Run(() => File.Copy(draft.CustomJar, copiedJar), cancel.Token);
                cancel.Token.ThrowIfCancellationRequested();
                var softwareName = download?.Recipe.Software ?? DetectSoftware(copiedJar);
                var server = new Server { Name = draft.Name, Folder = target, Jar = Path.Combine(target, file),
                    Software = softwareName, Installation = download?.Recipe,
                    CustomInstallation = download == null, DownloadedLauncherSha256 = fingerprint,
                    GameVersion = download?.Recipe.Version ?? draft.Version, RamMb = ServerProcess.RamRange().Default * 1024 };
                if (server.AddonFolder is { } addon) Directory.CreateDirectory(Path.Combine(temp, addon));
                Directory.Move(temp, target);
                try
                {
                    server.DetectedVersionJar = Server.JarStamp(new FileInfo(server.Jar));
                    SaveRegistration(server);
                }
                catch { Directory.Move(target, temp); throw; }
                created = server;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { cancelled = true; }
            catch (Exception error)
            {
                state.Text = error.Message;
                state.Foreground = Brush("DangerInk");
                Notify(error.Message, true);
            }
            finally
            {
                operation = null;
                importing = false;
                fields.IsEnabled = back.IsEnabled = true;
                bar.Visibility = Visibility.Collapsed;
                Guard(() => { if (Directory.Exists(temp)) Directory.Delete(Storage.Within(parent, temp), true); });
            }
            if (created != null)
            {
                closeModal?.Invoke();
                CompleteRegistration(created, T("Server created. Start it to complete the setup.", "Server creato. Avvia il server per completare il primo avvio."));
                ShowNotice(T("Server ready", "Server pronto"), T("{0} is ready. The first start will prepare the server files.", "{0} è pronto. Il primo avvio prepara i file del server.", created.Name));
            }
            else if (cancelled) closeModal?.Invoke();
        }
    }

    private static UIElement NewServerSteps(string[] headings, int active)
    {
        var track = GridOf([-1, -1, -1, -1]);
        track.Margin = new Thickness(0, 0, 0, 18);
        for (var index = 0; index < headings.Length; index++)
        {
            var tone = index < active ? "Green" : index == active ? "Accent" : "Muted";
            var marker = Text((index + 1).ToString(), 12, tone, true);
            marker.HorizontalAlignment = HorizontalAlignment.Center;
            marker.VerticalAlignment = VerticalAlignment.Center;
            var circle = new Border { Width = 25, Height = 25, CornerRadius = new CornerRadius(13),
                BorderBrush = Brush(tone), BorderThickness = new Thickness(1), Child = marker };
            var label = Text(headings[index], 12, tone, true);
            label.VerticalAlignment = VerticalAlignment.Center;
            Put(track, Row(circle, label), 0, index);
        }
        return track;
    }

    private static string NewServerTarget(string path)
    {
        if (!Path.IsPathFullyQualified(path)) throw new IOException(T("Choose a path for the new folder.", "Scegli il percorso della nuova cartella."));
        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var parent = Path.GetDirectoryName(target);
        if (parent == null || !Directory.Exists(parent)) throw new IOException(T("Choose an existing location for the new server folder.", "Scegli una posizione esistente per creare la cartella del server."));
        Storage.FileName(Path.GetFileName(target));
        if (Path.Exists(target)) throw new IOException(T("The destination already exists. Choose a new folder.", "La destinazione esiste già. Scegli una nuova cartella."));
        return Storage.Within(parent, target);
    }
}
