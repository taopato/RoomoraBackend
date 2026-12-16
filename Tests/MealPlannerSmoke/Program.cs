using System.Diagnostics;
using Application.Features.MealPlans;

var catalog = MealCatalog.Default;
Assert(catalog.Recipes.Count >= 80, "tarif sayısı");
Assert(catalog.Ingredients.Count >= 60, "malzeme sayısı");
Assert(catalog.Recipes["menemen"].IsVegetarian, "menemen vejetaryen");
Assert(!catalog.Recipes["karniyarik"].IsVegetarian && catalog.Recipes["karniyarik"].ProteinKind == "red", "karnıyarık etli");
Assert(catalog.Recipes["firin-levrek"].IsPescatarian && !catalog.Recipes["firin-levrek"].IsVegetarian, "levrek pesketaryen");

var planner = new MealPlanner(catalog);

FoodPreferences Week(Action<FoodPreferences>? change = null)
{
    var prefs = new FoodPreferences
    {
        Days = Enumerable.Range(0, 7).Select(day => new PlanDay { Day = day, Meals = new() { "kahvalti", "ogle", "aksam" } }).ToList(),
        MaxMinutes = 60,
    };
    change?.Invoke(prefs);
    return prefs;
}

IEnumerable<MealRecipe> Dishes(MealPlanResult result) => result.Slots
    .SelectMany(slot => new[] { slot.RecipeId, slot.SideId })
    .Where(id => id is not null)
    .Select(id => catalog.Recipes[id!]);

// 1) Sevilmeyen malzemeler hiçbir tarifte ve yan yemekte gelmez.
for (var seed = 1; seed <= 25; seed++)
{
    var result = planner.Plan(new MealPlanInput
    {
        Preferences = Week(p => p.DislikedIngredientIds = new() { "patlican", "bamya", "kiyma" }),
        Servings = 3,
        Seed = seed,
    });
    Assert(result.Slots.Count == 21, $"21 öğün (seed {seed})");
    Assert(Dishes(result).All(r => r.Ingredients.All(i => i.IngredientId is not ("patlican" or "bamya" or "kiyma"))), $"sevilmeyen malzeme sızdı (seed {seed})");
    Assert(result.Shopping.All(line => line.IngredientId is not ("patlican" or "bamya" or "kiyma")), "listede sevilmeyen malzeme");
}

// 2) Diyet ve alerjiler.
var veg = planner.Plan(new MealPlanInput { Preferences = Week(p => { p.Diet = "vejetaryen"; p.Allergens = new() { "gluten" }; }), Seed = 7 });
Assert(Dishes(veg).All(r => r.IsVegetarian), "vejetaryen plan");
Assert(Dishes(veg).All(r => !r.Allergens.Contains("gluten")), "glutensiz plan");

// 3) Süre sınırı ve ekipman.
var quick = planner.Plan(new MealPlanInput { Preferences = Week(p => { p.MaxMinutes = 30; p.Equipment = new(); }), Seed = 3 });
Assert(quick.Slots.All(slot => catalog.Recipes[slot.RecipeId].Minutes <= 30), "30 dakika sınırı");
Assert(Dishes(quick).All(r => r.Equip.Length == 0), "fırın yokken fırın tarifi");

// 4) Aynı tohum aynı planı verir; tekrar az olur.
var a = planner.Plan(new MealPlanInput { Preferences = Week(), Servings = 2, Seed = 42 });
var b = planner.Plan(new MealPlanInput { Preferences = Week(), Servings = 2, Seed = 42 });
Assert(a.Slots.Select(s => s.RecipeId).SequenceEqual(b.Slots.Select(s => s.RecipeId)), "aynı tohum");
var mains = a.Slots.Where(s => s.Meal != "kahvalti").Select(s => s.RecipeId).ToList();
Assert(mains.Distinct().Count() >= 13, $"ana yemek çeşitliliği ({mains.Distinct().Count()}/14)");

// 5) Kilit ve kaçınma (bir öğünü değiştir).
var locked = planner.Plan(new MealPlanInput
{
    Preferences = Week(),
    Seed = 5,
    Locks = new() { ["2-aksam"] = "karniyarik" },
    Avoid = new() { ["3-aksam"] = new() { a.Slots.First(s => s.Key == "3-aksam").RecipeId } },
});
Assert(locked.Slots.First(s => s.Key == "2-aksam").RecipeId == "karniyarik" && locked.Slots.First(s => s.Key == "2-aksam").Locked, "kilitli öğün");
Assert(locked.Slots.First(s => s.Key == "3-aksam").RecipeId != a.Slots.First(s => s.Key == "3-aksam").RecipeId, "değiştirilen öğün");

// 6) Ev planındaki öğünler kişisel planda atlanır.
var personal = planner.Plan(new MealPlanInput { Preferences = Week(), Seed = 9, ExcludedSlots = new() { "0-aksam", "1-aksam" } });
Assert(personal.Slots.All(s => s.Key is not ("0-aksam" or "1-aksam")) && personal.Slots.Count == 19, "ev planı öğünleri hariç");

// 7) Bütçe planı ucuzlatır.
decimal AverageCost(decimal? budget)
{
    decimal sum = 0;
    for (var seed = 1; seed <= 6; seed++)
        sum += planner.Plan(new MealPlanInput { Preferences = Week(p => p.WeeklyBudget = budget), Servings = 2, Seed = seed }).EstimatedTotal;
    return sum / 6;
}
var free = AverageCost(null);
var tight = AverageCost(1200);
Assert(tight < free, $"bütçe etkisi ({tight:0} < {free:0})");

// 8) Kalan yemek (ertesi gün öğle) yalnız saklanabilen akşam yemeğinden olur.
var leftovers = planner.Plan(new MealPlanInput { Preferences = Week(p => p.Leftovers = true), Seed = 11 });
foreach (var slot in leftovers.Slots.Where(s => s.Leftover))
{
    var dinner = leftovers.Slots.First(s => s.Day == slot.Day - 1 && s.Meal == "aksam");
    Assert(slot.Meal == "ogle" && dinner.RecipeId == slot.RecipeId && catalog.Recipes[slot.RecipeId].Keeps, "kalan yemek kuralı");
}

// 9) Paket hesabı.
var kiyma = catalog.Ingredients["kiyma"];
var cover = ShoppingMath.Cover(kiyma, 650, 800);
Assert(cover.BoughtGrams == 800 && cover.Text == "2 × 400 g" && cover.Cost == 640, $"kıyma paketi: {cover}");
var egg = ShoppingMath.Cover(catalog.Ingredients["yumurta"], 4 * 55, 6);
Assert(egg.BoughtGrams == 10 * 55 && egg.Cost == 60, $"yumurta paketi: {egg}");
var tomato = ShoppingMath.Cover(catalog.Ingredients["domates"], 1130, 50);
Assert(tomato.BoughtGrams == 1250 && tomato.Text == "1,25 kg", $"dökme domates: {tomato}");

// 10) Fiyat eşleştirme: kategori, yasaklı kelime, birim ve aykırı değer.
var tomatoPrices = MarketOfferMatcher.Pick(catalog.Ingredients["domates"], new[]
{
    Product("Tukaş Domates Salçası 1.65 Kg", "Salça", ("migros", "136,94 ₺/Kg", 136.94m)),
    Product("Domates 1 Kg", "Sebze", ("bim", "59,90 ₺/Kg", 59.90m), ("migros", "74,95 ₺/Kg", 74.95m)),
    Product("Şeker Domates 250 Gr", "Sebze", ("bim", "199,60 ₺/Kg", 199.6m)),
    Product("Yerli Domates 1 Kg", "Sebze", ("migros", "69,95 ₺/Kg", 69.95m)),
    Product("Domates Paket", "Sebze", ("sok", "3,00 ₺/Adet", 3m)),
});
Assert(tomatoPrices.Count == 2 && tomatoPrices["bim"] == 59.90m && tomatoPrices["migros"] == 69.95m, "domates eşleştirme");
var milk = MarketOfferMatcher.Pick(catalog.Ingredients["sut"], new[]
{
    Product("İçim Süt 1 Lt", "Süt", ("a101", "47,50 ₺/Lt", 47.5m)),
    Product("Sütaş Çilekli Süt 6x180 Ml", "Süt", ("a101", "30,00 ₺/Lt", 30m)),
    Product("Pınar Süt 1 Lt", "Süt", ("a101", "5,00 ₺/Lt", 5m)),
});
Assert(milk["a101"] == 47.5m, "süt: çilekli ve aykırı ucuz fiyat elenmeli");

// 11) Market karşılaştırması ve iki markete bölme.
var snapshot = new MarketPriceSnapshot { Available = true, CheckedAt = DateTime.UtcNow };
snapshot.Branches.Add(new NearbyBranch { Market = "bim", Name = "Moda", DistanceMeters = 300 });
snapshot.Branches.Add(new NearbyBranch { Market = "migros", Name = "Bahariye", DistanceMeters = 500 });
foreach (var ingredient in catalog.Ingredients.Values)
{
    snapshot.Prices[ingredient.Id] = new Dictionary<string, decimal>
    {
        ["bim"] = ingredient.Kind is "veg" or "herb" ? ingredient.Price * 1.4m : ingredient.Price * 0.9m,
        ["migros"] = ingredient.Kind is "veg" or "herb" ? ingredient.Price * 0.8m : ingredient.Price * 1.2m,
    };
}
var priced = planner.Plan(new MealPlanInput { Preferences = Week(), Servings = 2, Seed = 21 }, snapshot);
Assert(priced.Markets.Count == 2 && priced.BestMarket is not null && priced.PriceSource == "live", "market toplamları");
Assert(priced.BestSplit is not null && priced.BestSplit.Saving > 0 && priced.BestSplit.Total < priced.BestMarket!.Total, "iki markete bölme");
Assert(priced.EstimatedTotal == priced.BestMarket!.Total, "toplam en ucuz market");
Assert(priced.Recipes.Values.All(card => card.CostPerPortion > 0 && card.Steps.Length > 0), "tarif kartları");

// 12) Yemek sırası: öğle/akşam katılımcılar arasında döner, kahvaltı ve kalan yemek atanmaz.
MealPlanner.AssignCooks(leftovers, new[] { 38, 39, 40 });
var cooks = leftovers.Slots.Where(s => s.CookUserId is not null).Select(s => s.CookUserId!.Value).ToList();
Assert(cooks.Take(3).SequenceEqual(new[] { 38, 39, 40 }), "yemek sırası");
Assert(leftovers.Slots.Where(s => s.Meal == "kahvalti" || s.Leftover).All(s => s.CookUserId is null), "kahvaltıya aşçı atanmaz");

// 13) Performans: 21 öğün, 4 kişi.
var watch = Stopwatch.StartNew();
for (var i = 0; i < 5; i++) planner.Plan(new MealPlanInput { Preferences = Week(), Servings = 4, Seed = 100 + i }, snapshot);
watch.Stop();
Assert(watch.ElapsedMilliseconds < 5000, $"performans: 5 plan {watch.ElapsedMilliseconds} ms");

// 14) Tarif kartı: her tarif her yönteminde açık yer tutucu bırakmadan çizilir.
var gramSteps = new List<string>();
foreach (var recipe in catalog.Recipes.Values)
foreach (var method in RecipeRenderer.AvailableMethods(recipe, null))
foreach (var servings in new[] { 1, 2, 4 })
{
    var card = ShoppingCalculator.Card(catalog, recipe, servings, method);
    Assert(card.Steps.All(s => !s.Contains('{') && !s.Contains('}')), $"{recipe.Id}/{method}: açık yer tutucu");
    Assert(card.Items.All(i => !string.IsNullOrWhiteSpace(i.Amount)), $"{recipe.Id}: boş miktar");
    if (servings == 2) gramSteps.AddRange(card.Steps.Where(s => System.Text.RegularExpressions.Regex.IsMatch(s, @"\d+ g\b")).Select(s => recipe.Id + ": " + s));
}
if (args.Contains("--grams")) Console.WriteLine(string.Join("\n", gramSteps));
var pilaf = ShoppingCalculator.Card(catalog, catalog.Recipes["pirinc-pilavi"], 4, "ocak");
Assert(pilaf.Steps.Any(s => s.Contains("su bardağı")), "pilav suyu su bardağıyla: " + string.Join(" / ", pilaf.Steps));
foreach (var id in new[] { "mercimek-corbasi", "pirinc-pilavi", "izmir-kofte", "pankek" })
{
    var card = ShoppingCalculator.Card(catalog, catalog.Recipes[id], 4, RecipeRenderer.PickMethod(catalog.Recipes[id], null, null));
    Console.WriteLine($"  [{card.Name}, 4 kişi] " + string.Join("; ", card.Items.Select(i => $"{i.Name}: {i.Amount}")));
    Console.WriteLine("     " + string.Join("\n     ", card.Steps));
}

Console.WriteLine($"Meal planner smoke tests passed. (5 plan {watch.ElapsedMilliseconds} ms; serbest ort. {free:0} TL, 1200 TL bütçeli ort. {tight:0} TL)");
foreach (var group in a.Slots.GroupBy(s => s.Day))
    Console.WriteLine($"  {MealPlanner.DayName(group.Key),-10} " + string.Join(" | ", group.Select(s => catalog.Recipes[s.RecipeId].Name + (s.SideId is null ? "" : " + " + catalog.Recipes[s.SideId].Name) + (s.Leftover ? " (dünden)" : ""))));
var bases = a.Slots.Where(s => s.Meal != "kahvalti").Select(s => catalog.Recipes[s.RecipeId].Base ?? (s.SideId is null ? null : catalog.Recipes[s.SideId].Base)).Where(x => x is not null).GroupBy(x => x).ToDictionary(g => g.Key!, g => g.Count());
Assert(bases.Values.All(count => count <= 3), "taban tekrarı: " + string.Join(",", bases.Select(kv => kv.Key + "=" + kv.Value)));
var animal = a.Slots.Count(s => s.Meal != "kahvalti" && catalog.Recipes[s.RecipeId].IsAnimalMain);
Assert(animal >= 3, $"dengeli planda et/tavuk/balık ({animal})");
Console.WriteLine($"Tahmini toplam: {a.EstimatedTotal:0} TL, liste {a.Shopping.Count} kalem. Notlar: {string.Join(" / ", a.Notes)}");

static MarketProduct Product(string title, string category, params (string Market, string Unit, decimal Value)[] offers) => new()
{
    Title = title,
    MainCategory = category,
    Offers = offers.Select(offer => new MarketOffer { Market = offer.Market, UnitPrice = offer.Unit, UnitPriceValue = offer.Value }).ToList(),
};

static void Assert(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
