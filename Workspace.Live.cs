using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;

namespace TabulaImperi;

public partial class Workspace
{
    private void ConsolePage()
    {
        var view = GridOf([], 0, 0, -1, 0);
        body.Children.Add(view);
        Put(view, Heading("Console"));
        var query = Field(T("Search the console", "Cerca nella console"));
        var warnings = ConsoleToggle(T("Warnings and errors only", "Solo avvisi ed errori"), "E7BA", false);
        var follow = ConsoleToggle(T("Follow console", "Segui console"), "E74B", settings.FollowConsole);
        var paragraph = new Paragraph { Margin = new Thickness(0) };
        var output = new RichTextBox(new FlowDocument(paragraph) { PagePadding = new Thickness(10) })
        {
            IsReadOnly = true, IsUndoEnabled = false, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = Math.Clamp(settings.ConsoleFont, 11, 20),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            BorderThickness = new Thickness(0), Background = Brush("Input"), Foreground = Brush("Ink")
        };
        System.Windows.Automation.AutomationProperties.SetName(output, T("Java log", "Log Java"));
        var empty = Text(T("Java messages will appear here when you start the server.", "I messaggi di Java appariranno qui quando avvii il server."), 13, "Muted");
        empty.Margin = new Thickness(12, 10, 12, 0);
        empty.IsHitTestVisible = false;
        var console = new Grid();
        console.Children.Add(output);
        console.Children.Add(empty);
        var end = Button(T("Scroll to bottom", "Vai in fondo"), () => output.ScrollToEnd(), null, "E74B");
        var toolbar = InputWith(Placeholder(query, T("Search the console", "Cerca nella console")), warnings, follow, end, Button(T("Copy log", "Copia log"), () => Guard(() =>
        {
            if (paragraph.Inlines.Count != 0) Clipboard.SetText(new TextRange(output.Document.ContentStart, output.Document.ContentEnd).Text);
        }), null, "E8C8"));
        toolbar.Margin = new Thickness(0, 0, 0, 9);
        Put(view, toolbar, 1);
        Put(view, Panel(console, 1), 2);
        var command = Field(T("Minecraft command", "Comando Minecraft"));
        var send = Button(T("Send", "Invia"), () => GuardAsync(Send), "Primary", "E724");
        var input = Labeled(T("Minecraft command", "Comando Minecraft"), InputWith(command, send));
        ((FrameworkElement)input).Margin = new Thickness(0, 10, 0, 0);
        Put(view, input, 3);
        var lastRuntime = Current;
        long sequence = 0;
        var count = 0;
        var visibleCharacters = 0;
        void Draw(bool clear)
        {
            var live = Current;
            clear |= live != lastRuntime;
            lastRuntime = live;
            if (clear)
            {
                paragraph.Inlines.Clear();
                sequence = 0;
                count = 0;
                visibleCharacters = 0;
            }
            var chunk = live?.Logs(sequence) ?? [];
            send.IsEnabled = live?.State is Phase.Starting or Phase.Online;
            if (chunk.Length > 0)
            {
                sequence = chunk[^1].Number;
                var filter = query.Text.Trim();
                var warningsOnly = warnings.IsChecked == true;
                LogLine[] Filter(LogLine[] lines) => !warningsOnly && filter.Length == 0 ? lines :
                    lines.Where(line => (!warningsOnly || line.Warning) && line.Text.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
                var matching = Filter(chunk);
                if (matching.Length > 0)
                {
                    if (count + matching.Length > 2500 || visibleCharacters + matching.Sum(line => line.Text.Length) > 1_000_000)
                    {
                        paragraph.Inlines.Clear();
                        matching = Filter(live!.Logs());
                        count = 0;
                        visibleCharacters = 0;
                    }
                    using (output.DeclareChangeBlock())
                    {
                        foreach (var line in matching)
                        {
                            paragraph.Inlines.Add(new Run(line.Text) { Foreground = Brush(line.Level switch
                            {
                                LogLevel.Warning => "WarningInk", LogLevel.Error => "DangerInk", _ => "Ink"
                            }) });
                            paragraph.Inlines.Add(new LineBreak());
                        }
                    }
                    count += matching.Length;
                    visibleCharacters += matching.Sum(line => line.Text.Length);
                    if (follow.IsChecked == true) output.ScrollToEnd();
                }
            }
            empty.Text = live == null ? T("Java messages will appear here when you start the server.", "I messaggi di Java appariranno qui quando avvii il server.") : T("No matching messages.", "Nessun messaggio corrispondente.");
            empty.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        async Task Send()
        {
            if (Current == null) return;
            var text = command.Text.Trim();
            if (text.Length == 0) return;
            await Current.Send(text.TrimStart('/'));
            if (command.Text.Trim() == text) command.Clear();
            command.Focus();
        }
        command.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && send.IsEnabled) { GuardAsync(Send); e.Handled = true; }
        };
        query.TextChanged += (_, _) => Draw(true);
        warnings.Click += (_, _) => Draw(true);
        follow.Click += (_, _) => Guard(() =>
        {
            var old = settings.FollowConsole;
            settings.FollowConsole = follow.IsChecked == true;
            try { Save(); }
            catch { settings.FollowConsole = old; follow.IsChecked = old; throw; }
            if (settings.FollowConsole) output.ScrollToEnd();
        });
        refreshLive = () => Draw(false);
        Draw(false);
    }

    private ToggleButton ConsoleToggle(string label, string icon, bool value)
    {
        var control = new ToggleButton { Content = Row(Glyph(icon, 14), Text(label, 12, "Ink", true)), IsChecked = value,
            Style = (Style)FindResource("ConsoleToggle") };
        AutomationProperties.SetName(control, label);
        return control;
    }

    private void PlayersPage()
    {
        var server = selected!;
        var entries = Stack();
        var lastXp = DateTime.MinValue;
        var queryXp = false;
        async Task Poll(bool roster)
        {
            if (queryXp || Current is not { State: Phase.Online } live) return;
            queryXp = true;
            lastXp = DateTime.UtcNow;
            try
            {
                if (roster) await live.Send("list");
                foreach (var player in live.Players().Where(ServerProcess.ValidPlayer))
                {
                    if (live.State != Phase.Online || selected != server || page != Page.Players) break;
                    await live.Send($"experience query {player} levels");
                }
            }
            finally { queryXp = false; }
        }
        var update = Button(T("Refresh players", "Aggiorna giocatori"), () => GuardAsync(() => Poll(true)), null, "E72C");
        var add = Button(T("Add to whitelist", "Aggiungi alla whitelist"), () =>
        {
            var input = Field(T("Player name", "Nome giocatore"));
            Modal(T("Add to whitelist", "Aggiungi alla whitelist"), Labeled(T("Minecraft name", "Nome Minecraft"), input), T("Add", "Aggiungi"), () =>
            {
                var name = input.Text.Trim();
                if (!ServerProcess.ValidPlayer(name)) throw new IOException(T("Enter a valid Minecraft name.", "Inserisci un nome Minecraft valido."));
                if (Current is not { State: Phase.Online } live) throw new IOException(T("Start the server to edit the whitelist.", "Avvia il server per modificare la whitelist."));
                GuardAsync(() => SendPlayerAction(live, "whitelist add", name));
                return true;
            });
            input.Focus();
        }, "Primary", "E710");
        var count = Text("", 13, "Muted");
        count.Margin = new Thickness(0, 0, 0, 12);
        body.Children.Add(Scroll(Stack(Heading(T("Players", "Giocatori"), null, Row(update, add)), PrivacyNotice(true), count, Panel(entries, 12))));
        string? identity = null;
        string[] ops = [];
        string[] allowed = [];
        bool whitelist = false;
        bool? configuredWhitelist = null;
        DateTime nextDisk = DateTime.MinValue;
        var errors = new List<string>();
        void Draw(bool poll = true)
        {
            var live = Current;
            var online = live?.Players() ?? [];
            update.IsEnabled = live?.State == Phase.Online;
            if (DateTime.UtcNow >= nextDisk)
            {
                nextDisk = DateTime.UtcNow.AddSeconds(2);
                configuredWhitelist = ServerAccess.Read(server).Whitelist;
                whitelist = configuredWhitelist == true;
                errors.Clear();
                ops = ReadUsers("ops.json");
                allowed = whitelist ? ReadUsers("whitelist.json") : [];
            }
            add.Visibility = whitelist ? Visibility.Visible : Visibility.Collapsed;
            add.IsEnabled = update.IsEnabled;
            add.ToolTip = update.IsEnabled ? null : T("Start the server to edit the whitelist.", "Avvia il server per modificare la whitelist.");
            if (poll && update.IsEnabled && DateTime.UtcNow - lastXp >= TimeSpan.FromSeconds(15)) GuardAsync(() => Poll(lastXp == DateTime.MinValue));
            string[] ReadUsers(string filename)
            {
                var file = Path.Combine(server.Folder, filename);
                try { return File.Exists(file) ? ReadOperators(server, file) : []; }
                catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
                {
                    errors.Add(T("Could not read {0}.", "Impossibile leggere {0}.", filename));
                    return [];
                }
            }
            var signature = string.Join(',', online.Select(name => $"{name}={live?.Experience(name)}")) + "|" + string.Join(',', ops)
                + "|" + string.Join(',', allowed) + "|" + configuredWhitelist + "|" + update.IsEnabled + string.Join('|', errors);
            if (identity == signature) return;
            identity = signature;
            count.Text = T("{0} online  ·  {1} operators  ·  ", "{0} online  ·  {1} operatori  ·  ", online.Length, ops.Length) +
                (configuredWhitelist == null ? T("Whitelist status unknown", "Whitelist da verificare") : whitelist ? T("Whitelist enabled ({0})", "Whitelist attiva ({0})", allowed.Length) : T("Whitelist disabled", "Whitelist disattivata"));
            entries.Children.Clear();
            foreach (var error in errors) entries.Children.Add(Wrap(error, 13, "Accent"));
            foreach (var name in online.Union(ops, StringComparer.OrdinalIgnoreCase).Union(allowed, StringComparer.OrdinalIgnoreCase).Order())
            {
                var isOnline = online.Contains(name, StringComparer.OrdinalIgnoreCase);
                var isOp = ops.Contains(name, StringComparer.OrdinalIgnoreCase);
                var isAllowed = allowed.Contains(name, StringComparer.OrdinalIgnoreCase);
                var row = GridOf([34, -1, 122, 134, 0]);
                row.MinHeight = 42;
                Put(row, PlayerHead(name));
                var label = Text(name, 14, "Ink", true);
                label.VerticalAlignment = VerticalAlignment.Center;
                Put(row, label, 0, 1);
                var status = Text((isOnline ? "Online" : "Offline") + (isOp ? " · OP" : "") + (isAllowed ? " · WL" : ""), 12, isOnline ? "Green" : "Muted");
                status.VerticalAlignment = VerticalAlignment.Center;
                Put(row, status, 0, 2);
                var xp = Text(isOnline ? live?.Experience(name) is int level ? T("XP level {0}", "Livello XP {0}", level) : T("XP level —", "Livello XP —") : "", 12, "Muted");
                xp.VerticalAlignment = VerticalAlignment.Center;
                Put(row, xp, 0, 3);
                var manage = Button(T("Actions for {0}", "Azioni per {0}", name), () => { }, "Quiet");
                manage.Content = T("Actions ▾", "Azioni ▾");
                manage.IsEnabled = update.IsEnabled && ServerProcess.ValidPlayer(name);
                manage.Click += (_, _) =>
                {
                    List<(string, Action, bool)> actions =
                    [
                        (isOp ? T("Revoke OP", "Revoca OP") : T("Grant OP", "Assegna OP"), () => ConfirmPlayer(isOp ? "deop" : "op", name, isOp ? T("Revoke OP", "Revoca OP") : T("Grant OP", "Assegna OP")), true),
                        (T("Kick…", "Espelli…"), () => ConfirmPlayer("kick", name, T("Kick player", "Espelli giocatore")), isOnline)
                    ];
                    if (whitelist) actions.Insert(1, isAllowed
                        ? (T("Remove from whitelist…", "Rimuovi dalla whitelist…"), () => ConfirmPlayer("whitelist remove", name, T("Remove from whitelist", "Rimuovi dalla whitelist")), true)
                        : (T("Add to whitelist", "Aggiungi alla whitelist"), () => ConfirmPlayer("whitelist add", name, T("Add to whitelist", "Aggiungi alla whitelist")), true));
                    ShowMenu(manage, actions);
                };
                Put(row, manage, 0, 4);
                entries.Children.Add(row);
            }
            if (entries.Children.Count == 0) entries.Children.Add(Wrap(T("No players are online and no operators are registered.", "Nessun giocatore online o operatore registrato.")));
        }
        refreshLive = () => Draw();
        Draw();
    }

    private void ConfirmPlayer(string cmd, string name, string label)
    {
        if (Current is not { State: Phase.Online } live || !ServerProcess.ValidPlayer(name)) return;
        var message = cmd == "op"
            ? T("Grant operator rights to {0}? Depending on the OP level, they can change the world, manage players or stop the server. Only grant OP to trusted administrators.",
                "Assegnare OP a {0}? In base al livello OP potrà modificare il mondo, gestire i giocatori o fermare il server. Concedi OP solo ad amministratori fidati.", name)
            : T("Confirm this action for {0}.", "Conferma l’azione per {0}.", name);
        Confirm(label, message, label, () => GuardAsync(() => SendPlayerAction(live, cmd, name)));
    }

    private async Task SendPlayerAction(ServerProcess live, string command, string name)
    {
        await live.Send($"{command} {name}");
        Notify(T("Command sent. The response is in the console.", "Comando inviato. La risposta è nella console."));
    }

    private static string[] ReadOperators(Server server, string file)
    {
        using var json = JsonDocument.Parse(Storage.ReadText(Storage.Within(server.Folder, file)));
        if (json.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException();
        return json.RootElement.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object)
            .Select(item => item.TryGetProperty("name", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null)
            .OfType<string>().Where(ServerProcess.ValidPlayer).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
