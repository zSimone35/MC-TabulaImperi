using System.Net.Http;
using System.IO.Compression;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TabulaImperi;

public partial class Workspace
{
    private static readonly HttpClient Skins = new(new HttpClientHandler { AllowAutoRedirect = false, CheckCertificateRevocationList = true })
        { Timeout = TimeSpan.FromSeconds(7), MaxResponseContentBufferSize = 524_288 };
    private readonly Dictionary<string, (DateTime Expires, Task<BitmapSource?> Fetch)> skinCache = new(StringComparer.OrdinalIgnoreCase);
    private Task<BitmapSource[]>? defaultHeads;
    private static readonly string[] DefaultSkinNames = ["steve", "alex", "ari", "sunny", "efe"];

    private UIElement PlayerHead(string player)
    {
        var index = DefaultSkinIndex(player);
        var image = new Image { Width = 24, Height = 24, Source = StandInHead(index) };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        var slot = new Border { Width = 27, Height = 27, Background = Color("#B5243348"), CornerRadius = new CornerRadius(5),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Child = image };
        System.Windows.Automation.AutomationProperties.SetName(image, T("Face of {0}", "Volto di {0}", player));
        _ = Load();
        return slot;

        async Task Load()
        {
            var fallback = defaultHeads ??= LoadDefaultHeads();
            if (!settings.OnlineSkins || !ServerProcess.ValidPlayer(player))
            {
                image.Source = (await fallback)[index];
                return;
            }
            if (!skinCache.TryGetValue(player, out var lookup) || lookup.Expires < DateTime.UtcNow)
            {
                if (skinCache.Count >= 128) skinCache.Clear();
                skinCache[player] = lookup = (DateTime.UtcNow.AddMinutes(15), FetchSkin(player, skinRequests.Token, lookupClient));
            }
            await Task.WhenAny(fallback, lookup.Fetch);
            if (!lookup.Fetch.IsCompleted && fallback.IsCompletedSuccessfully) image.Source = fallback.Result[index];
            var custom = await lookup.Fetch;
            image.Source = custom ?? (await fallback)[index];
        }
    }

    private static int DefaultSkinIndex(string name)
    {
        uint hash = 2166136261;
        foreach (var letter in name) hash = unchecked((hash ^ char.ToUpperInvariant(letter)) * 16777619);
        return (int)(hash % DefaultSkinNames.Length);
    }

    private static async Task<BitmapSource[]> LoadDefaultHeads()
    {
        var textures = await Task.Run(ReadDefaultTextures);
        return textures.Select((bytes, index) =>
        {
            if (bytes != null)
            {
                try
                {
                    using var stream = new MemoryStream(bytes);
                    if (CropHead(BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad)) is { } face)
                        return face;
                }
                catch (Exception error) when (error is FileFormatException or IOException or NotSupportedException or ArgumentException) { }
            }
            return StandInHead(index);
        }).ToArray();
    }

    private static byte[]?[] ReadDefaultTextures()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var cache = new byte[]?[DefaultSkinNames.Length];
        foreach (var root in new[] { ".minecraft/versions", "ModrinthApp/meta/versions", "PrismLauncher/libraries/com/mojang/minecraft" })
        {
            var path = Path.Combine(profile, root);
            if (!Directory.Exists(path)) continue;
            try
            {
                var candidates = Directory.EnumerateFiles(path, "*.jar", new EnumerationOptions
                    { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                    .OrderByDescending(File.GetLastWriteTimeUtc).Take(20);
                foreach (var candidate in candidates)
                {
                    try
                    {
                        using var jar = ZipFile.OpenRead(candidate);
                        for (var index = 0; index < cache.Length; index++)
                        {
                            if (cache[index] != null) continue;
                            var name = DefaultSkinNames[index];
                            var model = name is "alex" or "efe" ? "slim" : "wide";
                            var entry = jar.GetEntry($"assets/minecraft/textures/entity/player/{model}/{name}.png")
                                ?? jar.GetEntry($"assets/minecraft/textures/entity/{name}.png");
                            if (entry is not { Length: > 0 and <= 65_536 }) continue;
                            using var data = entry.Open();
                            var bytes = new byte[(int)entry.Length];
                            data.ReadExactly(bytes);
                            cache[index] = bytes;
                        }
                        if (cache.All(texture => texture != null)) return cache;
                    }
                    catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) { }
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        return cache;
    }

    private static BitmapSource StandInHead(int index)
    {
        var palette = new (uint Skin, uint Hair, uint Accent)[]
        {
            (0xffb67d62, 0xff523b58, 0xff9ad5cc), (0xffdfac8f, 0xff783921, 0xfff1cc59),
            (0xffa76851, 0xff22404b, 0xff6faedf), (0xff8c5442, 0xff342a48, 0xffc19dd6),
            (0xffdabd99, 0xff3f5047, 0xffe89088)
        };
        var (skin, hair, accent) = palette[index];
        var pixels = new uint[64];
        Array.Fill(pixels, skin);
        for (var i = 0; i < 16; i++) pixels[i] = hair;
        for (var row = 2; row < 7; row++) pixels[row * 8 + (index % 2 == 0 ? 0 : 7)] = hair;
        pixels[26] = pixels[29] = 0xff2a1c24;
        pixels[43] = pixels[44] = 0xff713f46;
        pixels[55] = pixels[48] = accent;
        var head = BitmapSource.Create(8, 8, 96, 96, PixelFormats.Bgra32, null, pixels, 32);
        head.Freeze();
        return head;
    }

    private static async Task<BitmapSource?> FetchSkin(string name, CancellationToken token = default, HttpClient? client = null)
    {
        try
        {
            if (!ServerProcess.ValidPlayer(name)) return null;
            client ??= Skins;
            using var profile = JsonDocument.Parse(await client.GetByteArrayAsync($"https://api.mojang.com/users/profiles/minecraft/{name}", token));
            var uuid = profile.RootElement.GetProperty("id").GetString();
            if (!Guid.TryParse(uuid, out var id)) return null;
            using var textures = JsonDocument.Parse(await client.GetByteArrayAsync($"https://sessionserver.mojang.com/session/minecraft/profile/{id:N}", token));
            foreach (var item in textures.RootElement.GetProperty("properties").EnumerateArray())
            {
                if (item.GetProperty("name").GetString() != "textures") continue;
                using var decoded = JsonDocument.Parse(Convert.FromBase64String(item.GetProperty("value").GetString()!));
                if (!decoded.RootElement.GetProperty("textures").TryGetProperty("SKIN", out var skin)) return null;
                if (!Uri.TryCreate(skin.GetProperty("url").GetString(), UriKind.Absolute, out var uri)
                    || uri.Host != "textures.minecraft.net" || uri.UserInfo.Length != 0 || !uri.IsDefaultPort
                    || uri.Scheme is not ("http" or "https")) return null;
                var target = new UriBuilder(uri) { Scheme = "https", Port = -1 }.Uri;
                using var stream = new MemoryStream(await client.GetByteArrayAsync(target, token));
                var bitmap = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                return CropHead(bitmap);
            }
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or IOException or FormatException or
             OperationCanceledException or KeyNotFoundException or InvalidOperationException or NotSupportedException) { }
        return null;
    }

    internal static BitmapSource? CropHead(BitmapSource bitmap)
    {
        if (bitmap.PixelWidth != 64 || bitmap.PixelHeight is not (32 or 64)) return null;
        var face = new CroppedBitmap(bitmap, new Int32Rect(8, 8, 8, 8));
        var hat = new CroppedBitmap(bitmap, new Int32Rect(40, 8, 8, 8));
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
        {
            draw.DrawImage(face, new Rect(0, 0, 8, 8));
            draw.DrawImage(hat, new Rect(0, 0, 8, 8));
        }
        var head = new RenderTargetBitmap(8, 8, 96, 96, PixelFormats.Pbgra32);
        head.Render(visual);
        head.Freeze();
        return head;
    }
}
