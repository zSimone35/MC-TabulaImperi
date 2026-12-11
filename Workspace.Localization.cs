using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TabulaImperi;

public partial class Workspace
{
    private static bool ChooseStartupLanguage()
    {
        var dialog = new Window
        {
            Title = "Tabula Imperi · Lingua / Language",
            Icon = new BitmapImage(ArtUri("logo.png")),
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.Height,
            Width = 480,
            FontFamily = new FontFamily("Segoe UI"),
            Background = Brush("SolidSurface"),
            Foreground = Brush("Ink"),
            Language = XmlLanguage.GetLanguage("it-IT")
        };
        var keepEnglish = Button("Keep English", () => dialog.DialogResult = false, "Quiet");
        keepEnglish.IsDefault = true;
        keepEnglish.Language = XmlLanguage.GetLanguage("en-US");
        var italian = Button("Passa all’italiano", () => dialog.DialogResult = true, "Primary");
        var actions = Row(keepEnglish, italian);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        actions.Margin = new Thickness(0, 20, 0, 0);
        var prompt = Wrap("Windows è in italiano. Vuoi usare Tabula Imperi in italiano?", 16, "Ink");
        var englishPrompt = Wrap("Windows is set to Italian. Would you like to switch Tabula Imperi to Italian?");
        englishPrompt.Language = XmlLanguage.GetLanguage("en-US");
        englishPrompt.Margin = new Thickness(0, 8, 0, 0);
        var content = Stack(prompt, englishPrompt, actions);
        content.Margin = new Thickness(22);
        KeyboardNavigation.SetTabNavigation(content, KeyboardNavigationMode.Cycle);
        dialog.Content = content;
        dialog.Loaded += (_, _) => keepEnglish.Focus();
        dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            dialog.DialogResult = false;
        };
        return dialog.ShowDialog() == true;
    }

    private static ComboBox SoftwareSelector(IEnumerable<string> options, string selectedSoftware) => new()
    {
        ItemsSource = options.Select(value => new { Value = value, Label = SoftwareLabel(value) }).ToArray(),
        DisplayMemberPath = "Label",
        SelectedValuePath = "Value",
        SelectedValue = selectedSoftware
    };
}
