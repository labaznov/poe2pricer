using OpenCvSharp;
using Poe2Pricer.Core;
using Poe2Pricer.Core.Market;
using System.Text.Json.Nodes;

// F1 §1–2. Public smoke tests use only shipped artwork. The longer replay
// suite below takes locally supplied captures and a price cache.
if (args.Length == 0)
{
    var engine = new Recognizer("data/catalog");
    var layout = new FavoursGrid(UiMode.KeyboardMouse, new Box(0, 0, 842, 702), Tuning.Favours.Cell, 1);
    using var board = new Mat(702, 842, MatType.CV_8UC3, Scalar.Black);
    void Draw(string id, int column, bool mirror = false, bool inset = false)
    {
        var item = engine.Catalog.Items.Single(i => i.Id == id);
        using var icon = Cv2.ImRead(Path.Combine("data/catalog", item.Image), ImreadModes.Color);
        if (mirror)
            Cv2.Flip(icon, icon, FlipMode.Y);
        using var cell = new Mat(board, FavoursLocator.CellBox(layout, column, 0, 1, 1).Rect());
        var size = inset ? 66 : 70;
        using var art = new Mat(cell, new Rect(0, 0, size, size));
        Cv2.Resize(icon, art, art.Size(), 0, 0, InterpolationFlags.Area);
    }
    Draw("Kalandras_Touch", 0);
    Draw("Kalandras_Touch", 2, mirror: true);
    Draw("Idol_of_the_Sycophant", 4, inset: true);
    var matches = engine.Recognize(board, layout).Items;
    if (matches.Length != 3 || matches.Any(i => i.Uncertain || i.CatalogId != (i.Column == 4 ? "Idol_of_the_Sycophant" : "Kalandras_Touch")))
        throw new InvalidDataException("F1 §2 unexpected recognition of the mirror rings or the deferred idol");
    Console.WriteLine("PASS F1 §2 Both mirror ring orientations and the inset idol");
    if (!UpdateCheck.Repository.Equals("labaznov/poe2pricer") || !AppInfo.Repository.Equals(UpdateCheck.RepositoryPage))
        throw new InvalidDataException("F1 §1 the portable build must identify its own fork");
    Console.WriteLine("PASS F1 §1 The fork owns its update links");
    return 0;
}

using var capture = Cv2.ImRead(args[0]);
using var frame = new Mat();
double scale = Tuning.Favours.Cell / 74.2;
Cv2.Resize(capture, frame, new Size(), scale, scale, InterpolationFlags.Area);
var grid = new FavoursGrid(UiMode.KeyboardMouse, new Box(70, 199, 842, 702), Tuning.Favours.Cell, 1);
using var pipeline = new Pipeline("data/catalog", "data/ui");
var result = pipeline.Scan(frame, grid);
var failures = 0;
void Check(string name, bool pass)
{
    Console.WriteLine($"{(pass ? "PASS" : "FAIL")} {name}");
    if (!pass) failures++;
}
ItemMatch[] Spear(Recognition scan) => scan.Items.Where(i => i.Column == 0 && i.Row < 9 && i.Row + i.Rows > 5).ToArray();
Check("§1 Socketed spear is a single confident match", Spear(result) is [{ Row: 5, Rows: 4, Columns: 1, CatalogId: "Tangletongue", Uncertain: false }]);
foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
{
    var shifted = grid with { Bounds = grid.Bounds with { X = grid.Bounds.X + dx, Y = grid.Bounds.Y + dy } };
    var items = Spear(pipeline.Scan(frame, shifted));
    Check($"§1 Socketed spear at offset {dx},{dy}", items is [{ Row: 5, Rows: 4, Columns: 1, CatalogId: "Tangletongue", Uncertain: false }]);
}
Check("§2 Adjacent uniques retain their shape", result.Items.Count(i => !i.Uncertain && i.Columns == 2 && i.Row is 2 or 4 or 5 or 9) == 4);

// Keep only the outer corners. Even a perfect one-cell picture between them is not a gem.
using var obscured = frame.Clone();
var span = FavoursLocator.CellBox(grid, 0, 5, 1, 4);
Cv2.Rectangle(obscured, new Rect(span.X, span.Y + 24, span.Width, span.Height - 48), new Scalar(28, 1, 1), -1);
void Place(Mat target, int column, int row)
{
    var gem = pipeline.Recognizer.Catalog.Items.Single(i => i.Id == "Rigwalds_Ferocity");
    using var art = Cv2.ImRead(Path.Combine("data/catalog", gem.Image), ImreadModes.Color);
    using var cell = new Mat(target, FavoursLocator.CellBox(grid, column, row, 1, 1).Rect());
    Cv2.Resize(art, cell, cell.Size(), 0, 0, InterpolationFlags.Area);
}
Place(obscured, 0, 7);
Place(obscured, 4, 7);
var masked = pipeline.Scan(obscured, grid);
Check("§2 Unknown weapon cannot price its socket", Spear(masked) is [{ Rows: 4, Uncertain: true }]);
Check("§2 A separate real gem still gets a price", masked.Items.Any(i => i is { Column: 4, Row: 7, CatalogId: "Rigwalds_Ferocity", Uncertain: false }));
using var gap = obscured.Clone();
Cv2.Rectangle(gap, FavoursLocator.CellBox(grid, 0, 6, 1, 1).Rect(), Scalar.Black, -1);
Check("§2 A gap separates a gem from unrelated corners", Spear(pipeline.Scan(gap, grid)).Any(i => i is { Row: 7, CatalogId: "Rigwalds_Ferocity", Uncertain: false }));

if (args.Length > 1)
{
    JsonNode Read(string name) => JsonNode.Parse(JsonNode.Parse(File.ReadAllText(Path.Combine(args[1], name + ".json")))!["Body"]!.GetValue<string>())!;
    var prices = new PriceBook(Path.GetFileName(args[1]));
    prices.UseCurrencyRate(Read("Currency"));
    prices.AddUniques(Read("UniqueWeapons"), "UniqueWeapons");
    prices.AddExchange(Read("LineageSupportGems"), "LineageSupportGems");
    var labels = Labels.For(Spear(result), prices, 0, "ex");
    foreach (var label in labels)
        Console.WriteLine($"R6–9 {label.Text}");
    Check("§1 Only the plain spear price is shown", labels is [{ Text: { } amount }] && amount == prices.Find("Tangletongue")?.TextIn("ex"));
    Check("§2 A covered weapon produces no price label", Labels.For(Spear(masked), prices, 0, "ex").Length == 0);
    if (args.Length > 2)
    {
        prices.AddExchange(Read("Ritual"), "Ritual");
        prices.AddUniques(Read("UniqueArmours"), "UniqueArmours");
        prices.AddUniques(Read("UniqueAccessories"), "UniqueAccessories");
        using var screen = Cv2.ImRead(args[2]);
        using var panel = GameView.Of(screen.Width, screen.Height).Read(screen);
        var board = pipeline.Locator.Locate(panel)!;
        var scan = pipeline.Scan(panel, board);
        var drawn = Labels.For(scan.Items, prices, 0, "ex");
        var value = prices.Find("Omen of Resurgence")!.TextIn("ex");
        foreach (var row in new[] { 8, 9 })
        {
            var box = FavoursLocator.CellBox(board, 10 - row, row, 1, 1);
            Check($"§2 Omen at R{row + 1} has its own price", drawn.Any(l => l.Bounds == box && l.Text == value));
        }
        Check("§3 All five greyed omens can be identified on hover", drawn.Count(l => l.Bounds.X == board.Bounds.X && l.Bounds.Y < board.Bounds.Y + board.CellSize * 5 && l.Mark == "!") == 5);
        var gloves = FavoursLocator.CellBox(board, 0, 7, 2, 2);
        Check("§4 Gold gauntlets have a single price", drawn.Where(l => l.Bounds.Intersects(gloves)).ToArray() is [{ Text: { } cost }] && cost == prices.Find("Caged Mammoth")?.TextIn("ex"));
        Check("§4 Gold gauntlets occupy a single slot", scan.Items.Where(i => i.Bounds.Intersects(gloves)).ToArray() is [{ CatalogId: "Caged_Mammoth", Columns: 2, Rows: 2 }]);
        Check("§4 No prices on empty columns", drawn.All(l => l.Bounds.X < board.Bounds.X + 4 * board.CellSize));
        var before = GridPicture.Of(panel, board);
        var memory = CellMemory.Empty(board).With(before, Enumerable.Range(0, 120), c => Recognizer.CellOccupied(panel, board, c % 12, c / 12));
        using var covered = panel.Clone();
        var tile = FavoursLocator.CellBox(board, 0, 2, 2, 5);
        using (var shade = new Mat(covered, tile.Rect()))
            shade.ConvertTo(shade, -1, 0.16, 2);
        var dark = GridPicture.Of(covered, board);
        var looks = memory.Look(dark);
        var hidden = new[] { 24, 36, 48, 60, 61, 72, 73 };
        Check("§3 A tooltip cannot purchase rewards", hidden.All(c => looks[c] is { Covered: true } && !memory.LooksEmpty(dark, c)));
        using var empty = panel.Clone();
        using (var origin = new Mat(panel, FavoursLocator.CellBox(board, 7, 2, 1, 1).Rect()))
        using (var cell = new Mat(empty, FavoursLocator.CellBox(board, 0, 2, 1, 1).Rect()))
            Cv2.Resize(origin, cell, cell.Size());
        Check("§3 A bought omen leaves an empty cell", memory.LooksEmpty(GridPicture.Of(empty, board), 24));
        var context = new LookContext(RumourBook.LoadCached("tests/Ritual"), new Settings(), _ => { });
        var screenBounds = new Box(0, 0, screen.Width, screen.Height);
        using var clean = new GameCapture.Frame(panel.Clone(), screenBounds);
        using var tooltip = new GameCapture.Frame(covered.Clone(), screenBounds);
        var open = (await new FavoursGameWindow(pipeline).LookAsync(clean, context))!;
        var book = Task.FromResult(prices);
        var first = await open.LabelAsync(clean, book, context);
        Console.WriteLine(string.Join(", ", first.Labels.Select(l => l.Text ?? l.Mark)));
        Check("§4 Every reward in the diagnostic has one label", first.Labels.Length == 13);
        var hover = (await first.Next.FollowAsync(tooltip, context))!;
        var hiddenLabels = await hover.LabelAsync(tooltip, book, context);
        var returned = (await hiddenLabels.Next.FollowAsync(clean, context))!;
        var restored = await returned.LabelAsync(clean, book, context);
        Console.WriteLine($"Favours {first.Labels.Length} -> {hiddenLabels.Labels.Length} -> {restored.Labels.Length}");
        Check("§3 Hovering restores all original labels", restored.Labels.OrderBy(l => l.Bounds.Y).ThenBy(l => l.Bounds.X).SequenceEqual(first.Labels.OrderBy(l => l.Bounds.Y).ThenBy(l => l.Bounds.X)));
        Check("§3 A real purchase removes the label", await Purchase());
        async Task<bool> Purchase()
        {
            using var bought = new GameCapture.Frame(empty.Clone(), screenBounds);
            var after = (await first.Next.FollowAsync(bought, context))!;
            var labelled = await after.LabelAsync(bought, book, context);
            return labelled.Labels.Length == first.Labels.Length - 1 && labelled.Labels.All(l => l.Bounds != FavoursLocator.CellBox(board, 0, 2, 1, 1));
        }
        using var variants = panel.Clone();
        int index = 0;
        var family = pipeline.Recognizer.Catalog.Items.Where(i => i.Art.Contains("/VoodooOmens2")).ToArray();
        foreach (var variant in family)
        {
            using var art = Cv2.ImRead(Path.Combine("data/catalog", variant.Image), ImreadModes.Color);
            using var dest = new Mat(variants, FavoursLocator.CellBox(board, 6, index++, 1, 1).Rect());
            Cv2.Resize(art, dest, dest.Size());
        }
        var siblings = pipeline.Scan(variants, board);
        Check("§2 Different sparks cannot inherit a neighbour's price", siblings.Items.Where(i => i.Column == 6 && !i.Uncertain).Select(i => i.CatalogId).SequenceEqual(family.Select(i => i.Id)));
        if (args.Length >= 8)
        {
            GameCapture.Frame Capture(string path)
            {
                using var image = Cv2.ImRead(path);
                return new GameCapture.Frame(GameView.Of(image.Width, image.Height).Read(image), new Box(0, 0, image.Width, image.Height));
            }

            async Task<Picture> Fresh(GameCapture.Frame snapshot, PriceBook? quotes = null)
            {
                var window = await new FavoursGameWindow(pipeline).LookAsync(snapshot, context);
                return await window!.LabelAsync(snapshot, quotes is null ? book : Task.FromResult(quotes), context);
            }

            async Task<Picture> Follow(Picture previous, GameCapture.Frame snapshot)
            {
                var window = await previous.Next.FollowAsync(snapshot, context);
                return await window!.LabelAsync(snapshot, book, context);
            }

            bool Same(Picture shown, Picture expected, int count = 14) => expected.Labels.Length == count &&
                shown.Labels.OrderBy(l => l.Bounds.Y).ThenBy(l => l.Bounds.X)
                    .SequenceEqual(expected.Labels.OrderBy(l => l.Bounds.Y).ThenBy(l => l.Bounds.X));

            using var initial = Capture(args[3]);
            using var second = Capture(args[4]);
            using var third = Capture(args[5]);
            using var prior = Capture(args[6]);
            using var manual = Capture(args[7]);
            var current = await Fresh(initial);
            var next = await Fresh(second);
            var reopened = await Fresh(manual);
            Check("§5 The first glance clears stale prices before reading", current.Next.Glance(second.Image, prices, context) is Glance.Reread { ClearNow: true });
            Check("§5 The second glance clears stale prices before reading", next.Next.Glance(third.Image, prices, context) is Glance.Reread { ClearNow: true });
            Check("§5 A stable count does not clear prices", reopened.Next.Glance(prior.Image, prices, context) is not Glance.Reread { ClearNow: true });
            var one = await Follow(current, second);
            var two = await Follow(next, third);
            var automatic = await Follow(next, prior);
            var same = await Follow(automatic, manual);
            Console.WriteLine($"Favours {current.Labels.Length} -> {one.Labels.Length}, {next.Labels.Length} -> {two.Labels.Length}, before/after {automatic.Labels.Length}/{reopened.Labels.Length}");
            Check("§5 First reroll replaces every old price", Same(one, next));
            Check("§5 Second reroll restores all prices immediately", Same(two, reopened));
            Check("§5 Following matches a manual refresh", Same(automatic, reopened));
            Check("§5 Unchanged rewards keep their labels", Same(same, reopened));
            var area = pipeline.Locator.Locate(initial.Image)!;
            var twoLeft = RerollMark.Of(initial.Image, area);
            var oneLeft = RerollMark.Of(second.Image, area);
            var noneLeft = RerollMark.Of(prior.Image, area);
            Check("§5 Two rerolls become one", twoLeft?.OtherNumber(second.Image, area) == true);
            Check("§5 One reroll becomes zero", oneLeft?.OtherNumber(third.Image, area) == true);
            Check("§5 The grey button reads zero on both captures", noneLeft?.OtherNumber(manual.Image, area) == false);
            var rectangle = RerollCount.Button(area).Rect();
            using var faded = initial.Image.Clone();
            using (var button = new Mat(faded, rectangle))
                button.ConvertTo(button, -1, 0.55);
            Check("§5 A dimmed button has no readable number", RerollMark.Of(faded, area) is null);
            Check("§5 Dimming cannot change a readable count", twoLeft?.OtherNumber(faded, area) == false);
            using var blank = prior.Image.Clone();
            using (var button = new Mat(blank, rectangle))
                Cv2.Rectangle(button, new Rect(10, 64, 16, 18), Scalar.All(36), -1);
            Check("§5 The die and arrows alone are not digits", RerollMark.Of(blank, area) is null);

            if (args.Length >= 14)
            {
                var quotes = new PriceBook(Path.GetFileName(args[1]));
                quotes.UseCurrencyRate(Read("Currency"));
                foreach (var category in new[] { "Currency", "Idols", "Ritual", "Abyss", "LineageSupportGems" })
                    quotes.AddExchange(Read(category), category);
                foreach (var category in new[] { "UniqueWeapons", "UniqueArmours", "UniqueAccessories" })
                    quotes.AddUniques(Read(category), category);

                // Recreate a partial first read. A bright tooltip edge leaves a dark cell
                // looking covered even after the rest of the picture has come back.
                using var armour = Capture(args[13]);
                var located = pipeline.Locator.Locate(armour.Image)!;
                // The diagnostic's remembered grid was one pixel left of the new anchor.
                using (var source = new Mat(armour.Image, new Rect(0, located.Bounds.Bottom, armour.Image.Width, armour.Image.Height - located.Bounds.Bottom)))
                using (var copy = source.Clone())
                using (var origin = new Mat(copy, new Rect(1, 0, copy.Width - 1, copy.Height)))
                using (var target = new Mat(source, new Rect(0, 0, copy.Width - 1, copy.Height)))
                    origin.CopyTo(target);
                var armourGrid = pipeline.Locator.Locate(armour.Image)!;
                var chip = FavoursLocator.CellBox(armourGrid, 2, 4, 1, 1);
                using var fragment = new Mat(armour.Image, chip.Rect());
                using var crossbow = Capture(args[12]);
                async Task<Picture> Continue(Picture previous, GameCapture.Frame shot)
                {
                    var window = await previous.Next.FollowAsync(shot, context);
                    return await window!.LabelAsync(shot, Task.FromResult(quotes), context);
                }
                async Task Uncover(GameCapture.Frame shot, int x, int y, int height, string name)
                {
                    var layout = pipeline.Locator.Locate(shot.Image)!;
                    var slot = FavoursLocator.CellBox(layout, x, y, 2, height);
                    var part = FavoursLocator.CellBox(layout, x, y + height - 1, 1, 1);
                    var expected = await Fresh(shot, quotes);
                    using var partial = new GameCapture.Frame(shot.Image.Clone(), shot.ScreenBounds);
                    Cv2.Rectangle(partial.Image, slot.Rect(), Scalar.Black, -1);
                    Cv2.Rectangle(partial.Image, FavoursLocator.CellBox(layout, x, y, 1, 1).Rect(), Scalar.All(215), -1);
                    using (var cell = new Mat(partial.Image, part.Rect()))
                        Cv2.Resize(fragment, cell, cell.Size());
                    var opening = await Fresh(partial, quotes);
                    var recovered = await Continue(opening, shot);
                    var stable = await Continue(recovered, shot);
                    string Tags(Picture picture) => string.Join(", ", picture.Labels.Where(l => l.Bounds.Intersects(slot)).Select(l => $"{l.Bounds.Width}x{l.Bounds.Height} {l.Text}"));
                    Console.WriteLine($"R14 {name} {Tags(opening)} -> {Tags(recovered)} -> {Tags(stable)}, fresh {Tags(expected)}, {expected.Labels.Length} labels");
                    Check($"§14 {name} has exactly its own price on the first clean frame", recovered.Labels.Where(l => l.Bounds.Intersects(slot)).ToArray()
                        is [{ Bounds: var whole, Text: var text, RitualExalted: var raw }] && whole == slot && text == quotes.Find(name)?.TextIn("ex") && raw == quotes.Find(name)?.Exalted);
                    Check($"§14 {name} restores the neighbours, leader and borders", Same(recovered, expected, expected.Labels.Length));
                    Check($"§14 {name} stays correct on the next frame", Same(stable, expected, expected.Labels.Length));
                    using var hinted = new GameCapture.Frame(shot.Image.Clone(), shot.ScreenBounds);
                    using (var hint = Cv2.ImRead("data/ui/hint-alt.png"))
                    using (var destination = new Mat(hinted.Image, new Rect(slot.Right - 48, slot.Y + 12, hint.Width, hint.Height)))
                        hint.CopyTo(destination);
                    var obscuredItem = await Continue(opening, hinted);
                    var shownAgain = await Continue(obscuredItem, shot);
                    Console.WriteLine($"R14 hint on {name} {Tags(obscuredItem)} -> {Tags(shownAgain)}");
                    Check($"§14 The hint on {name} hides the conflicting price", obscuredItem.Labels.All(l => !l.Bounds.Intersects(slot)));
                    Check($"§14 Removing the hint restores {name} without a refresh", Same(shownAgain, expected, expected.Labels.Length));
                    var coveredAgain = await Continue(recovered, partial);
                    var clearAgain = await Continue(coveredAgain, shot);
                    Console.WriteLine($"R14 cover again {name} {Tags(coveredAgain)} -> {Tags(clearAgain)}");
                    Check($"§14 A later partial reading cannot split {name}", coveredAgain.Labels.All(l => !l.Bounds.Intersects(slot) || l.Bounds == slot));
                    Check($"§14 A second uncover keeps the whole {name}", Same(clearAgain, expected, expected.Labels.Length));
                    using var bought = new GameCapture.Frame(shot.Image.Clone(), shot.ScreenBounds);
                    using (var vacant = new Mat(shot.Image, FavoursLocator.CellBox(layout, 8, y, 2, height).Rect()))
                    using (var destination = new Mat(bought.Image, slot.Rect()))
                        Cv2.Resize(vacant, destination, destination.Size());
                    var purchased = await Continue(recovered, bought);
                    Check($"§14 Buying {name} removes its price and keeps the rest", Same(purchased, await Fresh(bought, quotes), expected.Labels.Length - 1));
                }
                await Uncover(armour, 2, 2, 3, "Bristleboar");
                await Uncover(crossbow, 3, 0, 4, "Mist Whisper");
            }

            if (args.Length >= 11)
            {
                using var changed = Capture(args[10]);
                var target = pipeline.Locator.Locate(changed.Image)!;
                var expected = await Fresh(changed);
                var price = prices.Find("Omen of Amelioration")!.TextIn("ex");
                var corner = FavoursLocator.CellBox(target, 0, 0, 1, 1);
                var vacant = FavoursLocator.CellBox(target, 1, 9, 1, 1);
                // Replay a refresh for which the button cannot tell us about the change.
                // The old layout is a different saved roll, never the expected labels.
                async Task<Picture> Replace(GameCapture.Frame from, GameCapture.Frame to, bool coveredButton)
                {
                    using var old = new GameCapture.Frame(to.Image.Clone(), to.ScreenBounds);
                    var previous = pipeline.Locator.Locate(old.Image)!;
                    using var source = new Mat(from.Image, pipeline.Locator.Locate(from.Image)!.Bounds.Rect());
                    using var destination = new Mat(old.Image, previous.Bounds.Rect());
                    Cv2.Resize(source, destination, destination.Size());
                    if (coveredButton)
                        Cv2.Rectangle(old.Image, RerollCount.Button(previous).Rect(), Scalar.Black, -1);
                    var start = await Fresh(old);
                    var mark = RerollMark.Of(old.Image, previous);
                    var result = await Follow(start, to);
                    Console.WriteLine($"R11 button={(mark is null ? "missing" : "visible")}, changed={mark?.OtherNumber(to.Image, previous)}, labels {start.Labels.Length} -> {result.Labels.Length}");
                    return result;
                }

                var updated = await Replace(initial, changed, false);
                Check("§10 A reroll with an unchanged digit prices the whole new board", Same(updated, expected, 10));
                Check("§10 The top three omens have their own quotes", updated.Labels.Any(l => l.Bounds == corner && l.Text == prices.Find("Omen of Dextral Crystallisation")!.TextIn("ex"))
                    && new[] { 1, 2 }.All(y => updated.Labels.Any(l => l.Bounds == FavoursLocator.CellBox(target, 0, y, 1, 1) && l.Text == price)));
                Check("§10 No previous quote remains in the empty bottom cell", updated.Labels.Length == 10 && !updated.Labels.Any(l => l.Bounds.Intersects(vacant)));
                Check("§10 A missing original digit also restores the whole new board", Same(await Replace(second, changed, true), expected, 10));
                Check("§10 An unrelated roll also recovers without the counter", Same(await Replace(changed, manual, false), reopened));
                Check("§10 Following again keeps the corrected roll", Same(await Follow(updated, changed), expected, 10));

                // A purchase, tooltip, dimming or an unchanged frame must never reset item memory.
                var messages = new List<string>();
                var watch = new LookContext(RumourBook.LoadCached("tests/Ritual"), new Settings(), messages.Add);
                using var purchased = new GameCapture.Frame(empty.Clone(), screenBounds);
                using var dim = new GameCapture.Frame(panel.Clone(), screenBounds);
                dim.Image.ConvertTo(dim.Image, -1, .52);
                foreach (var sample in new[] { clean, tooltip, purchased, dim })
                    await first.Next.FollowAsync(sample, watch);
                Check("§11 One board survives ordinary interactions without a new roll", !messages.Any(m => m.Contains("new roll detected")));
            }

            if (args.Length >= 12)
            {
                using var sword = Capture(args[11]);
                var layout = pipeline.Locator.Locate(sword.Image)!;
                var bladeBox = FavoursLocator.CellBox(layout, 4, 4, 2, 3);
                ItemMatch[] Blade(Mat image, FavoursGrid board) => pipeline.Scan(image, board).Items.Where(i =>
                    i.Column < 6 && i.Column + i.Columns > 4 && i.Row < 7 && i.Row + i.Rows > 4).ToArray();
                var blade = Blade(sword.Image, layout);
                var market = new PriceBook(Path.GetFileName(args[1]));
                market.UseCurrencyRate(Read("Currency"));
                foreach (var category in new[] { "Currency", "Idols", "Ritual", "LineageSupportGems" })
                    market.AddExchange(Read(category), category);
                foreach (var category in new[] { "UniqueWeapons", "UniqueArmours", "UniqueAccessories" })
                    market.AddUniques(Read(category), category);
                var picture = await Fresh(sword, market);
                var onBlade = picture.Labels.Where(l => l.Bounds.Intersects(bladeBox)).ToArray();
                Console.WriteLine("R12 " + string.Join(", ", blade.Select(i => $"{i.CatalogId} {i.Score:F3}")) +
                    $" / {picture.Labels.Length} labels, blade " + string.Join(", ", onBlade.Select(l => l.Text)));
                Check("§12 The socketed sword is one confident 2x3 match", blade is [{ CatalogId: "Bluetongue", Uncertain: false, Bounds: var whole }] && whole == bladeBox);
                var quote = market.Find("Bluetongue")!;
                Check("§12 Only the whole sword receives a price and defer value", onBlade is [{ Bounds: var slot, Text: var price, RitualExalted: var raw }]
                    && slot == bladeBox && price == quote.TextIn("ex") && raw == quote.Exalted);
                Check("§12 The sword has one price in addition to all 17 neighbours", picture.Labels.Length == 18 &&
                    picture.Labels.Any(l => l.Bounds == FavoursLocator.CellBox(layout, 2, 5, 2, 4) && l.Text == market.Find("Hiltless")?.TextIn("ex")));
                foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
                {
                    var shift = layout with { Bounds = layout.Bounds with { X = layout.Bounds.X + dx, Y = layout.Bounds.Y + dy } };
                    Check($"§12 The sword survives offset {dx},{dy}", Blade(sword.Image, shift) is [{ CatalogId: "Bluetongue", Uncertain: false, Columns: 2, Rows: 3 }]);
                }

                // Keep both ornaments and their search margins, but remove the artwork.
                Mat Hide(Mat image, Box box)
                {
                    var maskedSlot = image.Clone();
                    Cv2.Rectangle(maskedSlot, box.Rect(), new Scalar(28, 1, 1), -1);
                    foreach (var corner in new[] { new Rect(box.X, box.Y, 36, 36), new Rect(box.Right - 36, box.Bottom - 36, 36, 36) })
                    {
                        using var original = new Mat(image, corner);
                        using var target = new Mat(maskedSlot, corner);
                        original.CopyTo(target);
                    }
                    return maskedSlot;
                }
                using var unknown = Hide(sword.Image, bladeBox);
                var center = FavoursLocator.CellBox(layout, 4, 5, 1, 1);
                using (var source = new Mat(obscured, FavoursLocator.CellBox(grid, 4, 7, 1, 1).Rect()))
                using (var target = new Mat(unknown, center.Rect()))
                    Cv2.Resize(source, target, target.Size());
                Check("§12 An unknown 2x3 weapon cannot price a convincing fragment", Blade(unknown, layout) is [{ Uncertain: true, Bounds: var hiddenArea }] && hiddenArea == bladeBox);
                using var separate = unknown.Clone();
                Cv2.Rectangle(separate, FavoursLocator.CellBox(layout, 5, 5, 1, 1).Rect(), Scalar.Black, -1);
                bool Gem(Mat image) => Blade(image, layout).Any(i => i.Bounds == center && i is { CatalogId: "Rigwalds_Ferocity", Uncertain: false });
                Check("§12 A gap keeps a real item separate", Gem(separate));
                using (var source = new Mat(sword.Image, FavoursLocator.CellBox(layout, 4, 4, 1, 1).Rect()))
                using (var target = new Mat(unknown, FavoursLocator.CellBox(layout, 5, 5, 1, 1).Rect()))
                    Cv2.Resize(source, target, target.Size());
                Check("§12 An inner ornament keeps a real item separate", Gem(unknown));

                if (args.Length >= 13)
                {
                    using var bow = Capture(args[12]);
                    var bowGrid = pipeline.Locator.Locate(bow.Image)!;
                    var weapon = FavoursLocator.CellBox(bowGrid, 3, 0, 2, 4);
                    ItemMatch[] Crossbow(Mat image, FavoursGrid position) => pipeline.Scan(image, position).Items
                        .Where(i => i.Bounds.Intersects(FavoursLocator.CellBox(position, 3, 0, 2, 4))).ToArray();
                    var parts = Crossbow(bow.Image, bowGrid);
                    var bowPicture = await Fresh(bow, market);
                    var tags = bowPicture.Labels.Where(l => l.Bounds.Intersects(weapon)).ToArray();
                    var expectedPrice = market.Find("Mist Whisper")!;
                    Console.WriteLine("R13 " + string.Join(", ", parts.Select(i => $"{i.CatalogId} {i.Score:F3}")) +
                        $" / {bowPicture.Labels.Length} labels, crossbow " + string.Join(", ", tags.Select(l => l.Text)));
                    Check("§13 Both sockets belong to one 2x4 Mist Whisper", parts is [{ CatalogId: "Mist_Whisper", Uncertain: false, Bounds: var full }] && full == weapon);
                    Check("§13 The first frame prices only the whole crossbow", tags is [{ Bounds: var region, Text: var bowText, RitualExalted: var bowAmount }]
                        && region == weapon && bowText == expectedPrice.TextIn("ex") && bowAmount == expectedPrice.Exalted);
                    using var without = new GameCapture.Frame(bow.Image.Clone(), bow.ScreenBounds);
                    Cv2.Rectangle(without.Image, weapon.Rect(), Scalar.Black, -1);
                    var neighbours = bowPicture with { Labels = bowPicture.Labels.Where(l => !l.Bounds.Intersects(weapon)).ToArray() };
                    Check("§13 All fourteen neighbours keep their labels and leader", bowPicture.Labels.Length == 15 &&
                        Same(neighbours, await Fresh(without, market), 14));
                    foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
                    {
                        var moved = bowGrid with { Bounds = bowGrid.Bounds with { X = bowGrid.Bounds.X + dx, Y = bowGrid.Bounds.Y + dy } };
                        Check($"§13 Crossbow at offset {dx},{dy}", Crossbow(bow.Image, moved) is [{ CatalogId: "Mist_Whisper", Uncertain: false, Columns: 2, Rows: 4 }]);
                    }

                    using var unreadable = Hide(bow.Image, weapon);
                    var middle = FavoursLocator.CellBox(bowGrid, 4, 2, 1, 1);
                    using (var original = new Mat(obscured, FavoursLocator.CellBox(grid, 4, 7, 1, 1).Rect()))
                    using (var target = new Mat(unreadable, middle.Rect()))
                        Cv2.Resize(original, target, target.Size());
                    Check("§13 A fragment of an unknown 2x4 item gets no price", Crossbow(unreadable, bowGrid) is [{ Uncertain: true, Bounds: var coveredSlot }] && coveredSlot == weapon);
                    bool Separate() => Crossbow(unreadable, bowGrid).Any(i => i.Bounds == middle && i is { CatalogId: "Rigwalds_Ferocity", Uncertain: false });
                    var lastRow = FavoursLocator.CellBox(bowGrid, 3, 3, 1, 1).Rect();
                    Cv2.Rectangle(unreadable, lastRow, Scalar.Black, -1);
                    Check("§13 A gap on the fourth row prevents joining a real gem", Separate());
                    using (var original = new Mat(bow.Image, FavoursLocator.CellBox(bowGrid, 3, 0, 1, 1).Rect()))
                    using (var target = new Mat(unreadable, lastRow))
                        Cv2.Resize(original, target, target.Size());
                    Check("§13 An inner corner on the fourth row protects a real gem", Separate());
                }

                if (args.Length >= 15)
                {
                    using var helmet = Capture(args[14]);
                    var helmetGrid = pipeline.Locator.Locate(helmet.Image)!;
                    Box Slot(FavoursGrid position) => FavoursLocator.CellBox(position, 1, 4, 2, 2);
                    var square = Slot(helmetGrid);
                    ItemMatch[] Headgear(Mat image, FavoursGrid position) => pipeline.Scan(image, position).Items
                        .Where(i => i.Bounds.Intersects(Slot(position))).ToArray();
                    market.AddExchange(Read("Fragments"), "Fragments");
                    var hits = Headgear(helmet.Image, helmetGrid);
                    var actual = await Fresh(helmet, market);
                    var tags = actual.Labels.Where(l => l.Bounds.Intersects(square)).ToArray();
                    var expectedPrice = market.Find("Visage of Ayah")!;
                    Console.WriteLine("R15 " + string.Join(", ", hits.Select(i => $"{i.CatalogId} {i.Score:F3}")) +
                        $" / {actual.Labels.Length} labels, helmet " + string.Join(", ", tags.Select(l => l.Text)));
                    Check("§15 The socket belongs to one 2x2 Visage of Ayah", hits is [{ CatalogId: "Visage_of_Ayah", Uncertain: false, Bounds: var full }] && full == square);
                    Check("§15 Only the whole helmet receives a price and defer value", tags is [{ Bounds: var region, Text: var helmetText, RitualExalted: var helmetAmount }]
                        && region == square && helmetText == expectedPrice.TextIn("ex") && helmetAmount == expectedPrice.Exalted);
                    using var without = new GameCapture.Frame(helmet.Image.Clone(), helmet.ScreenBounds);
                    Cv2.Rectangle(without.Image, square.Rect(), Scalar.Black, -1);
                    var neighbours = actual with { Labels = actual.Labels.Where(l => !l.Bounds.Intersects(square)).ToArray() };
                    Check("§15 All eighteen neighbours keep their prices and leader", actual.Labels.Length == 19 &&
                        Same(neighbours, await Fresh(without, market), 18));
                    foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
                    {
                        var moved = helmetGrid with { Bounds = helmetGrid.Bounds with { X = helmetGrid.Bounds.X + dx, Y = helmetGrid.Bounds.Y + dy } };
                        Check($"§15 Helmet at offset {dx},{dy}", Headgear(helmet.Image, moved) is [{ CatalogId: "Visage_of_Ayah", Uncertain: false, Columns: 2, Rows: 2 }]);
                    }

                    using var unreadable = Hide(helmet.Image, square);
                    var right = FavoursLocator.CellBox(helmetGrid, 2, 4, 1, 1);
                    using (var original = new Mat(obscured, FavoursLocator.CellBox(grid, 4, 7, 1, 1).Rect()))
                    using (var target = new Mat(unreadable, right.Rect()))
                        Cv2.Resize(original, target, target.Size());
                    Check("§15 An unknown 2x2 item suppresses a convincing fragment", Headgear(unreadable, helmetGrid) is [{ Uncertain: true, Bounds: var coveredSlot }] && coveredSlot == square);
                    bool Separate() => Headgear(unreadable, helmetGrid).Any(i => i.Bounds == right && i is { CatalogId: "Rigwalds_Ferocity", Uncertain: false });
                    var left = FavoursLocator.CellBox(helmetGrid, 1, 5, 1, 1).Rect();
                    Cv2.Rectangle(unreadable, left, Scalar.Black, -1);
                    Check("§15 A gap keeps a real gem separate from unrelated corners", Separate());
                    using (var original = new Mat(helmet.Image, FavoursLocator.CellBox(helmetGrid, 1, 4, 1, 1).Rect()))
                    using (var target = new Mat(unreadable, left))
                        Cv2.Resize(original, target, target.Size());
                    Check("§15 An extra corner keeps a real gem separate", Separate());
                }

                if (args.Length >= 17)
                {
                    using var idols = Capture(args[15]);
                    using var ring = Capture(args[16]);
                    var firstRoll = await Fresh(idols, market);
                    var secondRoll = await Fresh(ring, market);
                    var idolPrice = market.Find("Idol of the Sycophant")!;
                    var ringPrice = market.Find("Kalandra's Touch")!;
                    var ringGrid = pipeline.Locator.Locate(ring.Image)!;
                    var ringBox = FavoursLocator.CellBox(ringGrid, 0, 5, 1, 1);
                    var idolGrid = pipeline.Locator.Locate(idols.Image)!;
                    bool Priced(Picture page, Box cell, Price price) => page.Labels.Where(l => l.Bounds == cell).ToArray()
                        is [{ Text: var text, RitualExalted: var raw, Mark: null }] && text == price.Text && raw == price.Exalted;
                    foreach (var (page, position, x, y) in new[] {
                        (firstRoll, idolGrid, 1, 2), (firstRoll, idolGrid, 0, 8), (firstRoll, idolGrid, 0, 9),
                        (secondRoll, ringGrid, 0, 2), (secondRoll, ringGrid, 0, 3) })
                        Check($"§16 Idol at R{y + 1}C{x + 1} has its own price and outline value",
                            Priced(page, FavoursLocator.CellBox(position, x, y, 1, 1), idolPrice));
                    Check("§16 The dim mirror ring gets the accessory quote", Priced(secondRoll, ringBox, ringPrice));
                    Check("§16 The highest price on the second roll belongs to the ring", secondRoll.Labels
                        .Where(l => l.MostValuable).ToArray() is [{ Bounds: var winner, Unit: "div" }] && winner == ringBox);
                    Check("§16 Both rolls retain the other prices", firstRoll.Labels.Length == 15 && secondRoll.Labels.Length == 12);
                    var changed = await (await firstRoll.Next.FollowAsync(ring, context))!.LabelAsync(ring, Task.FromResult(market), context);
                    Check("§16 Rerolling gives the same twelve prices as opening", Same(changed, secondRoll, 12));
                    foreach (var (dx, dy) in new[] { (0, 0), (-1, 0), (1, 0), (0, -1), (0, 1) })
                    {
                        var moved = ringGrid with { Bounds = ringGrid.Bounds with { X = ringGrid.Bounds.X + dx, Y = ringGrid.Bounds.Y + dy } };
                        var scanned = pipeline.Scan(ring.Image, moved).Items;
                        var targets = scanned.Where(i => i.Column == 0 && i.Row is 2 or 3 or 5).ToArray();
                        Console.WriteLine($"R16 {dx},{dy} " + string.Join(", ", targets.Select(i => $"{i.CatalogId} {i.Score:F3}")) +
                            $" / {firstRoll.Labels.Length}, {secondRoll.Labels.Length} labels, {idolPrice.Text}, {ringPrice.Text}");
                        Check($"§16 Both idols at offset {dx},{dy}", targets.Count(i => i is { Row: 2 or 3, CatalogId: "Idol_of_the_Sycophant", Uncertain: false }) == 2);
                        Check($"§16 Mirror ring at offset {dx},{dy}", targets.Any(i => i is { Row: 5, CatalogId: "Kalandras_Touch", Uncertain: false }));
                    }

                    using var control = ring.Image.Clone();
                    foreach (var id in new[] { "Kalandras_Touch", "Blackflame", "Idol_of_Kraityn" })
                    {
                        var reference = pipeline.Recognizer.Catalog.Items.Single(i => i.Id == id);
                        using var art = Cv2.ImRead(Path.Combine("data/catalog", reference.Image), ImreadModes.Color);
                        using var cell = new Mat(control, ringBox.Rect());
                        Cv2.Resize(art, cell, cell.Size(), 0, 0, InterpolationFlags.Area);
                        Check($"§16 The normal artwork still identifies {id}", pipeline.Scan(control, ringGrid).Items
                            .Any(i => i.Bounds == ringBox && i.CatalogId == id && !i.Uncertain));
                    }
                }
            }

            if (args.Length >= 9)
            {
                using var rewards = Capture(args[8]);
                var layout = pipeline.Locator.Locate(rewards.Image)!;
                var slot = FavoursLocator.CellBox(layout, 0, 1, 1, 1);
                var items = pipeline.Scan(rewards.Image, layout).Items;
                var matches = items.Where(i => i.Bounds == slot).ToArray();
                var shield = FavoursLocator.CellBox(layout, 0, 4, 2, 3);
                var picture = await Fresh(rewards);
                var quote = prices.Find("Omen of Catalysing Exaltation")!;
                var red = picture.Labels.Where(l => l.Bounds == slot).ToArray();
                Console.WriteLine($"R2C1 {matches.SingleOrDefault()?.CatalogId} {matches.SingleOrDefault()?.Score:F5}, {red.SingleOrDefault()?.Text}, {picture.Labels.Length} labels");
                Check("§6 The deferred red omen is a confident one-cell match", matches is [{ CatalogId: "Omen_of_Catalysing_Exaltation", Uncertain: false }]);
                Check("§6 The first frame shows the red omen's own quote", red is [{ Text: { } text }] && text == quote.TextIn("ex"));
                Check("§6 The defer border receives the unrounded red omen value", red is [{ RitualExalted: { } exact }] && exact == quote.Exalted);
                Check("§6 All twelve labels outside the shield retain both neighbouring prices", picture.Labels.Count(l => !l.Bounds.Intersects(shield)) == 12 && new[] { 0, 2 }.All(y =>
                    picture.Labels.Any(l => l.Bounds == FavoursLocator.CellBox(layout, 0, y, 1, 1) && l.Text == prices.Find("Omen of Amelioration")?.TextIn("ex"))));

                var phoenix = items.Where(i => i.Bounds.Intersects(shield)).ToArray();
                var shieldQuote = prices.Find("Rise of the Phoenix")!;
                var pricesOnShield = picture.Labels.Where(l => l.Bounds.Intersects(shield)).ToArray();
                Console.WriteLine($"R5C1 {phoenix.Length} matches, {phoenix.FirstOrDefault()?.Score:F5}, {pricesOnShield.FirstOrDefault()?.Text}, {picture.Labels.Length} labels");
                Check("§7 The flaming shield occupies all six cells", phoenix is [{ CatalogId: "Rise_of_the_Phoenix", Uncertain: false, Bounds: var bounds }] && bounds == shield);
                Check("§7 The shield has one quote on the first frame", pricesOnShield is [{ Bounds: var areaOfShield, Text: var shown, RitualExalted: var raw }]
                    && areaOfShield == shield && shown == shieldQuote.TextIn("ex") && raw == shieldQuote.Exalted);
                Check("§7 The shield adds one label to the twelve existing rewards", picture.Labels.Length == 13);

                var market = new PriceBook("Ritual");
                market.AddUniques(JsonNode.Parse("""
                    {"core":{"primary":"divine","rates":{"exalted":100}},"lines":[
                      {"name":"Rise of the Phoenix","baseType":"Runemastered Omen Crest Shield","primaryValue":1.27,"listingCount":901},
                      {"name":"Rise of the Phoenix","baseType":"Omen Crest Shield","primaryValue":0.013,"listingCount":31}
                    ]}
                    """)!, "UniqueArmours");
                Check("§7 The shield cannot inherit the more common Runemastered price", Labels.For(phoenix, market, 0, "ex") is [{ RitualExalted: 1.3m }]);
            }

            if (args.Length >= 10)
            {
                using var opening = Capture(args[9]);
                var preview = await Fresh(opening);
                var reading = pipeline.Scan(opening.Image);
                var cell = FavoursLocator.CellBox(reading.Grid!, 0, 6, 1, 1);
                var omen = reading.Items.Single(i => i.Bounds == cell);
                var estimate = preview.Labels.Single(l => l.Bounds == cell);
                var whittling = prices.Find("Omen of Whittling")!;
                Console.WriteLine($"R7C1 {estimate.Mark} {estimate.Text}, top={estimate.MostValuable}, ex={estimate.RitualExalted}, {preview.Labels.Length} labels");
                Check("§8 The first frame prices the grey omen before hover", estimate is { Mark: "!", Unit: "div" } && estimate.Text == whittling.TextIn("ex"));
                Check("§8 The first frame ranks Whittling above the belt", preview.Labels.Where(l => l.MostValuable).SequenceEqual([estimate]) && preview.Labels.Length == 13);
                Check("§8 The first frame carries the unrounded defer value", estimate.RitualExalted == whittling.Exalted);
                var again = await Follow(preview, opening);
                Check("§8 The price stays visible on the next frame", again.Labels.Single(l => l.Bounds == cell) == estimate && estimate.Text is not null);

                var cheap = new Candidate("Omen_of_Refreshment", "Omen of Refreshment", .31);
                var weak = omen with { CatalogId = cheap.Id, Name = cheap.Name, Score = cheap.Score, Candidates = [cheap, omen.Candidates[0] with { Score = .309 }] };
                var guess = Labels.For([weak], prices, 0, "chaos").Single();
                Check("§8 Even a weak lead uses the first variant rather than the most expensive", guess.Mark == "!" && guess.Text == prices.Find(cheap.Name)!.TextIn("chaos"));
                var missing = Labels.For([omen], new PriceBook("Empty"), 0).Single();
                Check("§9 An unavailable quote leaves a lone warning", missing is { Mark: "!", Text: null, RitualExalted: null, MostValuable: false });
                var resolved = TooltipResolver.Resolve(reading, [(new Occluder("tooltip-item", cell, 1), [cheap.Name])],
                    pipeline.Recognizer.Catalog, pointer: (cell.X + 11, cell.Y + 17));
                var confirmed = Labels.For(resolved.Items, prices, 0);
                Check("§9 The tooltip replaces the estimate and restores the previous leader", confirmed.Single(l => l.Bounds == cell) is { Mark: null, MostValuable: false, Text: var final }
                    && final == prices.Find(cheap.Name)!.TextIn("ex") && confirmed.Single(l => l.MostValuable).Bounds ==
                        reading.Items.Where(i => i.Bounds != cell).MaxBy(i => prices.Find(i.Name)?.Divine)!.Bounds);

                // Recreate the original market ordering even when the daily quotes have moved.
                var fixedBook = new PriceBook("Ritual");
                fixedBook.AddExchange(JsonNode.Parse("""
                    {"core":{"primary":"divine","rates":{"exalted":200}},"items":[
                      {"id":"belt","name":"Solerai's Radiance"},{"id":"cheap","name":"Omen of Refreshment"},{"id":"high","name":"Omen of Whittling"}],
                      "lines":[{"id":"belt","primaryValue":0.37},{"id":"cheap","primaryValue":0.02},{"id":"high","primaryValue":2.4}]}
                    """)!, "Ritual");
                Check("§9 A tooltip restores the belt when its quote is next highest",
                    Labels.For(resolved.Items, fixedBook, 0).Single(l => l.MostValuable).Bounds == FavoursLocator.CellBox(reading.Grid!, 0, 4, 2, 1));
            }
        }
    }
}
return failures;
