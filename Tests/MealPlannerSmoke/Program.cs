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

// 13b) Tatlı, mutfak tercihi, sevilen/sevilmeyen tarif, mevsim.
Assert(catalog.Recipes.Values.Count(r => r.Type == "tatli") >= 15, "tatlı sayısı");
Assert(catalog.Recipes.Values.Count(r => r.Cuisine != "turk") >= 40, "dünya mutfağı sayısı");
var sweet = planner.Plan(new MealPlanInput { Preferences = Week(p => p.DessertsPerWeek = 2), Seed = 5, Month = 6 });
var desserts = sweet.Slots.Where(s => s.Meal == MealSlots.Dessert).ToList();
Assert(desserts.Count == 2 && desserts.All(s => catalog.Recipes[s.RecipeId].Type == "tatli"), "haftada 2 tatlı");
Assert(sweet.Slots.Where(s => s.Meal != MealSlots.Dessert).All(s => catalog.Recipes[s.RecipeId].Type != "tatli"), "tatlı yalnız tatlı öğününde");
var winter = Enumerable.Range(1, 6).Select(seed => planner.Plan(new MealPlanInput { Preferences = Week(p => p.DessertsPerWeek = 3), Seed = seed, Month = 12 }))
    .SelectMany(r => r.Slots).Where(s => s.Meal == MealSlots.Dessert).ToList();
Assert(winter.All(s => catalog.Recipes[s.RecipeId].Ingredients.All(i => i.Optional || i.IngredientId != "cilek")), "kışın çilekli tatlı gelmez");
var world = planner.Plan(new MealPlanInput { Preferences = Week(p => p.Cuisines = new() { "meksika", "asya" }), Seed = 8 });
var worldCuisines = world.Slots.Select(s => catalog.Recipes[s.RecipeId].Cuisine).ToList();
Assert(worldCuisines.Contains("meksika") && worldCuisines.Contains("asya"), "seçilen mutfaklar planda: " + string.Join(",", worldCuisines.Distinct()));
var noMenemen = Enumerable.Range(1, 10).All(seed => planner.Plan(new MealPlanInput { Preferences = Week(p => p.DislikedRecipeIds = new() { "menemen" }), Seed = seed }).Slots.All(s => s.RecipeId != "menemen"));
Assert(noMenemen, "sevilmeyen tarif gelmez");
var likedCount = Enumerable.Range(1, 10).Count(seed => planner.Plan(new MealPlanInput { Preferences = Week(p => p.LikedRecipeIds = new() { "tavuk-kori" }), Seed = seed }).Slots.Any(s => s.RecipeId == "tavuk-kori"));
Assert(likedCount >= 7, $"sevilen tarif çoğu planda ({likedCount}/10)");
var airOnly = planner.Plan(new MealPlanInput { Preferences = Week(p => p.Equipment = new() { "airfryer" }), Seed = 4 });
Assert(airOnly.Slots.All(s => RecipeRenderer.CanMake(catalog.Recipes[s.RecipeId], new[] { "airfryer" })), "fırın yoksa fırın-only tarif gelmez");
Console.WriteLine($"  Dünya planı: {string.Join(", ", world.Slots.Where(s => catalog.Recipes[s.RecipeId].Cuisine != "turk").Select(s => catalog.Recipes[s.RecipeId].Name))}");
Console.WriteLine($"  Tatlılar (haziran): {string.Join(", ", desserts.Select(s => catalog.Recipes[s.RecipeId].Name))}; (aralık): {string.Join(", ", winter.Select(s => catalog.Recipes[s.RecipeId].Name).Distinct())}");

// 13e) Öğrenci evi: tavuk ve kıyma ağırlıklı, pilav seven bir ev.
Assert(catalog.Recipes["tavuk-sote"].ProteinGroup == "tavuk" && catalog.Recipes["kofte-ekmek"].ProteinGroup == "kiyma" && catalog.Recipes["ton-makarna"].ProteinGroup == "balik", "protein grupları");
FoodPreferences Student(Action<FoodPreferences>? change = null) => Week(p =>
{
    p.Days = Enumerable.Range(0, 7).Select(day => new PlanDay { Day = day, Meals = new() { "ogle", "aksam" } }).ToList();
    p.Styles = new() { "ekonomik" };
    change?.Invoke(p);
});
(double Chicken, double Mince, double Fish, double Pilav, int Tuna) Mix(Func<int, MealPlanResult> run)
{
    double chicken = 0, mince = 0, fish = 0, pilav = 0, total = 0; var tuna = 0;
    for (var seed = 1; seed <= 12; seed++)
    {
        var result = run(seed);
        foreach (var slot in result.Slots)
        {
            var recipe = catalog.Recipes[slot.RecipeId];
            if (recipe.Type != "ana") continue;
            total++;
            if (recipe.ProteinGroup == "tavuk") chicken++;
            if (recipe.ProteinGroup == "kiyma") mince++;
            if (recipe.ProteinGroup == "balik") fish++;
            if (recipe.Base == "pilav" || slot.SideId == "pirinc-pilavi") pilav++;
            if (recipe.Id == "ton-makarna") tuna++;
        }
    }
    return (chicken / total, mince / total, fish / total, pilav / total, tuna);
}
foreach (var (label, budget, economic) in new (string, decimal?, bool)[] { ("bütçesiz", null, false), ("ekonomik", null, true), ("bütçe 2500", 2500m, false), ("bütçe 1500+ekonomik", 1500m, true) })
{
    var mixA = Mix(seed => planner.Plan(new MealPlanInput { Preferences = Student(p => { p.WeeklyBudget = budget; p.Styles = economic ? new() { "ekonomik" } : new(); }), Servings = 4, Seed = seed }));
    var mixB = Mix(seed => planner.Plan(new MealPlanInput { Preferences = Student(p => { p.WeeklyBudget = budget; p.Styles = economic ? new() { "ekonomik" } : new(); p.FavoriteProteins = new() { "tavuk", "kiyma" }; p.FavoriteBases = new() { "pilav" }; }), Servings = 4, Seed = seed }));
    Console.WriteLine($"  [{label}] seçimsiz: tavuk %{mixA.Chicken * 100:0} kıyma %{mixA.Mince * 100:0} balık %{mixA.Fish * 100:0} pilav %{mixA.Pilav * 100:0} ton {mixA.Tuna} || favorili: tavuk %{mixB.Chicken * 100:0} kıyma %{mixB.Mince * 100:0} balık %{mixB.Fish * 100:0} pilav %{mixB.Pilav * 100:0} ton {mixB.Tuna}");
}
var plain = Mix(seed => planner.Plan(new MealPlanInput { Preferences = Student(), Servings = 4, Seed = seed }));
var student = Mix(seed => planner.Plan(new MealPlanInput { Preferences = Student(p => { p.FavoriteProteins = new() { "tavuk", "kiyma" }; p.FavoriteBases = new() { "pilav" }; }), Servings = 4, Seed = seed }));
Console.WriteLine($"  Öğrenci evi (seçimsiz): tavuk %{plain.Chicken * 100:0}, kıyma %{plain.Mince * 100:0}, balık %{plain.Fish * 100:0}, pilavlı %{plain.Pilav * 100:0}, ton makarna {plain.Tuna}/12 plan");
Console.WriteLine($"  Öğrenci evi (tavuk+kıyma+pilav): tavuk %{student.Chicken * 100:0}, kıyma %{student.Mince * 100:0}, balık %{student.Fish * 100:0}, pilavlı %{student.Pilav * 100:0}, ton makarna {student.Tuna}/12 plan");
Assert(student.Chicken + student.Mince >= 0.6, "tavuk+kıyma seçilince ana yemeklerin çoğu tavuk/kıyma");
Assert(student.Pilav >= 0.3, "pilav seçilince pilav sık gelir");
Assert(student.Tuna <= 2 && student.Fish <= 0.08, "seçilmeyen balık geri planda");
var lastWeek = planner.Plan(new MealPlanInput { Preferences = Student(), Servings = 4, Seed = 1 });
var lastIds = lastWeek.Slots.Select(s => s.RecipeId).ToHashSet();
var thisWeek = planner.Plan(new MealPlanInput { Preferences = Student(), Servings = 4, Seed = 2, RecentRecipeIds = lastIds });
var repeated = thisWeek.Slots.Count(s => lastIds.Contains(s.RecipeId) && catalog.Recipes[s.RecipeId].Type == "ana");
Console.WriteLine($"  Geçen haftayla tekrar eden ana yemek: {repeated}/{thisWeek.Slots.Count}");
Assert(repeated <= 3, "geçen haftanın yemekleri tekrar etmez");
var inferred = MealPlanner.Favorites(catalog, Week(p => p.LikedRecipeIds = new() { "tavuk-sote", "tavuk-tantuni", "tavuklu-pilav", "menemen" }));
Assert(inferred.Proteins.Contains("tavuk"), "tat testinden tavuk sevgisi çıkarılır");
var sample = planner.Plan(new MealPlanInput { Preferences = Student(p => { p.FavoriteProteins = new() { "tavuk", "kiyma" }; p.FavoriteBases = new() { "pilav" }; }), Servings = 4, Seed = 3 });
Console.WriteLine("  Örnek öğrenci haftası: " + string.Join(" | ", sample.Slots.Select(s => catalog.Recipes[s.RecipeId].Name + (s.SideId is null ? "" : " + " + catalog.Recipes[s.SideId].Name))));

// 13c) Tat testi: oylanmamış, çeşitli, diyete uygun.
var quizPrefs = Week(p => { p.Diet = "vejetaryen"; p.LikedRecipeIds = new() { "menemen" }; p.DislikedRecipeIds = new() { "falafel" }; });
var quiz = RecipeExplorer.Quiz(catalog, quizPrefs, 12, 1);
Assert(quiz.Count == 12 && quiz.Select(r => r.Id).Distinct().Count() == 12, "tat testi 12 farklı tarif");
Assert(quiz.All(r => r.IsVegetarian && r.Id is not ("menemen" or "falafel")), "tat testi diyete uyar, oylananı sormaz");
Assert(quiz.Select(r => r.Cuisine).Distinct().Count() >= 5, "tat testi en az 5 mutfak: " + string.Join(",", quiz.Select(r => r.Cuisine)));
Console.WriteLine("  Tat testi: " + string.Join(", ", quiz.Select(r => r.Name)));

// 13d) Bugün ne pişirsem: tavuk + kabak + soğan elde, yağ ve salça evde.
var pantryPrefs = Week(p => { p.Pantry = new() { "aycicek-yagi", "zeytinyagi", "salca", "un" }; p.Equipment = new() { "firin", "airfryer" }; });
var ideas = RecipeExplorer.Suggest(catalog, pantryPrefs, new SuggestRequest { Have = new() { "tavuk-gogus", "kabak", "sogan", "yogurt" }, Servings = 2 });
Assert(ideas.Count > 0 && ideas.All(i => i.Missing.Count <= 2 && i.Uses.Count > 0), "öneri: en çok 2 eksik, en az bir seçili malzeme");
Assert(ideas.First().Missing.Count == 0 || ideas.All(i => i.Missing.Count > 0), "hazır olanlar önce");
Assert(ideas.Where(i => i.Missing.Count > 0).All(i => i.MissingCost > 0), "eksiklerin tutarı");
Console.WriteLine("  Öneriler: " + string.Join(" | ", ideas.Take(6).Select(i => $"{i.Name} (eksik: {(i.Missing.Count == 0 ? "yok" : string.Join(", ", i.Missing.Select(m => m.Name)) + $" ~{i.MissingCost:0} TL")})")));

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
foreach (var id in (args.Length > 1 ? args.Skip(1).ToArray() : new[] { "mercimek-corbasi", "pirinc-pilavi", "izmir-kofte", "pankek" }))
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
