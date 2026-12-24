using OpenCvSharp;
using Poe2Pricer.Core;
using Poe2Pricer.Core.Market;
using System.Text.Json.Nodes;

var errors = 0;
void Check(string name, bool pass)
{
    Console.WriteLine($"{(pass ? "PASS" : "FAIL")} {name}");
    if (!pass)
        errors++;
}

var book = new PriceBook("Test League");
book.UseCurrencyRate(JsonNode.Parse("""{"core":{"primary":"divine","rates":{"exalted":200,"chaos":20}}}""")!);
book.AddExchange(JsonNode.Parse("""{"core":{"primary":"divine","rates":{"exalted":200}},"items":[{"id":"exalted","name":"Exalted Orb"}],"lines":[{"id":"exalted","primaryValue":0.005}]}""")!, "Currency");
var list = new RemnantWindow(UiMode.KeyboardMouse, new Box(0, 0, 700, 900), 800, 1);
RemnantRow[] rows = [new(1, "Skill Level 20: Voltaic Barrier", 100), new(1, "Support: Runic Infusion", 170), new(1, "Skill: Voltaic Barrier", 240)];
var clock = new TestClock();
var site = new TradeSite();
using var trade = new TradeClient(() => book, handler: site, clock: clock);
var directory = Directory.CreateTempSubdirectory("gem-prices-");
var cache = Path.Combine(directory.FullName, "quotes.json");
var names = new[] { "Rain of Blades", "Wardbound Minions", "Voltaic Barrier", "Hollow Shell", "Explosive Transmutation", "Animus Splinters" };
Check("E1 §1 All six explicit levels are parsed", names.All(n => GemReward.Read("Skill Level 20: " + n) == new GemReward(n, 20)));
Check("E1 §1 Supports accept a level and OCR case differences", GemReward.Read("Support Level 12: Fist of Kalguur") == new GemReward("Fist Of Kalguur", 12));
Check("E1 §1 A bare known name survives a missing OCR prefix", GemReward.Read("Explosive Transmutation") == new GemReward("Explosive Transmutation", null));
Check("E1 §1 Unknown text and broken levels are never sent", new[] { "Skill Level 2O: Rain of Blades", "Skill Level 0: Rain of Blades", "Skill: Private text", "Verisium Pile", "Uncut Skill Gem (Level 20)" }.All(t => GemReward.Read(t) is null));
try
{
    using var prices = new GemPrices(trade, cache, clock: clock, spacing: TimeSpan.Zero);
    var disabled = prices.Read(book, rows, null, false);
    Check("E1 §2 Disabled or diagnostic reads have no lookups", disabled.Values.Count == 0 && site.Searches.Count == 0);
    var opening = prices.Read(book, rows, null, true);
    for (int i = 0; i < 12; i++)
        prices.Read(book, rows, null, true);
    Check("E1 §3 Opening returns pending labels before HTTP completes", Labels.ForRows(rows, list, book, 0, gems: opening.Values).All(l => l.Mark == "…"));
    site.Ready.SetResult();
    await prices.Completion.WaitAsync(TimeSpan.FromSeconds(6));
    var page = prices.Read(book, rows, null, true);
    Check("E1 §3 Completion invalidates the opening labels", opening.Revision != prices.Revision && page.Revision == prices.Revision);
    Check("E1 §4 Repeated frames issue three distinct searches", site.Searches.Count == 3);
    var query = site.Searches[0]["query"]!;
    var filters = query["filters"]!;
    var level = filters["misc_filters"]!["filters"]!["gem_level"]!;
    Check("E1 §2 Trade looks up the exact level and clean gem", level["min"]!.ToString() == "20" && level["max"]!.ToString() == "20"
        && filters["misc_filters"]!["filters"]!["corrupted"]!["option"]!.ToString() == "false"
        && filters["type_filters"]!["filters"]!["quality"]!["max"]!.ToString() == "0" && query["type"]!.ToString() == "Voltaic Barrier");
    Check("E1 §2 No level filter is fabricated", site.Searches.Skip(1).All(q => q["query"]!["filters"]!["misc_filters"]!["filters"]!["gem_level"] is null));
    Check("E1 §2 Searches use the selected league", site.Paths.All(p => p == "/api/trade2/search/poe2/Test%20League"));
    var labels = Labels.ForRows(rows, list, book, 0, gems: page.Values);
    Check("E1 §1 A level 20 skill gets its own offer", labels[0].Text == "8 ex");
    Check("E1 §1 An unlevelled support gets a marked estimate", labels[1].Text == "≈3 ex");
    Check("E1 §1 An unlevelled skill gets a separate estimate", labels[2].Text == "≈1 ex");
    Check("E1 §3 The best price wins and uses the selected unit", labels[0].MostValuable && Labels.ForRows(rows, list, book, 0, unit: "chaos", gems: page.Values)[0].Text == "0.8 chaos");
    Check("E1 §3 The floor hides low offers", Labels.ForRows(rows, list, book, .03m, gems: page.Values).Length == 1);
    var offscreen = RemnantList.Of(rows) with { First = 1, Shown = 2 };
    Check("E1 §3 The best hidden gem has an arrow", Labels.ForRows(rows[1..], list, book, 0, whole: offscreen, gems: page.Values).Any(l => l.Arrow == "▲" && l.Text == "8 ex"));
    Check("E1 §3 A normal reward keeps its existing price", Labels.ForRows([new(2, "Exalted Orb", 100)], list, book, 0, gems: page.Values).Single().Text == "2 ex");
    using var reopened = new GemPrices(trade, cache, clock: clock, spacing: TimeSpan.Zero);
    clock.Advance(TimeSpan.FromMinutes(359));
    var hit = reopened.Read(book, rows, null, true);
    Check("E1 §4 The persisted cache survives reopening", Labels.ForRows(rows, list, book, 0, gems: hit.Values)[0].Text == "8 ex" && site.Searches.Count == 3);
    clock.Advance(TimeSpan.FromMinutes(1));
    reopened.Read(book, rows[..1], null, true);
    await reopened.Completion.WaitAsync(TimeSpan.FromSeconds(6));
    Check("E1 §4 Six hours permits a refresh", site.Searches.Count == 4);
    trade.InPerson = () => true;
    reopened.Read(book, rows[..1], null, true);
    await reopened.Completion.WaitAsync(TimeSpan.FromSeconds(6));
    Check("E1 §4 Seller modes are separate", site.Searches.Count == 5 && site.Searches[^1]["query"]!["status"]!["option"]!.ToString() == "available");
    var other = new PriceBook("Other");
    var newLeague = reopened.Read(other, rows[..1], null, true);
    Check("E1 §4 A different league cannot borrow a quote", newLeague.Values.Values.All(q => q.Price is null));
    await reopened.Completion.WaitAsync(TimeSpan.FromSeconds(6));
    RemnantRow[] missing = [new(1, "Skill Level 19: Voltaic Barrier", 100)];
    site.Status = 0;
    reopened.Read(book, missing, null, true);
    await reopened.Completion.WaitAsync(TimeSpan.FromSeconds(6));
    var empty = reopened.Read(book, missing, null, true);
    Check("E1 §3 An absent offer never falls back to level 20", Labels.ForRows(missing, list, book, 0, gems: empty.Values).Single().Mark == "–");
    site.Status = 429;
    var blocked = rows[1..2];
    reopened.Read(book, blocked, null, true);
    await reopened.Completion.WaitAsync(TimeSpan.FromSeconds(6));
    var count = site.Searches.Count;
    clock.Advance(TimeSpan.FromMinutes(12));
    var pause = reopened.Read(book, blocked, null, true);
    Check("E1 §4 Retry-After wins over the error pause", Labels.ForRows(blocked, list, book, 0, gems: pause.Values).Single().Mark == "⏳" && site.Searches.Count == count);
}
finally
{
    directory.Delete(true);
}
if (args.Length == 2)
{
    using var reader = new RemnantReader("data/ui", new TitleReader());
    foreach (var (path, area) in new[] { (args[0], new Box(78, 186, 690, 752)), (args[1], new Box(151, 185, 690, 740)) })
    {
        using var img = Cv2.ImRead(path);
        var seen = await reader.ReadAsync(img, list with { List = area });
        var found = seen.Select(r => GemReward.Read(r.Text)).OfType<GemReward>().ToArray();
        int expected = path == args[0] ? 6 : 9;
        Check($"E1 §1 OCR identifies {expected} expedition gems", found.Length == expected && found.All(g => g.Level == (expected == 6 ? 20 : (int?)null)));
    }
    // Exercise the overlay's actual window lifecycle. Reposition a cropped page on a
    // blank reference-size frame using the same artwork anchor as the game reader.
    using var pipeline = new Pipeline("data/catalog", "data/ui", new IconStore("tests/Expedition", fetch: false));
    using var anchor = Anchor.Load("data/ui", Tuning.Remnants.AnchorFile);
    using var http = new TradeSite();
    using var client = new TradeClient(() => book, handler: http);
    var folder = Directory.CreateTempSubdirectory("gem-page-");
    try
    {
        using var auto = new GemPrices(client, Path.Combine(folder.FullName, "page.json"), spacing: TimeSpan.Zero);
        var remnant = GameWindows.Standard(pipeline, client, gems: auto).All.OfType<RemnantGameWindow>().Single();
        var context = new LookContext(RumourBook.LoadCached("tests/Expedition"), new Settings { LiveTradePrice = true }, _ => { });
        for (int i = 0; i < args.Length; i++)
        {
            using var crop = Cv2.ImRead(args[i]);
            using var frame = new GameCapture.Frame(new Mat(1440, 2560, MatType.CV_8UC3, Scalar.All(0)), new Box(0, 0, 2560, 1440));
            using var scaled = new Mat();
            var fit = Enumerable.Range(90, 12).Select(percent =>
            {
                Cv2.Resize(crop, scaled, default, percent / 100.0, percent / 100.0, InterpolationFlags.Area);
                return (percent, match: Anchor.InRow(scaled, anchor, 120, 115)!.Value);
            }).MaxBy(m => m.match.Score);
            Cv2.Resize(crop, scaled, default, fit.percent / 100.0, fit.percent / 100.0, InterpolationFlags.Area);
            using (var target = new Mat(frame.Image, new Rect(100, (i == 0 ? 280 : 128) - fit.match.At.Y, scaled.Width, scaled.Height)))
                scaled.CopyTo(target);
            var open = (await remnant.LookAsync(frame, context))!;
            var ready = Task.FromResult(book);
            var diagnostic = await open.LabelAsync(frame, ready, context with { Observe = true });
            Check($"E1 §2 Page {i} diagnostics never queue a search", !diagnostic.Labels.Any(l => l.Mark == "…"));
            var initial = await open.LabelAsync(frame, ready, context);
            Console.WriteLine($"Page {i} match {fit.percent} " + string.Join(" | ", (await pipeline.Remnants.ReadAsync(frame.Image, pipeline.Remnants.Locate(frame.Image)!)).Select(r => r.Text)));
            if (i == 0)
                http.Ready.SetResult();
            await auto.Completion.WaitAsync(TimeSpan.FromSeconds(8));
            var changed = initial.Next.Glance(frame, book, context);
            Check($"E1 §3 Page {i} relabels automatically", changed is Glance.Relabel);
            var updated = await (changed is Glance.Relabel relabel ? relabel.Next : initial.Next).LabelAsync(frame, ready, context);
            Console.WriteLine($"Page {i} " + string.Join(" ", updated.Labels.Select(l => l.Text ?? l.Mark)));
            Check($"E1 §3 Page {i} includes each gem price", updated.Labels.Count(l => l.Text == (i == 0 ? "8 ex" : "≈1 ex") || i == 1 && l.Text == "≈3 ex") == (i == 0 ? 6 : 9));
        }
    }
    finally
    {
        folder.Delete(true);
    }
}
return errors;

// A controllable clock for cache and retry boundaries.
sealed class TestClock : TimeProvider
{
    private DateTimeOffset now = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => now;
    public void Advance(TimeSpan span) => now += span;
}

// A deterministic trade site with irrelevant offers before the valid one.
sealed class TradeSite : HttpMessageHandler
{
    public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public List<JsonNode> Searches { get; } = [];
    public List<string> Paths { get; } = [];
    public int Status { get; set; } = 200;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        await Ready.Task.WaitAsync(token);
        var reply = new HttpResponseMessage();
        reply.Headers.Add("X-Rate-Limit-Ip", "100:10:60");
        string body;
        if (request.Method == HttpMethod.Post)
        {
            Paths.Add(request.RequestUri!.AbsolutePath);
            Searches.Add(JsonNode.Parse(await request.Content!.ReadAsStringAsync(token))!);
            if (Status == 429)
            {
                reply.StatusCode = System.Net.HttpStatusCode.TooManyRequests;
                reply.Headers.RetryAfter = new(TimeSpan.FromMinutes(20));
            }
            body = Status == 0 ? """{"total":0,"result":[]}""" : """{"id":"test","total":10,"result":["id"]}""";
        }
        else if (request.RequestUri!.AbsolutePath.EndsWith("/static"))
            body = """{"result":[]}""";
        else
        {
            var query = Searches[^1]["query"]!;
            string name = query["type"]!.ToString();
            bool exact = query["filters"]!["misc_filters"]!["filters"]!["gem_level"] is not null;
            int price = exact ? 8 : name == "Runic Infusion" ? 3 : 1;
            object Offer(string type, int level, decimal amount) => new
            {
                item = new { baseType = type, properties = new[] { new { name = "Level", values = new object[][] { [level + " (Max)", 0] } } } },
                listing = new { price = new { amount, currency = "exalted" } }
            };
            var offers = new List<object> { Offer("Other", 20, .1m), Offer(name, 20, price) };
            if (exact)
                offers.Add(Offer(name, 19, .2m));
            body = System.Text.Json.JsonSerializer.Serialize(new { result = offers });
        }
        reply.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        return reply;
    }
}
