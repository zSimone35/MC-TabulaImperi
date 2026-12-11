#define PublishDir "bin\Release\net10.0-windows\win-x64\publish"
#define AppExe "MC-TabulaImperi.exe"
#if !FileExists(AddBackslash(SourcePath) + PublishDir + "\coreclr.dll")
  #error Run dotnet publish for win-x64 with --self-contained true before compiling the installer.
#endif
#define PublishedExe AddBackslash(SourcePath) + PublishDir + "\" + AppExe
#define ProductVersion GetStringFileInfo(PublishedExe, "ProductVersion")
#define MetadataStart Pos("+", ProductVersion)
#define AppVersion MetadataStart ? Copy(ProductVersion, 1, MetadataStart - 1) : ProductVersion

[Setup]
AppId={{60F932D1-1492-4A4D-83EF-3A425F368632}
AppName=Tabula Imperi
AppVersion={#AppVersion}
VersionInfoVersion={#GetVersionNumbersString(PublishedExe)}
DefaultDirName={autopf}\MC-TabulaImperi
DefaultGroupName=Tabula Imperi
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\{#AppExe}
SetupIconFile=Art\tabula.ico
AppMutex=Local\TabulaImperiV2
CloseApplications=no
PrivilegesRequired=lowest
MinVersion=10.0.14393
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
Compression=lzma2
SolidCompression=yes
OutputDir=..\dist
OutputBaseFilename=MC-TabulaImperi-{#AppVersion}-Setup-win-x64

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{group}\Tabula Imperi"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,Tabula Imperi}"; Flags: nowait postinstall skipifsilent
