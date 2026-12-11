using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TabulaImperi;

public partial class Workspace
{
    private static string[] WallpaperNames => ["Aster", T("Copper Valley", "Valle di rame"), T("Winter Portal", "Portale d’inverno")];
    private static readonly string[] WallpaperFiles = ["aster.jpg", "valle.jpg", "portale.jpg"];
    private BitmapImage? wallpaper;
    private int wallpaperIndex = -1;

    private static Uri ArtUri(string name) => new($"pack://application:,,,/Art/{name}");
    private BitmapImage Wallpaper(int? selectedWallpaper = null)
    {
        var index = Math.Clamp(selectedWallpaper ?? settings.Wallpaper, 0, WallpaperFiles.Length - 1);
        if (wallpaperIndex == index && wallpaper != null) return wallpaper;
        wallpaper = new BitmapImage(ArtUri(WallpaperFiles[index]));
        wallpaperIndex = index;
        return wallpaper;
    }

    private void ApplyWallpaper(bool? show = null, int? index = null, int? intensity = null)
    {
        var visible = show ?? settings.Glass;
        Backdrop.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible) return;
        WallpaperLayer.Background = new ImageBrush(Wallpaper(index)) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Center };
        WallpaperLayer.Opacity = Math.Clamp(intensity ?? settings.WallpaperStrength, 20, 85) / 100d;
    }

    private static Image ServerBadge(Server server, int size) =>
        new() { Width = size, Height = size, Source = ServerImage(server) };

    private static ImageSource ServerImage(Server server)
    {
        try
        {
            var path = Storage.Within(server.Folder, Path.Combine(server.Folder, "server-icon.png"));
            if (File.Exists(path) && new FileInfo(path).Length <= 2_097_152) return ReadImage(path);
        }
        catch (Exception error) when (error is FileFormatException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { }
        return new BitmapImage(ArtUri("logo.png"));
    }

    private static BitmapImage ReadImage(string path)
    {
        if (new FileInfo(path).Length > 35 * 1024 * 1024) throw new IOException(T("Choose an image up to 35 MiB.", "Scegli un’immagine di massimo 35 MiB."));
        using var stream = File.OpenRead(path);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = 640;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static byte[] ServerIconPng(BitmapSource image)
    {
        var side = Math.Min(image.PixelWidth, image.PixelHeight);
        var crop = new CroppedBitmap(image, new Int32Rect((image.PixelWidth - side) / 2, (image.PixelHeight - side) / 2, side, side));
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var context = visual.RenderOpen()) context.DrawImage(crop, new Rect(0, 0, 64, 64));
        return EncodeIcon(visual);
    }

    private static byte[] PresetIcon(int style)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var backgrounds = new[] { "#263651", "#154649", "#503950" };
            var accents = new[] { "#FFD187", "#85E6BF", "#E0AAFF" };
            var tint = Color(accents[style]);
            context.DrawRoundedRectangle(Color(backgrounds[style]), null, new Rect(1, 1, 62, 62), 12, 12);
            switch (style)
            {
                case 0:
                    context.DrawGeometry(tint, null, Geometry.Parse("M15,19 H23 V25 H28 V19 H36 V25 H41 V19 H49 V30 L43,37 V50 H36 V42 H28 V50 H21 V37 L15,30 Z"));
                    break;
                case 1:
                    context.DrawGeometry(tint, null, Geometry.Parse("M10,48 L28,17 L37,31 L43,24 L55,48 Z M23,34 L28,29 L33,34 L28,24 Z"));
                    break;
                default:
                    context.DrawGeometry(tint, null, Geometry.Parse("M31,12 H36 V18 H43 V24 H49 V49 H15 V24 H21 V18 H28 V12 Z M25,31 V42 H39 V31 L32,25 Z"));
                    break;
            }
        }
        return EncodeIcon(visual);
    }

    private static byte[] EncodeIcon(Visual visual)
    {
        var bitmap = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }

    private void WriteServerIcon(Server server, byte[] png)
    {
        var path = Storage.Within(server.Folder, Path.Combine(server.Folder, "server-icon.png"));
        Storage.Write(path, png);
        Notify(Locked(server) ? T("Icon saved. Minecraft will load it on the next start.", "Icona salvata. Minecraft la caricherà al prossimo avvio.") : T("Server icon saved.", "Icona del server salvata."));
    }

    private UIElement ServerIconPicker(Server server)
    {
        var image = ServerBadge(server, 48);
        void Set(byte[] png)
        {
            WriteServerIcon(server, png);
            image.Source = ServerImage(server);
            if (headerBadge != null) headerBadge.Source = image.Source;
        }
        var presets = Button(T("Presets ▾", "Predefinite ▾"), () => { });
        presets.Click += (_, _) => ShowMenu(presets, new[] { T("Fortress", "Fortezza"), T("Peak", "Vetta"), T("Portal", "Portale") }
            .Select((label, index) => (label, (Action)(() => Guard(() => Set(PresetIcon(index)))), true)));
        var upload = Button(T("Load image…", "Carica immagine…"), () => Guard(() =>
        {
            var file = FilePicker(T("Choose the server icon", "Scegli l’icona del server"), T("Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico;*.webp|All files|*.*", "Immagini|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico;*.webp|Tutti i file|*.*"));
            if (file != null) Set(ServerIconPng(ReadImage(file)));
        }), null, "E8B9");
        return Labeled(T("Server icon", "Icona del server"), Row(image, presets, upload));
    }

    private Slider SliderFor(string label, int min, int max, int value, double tick = 1)
    {
        var slider = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = tick, SmallChange = tick,
            LargeChange = tick, IsSnapToTickEnabled = true, MinHeight = 32, IsMoveToPointEnabled = true };
        AutomationProperties.SetName(slider, label);
        return slider;
    }
}
