using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TabulaImperi;

public partial class Workspace
{
    private bool browsing;
    private string catalogSearch = "";
    private string installedSearch = "";
    private int installedFilter;
    private AddonProject[] results = [];
    private string? resultKey;
    private bool moreResults;
    private InstalledAddon? matching;
    private CatalogFilter catalogFilter = new();
    private readonly Dictionary<string, int> dependencyHints = new(StringComparer.Ordinal);
    private string? searchBeforeMatch;
    private CancellationTokenSource? catalogRequest;
    private Func<Task>? catalogRefresh;

    private void ResetCatalog()
    {
        catalogRequest?.Cancel();
        browsing = false;
        catalogSearch = "";
        installedSearch = "";
        installedFilter = 0;
        resultKey = null;
        results = [];
        moreResults = false;
        catalogFilter = new();
        dependencyHints.Clear();
        matching = null;
        searchBeforeMatch = null;
    }

    private void AddonsPage()
    {
        var server = selected!;
        var version = server.Version();
        var kind = server.AddonFolder == "mods" ? "Mod" : "Plugin";
        var subtitle = browsing ? T("Modrinth downloads require SHA-512. Install only trusted projects.",
            "I download Modrinth richiedono SHA-512. Installa solo progetti affidabili.") : $"{kind} · {ServerSubtitle(server)}";
        var view = GridOf([], 0, 0, -1);
        body.Children.Add(view);
        var openFolder = Button(T("Open {0} folder", "Apri cartella {0}", server.AddonFolder), () =>
        {
            var folder = Path.Combine(server.Folder, server.AddonFolder!);
            if (Directory.Exists(folder)) ShowInFiles(Path.Combine(folder, "."));
            else Notify(T("The folder will be created during the first installation.", "La cartella sarà creata con la prima installazione."));
        }, "Quiet", "E838");
        Put(view, Heading(T("Mods and plugins", "Mod e plugin"), subtitle, openFolder));
        var tabs = Row(Button(T("Installed", "Installati"), () => Switch(false), browsing ? null : "Primary"),
            Button(T("Catalog", "Catalogo"), () => Switch(true), browsing ? "Primary" : null, "E721"));
        tabs.Margin = new Thickness(0, 0, 0, 10);
        Put(view, Stack(tabs, PrivacyNotice(false)), 1);
        void Switch(bool showCatalog)
        {
            if (browsing == showCatalog) return;
            if (!showCatalog && matching != null) FinishMatch();
            browsing = showCatalog;
            Render();
        }

        var frame = GridOf([], 0, 0, -1, 0);
        Put(view, Panel(frame, 12), 2);
        var cards = new UniformGrid { Columns = 2, VerticalAlignment = VerticalAlignment.Top };
        var state = Wrap("", 13);
        state.Margin = new Thickness(0, 8, 0, 7);
        Put(frame, state, 1);
        var content = Scroll(cards);
        Put(frame, content, 2);
        var request = new CancellationTokenSource();
        catalogRequest = request;
        var token = request.Token;
        bool IsHere() => !token.IsCancellationRequested && selected == server && page == Page.Addons;
        InstalledAddon[] local = [];
        (InstalledAddon Item, Release Release)[] updates = [];
        var reading = false;
        var searching = false;
        var scanningUpdates = false;
        var localRevision = 0;
        var checkingPlan = false;
        var checkedUpdates = false;
        var lastLock = Locked(server);
        var lastBusy = catalogMutation;
        string? failure = null;
        var localReady = false;
        var search = Field(browsing ? T("Search the Modrinth catalog", "Cerca nel catalogo Modrinth") : T("Search installed add-ons", "Cerca negli installati"), browsing ? catalogSearch : installedSearch);
        var find = Button(T("Search", "Cerca"), () => { }, "Primary", "E721");
        var filters = Button(T("Filters", "Filtri"), () => { }, null, "E71C");
        var more = Button(T("Show more projects", "Mostra altri progetti"), () => { });
        more.HorizontalAlignment = HorizontalAlignment.Center;
        more.Margin = new Thickness(0, 6, 0, 0);
        more.Visibility = Visibility.Collapsed;
        Put(frame, more, 3);
        var scan = Button(T("Check for updates", "Controlla aggiornamenti"), () => { }, null, "E72C");
        var updateAll = Button(T("Update all", "Aggiorna tutti"), () => { }, "Primary");
        var filter = new ComboBox { ItemsSource = new[] { T("All", "Tutti"), T("Enabled", "Attivi"), T("Disabled", "Disattivati") }, SelectedIndex = installedFilter, Width = 104 };
        AutomationProperties.SetName(filter, T("JAR status", "Stato dei JAR"));
        var refresh = IconButton("E72C", T("Refresh installed add-ons", "Aggiorna installati"), () => { });
        Put(frame, browsing ? InputWith(Placeholder(search, T("Search the Modrinth catalog", "Cerca nel catalogo Modrinth")), filters, find) :
            InputWith(Placeholder(search, T("Search installed add-ons", "Cerca negli installati")), filter, refresh, scan, updateAll));
        view.Unloaded += (_, _) =>
        {
            request.Cancel();
            if (catalogRequest == request) { catalogRequest = null; catalogRefresh = null; }
            request.Dispose();
        };
        catalogRefresh = Reload;
        refresh.Click += (_, _) => GuardAsync(Reload);
        find.Click += (_, _) => GuardAsync(() => Search());
        filters.Click += (_, _) => GuardAsync(FilterDialog);
        more.Click += (_, _) => GuardAsync(() => Search(true));
        scan.Click += (_, _) => GuardAsync(CheckUpdates);
        updateAll.Click += (_, _) => ApplyUpdates(updates);
        search.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && browsing) { GuardAsync(() => Search()); e.Handled = true; }
        };
        filter.SelectionChanged += (_, _) => { installedFilter = filter.SelectedIndex; Draw(); };
        search.TextChanged += (_, _) =>
        {
            if (browsing) catalogSearch = search.Text.Trim();
            else { installedSearch = search.Text.Trim(); Draw(); }
        };
        refreshLive = () =>
        {
            if (lastLock == Locked(server) && lastBusy == catalogMutation) return;
            lastLock = Locked(server);
            lastBusy = catalogMutation;
            Draw();
        };
        GuardAsync(async () =>
        {
            if (browsing && resultKey != SearchKey()) await Task.WhenAll(Reload(), Search());
            else await Reload();
            if (settings.MatchAddons && !browsing && localReady && local.Length > 0) await CheckUpdates();
        });

        string SearchKey() => $"{version}|{catalogSearch}|{catalogFilter}";

        async Task Reload()
        {
            if (!IsHere() || reading) return;
            localRevision++;
            reading = true;
            Draw();
            try
            {
                var links = server.AddonLinks.ToArray();
                var scanned = await Task.Run(() => Catalog.Scan(server, links), token);
                if (!IsHere()) return;
                local = scanned;
                localReady = true;
                updates = updates.Where(change => !Queued(change.Item.Project!) &&
                    scanned.Any(item => item.Path == change.Item.Path && item.Version != change.Release.Version)).ToArray();
                if (browsing)
                    local = await MatchInstalled(scanned, token);
                failure = null;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error) { if (IsHere()) failure = error.Message; }
            finally { reading = false; if (IsHere()) Draw(); }
        }

        async Task Search(bool append = false)
        {
            if (!IsHere() || searching || version.Length == 0) return;
            searching = true;
            failure = null;
            var key = SearchKey();
            var query = catalogSearch;
            var offset = append && resultKey == key ? results.Length : 0;
            if (offset == 0) content.ScrollToTop();
            Draw();
            try
            {
                var found = await Catalog.Search(server, version, query, token, offset, catalogFilter);
                if (!IsHere()) return;
                resultKey = key;
                results = offset > 0 ? results.Concat(found).DistinctBy(project => project.Id).ToArray() : found;
                moreResults = found.Length == Catalog.PageSize;
                _ = ReadHints(found);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error) { if (IsHere()) failure = error.Message; }
            finally { searching = false; if (IsHere()) Draw(); }
        }

        async Task ReadHints(AddonProject[] found)
        {
            try
            {
                var hints = await Catalog.DependencyHints(server, version, found, token);
                if (!IsHere()) return;
                foreach (var (id, count) in hints) dependencyHints[id] = count;
                if (!searching && !checkingPlan && closeModal == null) Draw();
            }
            catch (Exception error) when (error is HttpRequestException or System.Text.Json.JsonException or OperationCanceledException)
            { if (!token.IsCancellationRequested) Trace("Modrinth", "Indicatore dipendenze non disponibile"); }
        }

        async Task FilterDialog()
        {
            if (closeModal != null || !IsHere()) return;
            filters.IsEnabled = false;
            string[] categories;
            try { categories = await Catalog.Categories(server, token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (HttpRequestException) { categories = []; }
            finally { filters.IsEnabled = true; }
            if (!IsHere() || closeModal != null) return;
            string[] categoryNames = [T("All categories", "Tutte le categorie"), .. categories];
            if (catalogFilter.Category.Length > 0 && !categoryNames.Contains(catalogFilter.Category)) categoryNames = [.. categoryNames, catalogFilter.Category];
            var ordering = new[] { T("Relevance", "Pertinenza"), T("Most downloaded", "Più scaricati"), T("Most followed", "Più seguiti"), T("Newest", "Più recenti"), T("Recently updated", "Aggiornati di recente") };
            var sortIds = new[] { "relevance", "downloads", "follows", "newest", "updated" };
            var sides = new[] { "", "required", "optional" };
            var sideNames = new[] { T("All server projects", "Tutti i progetti per server"), T("Required on the server", "Richiesti sul server"), T("Optional on the server", "Opzionali sul server") };
            var category = new ComboBox { ItemsSource = categoryNames, SelectedIndex = Math.Max(0, Array.IndexOf(categoryNames, catalogFilter.Category)) };
            var sort = new ComboBox { ItemsSource = ordering, SelectedIndex = Math.Max(0, Array.IndexOf(sortIds, catalogFilter.Sort)) };
            var side = new ComboBox { ItemsSource = sideNames, SelectedIndex = Math.Max(0, Array.IndexOf(sides, catalogFilter.Side)) };
            var open = new CheckBox { Content = T("Open-source projects only", "Solo progetti open source"), IsChecked = catalogFilter.OpenSource };
            AutomationProperties.SetName(category, T("Modrinth category", "Categoria Modrinth"));
            AutomationProperties.SetName(sort, T("Catalog sort order", "Ordinamento catalogo"));
            AutomationProperties.SetName(side, T("Server compatibility", "Compatibilità server"));
            void Apply(CatalogFilter updated)
            {
                catalogFilter = updated;
                if (searching)
                {
                    resultKey = null;
                    Render();
                }
                else GuardAsync(() => Search());
            }
            Modal(T("Modrinth filters", "Filtri Modrinth"), Stack(Labeled(T("Category", "Categoria"), category), Labeled(T("Sort by", "Ordina per"), sort),
                Labeled(T("Compatibility", "Compatibilità"), side), open), T("Apply", "Applica"), () =>
                {
                    Dispatcher.InvokeAsync(() => Apply(new(category.SelectedIndex <= 0 ? "" : (string)category.SelectedItem,
                        sortIds[Math.Max(0, sort.SelectedIndex)], sides[Math.Max(0, side.SelectedIndex)], open.IsChecked == true)));
                    return true;
                }, extra: [Button(T("Reset filters", "Azzera filtri"), () =>
                {
                    category.SelectedIndex = sort.SelectedIndex = side.SelectedIndex = 0;
                    open.IsChecked = false;
                }, "Quiet")]);
        }

        async Task CheckUpdates()
        {
            if (!settings.MatchAddons || !IsHere() || scanningUpdates || reading || catalogMutation || version.Length == 0) return;
            var revision = localRevision;
            scanningUpdates = true;
            failure = null;
            Draw();
            try
            {
                var checkedItems = await MatchInstalled(local, token);
                var found = await Catalog.Updates(server, checkedItems, token, lookupClient);
                if (!IsHere() || revision != localRevision || catalogMutation) return;
                local = checkedItems;
                updates = found.Where(item => !Queued(item.Item.Project!)).ToArray();
                checkedUpdates = true;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error) { if (IsHere() && revision == localRevision && !catalogMutation) failure = error.Message; }
            finally { scanningUpdates = false; if (IsHere()) Draw(); }
        }

        bool Queued(AddonProject project) => server.PendingAddons.Any(item => SameProject(item.Link.Project, project));
        InstalledAddon? Installed(AddonProject project) => local.FirstOrDefault(item => item.Project != null && SameProject(item.Project, project));

        void Draw()
        {
            find.IsEnabled = version.Length > 0 && !searching && !reading;
            var activeFilters = (catalogFilter.Category.Length > 0 ? 1 : 0) + (catalogFilter.Sort != "relevance" ? 1 : 0)
                + (catalogFilter.Side.Length > 0 ? 1 : 0) + (catalogFilter.OpenSource ? 1 : 0);
            filters.Content = activeFilters > 0 ? T("Filters ({0})", "Filtri ({0})", activeFilters) : T("Filters", "Filtri");
            scan.Visibility = settings.MatchAddons ? Visibility.Visible : Visibility.Collapsed;
            scan.IsEnabled = settings.MatchAddons && localReady && local.Length > 0 && version.Length > 0 && !scanningUpdates && !catalogMutation;
            refresh.IsEnabled = !reading && !scanningUpdates;
            updateAll.Visibility = updates.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            updateAll.IsEnabled = !scanningUpdates && !catalogMutation;
            cards.Children.Clear();
            var pending = server.PendingAddons.Count;
            var pendingNote = pending != 0 ? T("  ·  {0} queued for the next start", "  ·  {0} in attesa del prossimo avvio", pending) :
                Locked(server) ? T("  ·  Downloaded changes apply on the next start", "  ·  Le modifiche scaricate si applicano al prossimo avvio") : "";
            if (browsing)
            {
                var compatible = resultKey?.StartsWith(version + "|", StringComparison.Ordinal) == true ? results : [];
                more.Visibility = moreResults && resultKey == SearchKey() && compatible.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                more.IsEnabled = !searching && !reading;
                state.Text = failure ?? (version.Length == 0 ? T("Start the server to detect the Minecraft version.", "Avvia il server per rilevare la versione Minecraft.") :
                    reading || searching ? T("Loading compatible mods…", "Caricamento delle mod compatibili…") :
                    compatible.Length == 0 ? T("No compatible projects found.", "Nessun progetto compatibile trovato.") : matching != null ? T("Choose a project for {0}.", "Scegli il progetto per {0}.", matching.Name) :
                    T("{0} compatible projects · Minecraft {1}", "{0} progetti compatibili · Minecraft {1}", compatible.Length, version) + pendingNote);
                foreach (var project in compatible)
                {
                    var addon = Installed(project);
                    var queued = Queued(project);
                    var icon = new Image { Width = 34, Height = 34, Source = DecodeIcon(addon?.Icon) };
                    var change = IconButton("E70F", addon != null ? T("Change version of {0}", "Cambia versione di {0}", project.Name) : T("Choose a version of {0}", "Scegli una versione di {0}", project.Name),
                        () => GuardAsync(() => ShowVersions(project, addon)));
                    change.IsEnabled = !queued && !catalogMutation && localReady && !checkingPlan;
                    var install = Button(T("Install", "Installa"), () => GuardAsync(() => Latest(project)), "Primary");
                    install.IsEnabled = localReady && !catalogMutation && !reading && !checkingPlan;
                    var installed = Text(addon?.Enabled == false ? T("Installed · disable", "Installata · disattiva") : T("Installed", "Installata"), 12, "Green", true);
                    installed.VerticalAlignment = VerticalAlignment.Center;
                    var detail = queued ? T("Pending restart", "In attesa del riavvio") : addon?.Version is { Length: > 0 } number ? number : "Modrinth";
                    if (!queued && dependencyHints.TryGetValue(project.Id, out var dependencies) && dependencies > 0)
                        detail += dependencies == 1 ? T("  ·  1 required dependency", "  ·  1 dipendenza richiesta") : T("  ·  {0} required dependencies", "  ·  {0} dipendenze richieste", dependencies);
                    var actions = matching is { } source ? Row(Button(T("Link", "Abbina"), () => GuardAsync(() => Match(source, project)), "Primary")) :
                        queued ? Row(Text(T("Queued", "In coda"), 12, "Accent", true)) : addon != null ? Row(installed, change) : Row(install, change);
                    cards.Children.Add(AddonCard(project.Name, detail, icon, actions));
                    if (icon.Source == null && project.Icon.Length > 0) _ = SetCatalogIcon(icon, project.Icon, token);
                }
            }
            else
            {
                var visible = local.Where(item => (installedFilter == 0 || item.Enabled == (installedFilter == 1)) &&
                    (item.Name.Contains(installedSearch, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(item.Path)
                    .Contains(installedSearch, StringComparison.OrdinalIgnoreCase))).ToArray();
                state.Text = failure ?? (reading ? T("Reading JARs…", "Lettura dei JAR…") : scanningUpdates ? T("Checking versions on Modrinth…", "Verifica delle versioni su Modrinth…") :
                    T("{0} of {1} JARs", "{0} di {1} JAR", visible.Length, local.Length) + (checkedUpdates ? $"  ·  {updates.Length} {(updates.Length == 1 ? T("update", "aggiornamento") : T("updates", "aggiornamenti"))}" : "") + pendingNote);
                foreach (var item in visible)
                {
                    var update = updates.FirstOrDefault(change => change.Item.Path == item.Path).Release;
                    var pendingReplacement = server.PendingAddons.Any(plan => plan.OldFile == Path.GetFileName(item.Path));
                    var change = IconButton("E70F", T("Change version of {0}", "Cambia versione di {0}", item.Name), () => GuardAsync(() => ChangeInstalled(item)));
                    change.IsEnabled = !pendingReplacement && !catalogMutation && !checkingPlan;
                    var toggleName = $"{(item.Enabled ? T("Disable", "Disattiva") : T("Enable", "Attiva"))} {item.Name}";
                    var toggle = new ToggleButton { Style = (Style)FindResource("AddonToggle"), IsChecked = item.Enabled,
                        IsEnabled = !Locked(server) && !catalogMutation && !fileMutation && !pendingReplacement,
                        ToolTip = Locked(server) ? T("Stop the server to enable or disable this JAR.", "Ferma il server per attivare o disattivare il JAR.") : toggleName };
                    ToolTipService.SetShowOnDisabled(toggle, true);
                    AutomationProperties.SetName(toggle, toggleName);
                    toggle.Click += (_, _) =>
                    {
                        toggle.IsChecked = item.Enabled;
                        GuardAsync(() => FileAction(() => Catalog.Toggle(server, item)));
                    };
                    var more = IconButton("E712", T("Actions for {0}", "Azioni per {0}", item.Name), () => { });
                    more.Click += (_, _) =>
                    {
                        var mutable = !Locked(server) && !catalogMutation && !fileMutation && !pendingReplacement;
                        var actions = new List<(string, Action, bool)>
                        {
                            (T("Link to catalog…", "Abbina al catalogo…"), () =>
                            {
                                matching = item;
                                searchBeforeMatch = catalogSearch;
                                catalogSearch = item.Name;
                                Switch(true);
                            }, !pendingReplacement && version.Length > 0),
                            (T("Show in Files", "Mostra nei File"), () => ShowInFiles(item.Path), true)
                        };
                        if (update != null) actions.Insert(0, (T("Update", "Aggiorna"), () => ApplyUpdates([(item, update)]), !catalogMutation && !checkingPlan));
                        ShowMenu(more, actions);
                    };
                    var detail = pendingReplacement ? T("Update pending restart", "Aggiornamento in attesa del riavvio") :
                        update != null ? $"{item.Version} → {update.Version}" : string.Join("  ·  ", new[] { item.Enabled ? T("Enabled", "Attivo") : T("Disabled", "Disattivato"), item.Version }
                            .Where(part => part.Length > 0));
                    var icon = new Image { Width = 34, Height = 34, Source = DecodeIcon(item.Icon) };
                    var remove = IconButton("E74D", T("Delete {0}", "Elimina {0}", item.Name), () =>
                    {
                        Modal(T("Delete JAR?", "Eliminare il JAR?"), Wrap(T("The JAR “{0}” will be permanently deleted from the server folder.", "Il JAR «{0}» verrà eliminato definitivamente dalla cartella del server.", item.Name), 14),
                            T("Delete permanently", "Elimina definitivamente"), () =>
                            {
                                GuardAsync(async () =>
                                {
                                    await FileAction(() =>
                                    {
                                        if (server.PendingAddons.Any(plan => plan.OldFile == Path.GetFileName(item.Path)))
                                            throw new IOException(T("Cancel the queued update first.", "Annulla prima l’aggiornamento in coda."));
                                        File.Delete(Storage.Within(server.Folder, item.Path));
                                    });
                                    ShowNotice(T("JAR deleted", "JAR eliminato"), item.Name);
                                });
                                return true;
                            }, actionStyle: "ForcePower");
                    });
                    ((TextBlock)remove.Content).Foreground = Brush("DangerInk");
                    remove.IsEnabled = !Locked(server) && !catalogMutation && !fileMutation && !pendingReplacement;
                    var controls = Row(toggle, change, remove, more);
                    if (update != null)
                    {
                        var download = IconButton("E896", T("Download update for {0}", "Scarica l’aggiornamento di {0}", item.Name), () => ApplyUpdates([(item, update)]));
                        ((TextBlock)download.Content).Foreground = Brush("Accent");
                        download.IsEnabled = !catalogMutation && !checkingPlan;
                        toggle.Margin = new Thickness(3, 0, 0, 0);
                        controls.Children.Insert(0, download);
                    }
                    cards.Children.Add(AddonCard(item.Name, detail, icon, controls));
                }
                foreach (var item in server.PendingAddons)
                {
                    if (!item.Link.Project.Name.Contains(installedSearch, StringComparison.OrdinalIgnoreCase)) continue;
                    cards.Children.Add(AddonCard(item.Link.Project.Name, T("{0} · Pending restart", "{0} · In attesa del riavvio", item.Link.Version),
                        new Image { Width = 34, Height = 34 }, Row(Button(T("Cancel queued change", "Annulla coda"), () => GuardAsync(() =>
                            MutateCatalog(server, async () =>
                            {
                                CancelQueued(server, item);
                                await RefreshCatalogFor(server);
                            }))))));
                }
            }
        }

        void FinishMatch()
        {
            matching = null;
            catalogSearch = searchBeforeMatch ?? "";
            searchBeforeMatch = null;
        }

        async Task Match(InstalledAddon item, AddonProject project)
        {
            var path = Storage.Within(server.Folder, item.Path);
            var hash = await Task.Run(() => Catalog.Hash(path), token);
            var releases = await Catalog.Versions(server, project, version, token);
            if (!IsHere() || closeModal != null) return;
            var known = releases.FirstOrDefault(release => release.Sha1.Equals(hash, StringComparison.OrdinalIgnoreCase));
            Confirm(T("Link to {0}", "Abbina a {0}", project.Name), known == null
                ? T("The file hash does not match a published version. Confirm only if you know where the JAR came from.", "L’hash del file non coincide con una versione pubblicata. Conferma se conosci la provenienza del JAR.")
                : T("The catalog recognized version {0}.", "Versione {0} riconosciuta dal catalogo.", known.Version), T("Link", "Abbina"), () => GuardAsync(async () =>
                {
                    if (await Task.Run(() => Catalog.Hash(path)) != hash) throw new IOException(T("The JAR changed. Link it to the catalog again.", "Il JAR è cambiato. Ripeti l’abbinamento."));
                    PersistLink(server, new(Catalog.BaseName(path), hash, project, known?.Version ?? item.Version), null);
                    FinishMatch();
                    browsing = false;
                    Notify(T("Catalog link saved.", "Abbinamento salvato."));
                    if (IsHere()) Render();
                }));
        }

        async Task FileAction(Action action) => await MutateCatalog(server, async () =>
        {
            if (Locked(server)) throw new IOException(T("Stop the server before changing installed JARs.", "Ferma il server prima di modificare i JAR installati."));
            await Task.Run(action);
            await RefreshCatalogFor(server);
        });

        async Task Latest(AddonProject project)
        {
            await Prepare(async () =>
            {
                if (Installed(project) != null || Queued(project)) throw new IOException(T("The mod is already installed or queued.", "La mod è già installata o in coda."));
                var releases = await Catalog.Versions(server, project, version, token);
                var latest = releases.FirstOrDefault(item => item.Url.Length > 0) ?? throw new IOException(T("No compatible version to install.", "Nessuna versione compatibile da installare."));
                return [(project, latest, null)];
            });
        }

        async Task ChangeInstalled(InstalledAddon addon)
        {
            if (addon.Project?.Provider == "Modrinth") { await ShowVersions(addon.Project, addon); return; }
            if (!settings.MatchAddons)
            {
                Confirm(T("JAR identification is off", "Riconoscimento JAR disattivato"),
                    T("Link the JAR manually from its menu or enable Modrinth identification in settings.",
                        "Abbina il JAR dal suo menu o abilita il riconoscimento su Modrinth nelle impostazioni."),
                    PrivacyTitle, () => Dispatcher.InvokeAsync(OpenPrivacy));
                return;
            }
            var identified = await Catalog.Identify(Storage.Within(server.Folder, addon.Path), token);
            if (IsHere()) await ShowVersions(identified.Project, addon);
        }

        async Task ShowVersions(AddonProject project, InstalledAddon? old)
        {
            if (version.Length == 0 || !IsHere() || closeModal != null) return;
            Notify(T("Loading compatible versions…", "Caricamento delle versioni compatibili…"));
            var releases = await Catalog.Versions(server, project, version, token);
            if (!IsHere() || closeModal != null) return;
            var list = Stack(Wrap($"{server.Software} · Minecraft {version} · Modrinth"));
            if (releases.Length == 0) list.Children.Add(Wrap(T("No compatible version.", "Nessuna versione compatibile.")));
            foreach (var release in releases)
            {
                var current = old?.Version == release.Version;
                var action = Button(current ? T("In use", "In uso") : old == null ? T("Install", "Installa") : T("Replace", "Sostituisci"), () =>
                {
                    closeModal?.Invoke();
                    GuardAsync(() => Prepare(() => Task.FromResult<(AddonProject, Release, InstalledAddon?)[]>([(project, release, old)])));
                }, current ? "Quiet" : "Primary");
                action.IsEnabled = !current && !catalogMutation && release.Url.Length > 0 && !Queued(project);
                var detail = release.Required.Length > 0 ? T("{0} · Required dependencies: {1}", "{0} · Dipendenze richieste: {1}", release.File, release.Required.Length) : release.File;
                list.Children.Add(AddonCard(release.Version, detail, new Image { Width = 34, Height = 34 }, Row(action)));
            }
            Notify(T("{0} compatible versions.", "{0} versioni compatibili.", releases.Length));
            Modal(project.Name, Scroll(list), width: 690, tall: true);
        }

        void ApplyUpdates((InstalledAddon Item, Release Release)[] changes) => GuardAsync(() => Prepare(() =>
            Task.FromResult(changes.Select(pair => (pair.Item.Project!, pair.Release, (InstalledAddon?)pair.Item)).ToArray())));

        async Task Prepare(Func<Task<(AddonProject Project, Release Release, InstalledAddon? Old)[]>> select)
        {
            if (checkingPlan || catalogMutation || !IsHere()) return;
            checkingPlan = true;
            failure = null;
            Draw();
            state.Text = T("Checking dependencies on Modrinth…", "Verifica delle dipendenze su Modrinth…");
            try
            {
                var wanted = await select();
                var links = server.AddonLinks.ToArray();
                var installed = await MatchInstalled(await Task.Run(() => Catalog.Scan(server, links), token), token);
                var unique = new Dictionary<string, PlannedAddon>(StringComparer.Ordinal);
                foreach (var (project, release, old) in wanted)
                {
                    if (Queued(project)) throw new IOException(T("{0} already has a queued change.", "{0} ha già una modifica in coda.", project.Name));
                    if (old == null && installed.Any(item => item.Project != null && SameProject(item.Project, project)))
                        throw new IOException(T("{0} is already installed.", "{0} è già installata.", project.Name));
                    foreach (var plan in await Catalog.Plan(server, version, project, release, old, installed, server.PendingAddons.ToArray(), token))
                    {
                        if (unique.TryGetValue(plan.Project.Id, out var existing) && existing.Release.Id != plan.Release.Id)
                            throw new IOException(T("The updates require different versions of {0}.", "Gli aggiornamenti richiedono versioni diverse di {0}.", plan.Project.Name));
                        unique.TryAdd(plan.Project.Id, plan);
                    }
                }
                if (!IsHere() || closeModal != null) return;
                var planList = unique.Values.ToArray();
                var dependencies = planList.Where(item => item.Dependency).ToArray();
                Trace("Modrinth", $"{string.Join(", ", wanted.Select(item => item.Project.Name))} · {dependencies.Length} dipendenze da installare");
                if (dependencies.Length == 0)
                {
                    await Execute(planList);
                    return;
                }
                var list = Stack(Wrap(T("{0} also requires these JARs.", "{0} richiede anche questi JAR.", string.Join(", ", wanted.Select(item => item.Project.Name)))));
                foreach (var item in dependencies)
                {
                    var icon = new Image { Width = 34, Height = 34 };
                    list.Children.Add(AddonCard(item.Project.Name, item.Old == null ? item.Release.Version :
                        $"{item.Old.Version} → {item.Release.Version}", icon, Text(T("Required", "Richiesta"), 12, "Accent")));
                    if (item.Project.Icon.Length > 0) _ = SetCatalogIcon(icon, item.Project.Icon, token);
                }
                var depScroll = Scroll(list);
                depScroll.MaxHeight = 350;
                Modal(T("Required dependencies", "Dipendenze richieste"), depScroll, T("Install with dependencies", "Installa con dipendenze"), () =>
                {
                    Dispatcher.InvokeAsync(() => GuardAsync(() => Execute(planList)));
                    return true;
                }, width: 650);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error) { if (IsHere()) failure = error.Message; Notify(error.Message, true); }
            finally { checkingPlan = false; if (IsHere()) Draw(); }
        }

        async Task Execute(PlannedAddon[] planList)
        {
            try
            {
                await MutateCatalog(server, async () =>
                {
                    var count = await InstallPlans(server, planList);
                    await RefreshCatalogFor(server);
                    Notify(Locked(server) ? T("{0} JARs queued for the next start.", "{0} JAR in coda per il prossimo avvio.", count) : T("{0} JARs installed.", "{0} JAR installati.", count));
                });
            }
            catch (Exception error)
            {
                if (IsHere()) { failure = T("Installation interrupted. ", "Installazione interrotta. ") + error.Message; Draw(); }
                Notify(T("Installation interrupted. ", "Installazione interrotta. ") + error.Message, true);
            }
        }
    }

    private UIElement AddonCard(string name, string detail, Image image, UIElement action)
    {
        var grid = GridOf([44, -1, 0]);
        var tile = new Grid { Width = 35, Height = 35, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        var glyph = Glyph("E74C", 17, "Accent");
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        tile.Children.Add(new Border { Background = Color("#B724344D"), CornerRadius = new CornerRadius(7), Child = glyph });
        tile.Children.Add(image);
        Put(grid, tile);
        var title = Text(name, 14, "Ink", true);
        title.ToolTip = name;
        var subtitle = Text(detail, 12, "Muted");
        subtitle.ToolTip = detail;
        var labels = Stack(title, subtitle);
        labels.Margin = new Thickness(0, 0, 8, 0);
        labels.VerticalAlignment = VerticalAlignment.Center;
        Put(grid, labels, 0, 1);
        ((FrameworkElement)action).VerticalAlignment = VerticalAlignment.Center;
        Put(grid, action, 0, 2);
        var card = Panel(grid, 9);
        card.Background = Color(settings.Glass ? "#C01D2A3E" : "#1C293D");
        card.Margin = new Thickness(0, 0, 7, 7);
        card.Height = 62;
        return card;
    }

    private static BitmapImage? DecodeIcon(byte[]? bytes)
    {
        if (bytes == null || bytes.Length == 0) return null;
        try
        {
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 72;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception error) when (error is FileFormatException or IOException or NotSupportedException or ArgumentException) { return null; }
    }

    private readonly Dictionary<string, Task<BitmapImage?>> addonIcons = new();
    private async Task SetCatalogIcon(Image image, string url, CancellationToken token)
    {
        if (!addonIcons.TryGetValue(url, out var download))
        {
            if (addonIcons.Count >= 150) addonIcons.Clear();
            addonIcons[url] = download = Download();
        }
        try
        {
            var icon = await download.WaitAsync(token);
            if (!token.IsCancellationRequested) image.Source = icon;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        async Task<BitmapImage?> Download() => DecodeIcon(await Catalog.Icon(url, CancellationToken.None));
    }

    private static bool SameProject(AddonProject left, AddonProject right) => left.Id == right.Id && left.Provider == right.Provider;
    private async Task MutateCatalog(Server server, Func<Task> work)
    {
        if (starting || catalogMutation || fileMutation) throw new IOException(T("Wait for active operations to finish.", "Attendi le operazioni in corso."));
        catalogMutation = true;
        UpdatePower();
        refreshLive?.Invoke();
        try
        {
            using var lease = testMode || Locked(server) ? null : Storage.LockServer(server.Folder);
            await work();
        }
        finally { catalogMutation = false; UpdatePower(); refreshLive?.Invoke(); }
    }

    private Task RefreshCatalogFor(Server server) => selected == server && page == Page.Addons && catalogRefresh != null ? catalogRefresh() : Task.CompletedTask;

    private async Task<int> InstallPlans(Server server, PlannedAddon[] plans)
    {
        var queue = Locked(server);
        var previous = server.PendingAddons.ToArray();
        var staged = new List<PendingAddon>();
        var batch = Guid.NewGuid().ToString("N");
        if (plans.Select(plan => plan.Release.File).Concat(previous.Select(plan => plan.Link.File)).Distinct(StringComparer.OrdinalIgnoreCase).Count()
            != plans.Length + previous.Length) throw new IOException(T("Two JARs use the same file name.", "Due JAR usano lo stesso nome file."));
        if (plans.Any(plan => previous.Any(old => SameProject(old.Link.Project, plan.Project))))
            throw new IOException(T("A selected project already has a queued change.", "Un progetto selezionato ha già una modifica in coda."));
        try
        {
            foreach (var item in plans)
            {
                Notify(T("Downloading {0}…", "Download di {0}…", item.Project.Name));
                Trace("Download Modrinth", item.Project.Name);
                await Catalog.Install(server, item.Project, item.Release, item.Old, _ => { }, CancellationToken.None,
                    plan => staged.Add(plan with { Batch = batch, RequiredProjects = item.Release.Required.Select(needed => needed.Project)
                        .Where(id => id.Length > 0).ToArray() }), enable: item.Dependency);
            }
            if (queue)
            {
                server.PendingAddons.AddRange(staged);
                try { Save(); }
                catch { server.PendingAddons.RemoveAll(item => item.Batch == batch); throw; }
                staged.Clear();
            }
            else
            {
                foreach (var item in staged.ToArray())
                {
                    Catalog.Apply(server, item, () => PersistLink(server, item.Link, item.OldFile == null ? null : Catalog.BaseName(item.OldFile)));
                    staged.Remove(item);
                }
            }
            return plans.Length;
        }
        finally
        {
            foreach (var item in staged) Guard(() => DeleteStaged(server, item));
        }
    }

    private void CancelQueued(Server server, PendingAddon plan)
    {
        var previous = server.PendingAddons.ToList();
        var removals = previous.Where(item => item == plan || plan.Batch is { Length: > 0 } && item.Batch == plan.Batch).ToArray();
        var other = previous.Except(removals).ToList();
        if (other.Any(item => item.RequiredProjects?.Any(id => removals.Any(removed => removed.Link.Project.Id == id)) == true))
            throw new IOException(T("Cancel any queued changes that require these JARs first.", "Annulla prima le modifiche in coda che richiedono questi JAR."));
        server.PendingAddons = other;
        try { Save(); } catch { server.PendingAddons = previous; throw; }
        foreach (var item in removals) DeleteStaged(server, item);
        Notify(removals.Length > 1 ? T("Canceled the queued group and its dependencies.", "Annullati il gruppo in coda e le relative dipendenze.") : T("Queued change canceled.", "Modifica in coda annullata."));
    }

    private static void DeleteStaged(Server server, PendingAddon item) =>
        File.Delete(Storage.Within(server.Folder, Path.Combine(server.Folder, ".tabula-pending-addons", Storage.FileName(item.Stage))));

    private void ApplyQueuedAddons(Server server)
    {
        foreach (var plan in server.PendingAddons.ToArray())
            Catalog.Apply(server, plan, () =>
            {
                server.PendingAddons.Remove(plan);
                try { PersistLink(server, plan.Link, plan.OldFile == null ? null : Catalog.BaseName(plan.OldFile)); }
                catch { server.PendingAddons.Insert(0, plan); throw; }
            });
    }

    private void PersistLink(Server server, AddonLink link, string? oldFile)
    {
        var previous = server.AddonLinks;
        server.AddonLinks = previous.Where(item => !item.File.Equals(link.File, StringComparison.OrdinalIgnoreCase)
            && !item.File.Equals(oldFile, StringComparison.OrdinalIgnoreCase)).Append(link).ToList();
        try { Save(); } catch { server.AddonLinks = previous; throw; }
    }
}
