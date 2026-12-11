using System.Text.Json;

namespace TabulaImperi;

internal sealed class UiJournal : IDisposable
{
    private StreamWriter? output;
    internal static string DirectoryPath => Path.Combine(Storage.DirectoryPath, "diagnostica");
    private readonly string directory;

    internal UiJournal(string directory) => this.directory = directory;

    internal void Record(string action, string section, string control)
    {
        try
        {
            if (output == null || output.BaseStream.Length >= 2_000_000)
            {
                output?.Dispose();
                output = null;
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, "interfaccia.jsonl");
                if (File.Exists(path) && new FileInfo(path).Length >= 2_000_000)
                    File.Move(path, Path.Combine(directory, "interfaccia.precedente.jsonl"), true);
                output = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
            }
            output.WriteLine(JsonSerializer.Serialize(new { ora = DateTimeOffset.Now, sezione = section, azione = action, controllo = control }));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose() => output?.Dispose();
}
