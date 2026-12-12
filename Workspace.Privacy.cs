using System.Windows;
using System.Windows.Controls;

namespace TabulaImperi;

public partial class Workspace
{
    private bool scrollToPrivacy;
    private readonly System.Net.Http.HttpClient? lookupClient;
    private CancellationTokenSource skinRequests = new();

    private static string PrivacyTitle => T("Privacy and diagnostics", "Privacy e diagnostica");
    private static string SkinInfo => T(
        "Mojang uses player names, including operators and whitelisted players, to load profile pictures. Turn this off to use local avatars.",
        "Per caricare le skin, il client invia a Mojang i nomi dei giocatori, inclusi OP e utenti in whitelist. Disattiva per usare avatar locali.");
    private static string AddonInfo => T(
        "Modrinth receives JAR fingerprints to identify installed add-ons and check for updates. Manual catalog searches remain available when this is off.",
        "Modrinth riceve le impronte dei JAR per riconoscere gli addon e cercare aggiornamenti. Se disattivi la funzione, puoi ancora cercare nel catalogo.");

    private void OpenPrivacy()
    {
        scrollToPrivacy = true;
        Navigate(Page.AppSettings);
    }

    private FrameworkElement PrivacyNotice(bool skins)
    {
        if (skins ? settings.SkinNoticeDismissed || !settings.OnlineSkins : settings.AddonNoticeDismissed || !settings.MatchAddons)
            return new Border();
        var note = new Border { Margin = new Thickness(0, 0, 0, 10) };
        var dismiss = IconButton("E8BB", T("Dismiss privacy notice", "Chiudi informativa"), () => Guard(() =>
        {
            if (skins) settings.SkinNoticeDismissed = true;
            else settings.AddonNoticeDismissed = true;
            try { Save(); }
            catch
            {
                if (skins) settings.SkinNoticeDismissed = false;
                else settings.AddonNoticeDismissed = false;
                throw;
            }
            note.Visibility = Visibility.Collapsed;
        }));
        var message = Wrap(skins ? SkinInfo : AddonInfo, 12, "Ink");
        message.VerticalAlignment = VerticalAlignment.Center;
        note.Child = Panel(InputWith(message, Button(PrivacyTitle, OpenPrivacy, "Quiet"), dismiss), 10);
        return note;
    }

    private Task<InstalledAddon[]> MatchInstalled(InstalledAddon[] items, CancellationToken token) =>
        settings.MatchAddons ? Catalog.ResolveInstalled(items, token, lookupClient) : Task.FromResult(items);
}
