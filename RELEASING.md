# Windows release checklist

## Prepare

1. Use a clean checkout of the intended revision. Review the diff, tags, screenshots and commit identity. Keep settings, logs, signing credentials and test results outside the repository. Check GitHub secret scanning, push protection and private reporting.
2. Check [Microsoft’s .NET 10 releases](https://dotnet.microsoft.com/download/dotnet/10.0) for security updates. Use the latest supported .NET 10 SDK. Update the minimum runtime in the project when required. Run `dotnet package list --vulnerable --include-transitive` and review findings.
3. Update the project version, README, SECURITY.md, site metadata and download links. Build from a fresh publish directory using the [packaging commands](README.md#build-from-source). Keep the bundled licenses.

## Test on Windows

Use a test session with a compatible JDK, including `javac` and `jar` on PATH. The verification suite creates temporary servers, runs a sample Java process and contacts live provider APIs. Keep its screenshots local because they can include Windows paths.

```powershell
$app = Resolve-Path '.\bin\Release\net10.0-windows\win-x64\publish\MC-TabulaImperi.exe'
$results = Join-Path $env:TEMP ([guid]::NewGuid().ToString())
$test = Start-Process -FilePath $app -ArgumentList "--verifica `"$results`"" -Wait -PassThru
if ($test.ExitCode -ne 0) { throw "Verification failed. Check $results" }
Get-Content "$results\verifica.txt"
```

- Check ZIP import, launch confirmation, cancellation with a pending change, EULA retry, file replacement, corrupted downloads, access warnings and independent privacy controls.
- Extract the final installer with a compatible Inno extractor. Check both framework versions in `MC-TabulaImperi.runtimeconfig.json` and the installed runtime DLLs. Install, start, close and uninstall in an isolated test location.
- Run Gitleaks with redaction on the source history, pending diff and extracted payload. Inspect file names and application binaries for local paths, private files and debug symbols.

## Sign and publish

For unsigned builds, disclose that status in the README, website and release. When a trusted signing service or certificate is available, keep keys outside the repository and build outputs. Sign the app before packaging, then sign the installer with SHA-256 and a trusted RFC 3161 timestamp. Verify both with [SignTool](https://learn.microsoft.com/windows/win32/seccrypto/signtool) using `verify /pa /all /v` and check the expected publisher and timestamp.

1. Compute SHA-256 on the final EXE after any signing. Publish the exact tested artifact, versioned tag, checksum, signing status, changes and upgrade instructions.
2. Download it again through the public link. Compare hashes and check the signature status and publisher. Verify the README, Pages deployment, release links and private reporting channel. Never replace an existing release file with different bytes.
