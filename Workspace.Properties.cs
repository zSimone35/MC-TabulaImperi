using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace TabulaImperi;

public partial class Workspace
{
    private static readonly (char Code, string English, string Italian, string Hex)[] MotdColors =
    [
        ('0', "Black", "Nero", "#000000"), ('1', "Dark blue", "Blu scuro", "#0000AA"), ('2', "Dark green", "Verde scuro", "#00AA00"),
        ('3', "Dark aqua", "Acqua scuro", "#00AAAA"), ('4', "Dark red", "Rosso scuro", "#AA0000"), ('5', "Dark purple", "Viola scuro", "#AA00AA"),
        ('6', "Gold", "Oro", "#FFAA00"), ('7', "Gray", "Grigio", "#AAAAAA"), ('8', "Dark gray", "Grigio scuro", "#555555"),
        ('9', "Blue", "Blu", "#5555FF"), ('a', "Green", "Verde", "#55FF55"), ('b', "Aqua", "Acqua", "#55FFFF"),
        ('c', "Red", "Rosso", "#FF5555"), ('d', "Pink", "Rosa", "#FF55FF"), ('e', "Yellow", "Giallo", "#FFFF55"), ('f', "White", "Bianco", "#FFFFFF")
    ];

    private void PropertiesPage()
    {
        var server = selected!;
        var path = Storage.Within(server.Folder, Path.Combine(server.Folder, "server.properties"));
        string original;
        try { original = File.Exists(path) ? Storage.ReadText(path) : ""; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.DecoderFallbackException)
        {
            var label = Wrap(T("Could not read server.properties. {0}", "Impossibile leggere server.properties. {0}", error.Message), 14, "DangerInk");
            body.Children.Add(Panel(Stack(Heading(T("Minecraft properties", "Proprietà Minecraft")), label)));
            return;
        }
        var values = ServerProperties.Read(original);
        var fields = new Dictionary<string, Func<string>>();
        string Value(string key, string fallback) => values.GetValueOrDefault(key, fallback);
        UIElement Number(string label, string key, int fallback, int min, int max)
        {
            var input = Field(label, Value(key, fallback.ToString(CultureInfo.InvariantCulture)));
            fields[key] = () => int.TryParse(input.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                && value >= min && value <= max ? value.ToString(CultureInfo.InvariantCulture)
                : throw new IOException(T("{0}: enter a number from {1} to {2}.", "{0}: inserisci un numero da {1} a {2}.", label, min, max));
            return Labeled(label, input);
        }
        UIElement Choice(string label, string key, params string[] options)
        {
            var current = Value(key, options[0]);
            if (!options.Contains(current)) options = [.. options, current];
            var input = new ComboBox
            {
                ItemsSource = options.Select(value => new { Value = value, Label = OptionLabel(value) }).ToArray(),
                DisplayMemberPath = "Label", SelectedValuePath = "Value", SelectedValue = current
            };
            AutomationProperties.SetName(input, label);
            fields[key] = () => (string)input.SelectedValue;
            return Labeled(label, input);
        }
        static string OptionLabel(string value) => value switch
        {
            "survival" => T("Survival", "Sopravvivenza"),
            "creative" => T("Creative", "Creativa"),
            "adventure" => T("Adventure", "Avventura"),
            "spectator" => T("Spectator", "Spettatore"),
            "peaceful" => T("Peaceful", "Pacifico"),
            "easy" => T("Easy", "Facile"),
            "normal" => T("Normal", "Normale"),
            "hard" => T("Hard", "Difficile"),
            _ => value
        };
        UIElement Check(string label, string key, bool fallback)
        {
            var input = new CheckBox { Content = label, IsChecked = bool.TryParse(Value(key, ""), out var value) ? value : fallback,
                Margin = new Thickness(0, 0, 0, 12) };
            fields[key] = () => input.IsChecked == true ? "true" : "false";
            return input;
        }

        var motd = new RichTextBox(MotdDocument(Value("motd", "A Minecraft Server"))) { MinHeight = 75, MaxHeight = 160,
            Padding = new Thickness(7), FontFamily = new FontFamily("Consolas"), FontSize = 17,
            Background = Color("#0D121A"), Foreground = Brush("Ink"), BorderBrush = Brush("Line"),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        AutomationProperties.SetName(motd, T("Server message", "Messaggio del server"));
        var motdEdited = false;
        motd.TextChanged += (_, _) => motdEdited = true;
        var palette = new WrapPanel { Margin = new Thickness(0, 7, 0, 7) };
        foreach (var option in MotdColors)
        {
            var label = T(option.English, option.Italian);
            var button = Button(label, () =>
            {
                if (motd.Selection.IsEmpty) { Notify(T("Select the MOTD text you want to color.", "Seleziona il testo del MOTD da colorare.")); motd.Focus(); return; }
                motd.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, Color(option.Hex));
                motdEdited = true;
                motd.Focus();
                Trace("MOTD", label);
            });
            button.Content = "";
            button.ToolTip = label;
            button.Focusable = false;
            button.Background = Color(option.Hex);
            button.Margin = new Thickness(0, 0, 5, 6);
            button.MinWidth = 26;
            button.MinHeight = 26;
            button.Padding = new Thickness(0);
            palette.Children.Add(button);
        }
        fields["motd"] = () => motdEdited ? MotdText(motd.Document) : Value("motd", "A Minecraft Server");
        var bind = Field(T("Bind IP", "IP di ascolto"), Value("server-ip", ""));
        bind.ToolTip = T("Leave blank to listen on all interfaces.", "Lascia vuoto per ascoltare su tutte le interfacce.");
        fields["server-ip"] = () =>
        {
            var value = bind.Text.Trim();
            if (value.Length != 0 && value != Value("server-ip", "") && !System.Net.IPAddress.TryParse(value, out _))
                throw new IOException(T("Enter a valid IP address or leave this field blank.", "Inserisci un indirizzo IP valido o lascia vuoto il campo."));
            return value;
        };

        string AccessText() => T("On disk · {0}", "Su disco · {0}", ServerAccess.From(values).Summary);
        var accessText = Wrap(AccessText(), 12, "Accent");
        var worlds = Stack(Heading(T("World", "Mondo")),
            Choice(T("Game mode", "Modalità di gioco"), "gamemode", "survival", "creative", "adventure", "spectator"),
            Choice(T("Difficulty", "Difficoltà"), "difficulty", "easy", "peaceful", "normal", "hard"),
            Check("PvP", "pvp", true), Check("Hardcore", "hardcore", false),
            Check(T("Allow flight", "Consenti volo"), "allow-flight", false), Check(T("Force game mode", "Forza modalità di gioco"), "force-gamemode", false));
        var network = Stack(Heading(T("Access and performance", "Accesso e prestazioni")), Number(T("Local port", "Porta locale"), "server-port", 25565, 1, 65535),
            Labeled(T("Bind IP", "IP di ascolto"), bind),
            Number(T("Maximum players", "Giocatori massimi"), "max-players", 20, 1, int.MaxValue),
            Number(T("View distance", "Distanza visiva"), "view-distance", 10, 3, 32),
            Number(T("Simulation distance", "Distanza di simulazione"), "simulation-distance", 10, 3, 32),
            Check("Whitelist", "white-list", false), Check(T("Enforce whitelist", "Applica whitelist"), "enforce-whitelist", false),
            Check(T("Verify Minecraft accounts", "Verifica account Minecraft"), "online-mode", true),
            Wrap(T("Account verification prevents impersonation on direct connections. A whitelist limits who can join a private server.",
                "La verifica account protegge dagli scambi di identità nelle connessioni dirette. La whitelist limita l’ingresso ai giocatori autorizzati."), 12),
            new Border { Height = 10 },
            accessText,
            Wrap(T("RCON allows remote console commands. Keep enable-rcon=false in server.properties unless needed. Restrict access and keep the password private.",
                "RCON permette di inviare comandi a distanza. Lascia enable-rcon=false in server.properties se non serve. Limita l’accesso e mantieni segreta la password."), 12));
        var form = GridOf([-1, -1]);
        worlds.Margin = new Thickness(0, 0, 18, 0);
        Put(form, worlds);
        Put(form, network, 0, 1);
        var save = Button(T("Save properties", "Salva proprietà"), () => { }, "Primary");
        save.Click += (_, _) => Guard(() =>
        {
            if (!save.IsHitTestVisible) return;
            if (starting || fileMutation || catalogMutation) throw new IOException(T("Wait for the current operation to finish.", "Attendi l’operazione in corso."));
            var current = File.Exists(path) ? Storage.ReadText(path) : "";
            if (current != original) throw new IOException(T("The file changed on disk. Reopen this page to load the updated version.", "Il file è cambiato sul disco. Riapri la schermata per caricare la versione aggiornata."));
            var changes = new Dictionary<string, string>();
            foreach (var (key, read) in fields)
            {
                var value = read();
                if (values.TryGetValue(key, out var old) && old == value) continue;
                changes[key] = value;
            }
            if (changes.Count == 0) { Notify(T("Properties are already up to date.", "Proprietà già aggiornate.")); ShowSaved(save); return; }
            var updated = ServerProperties.Patch(original, changes);
            if (File.Exists(path))
            {
                var backup = Storage.Backup(path);
                if (!testMode)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                    Storage.Write(backup, File.ReadAllBytes(path));
                }
            }
            Storage.Write(Storage.Within(server.Folder, path), Storage.Utf8.GetBytes(updated));
            original = updated;
            values = ServerProperties.Read(updated);
            accessText.Text = AccessText();
            motdEdited = false;
            Notify(Locked(server) ? T("Properties saved. Minecraft will read the changes on the next start.", "Proprietà salvate. Minecraft leggerà le modifiche al prossimo avvio.") : T("Properties saved.", "Proprietà salvate."));
            ShowSaved(save);
        });
        var help = Wrap(T("Select some text and choose a color.", "Seleziona una parte del testo e scegli un colore."));
        var file = Button(T("Open file editor", "Apri editor del file"), () =>
        {
            if (ReadEntry(path) is { } item) Guard(() => OpenFilePreview(server, item));
            else Notify(T("Save the properties to create the file.", "Salva le proprietà per creare il file."));
        }, "Quiet", "E7C3");
        var tabs = Row(Button(T("Startup and panel", "Avvio e pannello"), () => Navigate(Page.ServerSettings)), Button(T("Minecraft properties", "Proprietà Minecraft"), () => { }, "Primary"));
        tabs.Margin = new Thickness(0, 0, 0, 14);
        var editor = GridOf([], 0, -1);
        Put(editor, Stack(tabs, Heading(T("Minecraft properties", "Proprietà Minecraft"), "server.properties", Row(file, save))));
        Put(editor, Scroll(Stack(Labeled(T("Server list message · MOTD", "Messaggio nella lista server · MOTD"), Stack(motd, palette, help)), form)), 1);
        var fieldsPanel = Panel(editor, 18);
        var layout = GridOf([-1, 0]);
        layout.ColumnDefinitions[0].MaxWidth = 820;
        Put(layout, fieldsPanel);
        body.Children.Add(layout);
    }

    private static FlowDocument MotdDocument(string text)
    {
        var paragraph = new Paragraph { Margin = new Thickness(0) };
        var color = 'f';
        bool bold = false, italic = false, underline = false, strike = false, shuffled = false;
        for (var index = 0; index < text.Length;)
        {
            if (text[index] == '§' && index + 1 < text.Length)
            {
                var code = char.ToLowerInvariant(text[index + 1]);
                if ("0123456789abcdefklmnor".Contains(code))
                {
                    if ("0123456789abcdefr".Contains(code))
                    {
                        color = code == 'r' ? 'f' : code;
                        bold = italic = underline = strike = shuffled = false;
                    }
                    bold |= code == 'l';
                    italic |= code == 'o';
                    underline |= code == 'n';
                    strike |= code == 'm';
                    shuffled |= code == 'k';
                    index += 2;
                    continue;
                }
            }
            if (text[index] == '\n') { paragraph.Inlines.Add(new LineBreak()); index++; continue; }
            var end = index + 1;
            while (end < text.Length && text[end] is not ('§' or '\n')) end++;
            var run = new Run(text[index..end])
            {
                Foreground = Color(MotdColors.Single(option => option.Code == color).Hex),
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, FontStyle = italic ? FontStyles.Italic : FontStyles.Normal, Tag = shuffled
            };
            if (underline || strike) run.TextDecorations = new TextDecorationCollection(
                (underline ? TextDecorations.Underline : []).Concat(strike ? TextDecorations.Strikethrough : []));
            paragraph.Inlines.Add(run);
            index = end;
        }
        return new FlowDocument(paragraph) { PagePadding = new Thickness(0) };
    }

    private static string MotdText(FlowDocument document)
    {
        var result = new System.Text.StringBuilder();
        const string white = "f";
        var previous = white;
        void Write(IEnumerable<Inline> inlines)
        {
            foreach (var item in inlines)
                if (item is Span span) Write(span.Inlines);
                else if (item is LineBreak) result.Append('\n');
                else if (item is Run run && run.Text.Length != 0)
                {
                    var match = run.Foreground is SolidColorBrush brush
                        ? MotdColors.FirstOrDefault(option => brush.Color.ToString().EndsWith(option.Hex[1..], StringComparison.OrdinalIgnoreCase)).Code : '\0';
                    var format = (match == '\0' ? white : match.ToString()) + (run.Tag is true ? "k" : "") + (run.FontWeight == FontWeights.Bold ? "l" : "")
                        + (run.FontStyle == FontStyles.Italic ? "o" : "") + (run.TextDecorations?.Any(d => d.Location == TextDecorationLocation.Underline) == true ? "n" : "")
                        + (run.TextDecorations?.Any(d => d.Location == TextDecorationLocation.Strikethrough) == true ? "m" : "");
                    if (format != previous) foreach (var code in format) result.Append('§').Append(code);
                    result.Append(run.Text);
                    previous = format;
                }
        }
        foreach (var paragraph in document.Blocks.OfType<Paragraph>())
        {
            if (paragraph.PreviousBlock != null) result.Append('\n');
            Write(paragraph.Inlines);
        }
        return result.ToString();
    }
}
