using System.Text.Json.Nodes;
using OpenCvSharp;
using Poe2Pricer.Core;
using Poe2Pricer.Core.Market;

var failures = 0;
void Check(string name, bool pass)
{
    Console.WriteLine($"{(pass ? "PASS" : "FAIL")} {name}");
    if (!pass)
        failures++;
}

JsonNode Read(string name) => JsonNode.Parse(JsonNode.Parse(File.ReadAllText(Path.Combine(args[2], name + ".json")))!["Body"]!.GetValue<string>())!;
var prices = new PriceBook(Path.GetFileName(args[2]));
prices.UseCurrencyRate(Read("Currency"));
prices.AddExchange(Read("Idols"), "Idols");
using var pipeline = new Pipeline("data/catalog", "data/ui", new IconStore("tests/Stash", fetch: false));
using var image = Cv2.ImRead(args[1]);
var bounds = new Box(0, 0, image.Width, image.Height);
using var sold = new GameCapture.Frame(GameView.Of(image.Width, image.Height).Read(image), bounds);
var tab = pipeline.Stash.Locate(sold.Image)!;
var slots = pipeline.Stash.Read(sold.Image, tab);
var rabbit = slots.Single(s => s.Name == "Rabbit Idol");
var panther = slots.Single(s => s.Name == "Panther Idol");

// Only the two unlabelled slots are taken from the cropped screenshot. All other
// slots come from the overlay-free capture after the Rabbit Idol was sold.
using var crop = Cv2.ImRead(args[0]);
using var stocked = new GameCapture.Frame(sold.Image.Clone(), bounds);
foreach (var (slot, x) in new[] { (rabbit, 303), (panther, 492) })
{
    using var art = new Mat(crop, new Rect(x, 376, 74, 74));
    using var target = new Mat(stocked.Image, slot.Bounds.Rect());
    Cv2.Resize(art, target, target.Size(), 0, 0, InterpolationFlags.Area);
}
var context = new LookContext(RumourBook.LoadCached("tests/Stash"), new Settings(), _ => { });
var book = Task.FromResult(prices);
var window = new StashGameWindow(pipeline);
var open = (await window.LookAsync(stocked, context))!;
var first = await open.LabelAsync(stocked, book, context);
var follow = (await first.Next.FollowAsync(sold, context))!;
var after = await follow.LabelAsync(sold, book, context);

bool Quoted(Picture picture, StashSlot slot) =>
    picture.Labels.Where(l => l.Bounds == slot.Bounds).ToArray() is [{ Text: { } amount }]
    && amount == prices.Find(slot.Name!)!.TextIn("ex");

Console.WriteLine($"Idols {first.Labels.Length} -> {after.Labels.Length}, Rabbit {prices.Find(rabbit.Name!)?.Text}, Panther {prices.Find(panther.Name!)?.Text}");
Check("S1 §1 Rabbit Idol has its own price on opening", Quoted(first, rabbit));
Check("S1 §1 Panther Idol has its own price on opening", Quoted(first, panther));
Check("S1 §1 All eleven occupied slots have labels", first.Labels.Length == 11);
Check("S1 §2 The clean capture still prices Panther Idol", Quoted(after, panther));
Check("S1 §2 The sale removes only Rabbit Idol", after.Labels.Length == 10 && after.Labels.SequenceEqual(first.Labels.Where(l => l.Bounds != rabbit.Bounds)));
Check("S1 §2 Only the ten occupied slots keep prices", new[] { 0, 1, 2, 3, 7, 11, 16, 22, 29, 30 }.All(i => Quoted(after, slots[i])) && after.Labels.Length == 10);

bool Present(Mat panel, StashSlot slot) => pipeline.Stash.Read(panel, tab)[slot.Index].Present;
using var blank = sold.Image.Clone();
Cv2.Rectangle(blank, panther.Bounds.Rect(), new Scalar(43, 3, 3), -1);
Check("S1 §2 A blue background alone is empty", !Present(blank, panther));
using var digit = sold.Image.Clone();
using (var from = new Mat(sold.Image, new Rect(panther.Bounds.X, panther.Bounds.Y, 24, 28)))
using (var to = new Mat(digit, new Rect(rabbit.Bounds.X, rabbit.Bounds.Y, 24, 28)))
{
    using var mask = GameText.Surround(from, 0);
    from.CopyTo(to, mask);
}
Check("S1 §2 A digit alone cannot fill a ghost slot", !Present(digit, rabbit));
using var dark = sold.Image.Clone();
using (var slot = new Mat(dark, panther.Bounds.Rect()))
    slot.ConvertTo(slot, -1, .12);
Check("S1 §2 A darkened slot cannot leak a price", !pipeline.Stash.Read(dark, tab).Any(s => s.Index == panther.Index && s.Present && !s.Covered));
var orbs = tab with { Kind = "Orbs" };
var orb = pipeline.Stash.Read(sold.Image, orbs)[0];
using var other = sold.Image.Clone();
using (var from = new Mat(sold.Image, panther.Bounds.Rect()))
using (var to = new Mat(other, orb.Bounds.Rect()))
    from.CopyTo(to);
Check("S1 §2 The same dark picture cannot bypass the Orbs brightness rule", !pipeline.Stash.Read(other, orbs)[orb.Index].Present);
return failures;
