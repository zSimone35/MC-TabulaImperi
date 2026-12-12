# <img src="docs/assets/logo.png" width="38" alt=""> Tabula Imperi 2 · Minecraft Java Server Manager for Windows

Tabula Imperi 2 is a Windows desktop client for running Minecraft Java Edition servers. Create a Vanilla, Fabric or Paper server, import an existing server from ZIP, or use a custom JAR. Manage the live console, Java memory and server files from the same panel.

[Project website](https://zsimone35.github.io/MC-TabulaImperi/) · [GitHub Releases](https://github.com/zSimone35/MC-TabulaImperi/releases)

![Aster demo server online in Tabula Imperi 2, showing player count, Java CPU and RAM, and the Stop server control](docs/assets/overview.webp)

**Read the live chart** · The solid amber line shows Java CPU usage on the left axis. The dashed blue line shows process RAM in GiB on the right. The maximum Java heap is listed separately. Java uses memory as needed.

## Inside the client

| Modrinth catalog | Built-in file manager |
| --- | --- |
| [![Modrinth catalog with compatible mods and Install buttons](docs/assets/mods.webp)](docs/assets/mods.webp) | [![Server file manager showing the Import files button and file actions](docs/assets/files.webp)](docs/assets/files.webp) |
| Install compatible mods and plugins, resolve dependencies and apply updates. | Import files, organize server folders and edit configuration files with backups. |

| Minecraft server settings | Player access |
| --- | --- |
| [![Minecraft properties with difficulty, player limits, ports and whitelist settings](docs/assets/configuration.webp)](docs/assets/configuration.webp) | [![Players page showing operator and whitelist badges and the Add to whitelist control](docs/assets/players.webp)](docs/assets/players.webp) |
| Adjust difficulty, game mode, MOTD, port and player limits in a graphical editor. | See who is online, grant or revoke OP, and manage the whitelist while the server is running. |

## Download and requirements

**[Download Tabula Imperi 2.3.0 for Windows x64](https://github.com/zSimone35/MC-TabulaImperi/releases/download/v2.3.0/MC-TabulaImperi-2.3.0-Setup-win-x64.exe)** · [Changelog and SHA-256](https://github.com/zSimone35/MC-TabulaImperi/releases/tag/v2.3.0)

**New in 2.3.0** · The client uses less CPU and memory in local tests. Overview shows CPU and RAM on separate scales and displays the Java heap limit alongside process memory. The client, installer, and default server icons use the new grass block and crown.

Tabula Imperi 2.3.0 runs on 64-bit Windows 10 and 11. The installer includes the .NET 10 runtime. Use a Java version compatible with your Minecraft server. The client supports English and Italian.

## Security

Use **2.3.0** for launch confirmations and privacy controls. The installer is unsigned. Compare its SHA-256 with the [release notes](https://github.com/zSimone35/MC-TabulaImperi/releases/tag/v2.3.0) before running it.

Review launch files before granting them your Windows permissions. Manage Mojang skins, Modrinth matching and local logs under **App settings → Privacy and diagnostics**.

[Security and privacy](SECURITY.md) · [Report a vulnerability privately](https://github.com/zSimone35/MC-TabulaImperi/security/advisories/new)

## Build from source

The client uses C#, WPF and the .NET 10 SDK (10.0.405 or later for packaging). Run `dotnet build -c Release` or `dotnet run -c Release` from the repository root.

To package the Windows x64 installer, publish a self-contained build and compile `Installer.iss` with Inno Setup 6.3 or later. [Download Inno Setup](https://jrsoftware.org/isdl.php)

```powershell
dotnet publish .\TabulaImperi.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None
if ($LASTEXITCODE -eq 0) {
    & "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" .\Installer.iss
}
```

[Release verification checklist](RELEASING.md)

Tabula Imperi is an independent project with no affiliation with Mojang or Microsoft.
