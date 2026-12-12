using System.Text;
using System.Text.RegularExpressions;

namespace TabulaImperi;

internal readonly record struct ServerAccess(bool? Online, bool? Whitelist, bool? Rcon)
{
    internal static ServerAccess Read(Server server)
    {
        try
        {
            var path = Storage.Within(server.Folder, Path.Combine(server.Folder, "server.properties"));
            return From(ServerProperties.Read(Storage.ReadText(path)));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or DecoderFallbackException or InvalidDataException)
        {
            return default;
        }
    }

    internal static ServerAccess From(Dictionary<string, string> properties)
    {
        bool? Flag(string name) => bool.TryParse(properties.GetValueOrDefault(name), out var value) ? value : null;
        return new(Flag("online-mode"), Flag("white-list"), Flag("enable-rcon"));
    }

    internal static string Status(bool? value) => value switch
    {
        true => T("on", "attiva"),
        false => T("off", "disattivata"),
        _ => T("unknown", "da verificare")
    };

    internal string Summary => T("Account verification {0}   ·   Whitelist {1}   ·   RCON {2}",
        "Verifica account {0}   ·   Whitelist {1}   ·   Console RCON {2}", Status(Online), Status(Whitelist), Status(Rcon));
}

internal static class ServerProperties
{
    private static readonly Regex Entry = new(@"^[ \t\f]*(?<key>(?:\\.|[^\s:=\\])+)(?:[ \t\f]+(?:[:=][ \t\f]*)?|[:=][ \t\f]*)?(?<value>.*)$");

    private static IEnumerable<(int Index, int End, string Key, string Value)> Entries(string[] lines)
    {
        for (var index = 0; index < lines.Length; index++)
        {
            var start = index;
            var line = lines[index];
            var first = line.TrimStart();
            if (first.Length == 0 || first[0] is '#' or '!') continue;
            while (index + 1 < lines.Length && (line.Length - line.TrimEnd('\\').Length) % 2 != 0)
                line = line[..^1] + lines[++index].TrimStart(' ', '\t', '\f');
            var entry = Entry.Match(line);
            if (entry.Success) yield return (start, index, Decode(entry.Groups["key"].Value), Decode(entry.Groups["value"].Value));
        }
    }

    internal static Dictionary<string, string> Read(string source)
    {
        var properties = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in Entries(Regex.Split(source, "\r\n|\n|\r"))) properties[item.Key] = item.Value;
        return properties;
    }

    internal static string Patch(string source, IReadOnlyDictionary<string, string> changes)
    {
        var newline = source.Contains("\r\n") ? "\r\n" : source.Contains('\r') && !source.Contains('\n') ? "\r" : "\n";
        var lines = Regex.Split(source, "\r\n|\n|\r");
        var entries = Entries(lines).ToArray();
        var locations = entries.ToDictionary(item => item.Index);
        var latest = entries.Where(item => changes.ContainsKey(item.Key)).GroupBy(item => item.Key)
            .ToDictionary(group => group.Key, group => group.Last());
        var output = new List<string>();
        for (var index = 0; index < lines.Length; index++)
        {
            if (locations.TryGetValue(index, out var item) && latest.TryGetValue(item.Key, out var last) && last.Index == index)
            {
                output.Add(item.Key + "=" + Encode(changes[item.Key]));
                index = item.End;
            }
            else output.Add(lines[index]);
        }
        foreach (var (key, value) in changes)
        {
            if (latest.ContainsKey(key)) continue;
            if (output.LastOrDefault() == "") output.RemoveAt(output.Count - 1);
            output.Add(key + "=" + Encode(value));
            output.Add("");
        }
        return string.Join(newline, output);
    }

    private static string Decode(string text) => Regex.Replace(text, @"\\(?:u([0-9a-fA-F]{4})|(.))", match =>
        match.Groups[1].Success ? ((char)Convert.ToInt32(match.Groups[1].Value, 16)).ToString() : match.Groups[2].Value switch
        {
            "n" => "\n", "r" => "\r", "t" => "\t", "f" => "\f", var value => value
        });

    private static string Encode(string text)
    {
        var output = new StringBuilder();
        foreach (var ch in text) output.Append(ch switch
        {
            '\\' => @"\\", '\n' => @"\n", '\r' => @"\r", '\t' => @"\t",
            ' ' when output.Length == 0 => @"\ ", < ' ' or > '~' => $"\\u{(int)ch:x4}", _ => ch.ToString()
        });
        return output.ToString();
    }
}
