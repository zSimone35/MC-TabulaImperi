# Security and privacy

[Report a vulnerability privately on GitHub](https://github.com/zSimone35/MC-TabulaImperi/security/advisories/new). Include the client version, Windows version, impact and steps using sample data. Keep sensitive details out of public issues. Never send credentials, full server archives or unedited logs.

## Check the installer

Use [Tabula Imperi 2.1.1 for Windows x64](https://github.com/zSimone35/MC-TabulaImperi/releases/tag/v2.1.1) or newer. This update includes .NET 10.0.16. Upgrade before importing ZIP files. Only the latest release receives fixes.

The installer is **unsigned**. In the download folder, run this PowerShell command and compare the entire result with the SHA-256 in the release notes. If it differs, discard the download. A matching checksum checks file integrity. It cannot authenticate the publisher.

```powershell
(Get-FileHash .\MC-TabulaImperi-2.1.1-Setup-win-x64.exe -Algorithm SHA256).Hash
```

## Before starting a server

- Launchers, mods and plugins run with your Windows account's permissions. Review imported files and their sources. Back up your world before making changes.
- Keep account verification enabled for direct connections. Use a whitelist for private servers and grant OP only to trusted administrators. Keep RCON off unless required and restrict access to a trusted network.
- A configured address does not establish whether the server is reachable from the internet.

## Data and logs

Player avatars use Mojang profile and texture services. Names may include operators and whitelisted players. Modrinth receives JAR fingerprints to identify installed add-ons and check for updates. Catalog searches send search terms and compatibility filters. Server downloads and Java requirements use the relevant provider's services.

Interface logs stay on this PC in `%LOCALAPPDATA%\TabulaImperiV2\diagnostica`. You can disable logging in **App settings → Privacy and diagnostics**. Remove local paths, IP addresses, player names and secrets before sharing any logs or screenshots.
