using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace TabulaImperi;

public partial class Workspace : Window
{
    private enum Page { Library, Overview, Console, Players, Files, Addons, Network, ServerSettings, Properties, AppSettings }
    private readonly Settings settings;
    private readonly bool testMode;
    private bool canSave = true;
    private Server? selected;
    private ServerProcess? runtime;
    private Page page = Page.Library;
    private Grid body = null!;
    private Button? power;
    private Button? forcePower;
    private Image? headerBadge;
    private TextBlock? versionLabel;
    private TextBlock? phaseLabel;
    private Action? refreshLive;
    private Action? closeModal;
    private bool starting, catalogMutation, importing;
    private DateTime lastMetrics, nextVersionCheck;
    private Forms.NotifyIcon? tray;
    private Forms.ToolStripItem? trayOpen, traySettings, trayExit;
    private System.Drawing.Icon? trayIcon;
    private UiJournal? journal;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private string? notice;
    private bool noticeIsError;
    private ServerProcess? eulaSeen;
    private bool exitAfterStop;
    private bool exitRequested;

    public Workspace() : this(null) { }

    internal Workspace(Settings? testSettings, System.Net.Http.HttpClient? lookupClient = null)
    {
        this.lookupClient = lookupClient;
        InitializeComponent();
        testMode = testSettings is not null;
        if (!testMode) journal = new UiJournal(UiJournal.DirectoryPath);
        try { settings = testSettings ?? Storage.Load(); }
        catch (Exception error)
        {
            settings = new();
            canSave = false;
            notice = T("Settings are read-only. ", "Impostazioni in sola lettura. ") + error.Message;
            noticeIsError = true;
        }

        if (!testMode && canSave && settings.Language is not (English or Italian))
        {
            settings.Language = InitialLanguage(settings.Language,
                CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, ChooseStartupLanguage);
            UseLanguage(settings.Language);
            try { Save(); }
            catch (Exception error)
            {
                notice = T("Could not save the language preference. ", "Impossibile salvare la lingua. ") + error.Message;
                noticeIsError = true;
            }
        }
        UseLanguage(settings.Language);

        Wordmark.Click += (_, _) => Navigate(Page.Library);
        timer.Interval = TimeSpan.FromSeconds(Math.Clamp(settings.RefreshSeconds, 1, 5));
        WindowButtons.Children.Add(IconButton("E921", "", () => WindowState = WindowState.Minimized));
        var maximize = IconButton("E922", "", () =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
        WindowButtons.Children.Add(maximize);
        WindowButtons.Children.Add(IconButton("E8BB", "", Close));
        StateChanged += (_, _) => maximize.Content = Glyph(WindowState == WindowState.Maximized ? "E923" : "E922", 13);
        PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (!e.IsRepeat && (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || key is >= Key.F1 and <= Key.F24
                || key is Key.Enter or Key.Escape or Key.Delete or Key.Tab))
                Trace("Tasto", key.ToString());
            if (e.Key == Key.Escape && closeModal != null) { closeModal(); e.Handled = true; }
        };
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is ButtonBase control && AutomationProperties.GetName(control) is { Length: > 0 } label)
                Trace("Pulsante", label);
        }), true);
        AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler((_, e) =>
        {
            if (e.OriginalSource is Selector { IsKeyboardFocusWithin: true } control
                && AutomationProperties.GetName(control) is { Length: > 0 } label) Trace("Selezione", label);
        }), true);
        Closing += (_, args) =>
        {
            if (closeModal != null) { args.Cancel = true; closeModal(); return; }
            if (runtime?.Active == true || starting)
            {
                args.Cancel = true;
                MoveToTray();
            }
            else if (catalogMutation || importing || fileMutation)
            {
                args.Cancel = true;
                Notify(T("Wait for the operation to finish.", "Attendi il completamento dell’operazione."), true);
            }
        };
        Closed += (_, _) =>
        {
            Trace("Chiusura", "Applicazione");
            timer.Stop();
            skinRequests.Cancel();
            skinRequests.Dispose();
            noticeTimer?.Stop();
            tray?.ContextMenuStrip?.Dispose();
            tray?.Dispose();
            trayIcon?.Dispose();
            runtime?.Dispose();
            journal?.Dispose();
            journal = null;
        };
        timer.Tick += (_, _) => Tick();
        if (!testMode) timer.Start();
        Render();
    }

    private void Trace(string action, string control)
    {
        if (settings.DiagnosticsEnabled) journal?.Record(action, page.ToString(), control);
    }

    private void MoveToTray()
    {
        if (tray == null)
        {
            using var stream = Application.GetResourceStream(ArtUri("tabula.ico")).Stream;
            using var icon = new System.Drawing.Icon(stream);
            trayIcon = (System.Drawing.Icon)icon.Clone();
            var menu = new Forms.ContextMenuStrip();
            trayOpen = menu.Items.Add("", null, (_, _) => RestoreFromTray());
            traySettings = menu.Items.Add("", null, (_, _) =>
            {
                Trace("Menu Windows", "Configurazione");
                RestoreFromTray();
                if (runtime?.Server is { } server) Select(server, Page.ServerSettings);
                else Navigate(Page.AppSettings);
            });
            menu.Items.Add(new Forms.ToolStripSeparator());
            trayExit = menu.Items.Add("", null, (_, _) =>
            {
                Trace("Menu Windows", "Chiudi tutto");
                exitRequested = true;
                FinishTrayExit();
            });
            tray = new Forms.NotifyIcon { Icon = trayIcon, Text = "Tabula Imperi", ContextMenuStrip = menu };
            tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) RestoreFromTray(); };
            tray.BalloonTipClicked += (_, _) => RestoreFromTray();
        }
        UpdateTrayLabels();
        Trace("Finestra", "Ridotta in background");
        tray.Visible = !testMode;
        Hide();
        if (!testMode)
        {
            var message = runtime?.State == Phase.Online ? T("{0} is still online.", "{0} è ancora online.", runtime.Server.Name) :
                starting ? T("The server is starting.", "Il server si sta avviando.") : T("{0} is still running.", "{0} è ancora in esecuzione.", runtime?.Server.Name);
            tray.ShowBalloonTip(4500, "Tabula Imperi", message + T(" Tabula Imperi remains in the background.", " Tabula Imperi resta in background."), Forms.ToolTipIcon.Info);
        }
    }

    private void RestoreFromTray()
    {
        Trace("Menu Windows", "Apri");
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (tray != null) tray.Visible = false;
        Tick();
    }

    private void UpdateTrayLabels()
    {
        if (trayOpen == null || traySettings == null || trayExit == null) return;
        trayOpen.Text = T("Open", "Apri");
        traySettings.Text = T("Configuration", "Configurazione");
        trayExit.Text = T("Exit app and stop server", "Chiudi tutto");
    }

    private void FinishTrayExit()
    {
        if (!exitRequested || starting || catalogMutation || importing || fileMutation) return;
        exitRequested = false;
        GuardAsync(async () =>
        {
            if (runtime?.Active == true)
            {
                try { await runtime.Stop(); }
                catch { RestoreFromTray(); throw; }
                exitAfterStop = true;
                if (!testMode) tray?.ShowBalloonTip(3500, "Tabula Imperi", T("Stopping the server…", "Arresto del server in corso…"), Forms.ToolTipIcon.Info);
            }
            else Close();
        });
    }

    private void Tick()
    {
        FinishTrayExit();
        if (exitAfterStop && runtime?.Active != true && !catalogMutation && !fileMutation && !importing)
        {
            exitAfterStop = false;
            Close();
            return;
        }
        DetectEula();
        if (runtime is { GameVersion.Length: > 0 } live && live.Server.LiveVersion != live.GameVersion)
        {
            live.Server.LiveVersion = live.GameVersion;
            Guard(() =>
            {
                var jar = new FileInfo(live.Server.Jar);
                if (!jar.Exists) return;
                live.Server.GameVersion = live.GameVersion;
                live.Server.DetectedVersionJar = Server.JarStamp(jar);
                Save();
            });
            if (selected == live.Server && page == Page.Addons && closeModal == null) Render();
        }
        if (runtime?.Active == true && DateTime.UtcNow - lastMetrics >= TimeSpan.FromSeconds(2))
        {
            lastMetrics = DateTime.UtcNow;
            if (runtime.PollMetrics() && !IsVisible && tray != null)
                tray.ShowBalloonTip(4500, "Tabula Imperi", T("Server performance warning.", "Avviso di prestazioni del server."), Forms.ToolTipIcon.Warning);
        }
        if (!IsVisible || WindowState == WindowState.Minimized) return;
        UpdatePower();
        refreshLive?.Invoke();
    }

    private static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);
    private static Brush Color(string value) => (Brush)new BrushConverter().ConvertFromString(value)!;
    private static TextBlock Text(string value, double size = 13, string tone = "Ink", bool bold = false) => new()
    {
        Text = value, FontSize = size, Foreground = Brush(tone),
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis
    };
    private static TextBlock Wrap(string value, double size = 13, string tone = "Muted")
    {
        var label = Text(value, size, tone);
        label.TextWrapping = TextWrapping.Wrap;
        return label;
    }
    private static TextBlock Glyph(string code, int size = 16, string tone = "Muted")
    {
        var icon = Text(char.ConvertFromUtf32(Convert.ToInt32(code, 16)), size, tone);
        icon.FontFamily = new FontFamily("Segoe MDL2 Assets");
        icon.VerticalAlignment = VerticalAlignment.Center;
        return icon;
    }
    private static StackPanel Stack(params UIElement[] children)
    {
        var panel = new StackPanel();
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }
    private static StackPanel Row(params UIElement[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (FrameworkElement child in children)
        {
            if (panel.Children.Count > 0) child.Margin = new Thickness(7, 0, 0, 0);
            panel.Children.Add(child);
        }
        return panel;
    }
    private static Grid GridOf(double[] columns, params double[] rows)
    {
        var grid = new Grid();
        static GridLength Size(double value) => value < 0 ? new GridLength(-value, GridUnitType.Star)
            : value == 0 ? GridLength.Auto : new GridLength(value);
        foreach (var column in columns) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = Size(column) });
        foreach (var row in rows) grid.RowDefinitions.Add(new RowDefinition { Height = Size(row) });
        return grid;
    }
    private static void Put(Grid grid, UIElement child, int row = 0, int col = 0, int span = 1)
    {
        Grid.SetRow(child, row);
        Grid.SetColumn(child, col);
        Grid.SetColumnSpan(child, span);
        grid.Children.Add(child);
    }
    private static Button Button(string label, Action click, string? style = null, string? glyph = null)
    {
        var control = new Button { Content = label };
        AutomationProperties.SetName(control, label);
        if (style != null) control.Style = (Style)Application.Current.FindResource(style);
        if (glyph != null)
        {
            var icon = Glyph(glyph, 15, style == "Primary" ? "Ink" : "Muted");
            if (style == "Primary") icon.Foreground = Color("#291A12");
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            text.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { Source = control });
            control.Content = Row(icon, text);
        }
        control.Click += (_, _) => click();
        return control;
    }
    private static Button IconButton(string glyph, string label, Action click)
    {
        var control = Button(label, click, "Quiet");
        control.Content = Glyph(glyph, 14);
        control.ToolTip = label;
        control.MinWidth = 34;
        control.Padding = new Thickness(8, 4, 8, 4);
        return control;
    }
    private Border Panel(UIElement child, double padding = 16) => new()
    {
        Child = child, Background = Brush(settings.Glass ? "Surface" : "SolidSurface"),
        BorderBrush = Brush("Line"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10), Padding = new Thickness(padding)
    };
    private static ScrollViewer Scroll(UIElement child) => new()
    {
        Content = child, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly
    };

    private void Navigate(Page destination)
    {
        if (closeModal != null) return;
        if (destination is not (Page.Library or Page.AppSettings) && selected is { } server && !ServerFolderAvailable(server))
        {
            page = Page.Library;
            Render();
            RecoverServer(server);
            return;
        }
        page = destination;
        Trace("Navigazione", destination.ToString());
        Render();
    }

    private void Select(Server server, Page destination = Page.Overview)
    {
        if (!ServerFolderAvailable(server))
        {
            if (page != Page.Library) { page = Page.Library; Render(); }
            RecoverServer(server);
            return;
        }
        if (server != selected)
        {
            ResetFiles();
            ResetCatalog();
        }
        selected = server;
        Navigate(destination);
    }

    private void Render()
    {
        Language = XmlLanguage.GetLanguage(AppCulture.Name);
        AutomationProperties.SetName(Wordmark, T("My servers", "I miei server"));
        var windowLabels = new[] { T("Minimize", "Riduci"), T("Maximize or restore", "Ingrandisci o ripristina"), T("Close", "Chiudi") };
        for (var index = 0; index < windowLabels.Length; index++)
        {
            var button = (Button)WindowButtons.Children[index];
            button.ToolTip = windowLabels[index];
            AutomationProperties.SetName(button, windowLabels[index]);
        }
        catalogRequest?.Cancel();
        catalogRefresh = null;
        ApplyWallpaper();
        Sidebar.Background = Color(settings.Glass ? "#BB111926" : "#121C29");
        PageHost.Children.Clear();
        refreshLive = null;
        power = null;
        forcePower = null;
        headerBadge = null;
        phaseLabel = null;
        versionLabel = null;
        Navigation.Children.Clear();
        NavBottom.Children.Clear();
        AddNav(Navigation, T("My servers", "I miei server"), "E8B7", Page.Library);
        if (selected is { } server && page is not (Page.Library or Page.AppSettings))
        {
            Group(T("Operations", "Operazioni"));
            AddNav(Navigation, T("Overview", "Panoramica"), "E80F", Page.Overview);
            AddNav(Navigation, "Console", "E756", Page.Console);
            AddNav(Navigation, T("Players", "Giocatori"), "E716", Page.Players);
            Group(T("Management", "Gestione"));
            AddNav(Navigation, T("Connection", "Connessione"), "E774", Page.Network);
            AddNav(Navigation, T("Configuration", "Configurazione"), "E9D9", Page.ServerSettings);
            Group(T("Content", "Contenuti"));
            AddNav(Navigation, T("Files", "File"), "E8B7", Page.Files);
            if (server.AddonFolder != null) AddNav(Navigation, T("Mods and plugins", "Mod e plugin"), "E74C", Page.Addons);
        }
        AddNav(NavBottom, T("App settings", "Impostazioni app"), "E713", Page.AppSettings);

        var layout = GridOf([], 0, -1);
        PageHost.Children.Add(layout);
        body = new Grid();
        Put(layout, body, 1);
        if (selected != null && page is not (Page.Library or Page.AppSettings))
            Put(layout, ServerHeader(selected));
        switch (page)
        {
            case Page.Library: Library(); break;
            case Page.Overview: Overview(); break;
            case Page.Console: ConsolePage(); break;
            case Page.Players: PlayersPage(); break;
            case Page.Files: FilesPage(); break;
            case Page.Addons: AddonsPage(); break;
            case Page.Network: NetworkPage(); break;
            case Page.ServerSettings: ServerSettings(); break;
            case Page.Properties: PropertiesPage(); break;
            case Page.AppSettings: Preferences(); break;
        }
        if (notice != null)
        {
            StatusMessage.Text = notice;
            StatusMessage.Foreground = Brush(noticeIsError ? "DangerInk" : "Muted");
        }
        UpdatePower();
    }

    private void Group(string title)
    {
        var text = Text(title.ToUpperInvariant(), 10, "Muted", true);
        text.Margin = new Thickness(10, 18, 0, 4);
        Navigation.Children.Add(text);
    }

    private void AddNav(StackPanel panel, string title, string glyph, Page target)
    {
        var button = Button(title, () => Navigate(target), "Nav", glyph);
        if (target == page || target == Page.ServerSettings && page == Page.Properties)
        {
            button.Background = Color("#4A95754B");
            button.BorderBrush = Color("#87937049");
            button.Foreground = Brush("Accent");
        }
        panel.Children.Add(button);
    }

    private UIElement ServerHeader(Server server)
    {
        var grid = GridOf([-1, 0], 0, 0);
        var title = Text(server.Name, 27, "Ink", true);
        title.ToolTip = server.Name;
        phaseLabel = Text("", 12, "Muted");
        versionLabel = Text(ServerSubtitle(server), 12, "Muted");
        var caption = Row(versionLabel, Text("·", 12, "Muted"), phaseLabel);
        caption.Margin = new Thickness(0, 3, 0, 0);
        var identity = GridOf([52, -1]);
        var badge = ServerBadge(server, 42);
        headerBadge = badge;
        badge.HorizontalAlignment = HorizontalAlignment.Left;
        badge.VerticalAlignment = VerticalAlignment.Center;
        Put(identity, badge);
        Put(identity, Stack(title, caption), 0, 1);
        Put(grid, identity);
        power = Button(T("Start server", "Avvia server"), () => GuardAsync(TogglePower), "StartPower");
        power.MinWidth = 115;
        forcePower = Button(T("Force stop", "Arresto forzato"), ForceStop, "ForcePower");
        var folder = IconButton("E838", T("Open server folder", "Apri cartella del server"), () =>
        {
            if (ServerFolderAvailable(server)) OpenFolder(server.Folder);
            else RecoverServer(server);
        });
        var remove = IconButton("E74D", T("Delete server", "Elimina server"), () => DeleteServerDialog(server));
        foreach (var shortcut in new[] { folder, remove })
        {
            shortcut.MinWidth = 38;
            shortcut.Background = Color("#B4212D40");
            shortcut.BorderBrush = Color("#7960748D");
            ((TextBlock)shortcut.Content).Foreground = Brush("Ink");
        }
        ((TextBlock)remove.Content).Foreground = Brush("DangerInk");
        var actions = Row(power, forcePower);
        actions.Margin = new Thickness(0, 10, 0, 0);
        Put(grid, actions, 1);
        var shortcuts = Row(folder, remove);
        shortcuts.VerticalAlignment = VerticalAlignment.Center;
        Put(grid, shortcuts, 0, 1);
        return new Border { Child = grid, Margin = new Thickness(0, 0, 0, 16), Padding = new Thickness(1, 0, 0, 11),
            BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = Brush("Line") };
    }

    private static string ServerSubtitle(Server server) =>
        server.Version() is { Length: > 0 } version ? $"{SoftwareLabel(server.Software)}  ·  Minecraft {version}" : SoftwareLabel(server.Software);

    private ServerProcess? Current => ReferenceEquals(runtime?.Server, selected) ? runtime : null;
    private bool Locked(Server server) => ReferenceEquals(runtime?.Server, server) && runtime?.Active == true || starting;
    private static string Label(Phase state) => state switch
    {
        Phase.Starting => T("Starting", "Avvio in corso"), Phase.Online => "Online", Phase.Stopping => T("Stopping", "Arresto in corso"),
        Phase.Failed => T("Startup error", "Errore di avvio"), _ => "Offline"
    };

    private void UpdatePower()
    {
        var state = Current?.State ?? Phase.Stopped;
        StatusBadge.Text = runtime?.Active == true ? $"{runtime.Server.Name}  ·  {Label(runtime.State)}" : "";
        if (phaseLabel != null)
        {
            phaseLabel.Text = starting ? T("Checking Java…", "Controllo Java…") : Label(state);
            phaseLabel.Foreground = Brush(state == Phase.Online ? "Green" : state == Phase.Failed ? "DangerInk" : "Muted");
        }
        if (power == null) return;
        if (selected != null && versionLabel != null && (versionLabel.Tag as string != selected.LiveVersion || DateTime.UtcNow >= nextVersionCheck))
        {
            versionLabel.Tag = selected.LiveVersion;
            versionLabel.Text = ServerSubtitle(selected);
            nextVersionCheck = DateTime.UtcNow.AddSeconds(5);
        }
        var stopping = state == Phase.Stopping;
        var active = state is Phase.Starting or Phase.Online;
        power.Style = (Style)FindResource(active || stopping ? "StopPower" : "StartPower");
        power.Content = starting ? T("Checking Java…", "Controllo Java…") : stopping ? T("Stopping…", "Arresto…") : active ? "Stop server" : T("Start server", "Avvia server");
        AutomationProperties.SetName(power, (string)power.Content);
        power.IsEnabled = !starting && !stopping && (active || !catalogMutation && !fileMutation && runtime?.Active != true);
        if (forcePower != null) forcePower.Visibility = Current?.Active == true ? Visibility.Visible : Visibility.Collapsed;
        power.ToolTip = !active && runtime?.Active == true ? T("The server {0} is already running.", "È già attivo il server {0}.", runtime.Server.Name) : null;
    }

    private async Task TogglePower()
    {
        if (selected is not { } server || starting) return;
        if (Current?.Active == true)
        {
            await Current.Stop();
            UpdatePower();
            return;
        }
        await StartServer(server);
    }

    private void ConfirmLaunch(Server server, LaunchReview review)
    {
        var title = server.ApprovedLaunchSha256 == null
            ? T("Trust these launch files?", "Autorizzare questi file di avvio?")
            : T("Launch files changed", "I file di avvio sono cambiati");
        var details = Stack(
            Wrap(T("Only start {0} if you trust its source. Java, mods and plugins run with your Windows account’s permissions and can access your files.",
                "Avvia {0} solo se conosci la provenienza dei file. Java, mod e plugin hanno i permessi del tuo account Windows e possono accedere ai tuoi file.", server.Name), 14, "Ink"),
            Labeled(T("Launcher", "Launcher"), Wrap(server.Jar)));
        details.Children[0].SetValue(MarginProperty, new Thickness(0, 0, 0, 12));
        if (server.Java is { Length: > 0 } java) details.Children.Add(Labeled("Java", Wrap(java)));
        if (review.Addons.Length > 0)
            details.Children.Add(Labeled(T("Active JARs after startup ({0})", "JAR attivi all’avvio ({0})", review.Addons.Length),
                Wrap(string.Join("\n", review.Addons))));
        details.Children.Add(Wrap(T("We’ll ask again if these files change. Cancel to leave the queue untouched.",
            "La conferma verrà richiesta di nuovo se i file cambiano. Annulla per conservare la coda senza applicarla.")));
        Modal(title, Scroll(details), T("Trust and start", "Autorizza e avvia"), () =>
        {
            Dispatcher.InvokeAsync(() => GuardAsync(() => StartServer(server, review.Fingerprint)));
            return true;
        }, width: 620);
    }

    private async Task StartServer(Server server, string? consent = null)
    {
        if (starting || runtime?.Active == true || catalogMutation || fileMutation || importing) return;
        if (!ServerFolderAvailable(server)) { RecoverServer(server); return; }
        starting = true;
        UpdatePower();
        var applying = false;
        var firstStart = !string.Equals(Storage.Property(server, "eula.txt", "eula"), "true", StringComparison.OrdinalIgnoreCase);
        try
        {
            var lease = testMode ? null : Storage.LockServer(server.Folder);
            ServerProcess next;
            try
            {
                var review = await Task.Run(() => LaunchReview.Inspect(server));
                if (review.NeedsApproval && consent != review.Fingerprint)
                {
                    if (closeModal == null && IsVisible && selected == server) ConfirmLaunch(server, review);
                    lease?.Dispose();
                    return;
                }
                if (server.ApprovedLaunchSha256 != review.Fingerprint)
                {
                    var previous = server.ApprovedLaunchSha256;
                    server.ApprovedLaunchSha256 = review.Fingerprint;
                    try { Save(); }
                    catch { server.ApprovedLaunchSha256 = previous; throw; }
                }
                var jar = new FileInfo(server.Jar);
                if (jar.Exists && server.DetectedVersionJar != Server.JarStamp(jar)) server.LiveVersion = "";
                applying = server.PendingAddons.Count > 0;
                ApplyQueuedAddons(server);
                Guard(() => UpdateDefaultIcon(server));
                next = await ServerProcess.Start(server, review);
            }
            catch { lease?.Dispose(); throw; }
            if (lease != null) next.Attach(lease);
            runtime?.Dispose();
            runtime = next;
            lastMetrics = DateTime.MinValue;
            if (selected == server && (page == Page.Console || firstStart))
            {
                if (firstStart) page = Page.Console;
                Render();
            }
            Notify(T("The Java process started.", "Il processo Java è stato avviato."));
            if (firstStart) ShowNotice(T("First server start", "Primo avvio"), T("Watch the console while the server prepares its files.", "Segui in Console la preparazione dei file del server."));
        }
        finally
        {
            starting = false;
            UpdatePower();
            refreshLive?.Invoke();
            if (applying) GuardAsync(() => RefreshCatalogFor(server));
        }
    }

    private void DetectEula()
    {
        if (runtime is not { Active: false, NeedsEula: true } process || process == eulaSeen || closeModal != null || starting) return;
        eulaSeen = process;
        var server = process.Server;
        if (string.Equals(Storage.Property(server, "eula.txt", "eula"), "true", StringComparison.OrdinalIgnoreCase)) return;
        if (!IsVisible) { Show(); Activate(); if (tray != null) tray.Visible = false; }
        Modal(T("Accept the Minecraft EULA?", "Accettare la EULA di Minecraft?"),
            Stack(Wrap(T("{0} requires you to accept the EULA before it can finish starting.", "{0} richiede l'accettazione della EULA per completare il primo avvio.", server.Name), 14),
                Button(T("Read the Minecraft EULA", "Leggi la EULA di Minecraft"), () => Guard(() => Launch("https://www.minecraft.net/eula")), "Quiet")),
            T("Accept and start", "Sì, accetto e avvia"), () =>
            {
                if (starting || runtime != process || catalogMutation || fileMutation) throw new IOException(T("Wait for the current operation to finish.", "Attendi l’operazione in corso."));
                using (testMode ? null : Storage.LockServer(server.Folder)) Storage.AcceptEula(server);
                Dispatcher.InvokeAsync(() => GuardAsync(() => StartServer(server)));
                return true;
            }, cancelLabel: "No");
    }

    private void ForceStop()
    {
        if (Current is not { Active: true } process) return;
        Confirm(T("Force stop", "Arresto forzato"), T("The Java process will end immediately. Unsaved changes to the world may be lost.", "Il processo Java verrà terminato subito. Il mondo potrebbe avere modifiche ancora da salvare."),
            T("Stop", "Arresta"), () => { process.Kill(); UpdatePower(); });
    }

    private void Notify(string message, bool bad = false)
    {
        if (bad)
        {
            Trace("Errore", message);
            ShowNotice(T("Warning", "Attenzione"), message, true);
        }
        notice = message;
        noticeIsError = bad;
        StatusMessage.Text = message;
        StatusMessage.Foreground = Brush(bad ? "DangerInk" : "Muted");
    }

    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception error) { Notify(error.Message, true); }
    }
    private async void GuardAsync(Func<Task> action)
    {
        try { await action(); }
        catch (Exception error) { Notify(error.Message, true); }
    }

    private void Save()
    {
        if (!canSave) throw new IOException(T("Settings are read-only.", "Impostazioni in sola lettura."));
        if (!testMode) Storage.Save(settings);
    }

    private void OpenFolder(string folder) => Guard(() =>
    {
        if (!Directory.Exists(folder)) throw new IOException(T("The folder does not exist.", "La cartella non esiste."));
        Launch(folder);
    });
    private static void Launch(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    private string? FolderPicker(string title, string? initial = null)
    {
        var picker = new OpenFolderDialog { Title = title, InitialDirectory = Directory.Exists(initial) ? initial : "" };
        return picker.ShowDialog(this) == true ? picker.FolderName : null;
    }
    private string? FilePicker(string title, string filter, string? initial = null)
    {
        var picker = new OpenFileDialog { Title = title, Filter = filter, InitialDirectory = Directory.Exists(initial) ? initial : "" };
        return picker.ShowDialog(this) == true ? picker.FileName : null;
    }

    private static void ShowMenu(FrameworkElement source, IEnumerable<(string Label, Action Action, bool Enabled)> commands,
        PlacementMode placement = PlacementMode.Bottom)
    {
        var menu = BuildMenu(commands);
        source.ContextMenu = menu;
        menu.PlacementTarget = source;
        menu.Placement = placement;
        menu.IsOpen = true;
    }
    private static ContextMenu BuildMenu(IEnumerable<(string Label, Action Action, bool Enabled)> commands)
    {
        var menu = new ContextMenu();
        foreach (var command in commands)
        {
            var item = new MenuItem { Header = command.Label, IsEnabled = command.Enabled };
            item.Click += (_, _) =>
            {
                if (Application.Current.MainWindow is Workspace window) window.Trace("Menu", command.Label);
                command.Action();
            };
            menu.Items.Add(item);
        }
        return menu;
    }

    private Button? Modal(string title, UIElement content, string? action = null, Func<bool>? accept = null,
        double width = 560, Button[]? extra = null, Func<bool>? canClose = null, bool tall = false, string? cancelLabel = null,
        string actionStyle = "Primary")
    {
        ModalOverlay.Children.Clear();
        ModalOverlay.Visibility = Visibility.Visible;
        var origin = Keyboard.FocusedElement;
        var grid = GridOf([-1, 0], 0, -1, 0, 0);
        var heading = Wrap(title, 23, "Ink");
        heading.FontWeight = FontWeights.SemiBold;
        heading.Margin = new Thickness(0, 0, 47, 15);
        Put(grid, heading, 0, 0, 2);
        var close = IconButton("E8BB", T("Close", "Chiudi"), () => closeModal?.Invoke());
        close.VerticalAlignment = VerticalAlignment.Top;
        close.HorizontalAlignment = HorizontalAlignment.Right;
        Put(grid, close, 0, 1);
        Put(grid, content, 1, 0, 2);
        var footer = Row();
        footer.HorizontalAlignment = HorizontalAlignment.Right;
        footer.Margin = new Thickness(0, 16, 0, 0);
        var message = Wrap("", 12, "DangerInk");
        message.Margin = new Thickness(0, 10, 12, 0);
        message.Visibility = Visibility.Collapsed;
        Put(grid, message, 2, 0, 2);
        void Dismiss()
        {
            ModalOverlay.Visibility = Visibility.Collapsed;
            ModalOverlay.Children.Clear();
            closeModal = null;
            if (origin != null) Keyboard.Focus(origin);
        }
        closeModal = () => { if (canClose?.Invoke() != false) Dismiss(); };
        if (extra != null) foreach (var button in extra) footer.Children.Add(button);
        Button? submit = null;
        if (action != null)
        {
            footer.Children.Add(Button(cancelLabel ?? T("Cancel", "Annulla"), () => closeModal?.Invoke(), "Quiet"));
            submit = Button(action, () =>
            {
                message.Visibility = Visibility.Collapsed;
                try { if (accept?.Invoke() != false) Dismiss(); }
                catch (Exception error) { message.Text = error.Message; message.Visibility = Visibility.Visible; }
            }, actionStyle);
            footer.Children.Add(submit);
        }
        Put(grid, footer, 3, 0, 2);
        var modal = Panel(grid, 20);
        modal.Background = Brush("SolidSurface");
        modal.HorizontalAlignment = HorizontalAlignment.Center;
        modal.VerticalAlignment = tall ? VerticalAlignment.Stretch : VerticalAlignment.Center;
        modal.Margin = new Thickness(20, 23, 20, 23);
        modal.Width = width;
        modal.MaxHeight = Math.Max(350, ActualHeight - 130);
        KeyboardNavigation.SetTabNavigation(modal, KeyboardNavigationMode.Cycle);
        ModalOverlay.Children.Add(modal);
        close.Focus();
        return submit;
    }

    private void Confirm(string title, string message, string action, Action accept)
        => Modal(title, Wrap(message, 14), action, () => { accept(); return true; });
}
