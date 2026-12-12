using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Recycle = Microsoft.VisualBasic.FileIO.FileSystem;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;

namespace TabulaImperi;

public partial class Workspace
{
    private sealed record FileEntry(string Path, string Name, bool Directory, bool Link, long Bytes, DateTime Date)
    {
        public string Icon => Link ? "\uE71B" : Directory ? "\uE8D5" : "\uE7C3";
        public Brush Tone => Brush(Directory ? "Accent" : "Muted");
        public string Size => Directory ? "—" : Storage.Size(Bytes);
        public string Modified => Date.ToString("g", AppCulture);
    }

    private readonly List<string> fileHistory = [];
    private int historyIndex;
    private string? fileSelection;
    private (Server Server, string Path, bool Move)? fileClipboard;
    private bool fileMutation;
    private void ResetFiles()
    {
        fileHistory.Clear();
        historyIndex = 0;
        fileSelection = null;
    }

    private void ShowInFiles(string path)
    {
        ResetFiles();
        fileHistory.Add(System.IO.Path.GetDirectoryName(path)!);
        fileSelection = path;
        Navigate(Page.Files);
    }

    private void FilesPage()
    {
        var server = selected!;
        var root = server.Folder;
        if (fileHistory.Count == 0) fileHistory.Add(root);
        var folder = fileHistory[historyIndex];
        var path = folder;
        var savedSelection = fileSelection;
        var view = GridOf([], 0, 0, 0, -1, 0);
        var host = body;
        host.Children.Add(view);
        Put(view, Heading(T("Files", "File"), T("Browse the server folder.", "Esplora la cartella del server.")));

        var toolbar = GridOf([0, -1, 0]);
        var back = IconButton("E72B", T("Back", "Indietro"), () => { });
        var next = IconButton("E72A", T("Next", "Avanti"), () => { });
        var up = IconButton("E74A", T("Up one folder", "Su di una cartella"), () => { });
        var reload = IconButton("E72C", T("Refresh list", "Aggiorna elenco"), () => { });
        Put(toolbar, Row(back, next, up, reload));
        var crumbs = Row();
        var crumbsScroll = new ScrollViewer { Content = crumbs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var address = Panel(crumbsScroll, 2);
        address.Margin = new Thickness(7, 0, 0, 0);
        Put(toolbar, address, 0, 1);
        var query = Field(T("Search this folder", "Cerca nella cartella"), "", 165);
        var search = Placeholder(query, T("Search this folder", "Cerca nella cartella"));
        search.Margin = new Thickness(8, 0, 0, 0);
        Put(toolbar, search, 0, 2);
        Put(view, toolbar, 1);

        var create = Button(T("New folder", "Nuova cartella"), () => { }, null, "E8F4");
        var import = Button(T("Import files", "Importa file"), () => { }, null, "E898");
        var paste = Button(T("Paste", "Incolla"), () => { }, null, "E77F");
        var buttons = Row(create, import, paste);
        buttons.Margin = new Thickness(0, 8, 0, 10);
        Put(view, buttons, 2);
        var panes = GridOf([138, -1, 197]);
        Put(view, panes, 3);
        var places = Stack();
        var placeTitle = Text(T("Locations", "Posizioni"), 12, "Muted", true);
        placeTitle.Margin = new Thickness(7, 4, 0, 8);
        places.Children.Add(placeTitle);
        Put(panes, Panel(Scroll(places), 7));

        var listing = GridOf([], 0, -1);
        var headers = GridOf([-1, 83, 111]);
        headers.Margin = new Thickness(36, 0, 8, 4);
        var nameOrder = Button(T("Name", "Nome"), () => { }, "Quiet");
        Put(headers, nameOrder);
        var sizeOrder = Button(T("Size", "Dim."), () => { }, "Quiet");
        Put(headers, sizeOrder, 0, 1);
        var dateOrder = Button(T("Modified", "Modifica"), () => { }, "Quiet");
        Put(headers, dateOrder, 0, 2);
        Put(listing, headers);
        var entries = new ListBox { ItemTemplate = (DataTemplate)FindResource("FileRow"), AllowDrop = true };
        AutomationProperties.SetName(entries, T("Files and folders", "File e cartelle"));
        var message = Wrap("", 13);
        message.Margin = new Thickness(10, 12, 10, 0);
        message.IsHitTestVisible = false;
        Put(listing, entries, 1);
        Put(listing, message, 1);
        var filePanel = Panel(listing, 5);
        filePanel.Margin = new Thickness(8, 0, 8, 0);
        Put(panes, filePanel, 0, 1);

        var details = Stack();
        Put(panes, Panel(Scroll(details), 12), 0, 2);
        var footer = Text("", 12, "Muted");
        footer.Margin = new Thickness(1, 8, 0, 0);
        Put(view, footer, 4);

        var listingVersion = 0;
        var order = 0;
        var ascending = true;
        var loading = false;
        var errorText = "";
        var lastLocked = Locked(server);
        FileEntry[] data = [];

        void AddPlace(string label, string destination, string icon)
        {
            var button = Button(label, () => Go(destination), "Nav", icon);
            button.ToolTip = destination;
            places.Children.Add(button);
        }

        void ChangeOrder(int column)
        {
            ascending = order != column || !ascending;
            order = column;
            DrawRows();
        }

        void MoveHistory(int increment)
        {
            historyIndex += increment;
            fileSelection = null;
            GuardAsync(Load);
        }
        void Go(string destination) => Guard(() =>
        {
            var target = Storage.Within(root, destination);
            if (!Directory.Exists(target)) throw new IOException(T("The folder does not exist.", "La cartella non esiste."));
            if (string.Equals(target, path, StringComparison.OrdinalIgnoreCase)) return;
            fileHistory.RemoveRange(historyIndex + 1, fileHistory.Count - historyIndex - 1);
            fileHistory.Add(target);
            historyIndex++;
            fileSelection = null;
            query.Clear();
            GuardAsync(Load);
        });

        void DrawBreadcrumb()
        {
            back.IsEnabled = historyIndex != 0;
            next.IsEnabled = historyIndex + 1 < fileHistory.Count;
            up.IsEnabled = !string.Equals(path, root, StringComparison.OrdinalIgnoreCase);
            crumbs.Children.Clear();
            AddCrumb(server.Name, root);
            var relative = Path.GetRelativePath(root, path);
            var current = root;
            if (relative != ".")
            {
                foreach (var piece in relative.Split(Path.DirectorySeparatorChar))
                {
                    current = Path.Combine(current, piece);
                    crumbs.Children.Add(Glyph("E76C", 10));
                    AddCrumb(piece, current);
                }
            }
            address.ToolTip = path;
            crumbsScroll.ScrollToRightEnd();
        }
        void AddCrumb(string label, string target)
        {
            var button = Button(label, () => Go(target), "Quiet");
            button.ToolTip = target;
            button.Padding = new Thickness(7, 3, 7, 3);
            button.MinHeight = 28;
            crumbs.Children.Add(button);
        }
        void DrawRows()
        {
            var previous = (entries.SelectedItem as FileEntry)?.Path ?? fileSelection;
            var filter = query.Text.Trim();
            var list = data.Where(entry => entry.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(entry => entry.Directory);
            var sorted = order switch
            {
                1 => ascending ? list.ThenBy(entry => entry.Bytes) : list.ThenByDescending(entry => entry.Bytes),
                2 => ascending ? list.ThenBy(entry => entry.Date) : list.ThenByDescending(entry => entry.Date),
                _ => ascending ? list.ThenBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
                    : list.ThenByDescending(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            };
            var visible = sorted.ToArray();
            entries.ItemsSource = visible;
            entries.SelectedItem = visible.FirstOrDefault(entry => string.Equals(entry.Path, previous, StringComparison.OrdinalIgnoreCase));
            if (entries.SelectedItem != null && filter.Length == 0) entries.ScrollIntoView(entries.SelectedItem);
            message.Text = loading ? T("Loading…", "Caricamento…")
                : errorText.Length != 0 ? errorText : filter.Length > 0 ? T("No matching files.", "Nessun file corrispondente.") : T("Empty folder.", "Cartella vuota.");
            message.Visibility = visible.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var folderName = Path.GetRelativePath(root, path);
            var displayPath = folderName == "." ? server.Name : Path.Combine(server.Name, folderName);
            footer.Text = errorText.Length > 0 ? displayPath : T("{0} items  ·  {1}", "{0} elementi  ·  {1}", visible.Length, displayPath);
            footer.ToolTip = path;
            var headerButtons = new[] { nameOrder, sizeOrder, dateOrder };
            var headerNames = new[] { T("Name", "Nome"), T("Size", "Dim."), T("Modified", "Modifica") };
            for (var index = 0; index < headerButtons.Length; index++)
            {
                headerButtons[index].Content = headerNames[index] + (index == order ? ascending ? " ▲" : " ▼" : "");
                headerButtons[index].HorizontalContentAlignment = HorizontalAlignment.Left;
                headerButtons[index].Padding = new Thickness(1, 3, 1, 3);
            }
            DrawDetails();
        }

        async Task Load()
        {
            var token = ++listingVersion;
            path = fileHistory[historyIndex];
            var current = path;
            var expected = fileSelection;
            loading = true;
            errorText = "";
            data = [];
            DrawBreadcrumb();
            DrawRows();
            try
            {
                var loaded = await Task.Run(() => Directory.EnumerateFileSystemEntries(Storage.Within(root, current))
                    .Select(ReadEntry).OfType<FileEntry>().ToArray());
                if (token != listingVersion || host != body) return;
                data = loaded;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            {
                if (token != listingVersion || host != body) return;
                errorText = error.Message;
            }
            loading = false;
            fileSelection = expected;
            DrawRows();
        }
        void Open(FileEntry entry)
        {
            if (entry.Link) { Notify(T("You cannot browse links or junctions.", "I collegamenti e le giunzioni non sono navigabili."), true); return; }
            if (entry.Directory) { Go(entry.Path); return; }
            Guard(() => OpenFilePreview(server, entry));
        }

        (string Label, Action Action, bool Enabled)[] Actions(FileEntry entry) =>
        [
            (entry.Directory ? T("Open folder", "Apri cartella") : T("Open / preview", "Apri / anteprima"), () => Open(entry), !entry.Link),
            (T("Copy", "Copia"), () => Remember(entry, false), !entry.Link),
            (T("Cut", "Taglia"), () => Remember(entry, true), !entry.Link && !Locked(server)),
            (T("Rename…", "Rinomina…"), () => Named(T("Rename item", "Rinomina elemento"), entry.Name, T("Rename", "Rinomina"), name => StartMutation(() =>
                MoveEntry(entry, Storage.Within(root, Path.Combine(path, name))))), !entry.Link && !Locked(server)),
            (T("Move to Recycle Bin…", "Sposta nel Cestino…"), () => Confirm(T("Move to Recycle Bin", "Sposta nel Cestino"), T("Move “{0}” to the Windows Recycle Bin?", "Spostare «{0}» nel Cestino di Windows?", entry.Name),
                T("Move to Recycle Bin", "Sposta nel Cestino"), () => StartMutation(() =>
                {
                    var target = Storage.Within(root, entry.Path);
                    if (entry.Directory) Recycle.DeleteDirectory(target, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
                    else Recycle.DeleteFile(target, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
                })), !entry.Link && !Locked(server))
        ];

        void DrawDetails()
        {
            details.Children.Clear();
            var detailHeading = Text(T("Details", "Dettagli"), 16, "Ink", true);
            detailHeading.Margin = new Thickness(0, 0, 0, 7);
            details.Children.Add(detailHeading);
            if (entries.SelectedItem is not FileEntry entry)
            {
                details.Children.Add(Wrap(T("Select an item from the list.", "Seleziona un elemento dall’elenco.")));
                return;
            }
            details.Children.Add(Glyph(entry.Directory ? "E838" : "E7C3", 23, entry.Directory ? "Accent" : "Muted"));
            var title = Wrap(entry.Name, 15, "Ink");
            title.FontWeight = FontWeights.SemiBold;
            title.Margin = new Thickness(0, 6, 0, 3);
            details.Children.Add(title);
            var ext = Path.GetExtension(entry.Name);
            var kind = entry.Link ? T("Link", "Collegamento") : entry.Directory ? T("Folder", "Cartella") : ext.Length > 0 ? T("{0} file", "File {0}", ext) : "File";
            details.Children.Add(Wrap(T("{0}  ·  {1}\nModified {2}", "{0}  ·  {1}\nModificato {2}", kind, entry.Size, entry.Modified), 12));
            var actions = Stack();
            actions.Margin = new Thickness(0, 7, 0, 0);
            foreach (var action in Actions(entry))
            {
                var button = Button(action.Label, action.Action, "Nav");
                button.IsEnabled = action.Enabled;
                button.MinHeight = 26;
                button.Padding = new Thickness(8, 3, 5, 3);
                actions.Children.Add(button);
            }
            details.Children.Add(actions);
        }

        void Remember(FileEntry entry, bool move)
        {
            fileClipboard = (server, entry.Path, move);
            Notify(move ? T("Ready to move · {0}", "Pronto da spostare · {0}", entry.Name) : T("Copied · {0}", "Copiato per incollare · {0}", entry.Name));
            UpdateToolbar();
        }
        void Paste()
        {
            var clip = fileClipboard;
            if (clip == null) return;
            StartMutation(() =>
            {
                var item = ReadEntry(Storage.Within(clip.Value.Server.Folder, clip.Value.Path))
                    ?? throw new IOException(T("The item to paste no longer exists.", "L’elemento da incollare non esiste."));
                var target = Storage.Within(root, Path.Combine(path, item.Name));
                if (Path.Exists(target)) throw new IOException(T("An item with that name already exists.", "Esiste già un elemento con quel nome."));
                if (item.Directory && IsInside(item.Path, target)) throw new IOException(T("Choose a destination outside the folder you are copying.", "Scegli una destinazione fuori dalla cartella da copiare."));
                if (clip.Value.Move)
                {
                    if (clip.Value.Server != server) throw new IOException(T("Use Copy to transfer items between servers.", "Per trasferire tra server, usa Copia."));
                    MoveEntry(item, target);
                }
                else CopyEntry(item, target);
            }, () => { if (clip.Value.Move && fileClipboard == clip) fileClipboard = null; });
        }
        void ImportFiles()
        {
            if (Locked(server)) return;
            var picker = new OpenFileDialog { Title = T("Import files into this folder", "Importa file nella cartella corrente"), Filter = T("All files|*.*", "Tutti i file|*.*"), Multiselect = true };
            if (picker.ShowDialog(this) != true) return;
            Import(picker.FileNames);
        }
        void Import(string[] sources)
        {
            StartMutation(() =>
            {
                var targets = sources.Select(source => (source, target: Storage.Within(root, Path.Combine(path, Path.GetFileName(source))))).ToArray();
                if (targets.Any(pair => Path.Exists(pair.target))) throw new IOException(T("A file with the same name already exists.", "Un file con lo stesso nome è già presente."));
                var completed = new List<string>();
                try
                {
                    foreach (var pair in targets)
                    {
                        var item = ReadEntry(pair.source) ?? throw new IOException(T("Source file unavailable.", "File di origine non disponibile."));
                        if (item.Directory) throw new IOException(T("Import individual files or select the files inside the folder.", "Importa file singoli o seleziona i file contenuti nella cartella."));
                        CopyEntry(item, pair.target);
                        completed.Add(pair.target);
                    }
                }
                catch { foreach (var target in completed) File.Delete(target); throw; }
            });
        }
        void StartMutation(Action action, Action? complete = null) => GuardAsync(async () =>
        {
            if (fileMutation || catalogMutation || Locked(server)) throw new IOException(T("Stop the server and wait for any active operations to finish.", "Ferma il server e attendi le operazioni in corso."));
            fileMutation = true;
            var destination = path;
            UpdateToolbar();
            UpdatePower();
            try
            {
                using var lease = testMode ? null : Storage.LockServer(root);
                // Operations use the path captured by disabling navigation until the worker completes.
                await Task.Run(() => { Storage.Within(root, destination); action(); });
                complete?.Invoke();
                Notify(T("Operation completed.", "Operazione completata."));
                if (ReferenceEquals(server, selected) && page == Page.Files) await Load();
            }
            finally { fileMutation = false; UpdateToolbar(); UpdatePower(); }
        });
        void UpdateToolbar()
        {
            var locked = Locked(server);
            toolbar.IsEnabled = !fileMutation;
            places.IsEnabled = !fileMutation;
            entries.IsEnabled = !fileMutation;
            details.IsEnabled = !fileMutation;
            buttons.IsEnabled = !fileMutation && !locked;
            ((Button)buttons.Children[2]).IsEnabled = fileClipboard.HasValue;
            if (lastLocked != locked)
            {
                lastLocked = locked;
                if (entries.SelectedItem is FileEntry item) entries.ContextMenu = BuildMenu(Actions(item));
                DrawDetails();
            }
        }
        nameOrder.Click += (_, _) => ChangeOrder(0);
        sizeOrder.Click += (_, _) => ChangeOrder(1);
        dateOrder.Click += (_, _) => ChangeOrder(2);
        back.Click += (_, _) => MoveHistory(-1);
        next.Click += (_, _) => MoveHistory(1);
        up.Click += (_, _) => Go(Path.GetDirectoryName(path)!);
        reload.Click += (_, _) => GuardAsync(Load);
        create.Click += (_, _) => Named(T("New folder", "Nuova cartella"), "", T("Create", "Crea"), name => StartMutation(() =>
        {
            var target = Storage.Within(root, Path.Combine(path, name));
            if (Path.Exists(target)) throw new IOException(T("An item with that name already exists.", "Esiste già un elemento con quel nome."));
            Directory.CreateDirectory(target);
        }));
        import.Click += (_, _) => ImportFiles();
        paste.Click += (_, _) => Paste();
        AddPlace("Server", root, "E7F4");
        var addon = server.AddonFolder;
        if (WorldDirectory(server) is { } level) AddPlace(T("World", "Mondo"), level, "E909");
        if (Directory.Exists(Path.Combine(root, "logs"))) AddPlace(T("Logs", "Log"), Path.Combine(root, "logs"), "E8A5");
        if (addon != null && Directory.Exists(Path.Combine(root, addon)))
            AddPlace(addon == "mods" ? "Mod" : "Plugin", Path.Combine(root, addon), "E74C");
        query.TextChanged += (_, _) => DrawRows();
        entries.SelectionChanged += (_, _) =>
        {
            fileSelection = (entries.SelectedItem as FileEntry)?.Path;
            entries.ContextMenu = entries.SelectedItem is FileEntry item ? BuildMenu(Actions(item)) : null;
            DrawDetails();
        };
        entries.PreviewMouseRightButtonDown += (_, e) =>
        {
            var row = ItemsControl.ContainerFromElement(entries, e.OriginalSource as DependencyObject) as ListBoxItem;
            if (row != null) row.IsSelected = true;
        };
        entries.MouseDoubleClick += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(entries, e.OriginalSource as DependencyObject) is ListBoxItem { DataContext: FileEntry item })
                Open(item);
        };
        entries.DragOver += (_, e) =>
        {
            e.Effects = !Locked(server) && !fileMutation && !catalogMutation && e.Data.GetDataPresent(DataFormats.FileDrop) &&
                e.AllowedEffects.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        entries.Drop += (_, e) =>
        {
            if (!Locked(server) && !fileMutation && !catalogMutation && e.Data.GetData(DataFormats.FileDrop) is string[] sources)
                Import(sources);
            e.Handled = true;
        };
        entries.KeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.V) { Paste(); e.Handled = true; return; }
            if (entries.SelectedItem is not FileEntry item) return;
            if (e.Key == Key.Enter) { Open(item); e.Handled = true; }
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.C or Key.X)
            {
                if (!item.Link && (e.Key == Key.C || !Locked(server))) Remember(item, e.Key == Key.X);
                e.Handled = true;
            }
            else if (e.Key is Key.F2 or Key.Delete)
            {
                var action = Actions(item)[e.Key == Key.F2 ? 3 : 4];
                if (action.Enabled) action.Action();
                e.Handled = true;
            }
        };
        refreshLive = UpdateToolbar;
        if (savedSelection != null) fileSelection = savedSelection;
        UpdateToolbar();
        GuardAsync(Load);
    }

    private static Grid Placeholder(TextBox box, string label)
    {
        var marker = Text(label, 12, "Muted");
        marker.Margin = new Thickness(29, 0, 5, 0);
        marker.VerticalAlignment = VerticalAlignment.Center;
        marker.IsHitTestVisible = false;
        var grid = new Grid();
        var icon = Glyph("E721", 13);
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.Margin = new Thickness(9, 0, 0, 0);
        icon.IsHitTestVisible = false;
        box.Padding = new Thickness(28, 4, 7, 4);
        grid.Children.Add(box);
        grid.Children.Add(icon);
        grid.Children.Add(marker);
        void Update() => marker.Visibility = box.Text.Length == 0 && !box.IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;
        box.TextChanged += (_, _) => Update();
        box.IsKeyboardFocusedChanged += (_, _) => Update();
        Update();
        return grid;
    }

    private static string? WorldDirectory(Server server)
    {
        try
        {
            var properties = Path.Combine(server.Folder, "server.properties");
            var key = File.Exists(properties) ? Storage.ReadText(Storage.Within(server.Folder, properties)).Split('\n')
                .FirstOrDefault(line => line.StartsWith("level-name=")) : null;
            var name = key?[11..].Trim() ?? "world";
            var path = Storage.Within(server.Folder, Path.Combine(server.Folder, Storage.FileName(name)));
            return Directory.Exists(path) ? path : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    private void Named(string title, string initial, string verb, Action<string> accept)
    {
        var input = Field(T("Item name", "Nome dell’elemento"), initial);
        Modal(title, Labeled(T("Name", "Nome"), input), verb, () => { accept(Storage.FileName(input.Text)); return true; });
        input.Focus();
        input.SelectAll();
    }

    private static bool IsInside(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return !Path.IsPathRooted(relative) && relative.Split(Path.DirectorySeparatorChar)[0] != "..";
    }
    private static FileEntry? ReadEntry(string path)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            var directory = attrs.HasFlag(FileAttributes.Directory);
            var link = attrs.HasFlag(FileAttributes.ReparsePoint);
            return new(path, Path.GetFileName(path), directory, link, directory || link ? 0 : new FileInfo(path).Length,
                File.GetLastWriteTime(path));
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
    private static void MoveEntry(FileEntry entry, string target)
    {
        Storage.Within(Path.GetDirectoryName(entry.Path)!, entry.Path);
        if (entry.Directory) Directory.Move(entry.Path, target);
        else File.Move(entry.Path, target);
    }
    private static void CopyEntry(FileEntry entry, string target)
    {
        if (entry.Link) throw new IOException(T("The copy includes a link or junction.", "La copia include un collegamento o una giunzione."));
        var temporary = Path.Combine(Path.GetDirectoryName(target)!, $".tabula-copy-{Guid.NewGuid():N}");
        try
        {
            if (entry.Directory)
            {
                Directory.CreateDirectory(temporary);
                var stack = new Stack<(string Source, string Target)>();
                stack.Push((entry.Path, temporary));
                while (stack.TryPop(out var folder))
                {
                    foreach (var source in Directory.EnumerateFileSystemEntries(folder.Source))
                    {
                        var item = ReadEntry(source) ?? throw new IOException(T("A source file was removed.", "Un file di origine è stato rimosso."));
                        if (item.Link) throw new IOException(T("The copy includes a link or junction.", "La copia include un collegamento o una giunzione."));
                        var output = Path.Combine(folder.Target, item.Name);
                        if (!item.Directory) File.Copy(item.Path, output);
                        else { Directory.CreateDirectory(output); stack.Push((item.Path, output)); }
                    }
                }
                Directory.Move(temporary, target);
            }
            else
            {
                File.Copy(entry.Path, temporary);
                File.Move(temporary, target);
            }
        }
        finally
        {
            if (Directory.Exists(temporary)) Directory.Delete(temporary, true);
            else if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private void OpenFilePreview(Server server, FileEntry item)
    {
        var path = Storage.Within(server.Folder, item.Path);
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".webp")
        {
            if (item.Bytes > 32L * 1024 * 1024) throw new IOException(T("Previews support images up to 32 MiB.", "L’anteprima supporta immagini fino a 32 MiB."));
            using var imageFile = File.OpenRead(path);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 1000;
            bitmap.StreamSource = imageFile;
            bitmap.EndInit();
            var image = new Image { Source = bitmap, Stretch = Stretch.Uniform };
            Modal(item.Name, image, width: 720, tall: true);
            return;
        }

        string original;
        try { original = Storage.ReadText(path); }
        catch (Exception error) when (error is InvalidDataException or System.Text.DecoderFallbackException)
        {
            Modal(item.Name, Wrap(T("Binary file · {0}\n{1}", "File binario · {0}\n{1}", item.Size, path)), extra: [Button(T("Show folder", "Mostra cartella"), () => OpenFolder(Path.GetDirectoryName(path)!))]);
            return;
        }
        var editor = Field(T("File contents", "Contenuto del file"), original);
        editor.AcceptsReturn = true;
        editor.AcceptsTab = true;
        editor.TextWrapping = TextWrapping.NoWrap;
        editor.VerticalContentAlignment = VerticalAlignment.Top;
        editor.FontFamily = new FontFamily("Cascadia Mono, Consolas");
        editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        editor.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        var backup = testMode ? Path.Combine(server.Folder, "backups", Path.GetFileName(path) + ".bak") : Storage.Backup(path);
        var restore = Button(T("Restore backup", "Ripristina backup"), () => Guard(() =>
        {
            editor.Text = Storage.ReadText(backup);
        }));
        restore.IsEnabled = File.Exists(backup);
        var label = Text(Locked(server) ? T("UTF-8 editor · settings read at startup apply on the next restart", "Editor UTF-8 · le impostazioni lette all’avvio si applicano al prossimo riavvio") : T("UTF-8 editor", "Editor UTF-8"), 12, "Muted");
        label.Margin = new Thickness(0, 0, 0, 6);
        var grid = GridOf([], 0, -1);
        Put(grid, label);
        Put(grid, editor, 1);
        Modal(item.Name, grid, T("Save", "Salva"), () =>
        {
            if (starting || catalogMutation || fileMutation) throw new IOException(T("Wait for the current operation to finish.", "Attendi l’operazione in corso."));
            using var lease = testMode || Locked(server) ? null : Storage.LockServer(server.Folder);
            var current = Storage.Within(server.Folder, path);
            if (Storage.ReadText(current) != original) throw new IOException(T("The file changed on disk. Reopen it before saving.", "Il file è cambiato sul disco. Riaprilo prima di salvare."));
            if (editor.Text == original) return true;
            var bytes = Storage.Utf8.GetBytes(editor.Text);
            if (bytes.Length > 2_097_152) throw new IOException(T("The text exceeds the 2 MiB limit.", "Il testo supera il limite di 2 MiB."));
            Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
            Storage.Write(backup, File.ReadAllBytes(current));
            Storage.Write(current, bytes);
            Notify(T("File saved. The previous version is available in the backup.", "File salvato. La versione precedente è disponibile nel backup."));
            return true;
        }, 815, [restore], () => editor.Text == original || MessageBox.Show(this,
            T("Close the editor and discard your changes?", "Chiudere l’editor e scartare le modifiche?"), T("Unsaved changes", "Modifiche da salvare"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes, true);
    }
}
