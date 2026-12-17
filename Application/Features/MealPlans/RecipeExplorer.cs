namespace Application.Features.MealPlans;

/// <summary>Mutfak ve mutfak aleti sözlüğü: istemci, yönetim ekranı ve planlayıcı aynı listeyi kullanır.</summary>
public static class MealVocabulary
{
    public static readonly (string Id, string Label)[] Cuisines =
    {
        ("turk", "Türk mutfağı"),
        ("italyan", "İtalyan"),
        ("meksika", "Meksika"),
        ("asya", "Uzak Doğu"),
        ("hint", "Hint"),
        ("ortadogu", "Orta Doğu"),
        ("akdeniz", "Akdeniz & Yunan"),
        ("amerikan", "Amerikan"),
        ("sokak", "Sokak lezzetleri"),
    };

    public static readonly (string Id, string Label)[] Equipment =
    {
        ("firin", "Fırın"),
        ("airfryer", "Airfryer"),
        ("thermomix", "Thermomix"),
        ("duduklu", "Düdüklü tencere"),
        ("blender", "Blender / rondo"),
        ("mikser", "Mikser"),
    };

    public static readonly string[] Types = { "kahvalti", "corba", "ana", "yan", "tatli" };

    /// <summary>"Evde en çok ne yenir?" seçenekleri (tarifin protein grubu).</summary>
    public static readonly (string Id, string Label)[] Proteins =
    {
        ("tavuk", "Tavuk"),
        ("kiyma", "Kıyma / köfte"),
        ("et", "Et (kuşbaşı)"),
        ("balik", "Balık"),
        ("bakliyat", "Bakliyat"),
        ("yumurta", "Yumurta"),
        ("sebze", "Sebze yemekleri"),
    };

    /// <summary>Sevilen yemek tabanları. "durum" lavaş ve ekmek arası yemekleri kapsar.</summary>
    public static readonly (string Id, string Label)[] Bases =
    {
        ("pilav", "Pilav"),
        ("makarna", "Makarna"),
        ("bulgur", "Bulgur"),
        ("durum", "Dürüm / ekmek arası"),
        ("patates", "Patates"),
    };

    public static bool IsProtein(string? id) => Proteins.Any(item => item.Id == id);
    public static bool IsBase(string? id) => Bases.Any(item => item.Id == id);

    /// <summary>Tarifin tabanını tercih listesindeki tabana çevirir (lavas/ekmek → durum).</summary>
    public static string? BaseGroup(string? recipeBase) => recipeBase is "lavas" or "ekmek" ? "durum" : recipeBase;

    public static bool IsCuisine(string? id) => Cuisines.Any(item => item.Id == id);
    public static bool IsEquipment(string? id) => Equipment.Any(item => item.Id == id);
    public static string CuisineLabel(string id) => Cuisines.FirstOrDefault(item => item.Id == id).Label ?? id;
}

/// <summary>Planın dışındaki tarif işleri: tat testi, "bugün ne pişirsem" önerisi, tarif tarama.</summary>
public static class RecipeExplorer
{
    /// <summary>Diyet, alerji ve sevilmeyen malzeme/tarif kurallarına uyuyor mu? Alet kuralı ayrıca istenir.</summary>
    public static bool Fits(MealRecipe recipe, FoodPreferences prefs, bool checkEquipment)
    {
        if (prefs.DislikedRecipeIds.Contains(recipe.Id)) return false;
        if (recipe.Ingredients.Any(item => !item.Optional && prefs.DislikedIngredientIds.Contains(item.IngredientId))) return false;
        if (recipe.Allergens.Overlaps(prefs.Allergens)) return false;
        if (checkEquipment && !RecipeRenderer.CanMake(recipe, prefs.Equipment)) return false;
        return prefs.Diet switch
        {
            "vejetaryen" => recipe.IsVegetarian,
            "pesketaryen" => recipe.IsPescatarian,
            _ => true,
        };
    }

    /// <summary>
    /// Tat testi için daha önce oylanmamış, birbirinden farklı tarifler: mutfaklar ve türler sırayla dolaşılır,
    /// aynı ana malzemeden (kıyma, tavuk, makarna…) art arda iki tarif gelmez.
    /// </summary>
    public static List<MealRecipe> Quiz(MealCatalog catalog, FoodPreferences prefs, int count, int seed)
    {
        var rated = prefs.LikedRecipeIds.Concat(prefs.DislikedRecipeIds).ToHashSet();
        var random = new Random(seed);
        var pool = catalog.Recipes.Values
            .Where(recipe => recipe.Type != "yan" && !rated.Contains(recipe.Id) && Fits(recipe, prefs, checkEquipment: false))
            .OrderBy(_ => random.Next())
            .ToList();

        // Önce kullanıcının seçtiği mutfaklar, sonra diğerleri; türler arasında ana yemek ağırlıklı.
        var cuisineOrder = prefs.Cuisines.Concat(MealVocabulary.Cuisines.Select(item => item.Id)).Distinct().ToList();
        var typeOrder = new[] { "ana", "ana", "tatli", "ana", "kahvalti", "ana", "corba" };
        var picked = new List<MealRecipe>();
        var usedKeys = new HashSet<string>();
        var round = 0;
        while (picked.Count < count && pool.Count > 0 && round < count * 6)
        {
            var cuisine = cuisineOrder[round % cuisineOrder.Count];
            var type = typeOrder[round % typeOrder.Length];
            round++;
            var candidate = pool.FirstOrDefault(recipe => recipe.Cuisine == cuisine && recipe.Type == type && !usedKeys.Contains(KeyOf(recipe)))
                ?? pool.FirstOrDefault(recipe => recipe.Cuisine == cuisine && !usedKeys.Contains(KeyOf(recipe)));
            if (candidate is null) continue;
            picked.Add(candidate);
            pool.Remove(candidate);
            usedKeys.Add(KeyOf(candidate));
            if (usedKeys.Count > 6) usedKeys.Clear();
        }
        // Çeşit tükenirse kalanlardan tamamla.
        picked.AddRange(pool.Take(count - picked.Count));
        return picked;
    }

    private static decimal Importance(MealIngredient ingredient) => ingredient.Kind switch
    {
        "red" or "poultry" or "fish" => 2.5m,
        "egg" or "legume" => 1.5m,
        "fat" or "herb" or "other" or "spice" => 0.4m,
        _ when ingredient.Id is "sogan" or "sarimsak" => 0.4m,
        _ => 1m,
    };

    private static string KeyOf(MealRecipe recipe) =>
        recipe.Type == "tatli" ? "tatli:" + recipe.Ingredients.FirstOrDefault()?.IngredientId : recipe.Base ?? recipe.ProteinKind;

    /// <summary>
    /// Evdekilerle yapılabilecek tarifler. Baharat, tuz, şeker, su ve isteğe bağlı malzemeler evde sayılır.
    /// Bugün seçilen malzemelerden en az biri kullanılmalı; eksik sayısı ve eksiklerin tahmini tutarıyla sıralanır.
    /// </summary>
    public static List<PantrySuggestion> Suggest(MealCatalog catalog, FoodPreferences prefs, SuggestRequest request)
    {
        var today = request.Have.Where(catalog.Ingredients.ContainsKey).ToHashSet();
        var have = today.Concat(prefs.Pantry).ToHashSet();
        var servings = Math.Clamp(request.Servings, 1, 12);
        var maxMissing = Math.Clamp(request.MaxMissing, 0, 5);
        var results = new List<PantrySuggestion>();

        foreach (var recipe in catalog.Recipes.Values)
        {
            if (request.Type is { Length: > 0 } type ? recipe.Type != type : recipe.Type is "yan") continue;
            if (request.Meal is { Length: > 0 } meal && !recipe.Meals.Contains(meal)) continue;
            if (!Fits(recipe, prefs, checkEquipment: true)) continue;
            if (request.MaxMinutes is int limit && RecipeRenderer.MinutesFor(recipe, RecipeRenderer.PickMethod(recipe, prefs.Equipment, null)) > limit) continue;

            var uses = new List<string>();
            var missing = new List<PantryMissing>();
            decimal usedGrams = 0, totalGrams = 0, todayGrams = 0;
            foreach (var item in recipe.Ingredients.GroupBy(item => item.IngredientId).Select(group => (Id: group.Key, Grams: group.Sum(x => x.Grams), Optional: group.All(x => x.Optional))))
            {
                var ingredient = catalog.Ingredients[item.Id];
                if (ingredient.Staple || ingredient.Free) continue;
                // Önem ağırlığı: et/tavuk/balık tarifin yıldızıdır, soğan-sarımsak ve yağ yardımcıdır.
                var weight = item.Grams * Importance(ingredient);
                totalGrams += weight;
                if (have.Contains(item.Id))
                {
                    usedGrams += weight;
                    if (today.Contains(item.Id))
                    {
                        uses.Add(ingredient.Name);
                        todayGrams += weight;
                    }
                    continue;
                }
                if (item.Optional) continue;
                var grams = item.Grams * servings;
                missing.Add(new PantryMissing
                {
                    IngredientId = item.Id,
                    Name = ingredient.Name,
                    Amount = RecipeRenderer.Format(ingredient, grams).List,
                    Cost = ShoppingMath.Round2(grams / (ingredient.Unit == "adet" ? Math.Max(1, ingredient.GramsPerUnit) : 1000m) * ingredient.Price),
                });
            }
            // Seçilen malzeme tarifte yalnız süs gibi kalıyorsa (bir parça soğan) önerme.
            var todayShare = totalGrams > 0 ? todayGrams / totalGrams : 0;
            if (uses.Count == 0 || todayShare < 0.25m || missing.Count > maxMissing) continue;

            var method = RecipeRenderer.PickMethod(recipe, prefs.Equipment, null);
            results.Add(new PantrySuggestion
            {
                RecipeId = recipe.Id,
                Name = recipe.Name,
                Type = recipe.Type,
                Cuisine = recipe.Cuisine,
                Minutes = RecipeRenderer.MinutesFor(recipe, method),
                Method = method,
                Img = recipe.Img,
                Uses = uses,
                Missing = missing,
                MissingCost = missing.Sum(item => item.Cost),
                Coverage = totalGrams > 0 ? Math.Round(usedGrams / totalGrams, 2) : 0,
                TodayShare = Math.Round(todayShare, 2),
                Liked = prefs.LikedRecipeIds.Contains(recipe.Id),
            });
        }

        return results
            .OrderBy(item => item.Missing.Count > 0)
            .ThenByDescending(item => item.TodayShare - 0.15m * item.Missing.Count + (item.Liked ? 0.1m : 0))
            .ThenByDescending(item => item.Coverage)
            .ThenBy(item => item.Minutes)
            .Take(Math.Clamp(request.Limit, 1, 60))
            .ToList();
    }

    /// <summary>Tarif listesinde gösterilen kısa özet.</summary>
    public static RecipeSummary Summary(MealRecipe recipe, ICollection<string>? equipment, FoodPreferences? prefs = null) => new()
    {
        Id = recipe.Id,
        Name = recipe.Name,
        Type = recipe.Type,
        Cuisine = recipe.Cuisine,
        Difficulty = recipe.Difficulty,
        Minutes = RecipeRenderer.MinutesFor(recipe, RecipeRenderer.PickMethod(recipe, equipment, null)),
        WaitHours = recipe.WaitHours,
        Img = recipe.Img,
        Methods = RecipeRenderer.AvailableMethods(recipe, null),
        Vegetarian = recipe.IsVegetarian,
        Kcal = Math.Round(recipe.KcalPerPortion),
        Liked = prefs?.LikedRecipeIds.Contains(recipe.Id) ?? false,
    };
}

public sealed class SuggestRequest
{
    /// <summary>Bugün elde olan malzemeler.</summary>
    public List<string> Have { get; set; } = new();
    public int Servings { get; set; } = 1;
    /// <summary>kahvalti, ogle, aksam; boşsa hepsi.</summary>
    public string? Meal { get; set; }
    /// <summary>ana, corba, kahvalti, tatli; boşsa yan yemek dışındakiler.</summary>
    public string? Type { get; set; }
    public int? MaxMinutes { get; set; }
    public int MaxMissing { get; set; } = 2;
    public int Limit { get; set; } = 30;
    /// <summary>Seçilenler "evde genelde bulunur" listesine de kaydedilsin.</summary>
    public bool SavePantry { get; set; }
}

public sealed class PantrySuggestion
{
    public string RecipeId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Cuisine { get; set; } = "turk";
    public int Minutes { get; set; }
    public string Method { get; set; } = "ocak";
    public bool Img { get; set; }
    public List<string> Uses { get; set; } = new();
    public List<PantryMissing> Missing { get; set; } = new();
    public decimal MissingCost { get; set; }
    public decimal Coverage { get; set; }
    /// <summary>Bugün seçilen malzemelerin tarifteki ağırlık payı.</summary>
    public decimal TodayShare { get; set; }
    public bool Liked { get; set; }
}

public sealed class PantryMissing
{
    public string IngredientId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Amount { get; set; } = string.Empty;
    public decimal Cost { get; set; }
}

public sealed class RecipeSummary
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Cuisine { get; set; } = "turk";
    public string Difficulty { get; set; } = "kolay";
    public int Minutes { get; set; }
    public decimal WaitHours { get; set; }
    public bool Img { get; set; }
    public List<string> Methods { get; set; } = new();
    public bool Vegetarian { get; set; }
    public decimal Kcal { get; set; }
    public bool Liked { get; set; }
}
