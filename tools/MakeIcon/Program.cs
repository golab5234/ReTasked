using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Writes a multi-size .ico (PNG entries) of the app icon: a play triangle inside a loop arrow in the brand colour.
if (args.Length != 1)
{
    Console.Error.WriteLine("usage: MakeIcon <output.ico>");
    return 2;
}

var root = AppContext.BaseDirectory;
while (root is not null && !File.Exists(Path.Combine(root, "ReTasked.slnx")))
{
    root = Path.GetDirectoryName(root.TrimEnd(Path.DirectorySeparatorChar));
}

if (root is null)
{
    Console.Error.WriteLine("repo root not found");
    return 1;
}

ResourceDictionary icons;
using (var s = File.OpenRead(Path.Combine(root, "src", "ReTasked", "Themes", "Icons.xaml")))
{
    icons = (ResourceDictionary)XamlReader.Load(s);
}

var brand = new SolidColorBrush(Color.FromRgb(0x6C, 0x4C, 0xE0));
brand.Freeze();
var sizes = new[] { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
var pngs = new List<byte[]>();
foreach (var size in sizes)
{
    var pen = new Pen(brand, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
    var visual = new DrawingVisual();
    using (var dc = visual.RenderOpen())
    {
        dc.PushTransform(new ScaleTransform(size / 16.0, size / 16.0));
        dc.DrawGeometry(null, pen, (Geometry)icons["Icon.App.Loop"]);
        dc.DrawGeometry(brand, null, (Geometry)icons["Icon.App.Play"]);
        dc.Pop();
    }

    var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
    bmp.Render(visual);
    var enc = new PngBitmapEncoder();
    enc.Frames.Add(BitmapFrame.Create(bmp));
    using var ms = new MemoryStream();
    enc.Save(ms);
    pngs.Add(ms.ToArray());
}

using var fs = File.Create(args[0]);
using var w = new BinaryWriter(fs);
w.Write((ushort)0);
w.Write((ushort)1);
w.Write((ushort)sizes.Length);
var offset = 6 + (16 * sizes.Length);
for (var i = 0; i < sizes.Length; i++)
{
    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
    w.Write((byte)0);
    w.Write((byte)0);
    w.Write((ushort)1);
    w.Write((ushort)32);
    w.Write(pngs[i].Length);
    w.Write(offset);
    offset += pngs[i].Length;
}

foreach (var p in pngs)
{
    w.Write(p);
}

Console.WriteLine("wrote " + args[0] + " (" + sizes.Length + " sizes)");
return 0;
