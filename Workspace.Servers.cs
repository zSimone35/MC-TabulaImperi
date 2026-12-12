using System.Windows;
using System.Windows.Controls;

namespace TabulaImperi;

public partial class Workspace
{
    private static bool ServerFolderAvailable(Server server)
    {
        if (!Directory.Exists(server.Folder)) return false;
        try
        {
            using var entries = Directory.EnumerateFileSystemEntries(server.Folder).GetEnumerator();
            _ = entries.MoveNext();
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    private void RecoverServer(Server server)
    {
        if (closeModal != null) return;
        var recipe = ServerDownloads.Recall(server);
        var missing = Wrap(T("The folder for “{0}” is unavailable.", "La cartella di «{0}» non è disponibile.", server.Name), 14, "DangerInk");
        var oldPath = Wrap(server.Folder);
        var known = recipe switch
        {
            { Software: "Fabric", Loader.Length: > 0 } => $"Fabric · Minecraft {recipe.Version} · loader {recipe.Loader}",
            { Software: "Paper", Build: > 0 } => $"Paper · Minecraft {recipe.Version} · build {recipe.Build}",
            { } => $"{recipe.Software} · Minecraft {recipe.Version}",
            _ => T("Choose an existing JAR in the new folder.", "Scegli un JAR esistente nella nuova cartella.")
        };
        var status = Wrap(known);
        var folderLabel = Wrap(T("No new folder selected.", "Nessuna nuova cartella selezionata."));
        var bar = ImportBar(T("Restoring the JAR", "Ripristino del JAR"));
        bar.Visibility = Visibility.Collapsed;
        string? folder = null, localJar = null;
        CancellationTokenSource? active = null;
        Button? downloadButton = null;
        var link = Button(T("Link folder", "Collega cartella"), () => Guard(() =>
        {
            if (folder == null || localJar == null) throw new IOException(T("Select the folder and its JAR.", "Seleziona la cartella e il suo JAR."));
            LinkRecovered(server, folder, localJar, null);
            closeModal?.Invoke();
            CompleteRegistration(server, T("Server folder linked.", "Cartella del server collegata."));
        }));
        link.IsEnabled = false;
        var pickJar = Button(T("Choose an existing JAR…", "Scegli un JAR esistente…"), () => Guard(() =>
        {
            if (folder == null) throw new IOException(T("Select the new folder first.", "Seleziona prima la nuova cartella."));
            if (FilePicker(T("Choose the JAR in the new folder", "Scegli il JAR nella nuova cartella"), T("Java archive (*.jar)|*.jar", "Archivio Java (*.jar)|*.jar"), folder) is { } path)
            {
                localJar = Storage.Within(folder, path);
                status.Text = T("Selected JAR · {0}", "JAR selezionato · {0}", Path.GetFileName(localJar));
                link.IsEnabled = true;
            }
        }), "Quiet");
        pickJar.IsEnabled = false;
        var browse = Button(T("Select a new folder…", "Seleziona una nuova cartella…"), () => Guard(() =>
        {
            if (FolderPicker(T("Select the new server folder", "Seleziona la nuova cartella del server"), Path.GetDirectoryName(server.Folder)) is not { } path) return;
            var candidate = Storage.Within(path, path);
            CheckRecoveryFolder(server, candidate);
            var oldJar = Path.Combine(candidate, Path.GetFileName(server.Jar));
            localJar = File.Exists(oldJar) ? oldJar : FindJar(candidate);
            folder = candidate;
            folderLabel.Text = folder;
            link.IsEnabled = localJar != null;
            pickJar.IsEnabled = true;
            if (downloadButton != null) downloadButton.IsEnabled = localJar == null || !File.Exists(oldJar);
            status.Text = localJar != null ? T("Found · {0}. You can link it now.", "Trovato · {0}. Puoi collegarlo subito.", Path.GetFileName(localJar)) :
                recipe != null ? T("Available to download · {0}", "Disponibile per il download · {0}", known) : known;
        }), null, "E838");
        var choices = Row(browse, pickJar);
        choices.Margin = new Thickness(0, 9, 0, 9);
        var note = Wrap(T("The download prepares the launcher files. To keep your worlds and settings, select the folder that contains them.", "Il download prepara i file di avvio. Per conservare mondi e configurazioni, seleziona la cartella che li contiene."), 12);
        note.Margin = new Thickness(0, 9, 0, 9);
        var libraryOnly = Button(T("Remove from library…", "Rimuovi dalla libreria…"), () =>
        {
            closeModal?.Invoke();
            DeleteServerDialog(server);
        }, "Quiet");
        downloadButton = Modal(T("Server folder not found", "Cartella del server non trovata"), Stack(missing, oldPath, choices, folderLabel, status, note, bar),
            recipe == null ? null : T("Download JAR", "Scarica il JAR"), () =>
            {
                if (active != null) return false;
                if (folder == null) throw new IOException(T("Select the new folder first.", "Seleziona prima la nuova cartella."));
                if (recipe == null) throw new IOException(T("This server needs an existing JAR.", "Per questo server serve un JAR esistente."));
                CheckRecoveryFolder(server, folder);
                GuardAsync(() => Download(folder, recipe));
                return false;
            }, width: 750, extra: [libraryOnly, link], canClose: () =>
            {
                if (active == null) return true;
                active.Cancel();
                status.Text = T("Canceling download…", "Annullamento del download…");
                return false;
            });
        if (downloadButton != null) downloadButton.IsEnabled = false;

        async Task Download(string destination, ServerRecipe desired)
        {
            using var cancellation = new CancellationTokenSource();
            active = cancellation;
            importing = true;
            choices.IsEnabled = link.IsEnabled = libraryOnly.IsEnabled = false;
            if (downloadButton != null) downloadButton.IsEnabled = false;
            bar.IsIndeterminate = true;
            bar.Visibility = Visibility.Visible;
            status.Foreground = Brush("Muted");
            status.Text = T("Looking for the official JAR…", "Ricerca del JAR ufficiale…");
            bool done = false;
            bool cancelled = false;
            try
            {
                await RestoreDownloadedServer(server, destination, desired, new Progress<int>(value =>
                {
                    bar.IsIndeterminate = false;
                    bar.Value = value;
                    status.Text = T("Downloading {0} · {1}%", "Download di {0} · {1}%", desired.Software, value);
                }), cancellation.Token);
                done = true;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { cancelled = true; }
            catch (Exception error)
            {
                status.Foreground = Brush("DangerInk");
                status.Text = error.Message;
                Notify(error.Message, true);
            }
            finally
            {
                active = null;
                importing = false;
                choices.IsEnabled = libraryOnly.IsEnabled = true;
                if (downloadButton != null) downloadButton.IsEnabled = true;
                link.IsEnabled = localJar != null;
                bar.Visibility = Visibility.Collapsed;
            }
            if (done)
            {
                closeModal?.Invoke();
                CompleteRegistration(server, T("JAR restored. The server is ready for its first start.", "JAR ripristinato. Il server è pronto per il primo avvio."));
                ShowNotice(T("Launcher files restored", "File di avvio ripristinati"), T("{0} will use the selected folder.", "{0} userà la cartella selezionata.", server.Name));
            }
            else if (cancelled) closeModal?.Invoke();
        }
    }

    private async Task RestoreDownloadedServer(Server server, string destination, ServerRecipe desired, IProgress<int> progress,
        CancellationToken token)
    {
        CheckRecoveryFolder(server, destination);
        using var lease = testMode ? null : Storage.LockServer(destination);
        var temp = Storage.Within(destination, Path.Combine(destination, $".tabula-recover-{Guid.NewGuid():N}.tmp"));
        string? placed = null;
        var committed = false;
        try
        {
            var download = await ServerDownloads.Resolve(desired, token);
            var target = Storage.Within(destination, Path.Combine(destination, download.File));
            if (Path.Exists(target)) throw new IOException(T("The JAR already exists in the destination. Use Link folder.", "Il JAR esiste già nella destinazione. Usa Collega cartella."));
            var fingerprint = await ServerDownloads.Fetch(download, temp, progress, token);
            token.ThrowIfCancellationRequested();
            File.Move(temp, target);
            placed = target;
            var folderType = new Server { Software = download.Recipe.Software }.AddonFolder;
            if (folderType != null) Directory.CreateDirectory(Storage.Within(destination, Path.Combine(destination, folderType)));
            LinkRecovered(server, destination, target, download.Recipe, fingerprint);
            committed = true;
        }
        finally
        {
            if (!committed && placed != null) File.Delete(Storage.Within(destination, placed));
            File.Delete(Storage.Within(destination, temp));
        }
    }

    private void CheckRecoveryFolder(Server server, string folder)
    {
        if (Locked(server) || catalogMutation || fileMutation || !Directory.Exists(folder))
            throw new IOException(T("Stop the server and choose an available folder.", "Ferma il server e scegli una cartella disponibile."));
        if (settings.Servers.Any(item => item != server && SameFolder(item.Folder, folder)))
            throw new IOException(T("The folder is already linked to another server.", "La cartella è già associata a un altro server."));
    }

    private void LinkRecovered(Server server, string folder, string jar, ServerRecipe? recipe, string? fingerprint = null)
    {
        CheckRecoveryFolder(server, folder);
        jar = Storage.Within(folder, jar);
        var old = (server.Folder, server.Jar, server.Software, server.Installation, server.GameVersion, server.DetectedVersionJar,
            server.LiveVersion, server.DetectedJava, server.PendingAddons, server.CustomInstallation, server.DownloadedLauncherSha256, server.ApprovedLaunchSha256);
        var previousRecipe = ServerDownloads.Recall(server);
        try
        {
            var pending = old.PendingAddons.Where(item =>
                File.Exists(Storage.Within(folder, Path.Combine(folder, ".tabula-pending-addons", Storage.FileName(item.Stage))))).ToList();
            server.Folder = folder;
            server.Jar = jar;
            server.DownloadedLauncherSha256 = fingerprint;
            server.ApprovedLaunchSha256 = null;
            server.LiveVersion = "";
            server.DetectedJava = 0;
            server.DetectedVersionJar = "";
            var detectedSoftware = recipe?.Software ?? DetectSoftware(jar);
            if (detectedSoftware != "Altro") server.Software = detectedSoftware;
            server.Installation = recipe ?? (Path.GetFileName(jar).Equals(Path.GetFileName(old.Jar), StringComparison.OrdinalIgnoreCase) ? previousRecipe : null);
            server.CustomInstallation = server.Installation == null && old.CustomInstallation;
            server.GameVersion = recipe?.Version ?? server.Version();
            server.DetectedVersionJar = Server.JarStamp(new FileInfo(jar));
            server.PendingAddons = pending;
            Save();
        }
        catch
        {
            (server.Folder, server.Jar, server.Software, server.Installation, server.GameVersion, server.DetectedVersionJar,
                server.LiveVersion, server.DetectedJava, server.PendingAddons, server.CustomInstallation, server.DownloadedLauncherSha256, server.ApprovedLaunchSha256) = old;
            throw;
        }
    }

    private void DeleteServerDialog(Server server)
    {
        if (closeModal != null) return;
        if (Locked(server) || catalogMutation || fileMutation || importing)
        {
            Modal(T("Server in use", "Server in uso"), Wrap(T("Stop the server and wait for active operations before deleting it.", "Ferma il server e attendi le operazioni in corso prima di eliminarlo."), 14),
                extra: [Button(T("Close", "Chiudi"), () => closeModal?.Invoke(), "Quiet")]);
            return;
        }
        var available = ServerFolderAvailable(server);
        var keep = Button(T("Keep folder", "Mantieni cartella"), () => Guard(() =>
        {
            RemoveRegistration(server);
            closeModal?.Invoke();
            ReturnToLibrary();
            ShowNotice(T("Server removed", "Server rimosso"), T("{0} was removed from the library. Its folder was kept.", "{0} è stato rimosso dalla libreria. La cartella è stata mantenuta.", server.Name));
        }));
        var info = Wrap(available
            ? T("Delete folder too permanently deletes the world, mods, backups and settings in the path below. Keep folder removes the server from the library and preserves its files.", "Elimina anche la cartella cancella definitivamente il mondo, le mod, i backup e la configurazione contenuti nel percorso qui sotto. Mantieni cartella rimuove solo il server dalla libreria.")
            : T("Choose Remove from library to delete this entry. The saved path is unavailable.", "Rimuovi dalla libreria per eliminare questa voce. Il percorso salvato non è disponibile."), 14);
        var location = Wrap(server.Folder, 12);
        location.Margin = new Thickness(0, 11, 0, 0);
        Modal(T("Delete {0}?", "Eliminare {0}?", server.Name), Stack(info, location), available ? T("Delete folder too", "Elimina anche la cartella") : T("Remove from library", "Rimuovi dalla libreria"), () =>
        {
            if (!available)
            {
                RemoveRegistration(server);
                ReturnToLibrary();
                ShowNotice(T("Server removed", "Server rimosso"), T("{0} was removed from the library.", "{0} è stato rimosso dalla libreria.", server.Name));
                return true;
            }
            var target = ServerDeletionTarget(server);
            GuardAsync(() => DeleteServerFolder(server, target));
            return true;
        }, width: 710, extra: available ? [keep] : null, actionStyle: "ForcePower");
    }

    private void RemoveRegistration(Server server)
    {
        if (Locked(server) || catalogMutation || importing)
            throw new IOException(T("The server is in use.", "Il server è in uso."));
        var index = settings.Servers.IndexOf(server);
        if (index < 0) throw new IOException(T("The server has already been removed.", "Server già rimosso."));
        settings.Servers.RemoveAt(index);
        try { Save(); }
        catch { settings.Servers.Insert(index, server); throw; }
    }

    private void ReturnToLibrary()
    {
        selected = null;
        ResetFiles();
        ResetCatalog();
        page = Page.Library;
        Render();
    }

    private static bool SameFolder(string left, string right) =>
        string.Equals(Path.TrimEndingDirectorySeparator(left), Path.TrimEndingDirectorySeparator(right), StringComparison.OrdinalIgnoreCase);

    private string ServerDeletionTarget(Server server)
    {
        var folder = Storage.Within(server.Folder, server.Folder);
        var parent = Path.GetDirectoryName(folder);
        var important = new[] { Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.DesktopDirectory,
            Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData }
            .Select(Environment.GetFolderPath).Where(path => path.Length > 0);
        if (parent == null || important.Any(path => IsInside(folder, path)) || IsInside(folder, AppContext.BaseDirectory)
            || settings.Servers.Where(item => item != server).Any(item => IsInside(folder, item.Folder) || IsInside(item.Folder, folder)))
            throw new IOException(T("The folder contains shared or system data. Use Keep folder.", "La cartella contiene dati condivisi o di sistema. Usa Mantieni cartella."));
        if (!File.Exists(Path.Combine(folder, "server.properties")) &&
            !(IsInside(folder, server.Jar) && File.Exists(server.Jar)))
            throw new IOException(T("The path contains no recognizable server files. Use Keep folder.", "Il percorso non contiene file riconoscibili del server. Usa Mantieni cartella."));
        return folder;
    }

    private async Task DeleteServerFolder(Server server, string target)
    {
        if (Locked(server) || catalogMutation || fileMutation || importing) throw new IOException(T("The server is in use.", "Il server è in uso."));
        var parent = Path.GetDirectoryName(target)!;
        var stage = Storage.Within(parent, Path.Combine(parent, $".tabula-delete-{Guid.NewGuid():N}"));
        fileMutation = true;
        try
        {
            using var lease = testMode ? null : Storage.LockServer(target);
            Directory.Move(target, stage);
            try { RemoveRegistration(server); }
            catch { Directory.Move(stage, target); throw; }
            ReturnToLibrary();
            try { await Task.Run(() => Directory.Delete(Storage.Within(parent, stage), true)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                throw new IOException(T("Server removed from the library. Windows could not delete some files. They are in {0}. {1}", "Server rimosso dalla libreria. I file che Windows non ha potuto eliminare sono in {0}. {1}", stage, error.Message), error);
            }
            ShowNotice(T("Server deleted", "Server eliminato"), T("{0} and its folder were deleted.", "{0} e la sua cartella sono stati eliminati.", server.Name));
        }
        finally { fileMutation = false; }
    }
}
