# Tabula Imperi 2 · Minecraft Java Server Manager for Windows

Tabula Imperi 2 is a C# and WPF desktop panel for creating, running and managing Minecraft Java Edition servers on your Windows PC. Set up a Vanilla, Fabric or Paper server, import a server from a ZIP archive or use a custom JAR.

**[Download the Windows installer](https://github.com/zSimone35/MC-TabulaImperi/releases/download/v2.1.0/MC-TabulaImperi-2.1.0-Setup-win-x64.exe)** · [Project website](https://zsimone35.github.io/MC-TabulaImperi/) · [Releases and changelogs](https://github.com/zSimone35/MC-TabulaImperi/releases)

![Fabric server overview in Tabula Imperi 2](docs/assets/overview.webp)

## Features

- **Console and performance.** Start and stop servers, send commands and monitor logs, CPU, memory and connected players.
- **Mods and plugins.** Search Modrinth, install compatible versions and manage available updates and dependencies.
- **Files and configuration.** Edit `server.properties`, allocate RAM, manage the whitelist and restore previous versions of files edited in the app.

## Requirements

Use 64-bit Windows 10 or 11 and a Java version compatible with your Minecraft server. The installer includes the .NET 10 runtime needed by Tabula Imperi.

## Install on Windows

Run `MC-TabulaImperi-2.1.0-Setup-win-x64.exe` and follow the setup instructions. Open **Tabula Imperi** from the Start menu, then select **New server** or **Import ZIP** in the library.

The app starts in English. On first launch, if Windows uses Italian as its display language, Tabula Imperi offers to switch to Italian. To change the language while the app is running, go to **App settings → Language** and select **Save preferences**.

## Build from source

Install the .NET SDK 10 for Windows and open PowerShell in the folder containing `TabulaImperi.csproj`.

```powershell
dotnet build -c Release
dotnet run -c Release
```

To build the installer, use Inno Setup 6.3 or later and adjust the path to `ISCC.exe` for your installation. [Download Inno Setup](https://jrsoftware.org/isdl.php)

```powershell
dotnet publish .\TabulaImperi.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None
if ($LASTEXITCODE -eq 0) {
    & "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" .\Installer.iss
}
```

## Manage servers

Select a server in **My servers** to open its dashboard. **New server** guides you through choosing a name, Minecraft version, server software and folder. The app downloads the official Vanilla, Fabric or Paper server JAR or copies a custom JAR. **Import ZIP** checks for a runnable server JAR and shows the version, server software, mods, packs, configuration and a filterable file list. Select **Next** to choose a name, destination folder, JAR and server software. Progress bars show downloads, archive inspection and extraction.

Tabula Imperi detects the Minecraft version from the JAR and console. It looks for Java on `PATH`, in `JAVA_HOME` and in common Windows installation folders. If Minecraft prompts for EULA acceptance, you can review it in the app. If you accept, Tabula Imperi saves your choice and restarts the server.

A red path indicates an unavailable folder. Select the server to choose a new path, link an existing JAR or download the official JAR again using the saved settings. The delete button lets you remove a server from the library while keeping its files or permanently delete its folder as well.

Tabula Imperi 2 imports server registrations and add-on associations from version 1 and stores app data in `%LOCALAPPDATA%\TabulaImperiV2`. Both versions reference the registered server folders. Editor backups made by version 1 remain in its data folder.

## Manage files, mods and players

- Double-click an item or press Enter to open it. In the file manager, use Ctrl+C to copy, Ctrl+X to cut, Ctrl+V to paste, F2 to rename and Delete to move items to the Recycle Bin.
- Edit and save configuration files while the server is running. **Restore backup** loads the previous version into the editor. Select **Save** to apply it. Settings read at startup take effect the next time the server starts.
- The Modrinth catalog matches the detected Minecraft version and server software. Filter by category, server support or open-source licensing. **Install** selects the latest compatible release and asks you to confirm any required dependencies. In **Installed**, the download arrow beside the toggle indicates an available update. Select it to start the update.
- Mods and updates downloaded while the server is running take effect on the next launch. Stop the server to disable or remove an active JAR. In **Installed**, the trash icon next to the edit icon permanently deletes the JAR after confirmation. The app keeps copies of replaced JARs in `.tabula-addon-backups`.
- If `white-list=true` in `server.properties`, use **Players** to add or remove names while the server is running. The app displays XP levels for online players when the server responds to the query. It looks up usernames through Mojang in all server modes. For profiles without skins, it uses Steve, Alex, Ari, Sunny or Efe from the installed Minecraft client, or the included pixel avatars if that client is unavailable.
- **Follow console** scrolls to each new visible console line. Turn it off to read earlier logs or jump to the bottom to see the newest output.
- Use **Startup and panel** to set the server RAM and generate a 64×64 `server-icon.png`. Use **Minecraft properties** to edit `server.properties` and color selected MOTD text. The address shown in **Overview** reflects the configured port. Minecraft uses the new port after restarting.
- Closing the window while the server is running moves Tabula Imperi to the system tray. Use **Exit app and stop server** in the tray menu to send the stop command and wait for Java to exit.
- **App settings → Privacy and diagnostics** explains the local interface log and lets you pause logging. The current and previous log files record navigation, controls, shortcuts and outcomes. Text typed into fields stays out of the log.

## Run the verification suite

With `java.exe`, `javac.exe` and `jar.exe` on `PATH`, the verification suite runs a small test server, checks the file manager and captures screenshots. Its online checks query Modrinth and download Vanilla, Fabric and Paper JARs into temporary folders.

```powershell
& .\bin\Release\net10.0-windows\MC-TabulaImperi.exe --verifica "$env:TEMP\TabulaImperi-verifica"
```

## Artwork

The [Art](Art) folder contains the Aster wallpaper and the ImageGen artwork for the golden voxel tower logo, the alpine fortress valley and the snowy portal at dusk.

Tabula Imperi is an independent project with no affiliation with Mojang or Microsoft.
