using System.Windows;

namespace TabulaImperi;

public partial class App : Application
{
    private Mutex? instance;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is ["--verifica", var output])
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Directory.CreateDirectory(output);
            try
            {
                await Workspace.Verify(output);
                Shutdown();
            }
            catch (Exception error)
            {
                File.WriteAllText(Path.Combine(output, "errore.txt"), error.ToString());
                Shutdown(1);
            }
            return;
        }

        instance = new Mutex(true, @"Local\TabulaImperiV2", out var first);
        if (!first)
        {
            try { UseLanguage(Storage.Load().Language); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
            MessageBox.Show(T("Tabula Imperi 2 is already open. If the panel is hidden, look for its icon in the notification area.", "Tabula Imperi 2 è già aperto. Se il pannello è nascosto, cerca l’icona nell’area di notifica."),
                "Tabula Imperi", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        MainWindow = new Workspace();
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        instance?.Dispose();
        base.OnExit(e);
    }
}
