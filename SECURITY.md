# Security and privacy

[Report a vulnerability privately on GitHub](https://github.com/zSimone35/MC-TabulaImperi/security/advisories/new). Include the client version, Windows version, impact and steps using sample data. Keep sensitive details out of public issues. Never send credentials, full server archives or unedited logs.

## Check the installer

Use [Tabula Imperi 2.2.0 for Windows x64](https://github.com/zSimone35/MC-TabulaImperi/releases/tag/v2.2.0) or newer. It includes .NET 10.0.16. Upgrade before importing ZIP files. Only the latest release receives fixes.

The installer is **unsigned**. In the download folder, run this PowerShell command and compare the entire result with the SHA-256 in the release notes. If it differs, discard the download. A matching checksum checks file integrity. It cannot authenticate the publisher.

```powershell
(Get-FileHash .\MC-TabulaImperi-2.2.0-Setup-win-x64.exe -Algorithm SHA256).Hash
```

## Downloads and launch confirmation

The client checks HTTPS certificate revocation and rejects mismatched downloads. Paper publishes SHA-256 and Mojang supplies SHA-1 for Vanilla. The official Fabric launcher relies on HTTPS without a provider checksum. Modrinth downloads require SHA-512, checked again before installation. Cancel and download any older queued add-ons without SHA-512 again.

Importing a ZIP does not run Java. Before starting an imported, custom or previously unknown server, review its launcher, custom Java executable and enabled add-ons. Cancel keeps the server stopped and the queue intact. A fresh client download with no extra code uses its locally recorded fingerprint.

Approval is tied to that server and a SHA-256 fingerprint of the listed files, including enabled JARs in the top level of `mods`, `plugins` and `plugins/update`. Changes prompt another review. Editing configuration or accepting the Minecraft EULA leaves that approval intact. This check cannot sandbox Java or inspect every library that third-party software loads.

## Before starting a server

- Launchers, mods and plugins run with your Windows account's permissions. Review imported files and their sources. Back up your world before making changes.
- **Overview → Review access** shows the settings saved in `server.properties`. Missing or unreadable values appear as unknown. Running servers may need a restart. The raw file editor can display passwords.
- Keep account verification enabled for direct connections. Use a whitelist for private servers and grant OP only to trusted administrators. Keep RCON off unless required and restrict access to a trusted network.
- A configured address does not establish whether the server is reachable from the internet.

## Data and logs

Both online features are on by default. Change them independently in **App settings → Privacy and diagnostics** and select **Save preferences**.

- **Load skins from Mojang** sends names of online players, operators and whitelisted players to Mojang and retrieves profiles and textures. Turn it off to use local avatars.
- **Identify JARs on Modrinth** sends SHA-1 fingerprints for identification and update checks. Turn it off to keep the local list and manual catalog search without sending JAR fingerprints. Catalog searches still send search terms and compatibility filters.
- Server downloads and Java version checks can still contact the relevant provider. These switches only control the client’s lookups. A running server or plugin may make its own requests.

Interface logs stay on this PC in `%LOCALAPPDATA%\TabulaImperiV2\diagnostica`. You can disable logging in **App settings → Privacy and diagnostics**. Remove local paths, IP addresses, player names and secrets before sharing any logs or screenshots.
