using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace TabulaImperi;

public partial class Workspace
{
    private sealed class ImportDraft
    {
        public string Name = "";
        public string Destination = "";
        public string? Jar;
        public string Software = "Vanilla";
    }

    private async Task ImportArchive()
    {
        if (importing) return;
        if (FilePicker(T("Choose the server ZIP", "Scegli lo ZIP del server"), T("ZIP archive (*.zip)|*.zip", "Archivio ZIP (*.zip)|*.zip")) is { } path)
            await OpenArchivePreview(path);
    }

    private async Task OpenArchivePreview(string path)
    {
        if (importing || closeModal != null) return;
        using var cancel = new CancellationTokenSource();
        var bar = ImportBar(T("Inspecting ZIP", "Analisi dello ZIP"));
        var state = Wrap(T("Reading archive structure and launcher files…", "Lettura della struttura e dei file di avvio…"));
        state.Margin = new Thickness(0, 0, 0, 8);
        var finished = false;
        importing = true;
        Modal(T("Inspecting ZIP", "Analisi dello ZIP"), Stack(Text(Path.GetFileName(path), 14, "Ink", true), state, bar), extra:
            [Button(T("Cancel", "Annulla"), () => closeModal?.Invoke(), "Quiet")], canClose: () =>
            {
                if (!finished) cancel.Cancel();
                return true;
            });
        try
        {
            var progress = new Progress<int>(value =>
            {
                bar.IsIndeterminate = false;
                bar.Value = value;
                state.Text = T("Inspecting contents · {0}%", "Analisi del contenuto · {0}%", value);
            });
            var inspection = await Task.Run(() => Storage.InspectZip(path, progress, cancel.Token));
            finished = true;
            if (cancel.IsCancellationRequested) return;
            closeModal?.Invoke();
            var name = Path.GetFileNameWithoutExtension(path).Trim();
            ShowArchiveContents(inspection, new ImportDraft
            {
                Name = name,
                Destination = Path.Combine(Path.GetDirectoryName(path)!, name),
                Jar = inspection.Main.Path,
                Software = inspection.Main.Software
            });
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            if (!cancel.IsCancellationRequested)
            {
                state.Text = error is InvalidDataException ? T("Unsupported ZIP. The archive is damaged or unreadable.", "ZIP non supportato. L’archivio è danneggiato o non è un file ZIP leggibile.") : error.Message;
                state.Foreground = Brush("DangerInk");
                bar.Visibility = Visibility.Collapsed;
                Notify(state.Text, true);
            }
        }
        finally { finished = true; importing = false; }
    }

    private void ShowArchiveContents(ZipInspection archive, ImportDraft draft)
    {
        var grid = GridOf([], 0, -1, 0);
        var summary = GridOf([304, -1], -1);
        var quick = Stack(Text(T("Summary", "Riepilogo"), 17, "Ink", true),
            Wrap(T("This ZIP contains Java code. Importing does not run it. Check the launcher and add-ons before starting.", "Lo ZIP contiene codice Java. L’importazione non lo esegue. Controlla launcher e addon prima dell’avvio."), 13, "Accent"),
            Labeled(T("Minecraft version", "Versione Minecraft"), Wrap(archive.Main.Version.Length > 0 ? archive.Main.Version : T("Detected on first start", "Rilevata al primo avvio"), 13, "Ink")),
            Labeled(T("Server software and launcher JAR", "Software e JAR di avvio"), Wrap($"{SoftwareLabel(archive.Main.Software)} · {Path.GetFileName(archive.Main.Path)}", 13, "Ink")),
            OverviewList(T("Mods and plugins · {0}", "Mod e plugin · {0}", archive.Mods.Length), archive.Mods, 10),
            OverviewList(T("Packs · {0}", "Pacchetti · {0}", archive.Packs.Length), archive.Packs, 5),
            OverviewList(T("Configuration files · {0}", "File di configurazione · {0}", archive.ConfigFiles.Length), archive.ConfigFiles, 4));
        var facts = new List<string>();
        foreach (var (key, label) in new[] { ("server-port", T("Port", "Porta")), ("max-players", T("Players", "Giocatori")), ("gamemode", T("Game mode", "Modalità")),
            ("difficulty", T("Difficulty", "Difficoltà")), ("level-name", T("World", "Mondo")), ("white-list", "Whitelist") })
            if (archive.ServerOptions.TryGetValue(key, out var value)) facts.Add($"{label} · {value}");
        if (facts.Count != 0) quick.Children.Add(Labeled(T("Server settings", "Impostazioni del server"), Wrap(string.Join("\n", facts), 12, "Ink")));
        var summaryPanel = Panel(Scroll(quick), 13);
        summaryPanel.Margin = new Thickness(0, 0, 12, 0);
        Put(summary, summaryPanel);
        var search = Field(T("Search the ZIP", "Cerca nello ZIP"));
        var mode = new ComboBox { ItemsSource = new[] { T("All contents", "Tutto il contenuto"), T("Mods and plugins", "Mod e plugin"), T("Launcher JAR", "JAR di avvio") }, SelectedIndex = 0, Width = 165 };
        AutomationProperties.SetName(mode, T("ZIP contents filter", "Filtro contenuto ZIP"));
        var filtering = InputWith(Placeholder(search, T("Search for a file or folder", "Cerca un file o una cartella")), mode);
        filtering.Margin = new Thickness(0, 9, 0, 8);
        Put(grid, Stack(Text(Path.GetFileName(archive.Path), 17, "Ink", true),
            Wrap(T("{0:N0} items · {1} after extraction", "{0:N0} elementi · {1} dopo l’estrazione", archive.Items.Length, Storage.Size(archive.ExtractedBytes))), filtering));
        var items = new ListBox { DisplayMemberPath = nameof(ZipItem.Label), Background = Brush("Input") };
        AutomationProperties.SetName(items, T("ZIP contents", "Contenuto dello ZIP"));
        VirtualizingPanel.SetIsVirtualizing(items, true);
        VirtualizingPanel.SetVirtualizationMode(items, VirtualizationMode.Recycling);
        ScrollViewer.SetCanContentScroll(items, true);
        ScrollViewer.SetHorizontalScrollBarVisibility(items, ScrollBarVisibility.Auto);
        Put(summary, Panel(items, 5), 0, 1);
        Put(grid, summary, 1);
        var count = Wrap("");
        count.Margin = new Thickness(0, 8, 0, 0);
        Put(grid, count, 2);
        void Filter()
        {
            var matches = mode.SelectedIndex switch
            {
                1 => archive.Items.Where(item => item.Addon),
                2 => archive.Items.Where(item => archive.Launchers.Any(jar => jar.Path == item.Path)),
                _ => archive.Items.AsEnumerable()
            };
            var query = search.Text.Trim();
            var visible = query.Length == 0 && mode.SelectedIndex == 0 ? archive.Items :
                matches.Where(item => item.Path.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
            items.ItemsSource = visible;
            count.Text = T("{0:N0} of {1:N0} items", "{0:N0} di {1:N0} elementi", visible.Length, archive.Items.Length);
        }
        search.TextChanged += (_, _) => Filter();
        mode.SelectionChanged += (_, _) => Filter();
        Filter();
        Modal(T("1 of 2 · ZIP contents", "1 di 2 · Contenuto dello ZIP"), grid, T("Next", "Avanti"), () =>
        {
            Dispatcher.InvokeAsync(() => ShowArchiveSetup(archive, draft));
            return true;
        }, width: 865, tall: true);

        static UIElement OverviewList(string title, string[] values, int limit)
        {
            var detail = values.Length == 0 ? T("None", "Nessuno") : string.Join("\n", values.Take(limit));
            if (values.Length > limit) detail += T("\n+ {0} more", "\n+ altri {0}", values.Length - limit);
            return Labeled(title, Wrap(detail, 12));
        }
    }

    private void ShowArchiveSetup(ZipInspection archive, ImportDraft draft)
    {
        var name = Field(T("Server name", "Nome del server"), draft.Name);
        var destination = Field(T("Destination folder", "Cartella di destinazione"), draft.Destination);
        var jar = new ComboBox { ItemsSource = archive.Launchers.Select(item => item.Path).ToArray(), SelectedItem = draft.Jar };
        var software = SoftwareSelector(Storage.Software, draft.Software);
        AutomationProperties.SetName(jar, T("Launcher JAR", "JAR di avvio"));
        AutomationProperties.SetName(software, T("Server software", "Tipo di software"));
        jar.SelectionChanged += (_, _) => software.SelectedValue = archive.Launchers.FirstOrDefault(item => item.Path == jar.SelectedItem as string)?.Software ?? "Altro";
        var automaticDestination = destination.Text;
        name.TextChanged += (_, _) =>
        {
            if (destination.Text != automaticDestination) return;
            var suggestion = name.Text.Trim();
            if (suggestion.Length == 0 || suggestion.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || suggestion is "." or "..") return;
            automaticDestination = Path.Combine(Path.GetDirectoryName(automaticDestination)!, suggestion);
            destination.Text = automaticDestination;
        };
        var browse = Button(T("Choose location…", "Scegli posizione…"), () => Guard(() =>
        {
            if (FolderPicker(T("Choose where to create the server folder", "Scegli dove creare la cartella del server"), Path.GetDirectoryName(destination.Text)) is not { } parent) return;
            automaticDestination = Path.Combine(parent, Storage.FileName(name.Text.Trim()));
            destination.Text = automaticDestination;
        }), null, "E838");
        var fields = Stack(Labeled(T("Name", "Nome"), name), Labeled(T("New destination folder", "Nuova cartella di destinazione"), InputWith(destination, browse)),
            Labeled(T("Launcher JAR", "JAR di avvio"), jar), Labeled(T("Server software", "Tipo di software"), Stack(software,
                Wrap(T("This choice identifies the server and filters the catalog. The server will use the launcher JAR chosen above.", "Questo campo identifica il server e filtra il catalogo. Verrà usato il JAR scelto qui sopra."), 12))));
        var status = Wrap("");
        status.Margin = new Thickness(0, 9, 0, 7);
        var bar = ImportBar(T("ZIP extraction progress", "Avanzamento estrazione ZIP"));
        bar.Visibility = Visibility.Collapsed;
        var panel = Stack(fields, status, bar);
        CancellationTokenSource? extraction = null;
        var back = Button(T("Back", "Indietro"), () =>
        {
            StoreDraft();
            closeModal?.Invoke();
            ShowArchiveContents(archive, draft);
        }, "Quiet");
        Modal(T("2 of 2 · Configure the server", "2 di 2 · Configura il server"), panel, T("Import server", "Importa server"), () =>
        {
            if (extraction != null) return false;
            StoreDraft();
            if (string.IsNullOrWhiteSpace(draft.Name)) throw new IOException(T("Enter the server name.", "Inserisci il nome del server."));
            if (!Path.IsPathFullyQualified(draft.Destination) || draft.Jar == null) throw new IOException(T("Choose a destination and a launcher JAR.", "Scegli una destinazione e il JAR di avvio."));
            var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(draft.Destination));
            var parent = Path.GetDirectoryName(target);
            if (parent == null || !Directory.Exists(parent)) throw new IOException(T("Choose an existing location for the new folder.", "Scegli una posizione esistente per la nuova cartella."));
            Storage.FileName(Path.GetFileName(target));
            Storage.Within(parent, target);
            if (Path.Exists(target)) throw new IOException(T("The destination already exists. Choose a name for a new folder.", "La destinazione esiste già. Scegli il nome di una nuova cartella."));
            extraction = new();
            importing = true;
            fields.IsEnabled = back.IsEnabled = false;
            bar.Visibility = Visibility.Visible;
            status.Foreground = Brush("Muted");
            status.Text = T("Extracting ZIP · 0%", "Estrazione ZIP · 0%");
            GuardAsync(() => Finish(target, parent, draft.Jar, extraction));
            return false;
        }, width: 680, extra: [back], canClose: () =>
        {
            if (extraction == null) return true;
            extraction.Cancel();
            status.Text = T("Canceling import…", "Annullamento dell’importazione…");
            return false;
        });

        void StoreDraft()
        {
            draft.Name = name.Text.Trim();
            draft.Destination = destination.Text.Trim();
            draft.Jar = jar.SelectedItem as string;
            draft.Software = (string)software.SelectedValue;
        }
        async Task Finish(string target, string parent, string jarPath, CancellationTokenSource cancellation)
        {
            var staging = Path.Combine(parent, $".tabula-preview-{Guid.NewGuid():N}");
            var cancelled = false;
            Server? registered = null;
            try
            {
                Directory.CreateDirectory(staging);
                var progress = new Progress<int>(value =>
                {
                    if (cancellation.IsCancellationRequested) return;
                    bar.IsIndeterminate = false;
                    bar.Value = value;
                    status.Text = value == 100 ? T("Registering server…", "Registrazione del server…") : T("Extracting ZIP · {0}%", "Estrazione ZIP · {0}%", value);
                });
                var extracted = await Task.Run(() => Storage.Extract(archive.Path, staging, archive, progress, cancellation.Token));
                cancellation.Token.ThrowIfCancellationRequested();
                var executable = Storage.Within(extracted, Path.Combine(extracted, jarPath));
                var selectedLauncher = archive.Launchers.Single(item => item.Path == jarPath);
                var root = Storage.Within(extracted, Path.Combine(extracted, selectedLauncher.Folder));
                var server = new Server
                {
                    Name = draft.Name, Folder = Path.GetFullPath(Path.Combine(target, Path.GetRelativePath(extracted, root))),
                    Jar = Path.Combine(target, Path.GetRelativePath(extracted, executable)), Software = draft.Software, GameVersion = selectedLauncher.Version,
                    RamMb = ServerProcess.RamRange().Default * 1024
                };
                ValidateJar(root, executable);
                Directory.Move(extracted, target);
                try
                {
                    server.DetectedVersionJar = Server.JarStamp(new FileInfo(server.Jar));
                    server.Installation = ServerDownloads.Recall(server);
                    SaveRegistration(server);
                }
                catch { Directory.Move(target, extracted); throw; }
                registered = server;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { cancelled = true; }
            catch (Exception error)
            {
                status.Text = error.Message;
                status.Foreground = Brush("DangerInk");
                bar.Visibility = Visibility.Collapsed;
                Notify(error.Message, true);
            }
            finally
            {
                importing = false;
                extraction = null;
                cancellation.Dispose();
                fields.IsEnabled = back.IsEnabled = true;
                Guard(() =>
                {
                    var checkedPath = Storage.Within(parent, staging);
                    if (Directory.Exists(checkedPath)) Directory.Delete(checkedPath, true);
                });
            }
            if (registered != null)
            {
                closeModal?.Invoke();
                CompleteRegistration(registered, T("Server imported.", "Server importato."));
            }
            else if (cancelled)
            {
                closeModal?.Invoke();
                Notify(T("Import canceled.", "Importazione annullata."));
            }
        }
    }

    private static ProgressBar ImportBar(string label)
    {
        var bar = new ProgressBar { Height = 8, Maximum = 100, IsIndeterminate = true,
            Foreground = Brush("Accent"), Background = Color("#405168") };
        AutomationProperties.SetName(bar, label);
        return bar;
    }
}
