using System.Windows.Media;

namespace Poe2Pricer.Ui;

// Colours of the program window. The only source of the colour values: Palette lays them into
// the resources as brushes, Themes/Theme.xaml names them from there.
// Colour has a meaning, it is no decoration: turquoise (Accent) for what is
// active, the main action, the focus and links, and for a hint that is no fault (the text-size
// line above the foot, issue #1); red (Warning) for a warning or an error; green
// (Ok) for "loaded" and "saved" in the status line; everything else in the neutral colours.
public sealed record Theme(
    Color Back,
    Color Panel,
    Color Field,
    Color TabIdle,
    Color Hover,
    Color Line,
    Color LineLight,
    Color Text,
    Color Muted,
    Color Accent,
    Color AccentHover,
    Color AccentDark,
    Color OnAccent,
    Color Gold,
    Color Chip,
    Color Warning,
    Color Ok
)
{
    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    // Ink and teal keep focus distinct from gold branding and semantic price colours.
    public static Theme Current { get; } = new(
        Back: C("#090F19"), Panel: C("#121F2C"), Field: C("#09151F"), TabIdle: C("#101A27"), Hover: C("#1C3640"),
        Line: C("#273C4C"), LineLight: C("#426069"), Text: C("#F3F4EC"), Muted: C("#A5BBC4"),
        Accent: C("#62E6CE"), AccentHover: C("#ADFFEC"), AccentDark: C("#218F8C"), OnAccent: C("#061D26"),
        Gold: C("#F4C37C"), Chip: C("#09151F"), Warning: C("#FF8782"), Ok: C("#66DE98"));

    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
