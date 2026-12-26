using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using TextBox = System.Windows.Controls.TextBox;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using System.Windows;
using Poe2Pricer.App;
using Poe2Pricer.Core.Market;
using Poe2Pricer.Core;
using Poe2Pricer.Ui.ViewModels;
using Poe2Pricer.Ui.Views;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;

// Exercises the real WPF label layer without launching the overlay or capturing the game.
internal static class LabelLayerTests
{
    [STAThread]
    public static int Main()
    {
        int failures = 0;
        void Check(string name, bool pass)
        {
            Console.WriteLine($"{(pass ? "PASS" : "FAIL")} {name}");
            if (!pass)
                failures++;
        }

        var price = new Label(new Box(0, 0, 70, 70), "2.5 div", null, "div", Tier.Divine, true);
        foreach (var unit in new[] { "ex", "chaos" })
        {
            var normal = Render(price with { Unit = unit, Text = $"2.5 {unit}" });
            Check($"§1 {unit} uses a larger unframed icon", normal.Icon is { Width: 28, Height: 28 } && normal.Red == 0);
        }

        foreach (int side in new[] { 54, 64, 70 })
        {
            var cell = Render(price with { Bounds = new Box(0, 0, side, side) });
            Check($"§2 Divine fills one quarter of a {side}px slot", cell.Icon.Size == new Size(side / 2, side / 2));
            Check($"§2 A red border surrounds Divine at {side}px", cell.Framed());
            Check($"§3 The icon clears the stack and price at {side}px",
                cell.Icon.Left >= side / 2 - 3 && cell.Icon.Right <= side && cell.Icon.Top >= 0
                && cell.Icon.Top <= 3 && cell.PriceTop > cell.Icon.Bottom && cell.PriceTop < side);
        }

        var large = Render(price with { Bounds = new Box(0, 0, 140, 140) });
        Check("§3 A 2x2 item keeps a single-cell icon", large.Icon is { Width: 35, Height: 35 });
        var scaled = Render(price, 2);
        Check("§3 The overlay scales the icon and border together", scaled.Icon.Width == 70 && scaled.Framed(2));

        var row = price with { Bounds = new Box(0, 0, 110, 34), Row = true, AlignRight = true, Arrow = "▲" };
        var div = Render(row);
        Check("§4 A Divine row has a framed icon beside its arrow", div.Icon is { Width: 28, Height: 28, Left: > 16 } && div.Framed());
        var ex = Render(row with { Text = "1 ex", Unit = "ex", AlignRight = false, Arrow = null });
        Check("§4 A normal row keeps its left alignment", ex.Icon is { Width: 24, Left: 6 } && ex.Red == 0);
        var longPrice = Render(row with { Text = "~121.02 div", AlignRight = false });
        Check("§4 A long price and arrow fit the row", longPrice.Pixels[(17 * 160 + 110) * 4 + 3] == 0);
        Check("§5 A missing image has no frame", Render(price, images: false).Red == 0);
        Check("§5 A question mark has no orb", Render(price with { Text = null, Mark = "?" }).Icon.IsEmpty);
        Check("§5 The best price stays green", Render(price).Green > 0);
        var rune = Render(price with { Bounds = new Box(0, 0, 50, 40), Text = null, Frame = "neutral" });
        Check("§5 A rune marker stays 20 pixels wide", rune.Width == 20);

        var original = JsonSerializer.Deserialize<Settings>(
            """{"currencyIconSize":100,"divineIconSize":100,"divineIconBorder":false,"liveTradePrice":false}""", JsonFiles.Options)!;
        var standard = Render(price, options: original);
        Check("§6 Explicit 100% Divine icon is 20 px and unframed", standard.Icon == new Rect(46, 4, 20, 20) && standard.Red == 0);
        Check("F1 §5 Saved opt-outs and the original currency size survive upgrades", !original.LiveTradePrice
            && Render(price with { Unit = "ex" }, options: original).Icon.Width == 20);
        var invalid = JsonSerializer.Deserialize<Settings>("""{"divineIconSize":999,"currencyIconSize":-5}""", JsonFiles.Options)!;
        Check("§6 Invalid sizes use the original size", Render(price, options: invalid).Icon.Width == 20
            && Render(price with { Unit = "ex" }, options: invalid).Icon.Width == 20);

        var book = new PriceBook("Test");
        book.UseCurrencyRate(JsonNode.Parse("""{"core":{"primary":"divine","rates":{"exalted":100,"chaos":10}}}""")!);
        book.AddUniques(JsonNode.Parse("""
            {"core":{"primary":"divine","rates":{"exalted":89}},"lines":[
              {"name":"Below","baseType":"Boots","primaryValue":0.19999},
              {"name":"Exact","baseType":"Belt","primaryValue":0.2},
              {"name":"Above","baseType":"Ring","primaryValue":0.20001},
              {"name":"Valuable","baseType":"Gloves","primaryValue":1.17}
            ]}
            """)!, "UniqueArmours");
        var tile = new Box(7, 9, 70, 70);
        var gloves = new Box(7, 9, 140, 140);
        var small = new ItemMatch(0, 0, 1, 1, tile, "Above", "Above", .96, false, []);
        var big = new ItemMatch(1, 0, 2, 2, gloves, "Valuable", "Valuable", .94, false, []);
        Label Reward(string name, string unit = "ex", decimal floor = 0) =>
            Labels.For([small with { Name = name }], book, floor, unit).Single();
        bool Highlight(Label label, Settings? settings = null) => Render(label, options: settings).Edge(tile);
        var rewards = Labels.For([small, big], book, 0);
        Check("R7 §2 A lower price rounded to 20 ex stays plain", !Highlight(Reward("Below")));
        Check("R7 §2 Exactly 20 ex stays plain", !Highlight(Reward("Exact")));
        Check("R7 §2 Every reward over 20 ex qualifies before rounding", rewards[0] is { MostValuable: false, Text: "20 ex" } && Highlight(rewards[0]));
        Check("R7 §2 Chaos display uses the league's Exalted rate", Reward("Above", "chaos").Unit == "chaos" && Highlight(Reward("Above", "chaos")));
        Check("R7 §2 Hiding the price keeps the independent defer hint", Reward("Above", floor: 1).Mark == "<" && Highlight(Reward("Above", floor: 1)));
        var stackBook = new PriceBook("Stack");
        stackBook.AddExchange(JsonNode.Parse("""
            {"core":{"primary":"divine","rates":{"exalted":100,"chaos":10}},
             "items":[{"id":"chaos","name":"Chaos Orb"},{"id":"perfect","name":"Perfect Chaos Orb"}],
             "lines":[{"id":"chaos","primaryValue":0.10001},{"id":"perfect","primaryValue":2}]}
            """)!, "Currency");
        var orbs = new ItemMatch(1, 0, 1, 1, tile, "Perfect_Chaos_Orb", "Perfect Chaos Orb", .82, true,
            [new("Perfect_Chaos_Orb", "Perfect Chaos Orb", .82), new("Chaos_Orb", "Chaos Orb", .82)],
            ["Greater_Chaos_Orb", "Perfect_Chaos_Orb", "Chaos_Orb"], Count: 4);
        var stack = Labels.For([orbs], stackBook, 0).Single();
        var limit = new Settings { HighlightDefer = true, DeferAboveExalted = 40m };
        Check("R22 §4 A stack worth 40.004 ex shows 40 ex and beats 40 regardless of candidate order",
            stack is { Text: "40 ex", Mark: "!", RitualExalted: 40.004m } && Highlight(stack with { Defer = DeferState.Deferred }, limit));
        Check("R22 §4 A new stack follows the threshold and switch",
            Render(stack with { Defer = DeferState.New }, options: limit).RedAt(29, 10)
            && !Highlight(stack, limit with { DeferAboveExalted = 40.004m })
            && !Highlight(stack, limit with { HighlightDefer = false }));
        Check("R22 §3 An unquoted grade cannot retain the provisional stack value",
            Labels.For([orbs with { Uncertain = false, Name = "Greater Chaos Orb", CatalogId = "Greater_Chaos_Orb", ResolvedBy = "tooltip" }], stackBook, 0)
                is [{ Text: null, RitualExalted: null, Mark: "?" }]);
        var outlined = Render(rewards[1]);
        Check("R7 §3 One green outline surrounds the whole 2x2 item", outlined.Edge(gloves) && !outlined.GreenAt(77, 42) && !outlined.GreenAt(31, 79));
        Check("R7 §3 The Divine orb retains its red outline inside the green one", outlined.Edge(gloves) && outlined.Framed());
        Check("R7 §3 The outline scales with the overlay", Render(rewards[0], 2).Edge(tile, 2));
        Check("R7 §4 Missing market prices have no hint", !Highlight(Reward("Unknown")));
        var grey = Labels.For([small with { Uncertain = true, Group = ["Above", "Exact"] }], book, 0).Single();
        Check("R7 §4 Unresolved omens have no hint", !Highlight(grey));
        foreach (var side in new[] { 54, 70 })
        {
            var box = new Box(7, 9, side, side);
            var priced = price with { Bounds = box, Text = "2.89 div", RitualExalted = 863.82m };
            var plain = Render(priced);
            var marked = Render(priced with { Mark = "!" });
            var changes = Enumerable.Range(0, 160 * 160).Where(i =>
                !plain.Pixels.AsSpan(4 * i, 4).SequenceEqual(marked.Pixels.AsSpan(4 * i, 4))).ToArray();
            Check($"R10 §9 A red warning sits on the left at {side}px without moving the price or icon", marked.Red > plain.Red && changes.Length > 0
                && changes.All(i => i % 160 >= box.X + 3 && i % 160 < box.X + side / 2 && i / 160 >= box.Y + side / 4 && i / 160 < box.Bottom - side * .4));
        }
        var sword = price with { Bounds = new Box(4, 4, 100, 150), Text = "1 ex", Unit = "ex" };
        var clear = Render(sword);
        var estimate = Render(sword with { Mark = "!" });
        var badge = Enumerable.Range(0, 160 * 160).Where(i =>
            !clear.Pixels.AsSpan(4 * i, 4).SequenceEqual(estimate.Pixels.AsSpan(4 * i, 4))).ToArray();
        Check("R20 §20 The sword has one small red warning at the left without moving price or orb",
            estimate.Red > clear.Red && badge.Length > 0 && badge.All(i => i % 160 is >= 7 and < 26 && i / 160 is >= 16 and < 45));
        var stash = Labels.ForStash([new StashSlot(0, "Valuable", tile, true, .81)], book, 0).Single();
        Check("R7 §4 Stash items have no hint", !Highlight(stash));
        var fresh = rewards[1] with { Defer = DeferState.New };
        var solid = Render(fresh);
        Check("R21 §5 Solid red encloses all four sides of a new 2x2 item",
            Enumerable.Range(12, 129).All(i => solid.RedAt(i, 10) && solid.RedAt(i, 147) && solid.RedAt(8, i) && solid.RedAt(145, i))
            && !solid.RedAt(77, 42) && !solid.RedAt(31, 79) && !solid.RedAt(6, 60) && !solid.RedAt(147, 60));
        var dashed = Render(fresh with { Defer = DeferState.Expiring });
        Check("R21 §7 Red dashes alternate with gaps around a deferred item at risk",
            Enumerable.Range(12, 125).Count(i => dashed.RedAt(i, 10) && !dashed.RedAt(i + 1, 10)) >= 5 && !dashed.GreenAt(77, 10));
        foreach (var state in Enum.GetValues<DeferState>())
        {
            var item = rewards[0] with { Defer = state };
            var custom = new Settings { HighlightDefer = true, DeferAboveExalted = 19.995m };
            bool Stroke(Settings options)
            {
                var sample = Render(item, options: options);
                return Enumerable.Range(10, 60).Any(x => state == DeferState.Deferred ? sample.GreenAt(x, 10) : sample.RedAt(x, 10));
            }
            Check($"R21 §8 {state} follows the configured fractional threshold and switch", Stroke(custom)
                && !Stroke(custom with { DeferAboveExalted = item.RitualExalted!.Value })
                && !Stroke(custom with { DeferAboveExalted = 29.75m }) && !Stroke(custom with { HighlightDefer = false }));
        }
        Check("R21 §8 All three hints explain the dashed warning", new[] { ("ru", "пунктир"), ("en", "dashed"), ("de", "gestrichelt") }
            .All(t => Texts.In(t.Item1, "TipDefer").Contains(t.Item2, StringComparison.OrdinalIgnoreCase)));
        foreach (var key in new[] { "HighlightDefer", "TipDefer", "InvalidDefer" })
            Check($"R7 §1 {key} has three translations", Texts.Has(key) && Texts.Languages.Select(l => Texts.In(l, key)).Distinct().Count() == 3);
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(folder.FullName, "settings.json");
            var initial = Settings.Load(file, out _);
            Check("F1 §5 A new profile enables live prices and retains the startup notice",
                initial is { LiveTradePrice: true, TradeInPerson: false, NoticeShown: false, ExtendedDiagnostics: false, StartWithWindows: false });
            Check("F1 §5 Default Divine covers a quarter of the cell with a red border",
                Render(price, options: initial) is { Icon.Width: 35, Icon.Height: 35 } initialIcon && initialIcon.Framed());
            Check("F1 §5 Default Exalted icon is 140 percent", Render(price with { Unit = "ex" }, options: initial).Icon.Width == 28);
            var classic = new MainWindow(new MainViewModel(original, ["Standard"], RumourBook.LoadCached(folder.FullName), store: s => s.Save(file)), "");
            WindowPicture.Of(classic, 0);
            Check("§6 Explicit original settings open unchanged", classic.FindName("currencySize") is ComboBox { SelectedItem: 100 }
                && classic.FindName("divineSize") is ComboBox { SelectedItem: 100 }
                && classic.FindName("divineBorder") is CheckBox { IsChecked: false });
            var model = new MainViewModel(initial, ["Standard"], RumourBook.LoadCached(folder.FullName), store: s => s.Save(file));
            var window = new MainWindow(model, "");
            WindowPicture.Of(window, 0);
            Check("F3 §1 Window and tray identify the portable release", window.Title == "Exile Lens"
                && AppInfo.NameAndVersion == $"Exile Lens v{AppInfo.Version}" && AppInfo.UserAgent.StartsWith("ExileLens/"));
            Check("F3 §1 Updates cross the previous Ritual version", UpdateCheck.Newer("1.6.1-ritual.22", "v" + AppInfo.Version));
            Check("F3 §2 The title uses a distinct turquoise lens colour",
                Poe2Pricer.Ui.Theme.Current.Accent.G > Poe2Pricer.Ui.Theme.Current.Accent.R);
            var currency = window.FindName("currencySize") as ComboBox;
            var divine = window.FindName("divineSize") as ComboBox;
            var border = window.FindName("divineBorder") as CheckBox;
            Check("§8 Both lists offer all sizes", currency?.Items.Cast<int>().SequenceEqual([100, 120, 140, 160, 175]) == true
                && divine?.Items.Cast<int>().SequenceEqual([100, 120, 140, 160, 175]) == true);
            Check("F1 §5 Settings show the fork defaults", currency?.SelectedItem is 140 && divine?.SelectedItem is 175 && border?.IsChecked == true);
            currency?.SetCurrentValue(ComboBox.SelectedItemProperty, 160);
            divine?.SetCurrentValue(ComboBox.SelectedItemProperty, 120);
            border?.SetCurrentValue(CheckBox.IsCheckedProperty, true);
            Check("§7 The settings window saves", model.Settings.Save() && File.Exists(file));
            var saved = Settings.Load(file, out _);
            var again = new MainViewModel(saved, ["Standard"], RumourBook.LoadCached(folder.FullName), store: s => s.Save(file));
            var reopened = new MainWindow(again, "");
            WindowPicture.Of(reopened, 0);
            Check("§7 Reopening restores all three controls", reopened.FindName("currencySize") is ComboBox { SelectedItem: 160 }
                && reopened.FindName("divineSize") is ComboBox { SelectedItem: 120 }
                && reopened.FindName("divineBorder") is CheckBox { IsChecked: true });
            var smaller = Render(price, options: saved);
            Check("§7 Saved settings resize Divine independently", smaller.Icon.Width == 24 && smaller.Framed());
            var bigger = Render(price with { Unit = "chaos" }, options: saved);
            Check("§7 The other currency keeps its own size and no border", bigger.Icon.Width == 32 && bigger.Red == 0);
            border?.SetCurrentValue(CheckBox.IsCheckedProperty, false);
            model.Settings.Save();
            var plain = Render(price, options: Settings.Load(file, out _));
            Check("§7 Turning the border off preserves the size", plain.Icon.Width == 24 && plain.Red == 0);

            var toggle = window.FindName("highlightDefer") as CheckBox;
            var threshold = window.FindName("deferAbove") as TextBox;
            Check("R7 §1 Existing settings default to enabled at 20 ex", toggle?.IsChecked == true && threshold?.Text == "20");
            threshold?.SetCurrentValue(TextBox.TextProperty, "20,5");
            Check("R7 §1 A decimal comma changes the effective threshold", model.Settings.Save() && !Highlight(rewards[0], Settings.Load(file, out _))
                && Render(rewards[1], options: Settings.Load(file, out _)).Edge(gloves));
            threshold?.SetCurrentValue(TextBox.TextProperty, "17.25");
            toggle?.SetCurrentValue(CheckBox.IsCheckedProperty, false);
            model.Settings.Save();
            var off = Settings.Load(file, out _);
            Check("R7 §2 Disabling the hint removes it even from Divine", !Render(rewards[1], options: off).Edge(gloves));
            var restored = new MainViewModel(off, ["Standard"], RumourBook.LoadCached(folder.FullName), store: s => s.Save(file));
            var controls = new MainWindow(restored, "");
            WindowPicture.Of(controls, 0);
            Check("R7 §1 Reopening restores the switch and fractional threshold", controls.FindName("highlightDefer") is CheckBox { IsChecked: false }
                && controls.FindName("deferAbove") is TextBox { Text: "17.25" });
            toggle?.SetCurrentValue(CheckBox.IsCheckedProperty, true);
            Check("R7 §1 Re-enabling uses the saved amount", model.Settings.Save() && Highlight(Reward("Exact"), Settings.Load(file, out _)));
            var prior = File.ReadAllText(file);
            foreach (var amount in new[] { "-1", "abc", "" })
            {
                threshold?.SetCurrentValue(TextBox.TextProperty, amount);
                Check($"R7 §1 Invalid threshold '{amount}' cannot overwrite settings", !model.Settings.Save() && File.ReadAllText(file) == prior);
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
        foreach (var key in new[] { "CurrencyIconSize", "DivineIconSize", "DivineIconBorder" })
            Check($"§8 {key} has three translations", Texts.Has(key) && Texts.Languages.Select(l => Texts.In(l, key)).Distinct().Count() == 3);
        return failures;
    }

    private static Sample Render(Label label, int scale = 1, bool images = true, Settings? options = null)
    {
        var orb = images ? BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 255, 255, 0, 255 }, 4) : null;
        options ??= new Settings { CurrencyIconSize = 140, DivineIconSize = 175, DivineIconBorder = true };
        var layer = new LabelLayer { Options = options, Divine = orb, Exalted = orb, Chaos = orb, Labels = [label], PixelScale = scale };
        var size = new Size(160, 160);
        layer.Measure(size);
        layer.Arrange(new Rect(size));
        var bitmap = new RenderTargetBitmap(160, 160, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(layer);
        var pixels = new byte[160 * 160 * 4];
        bitmap.CopyPixels(pixels, 160 * 4, 0);
        var icon = Rect.Empty;
        int red = 0, green = 0, width = 0, top = 160;
        for (int y = 0; y < 160; y++)
        for (int x = 0; x < 160; x++)
        {
            int offset = (y * 160 + x) * 4;
            byte b = pixels[offset], g = pixels[offset + 1], r = pixels[offset + 2];
            if (pixels[offset + 3] > 0 && y == 40)
                width++;
            if (g > 175 && r < 140 && b < 160)
            {
                green++;
                top = Math.Min(top, y);
            }
            bool border = r > 190 && g < 95 && b < 95;
            if (border)
                red++;
            if (border || (g > 160 && b > 160 && r < 90))
                icon.Union(new Rect(x, y, 1, 1));
        }
        return new(icon, red, green, width, top, pixels);
    }

    // Pixel measurements of one rendered label. Sample each side away from the rounded corners.
    private sealed record Sample(Rect Icon, int Red, int Green, int Width, int PriceTop, byte[] Pixels)
    {
        public bool RedAt(int x, int y)
        {
            int i = (y * 160 + x) * 4;
            return Pixels[i + 2] > 190 && Pixels[i + 1] < 95 && Pixels[i] < 95;
        }

        public bool GreenAt(int x, int y)
        {
            int i = (y * 160 + x) * 4;
            return Pixels[i + 1] > 210 && Pixels[i + 2] < 130 && Pixels[i] < 155;
        }

        public bool Edge(Box box, int scale = 1)
        {
            int left = box.X * scale, top = box.Y * scale, right = box.Right * scale, bottom = box.Bottom * scale;
            int x = (left + right) / 2, y = (top + bottom) / 2;
            return !GreenAt(left - 1, y) && !GreenAt(right, y) && !GreenAt(x, top - 1) && !GreenAt(x, bottom)
                && Enumerable.Range(0, 3 * scale).All(i => GreenAt(left + i, y) && GreenAt(right - i - 1, y)
                    && GreenAt(x, top + i) && GreenAt(x, bottom - i - 1));
        }

        public bool Framed(int scale = 1)
        {
            if (Icon.IsEmpty)
                return false;
            int x = (int)Icon.Left, y = (int)Icon.Top, side = (int)Icon.Width;
            bool IsRed(int dx, int dy)
            {
                int i = ((y + dy) * 160 + x + dx) * 4;
                return Pixels[i + 2] > 190 && Pixels[i + 1] < 95 && Pixels[i] < 95;
            }
            return Enumerable.Range(0, 2 * scale).All(i => IsRed(i, side / 2) && IsRed(side - i - 1, side / 2)
                && IsRed(side / 2, i) && IsRed(side / 2, side - i - 1));
        }
    }
}
