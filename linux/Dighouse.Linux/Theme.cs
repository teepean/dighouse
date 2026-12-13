using System.Globalization;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Media;

namespace Dighouse;

/// The looks a person can pick in Settings.
public enum Look { Earth, Canopy, Graphite }

public static class Looks
{
    public static readonly Look[] All = [Look.Earth, Look.Canopy, Look.Graphite];
    public static string Name(this Look look) => look.ToString();
    public static string Note(this Look look) => look switch { Look.Earth => "Soil brown", Look.Canopy => "Forest green", _ => "Neutral grey" };
    public static Look Named(string? name) => Enum.TryParse<Look>(name, out var look) ? look : Look.Earth;
}

/// The text sizes, smallest first. Ctrl+ and Ctrl− step through them, and Settings › How it looks lists them.
public static class TextSize
{
    public static readonly (string id, string name, double scale)[] All =
    [
        ("small", "Small", 0.92), ("standard", "Standard", 1), ("large", "Large", 1.1), ("larger", "Larger", 1.2), ("largest", "Largest", 1.3),
    ];

    public static double Scale(string? id) => All.FirstOrDefault(s => s.id == id) is { id: not null } found ? found.scale : 1;
}

/// Movement is short and quiet, and there is none when the desktop is set to show no animations (GNOME's and GTK's
/// setting; KDE's animation speed is not read).
public static class Motion
{
    public static bool Reduce { get; } = Environment.GetEnvironmentVariable("GTK_ENABLE_ANIMATIONS") == "0" || GnomeAnimationsOff();

    static bool GnomeAnimationsOff()
    {
        try
        {
            using var asked = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("gsettings", ["get", "org.gnome.desktop.interface", "enable-animations"])
                { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false });
            if (asked is null || !asked.WaitForExit(1000)) return false;
            return asked.StandardOutput.ReadToEnd().Trim() == "false";
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }
}

/// The colours and the text size. The colours are the Windows app's Themes/Theme.xaml, read here as data, under the names
/// they have on the Mac. A brush handed out here is the same object for as long as the app runs: a new look changes its
/// colour in place, so every part of the window follows without being made again.
public static class Theme
{
    static Dictionary<string, Dictionary<string, Color>>? colours;
    static readonly Dictionary<string, SolidColorBrush> brushes = [];
    static Look look = Looks.Named(Settings.Shared.String("look"));

    /// How large text is drawn, from Ctrl+ and Ctrl− or Settings › How it looks. Every font size is multiplied by it.
    public static double Scale { get; private set; } = TextSize.Scale(Settings.Shared.String("textSize"));

    /// Told when the text size changes, so pages draw themselves again at the new size.
    public static event Action? ScaleChanged;

    public static Look Look
    {
        get => look;
        set
        {
            look = value;
            foreach (var (key, brush) in brushes) brush.Color = Find(key);
            foreach (var (hover, shade) in surfaces) Shade(shade, hover);
        }
    }

    static readonly Dictionary<bool, LinearGradientBrush> surfaces = [];

    static void Shade(LinearGradientBrush brush, bool hover)
    {
        brush.GradientStops[0].Color = Find(hover ? "ink@0.085" : "ink@0.055");
        brush.GradientStops[1].Color = Find(hover ? "ink@0.05" : "ink@0.022");
    }

    /// The fill of a grouped surface: a soft shade from top to bottom. Under the pointer, a card that is a button is a little lighter.
    public static LinearGradientBrush Surface(bool hover)
    {
        if (surfaces.TryGetValue(hover, out var made)) return made;
        var brush = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative) };
        brush.GradientStops.Add(new GradientStop { Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Offset = 1 });
        Shade(brush, hover);
        return surfaces[hover] = brush;
    }

    public static void SetScale(string id)
    {
        Scale = TextSize.Scale(id);
        ScaleChanged?.Invoke();
    }

    /// Theme.xaml as look -> name -> colour; "" holds the colours that are the same in every look.
    static Dictionary<string, Dictionary<string, Color>> Colours => colours ??= Read(Path.Combine(AppContext.BaseDirectory, "Themes", "Theme.xaml"));

    static Dictionary<string, Dictionary<string, Color>> Read(string file)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var root = XDocument.Load(file).Root!;
        var out_ = new Dictionary<string, Dictionary<string, Color>> { [""] = [] };
        foreach (var element in root.Elements())
        {
            var key = (string?)element.Attribute(x + "Key") ?? "";
            if (element.Name.LocalName == "ResourceDictionary")
                out_[key] = element.Elements().Where(c => c.Name.LocalName == "Color").ToDictionary(c => (string)c.Attribute(x + "Key")!, c => Color.Parse(c.Value.Trim()));
            else if (element.Name.LocalName == "Color") out_[""][key] = Color.Parse(element.Value.Trim());
        }
        return out_;
    }

    /// A colour by its name, in the look that is on, or one of the colours that are the same in every look.
    public static Color Named(string name) => ColourIn(look, name);

    /// A colour as one of the looks has it, for a picture of that look.
    public static Color ColourIn(Look other, string name) =>
        Colours[other.ToString()].TryGetValue(name, out var found) ? found : Colours[""][name];

    /// "ink@0.07" is the ink colour at 7 parts in 100; "#000000@0.3" is a fixed colour.
    static Color Find(string key)
    {
        var parts = key.Split('@');
        var colour = parts[0].StartsWith('#') ? Color.Parse(parts[0]) : Named(parts[0]);
        if (parts.Length > 1) colour = Color.FromArgb((byte)Math.Round(255 * double.Parse(parts[1], CultureInfo.InvariantCulture)), colour.R, colour.G, colour.B);
        return colour;
    }

    /// A brush for a named colour, see-through by so much. It follows the look.
    public static SolidColorBrush Brush(string name, double opacity = 1)
    {
        var key = opacity >= 1 ? name : name + "@" + opacity.ToString("0.###", CultureInfo.InvariantCulture);
        if (!brushes.TryGetValue(key, out var brush)) brushes[key] = brush = new SolidColorBrush(Find(key));
        return brush;
    }

    public static SolidColorBrush Bg => Brush("bg");
    public static SolidColorBrush Side => Brush("side");
    public static SolidColorBrush Raised => Brush("raised");
    /// The surface of menus that float over a page.
    public static SolidColorBrush Pop => Brush("pop");
    /// The light colour that is laid over the background, faintly, for fills and outlines.
    public static SolidColorBrush Ink(double opacity = 1) => Brush("ink", opacity);
    public static SolidColorBrush Hover => Brush("ink", 0.07);
    public static SolidColorBrush Line => Brush("ink", 0.1);
    public static SolidColorBrush Text => Brush("text");
    public static SolidColorBrush Dim => Brush("dim");
    public static SolidColorBrush Faint => Brush("faint");
    public static SolidColorBrush Accent => Brush("accent");
    public static SolidColorBrush AccentDeep => Brush("accentDeep");
    public static SolidColorBrush Tan => Brush("tan");
    public static SolidColorBrush Green => Brush("green");
    public static SolidColorBrush Amber => Brush("amber");
    /// The seafloor from sonar, the same in every look.
    public static SolidColorBrush Water => Brush("water");
    /// Two more colours for telling choices apart, the same in every look.
    public static SolidColorBrush Violet => Brush("violet");
    public static SolidColorBrush Rose => Brush("rose");
    /// Fired clay: a warm colour that sits with the tan and the green in every look.
    public static SolidColorBrush Clay => Brush("clay");
    /// A sky seen through haze: the cool colour among the warm ones, quieter than the water.
    public static SolidColorBrush Sky => Brush("sky");
    /// The fill of the one main button on a screen.
    public static SolidColorBrush Primary => Brush("primary");
    public static SolidColorBrush Black(double opacity = 1) => Brush("#000000", opacity);
    public static SolidColorBrush White(double opacity = 1) => Brush("#FFFFFF", opacity);
    public static readonly SolidColorBrush Clear = new(Colors.Transparent);
}

/// Theme, as a view names it. Inside an Avalonia control "Theme" is the control's own style theme, so View hides that
/// with this, which forwards to the app's Theme: a screen's code then reads as on Windows.
public readonly struct ThemeNames
{
    public double Scale => Theme.Scale;
    public Look Look { get => Theme.Look; set => Theme.Look = value; }
    public SolidColorBrush Bg => Theme.Bg;
    public SolidColorBrush Side => Theme.Side;
    public SolidColorBrush Raised => Theme.Raised;
    public SolidColorBrush Pop => Theme.Pop;
    public SolidColorBrush Hover => Theme.Hover;
    public SolidColorBrush Line => Theme.Line;
    public SolidColorBrush Text => Theme.Text;
    public SolidColorBrush Dim => Theme.Dim;
    public SolidColorBrush Faint => Theme.Faint;
    public SolidColorBrush Accent => Theme.Accent;
    public SolidColorBrush AccentDeep => Theme.AccentDeep;
    public SolidColorBrush Tan => Theme.Tan;
    public SolidColorBrush Green => Theme.Green;
    public SolidColorBrush Amber => Theme.Amber;
    public SolidColorBrush Water => Theme.Water;
    public SolidColorBrush Violet => Theme.Violet;
    public SolidColorBrush Rose => Theme.Rose;
    public SolidColorBrush Clay => Theme.Clay;
    public SolidColorBrush Sky => Theme.Sky;
    public SolidColorBrush Primary => Theme.Primary;
    public LinearGradientBrush Surface(bool hover) => Theme.Surface(hover);
    public void SetScale(string id) => Theme.SetScale(id);
    public Color Named(string name) => Theme.Named(name);
    public Color ColourIn(Look other, string name) => Theme.ColourIn(other, name);
    public SolidColorBrush Brush(string name, double opacity = 1) => Theme.Brush(name, opacity);
    public SolidColorBrush Ink(double opacity = 1) => Theme.Ink(opacity);
    public SolidColorBrush Black(double opacity = 1) => Theme.Black(opacity);
    public SolidColorBrush White(double opacity = 1) => Theme.White(opacity);
    public SolidColorBrush Clear => Theme.Clear;
    public event Action? ScaleChanged { add => Theme.ScaleChanged += value; remove => Theme.ScaleChanged -= value; }
}
