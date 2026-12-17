using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Application.Features.MealPlans;

/// <summary>Malzeme kataloğu kaydı. Fiyatlar kg / lt / adet başınadır.</summary>
public sealed class MealIngredient
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    /// <summary>red, poultry, fish, egg, dairy, legume, grain, veg, herb, fruit, fat, nut, spice, other</summary>
    public string Kind { get; set; } = "other";
    public string Aisle { get; set; } = "Diğer";
    /// <summary>kg, lt veya adet.</summary>
    public string Unit { get; set; } = "kg";
    /// <summary>Adet ile satılan ürünlerde bir adedin yaklaşık gramı.</summary>
    public decimal GramsPerUnit { get; set; }
    /// <summary>Paket boyları: kg/lt ürünlerde gram, adet ürünlerde adet sayısı.</summary>
    public int[] Packs { get; set; } = Array.Empty<int>();
    /// <summary>Tartıyla (dökme) satılıyor mu?</summary>
    public bool Loose { get; set; }
    /// <summary>Tahmini birim fiyat (TL / kg, lt veya adet).</summary>
    public decimal Price { get; set; }
    /// <summary>100 g başına protein (g).</summary>
    public decimal Protein { get; set; }
    /// <summary>100 g başına kalori.</summary>
    public decimal Kcal { get; set; }
    public int ShelfDays { get; set; } = 30;
    public string[] Allergens { get; set; } = Array.Empty<string>();
    /// <summary>Tuz, baharat gibi çoğu evde bulunan ürünler. Alışveriş listesinde ayrı gösterilir.</summary>
    public bool Staple { get; set; }
    public MarketSearchRule Search { get; set; } = new();
    /// <summary>Ücretsiz/hesaba katılmayan malzeme (su). Alışveriş listesine girmez.</summary>
    public bool Free { get; set; }
    /// <summary>Mevsim ayları (1-12). Boşsa her mevsim bulunur.</summary>
    public int[] Season { get; set; } = Array.Empty<int>();
    /// <summary>Ev ölçüleri: su bardağı, yemek kaşığı, adet...</summary>
    public IngredientMeasure Measure { get; set; } = new();

    [JsonIgnore] public bool IsMeat => Kind is "red" or "poultry";
    [JsonIgnore] public bool IsAnimal => Kind is "red" or "poultry" or "fish";
}

/// <summary>Market Fiyatı aramasında ürünü tanıma kuralı.</summary>
public sealed class MarketSearchRule
{
    public string Q { get; set; } = string.Empty;
    public string[] Cat { get; set; } = Array.Empty<string>();
    /// <summary>Her kural ürün adında geçmeli; "a|b" seçeneklerden birinin geçmesi yeterli.</summary>
    public string[] Must { get; set; } = Array.Empty<string>();
    public string[] Not { get; set; } = Array.Empty<string>();
}

/// <summary>Ekipmana göre alternatif yapılış (airfryer, thermomix, düdüklü, fırın, ocak).</summary>
public sealed class RecipeMethod
{
    public int? Minutes { get; set; }
    public string[] Steps { get; set; } = Array.Empty<string>();
}

public sealed class MealRecipe
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    /// <summary>kahvalti, ana, corba, yan, tatli</summary>
    public string Type { get; set; } = "ana";
    /// <summary>turk, italyan, meksika, asya, hint, ortadogu, akdeniz, amerikan, sokak</summary>
    public string Cuisine { get; set; } = "turk";
    /// <summary>kolay, orta</summary>
    public string Difficulty { get; set; } = "kolay";
    /// <summary>Pişirme dışında bekleme (buzdolabı, ıslatma hariç) saati; tatlılarda soğuma.</summary>
    public decimal WaitHours { get; set; }
    /// <summary>Uygulamada fotoğrafı var mı (damak zevki testi için).</summary>
    public bool Img { get; set; }
    /// <summary>Ana yapılış dışındaki alternatifler; anahtar ekipman kimliği.</summary>
    public Dictionary<string, RecipeMethod> Methods { get; set; } = new();
    public string[] Meals { get; set; } = Array.Empty<string>();
    public int Minutes { get; set; }
    public string[] Styles { get; set; } = Array.Empty<string>();
    public bool Keeps { get; set; }
    public bool Soak { get; set; }
    public string[] Equip { get; set; } = Array.Empty<string>();
    public string[] Sides { get; set; } = Array.Empty<string>();
    /// <summary>JSON kaynağında [malzemeId, porsiyon başına gram, "opt"?]</summary>
    public List<JsonElement[]> Items { get; set; } = new();
    /// <summary>Kaynaktan (JSON ya da veritabanı) okunan malzeme satırları.</summary>
    [JsonIgnore] public List<RecipeItem> SourceItems { get; set; } = new();
    public string[] Steps { get; set; } = Array.Empty<string>();

    [JsonIgnore] public IReadOnlyList<RecipeItem> Ingredients { get; internal set; } = Array.Empty<RecipeItem>();
    /// <summary>Ana yapılışın ekipmanı: fırın gerekiyorsa "firin", yoksa "ocak".</summary>
    [JsonIgnore] public string MainMethod => Equip.Contains("airfryer") ? "airfryer" : Equip.Contains("firin") ? "firin" : "ocak";
    [JsonIgnore] public decimal ProteinPerPortion { get; internal set; }
    [JsonIgnore] public decimal KcalPerPortion { get; internal set; }
    [JsonIgnore] public decimal VegGramsPerPortion { get; internal set; }
    /// <summary>Ana protein kaynağı: red, poultry, fish, legume, egg, dairy, veg.</summary>
    [JsonIgnore] public string ProteinKind { get; internal set; } = "veg";
    /// <summary>Yemeğin tabanı (makarna, pilav, bulgur, lavas); aynı tabanın haftada çok tekrarını önlemek için.</summary>
    [JsonIgnore] public string? Base { get; internal set; }
    /// <summary>Kullanıcıya gösterilen protein grubu: tavuk, kiyma, et, balik, bakliyat, yumurta, sebze.</summary>
    [JsonIgnore] public string ProteinGroup { get; internal set; } = "sebze";
    [JsonIgnore] public bool IsAnimalMain => ProteinKind is "red" or "poultry" or "fish";
    [JsonIgnore] public bool IsVegetarian { get; internal set; }
    [JsonIgnore] public bool IsPescatarian { get; internal set; }
    [JsonIgnore] public HashSet<string> Allergens { get; internal set; } = new();
}

/// <param name="Optional">Süs/isteğe bağlı malzeme; "evde ne var" önerisinde eksik sayılmaz.</param>
public sealed record RecipeItem(string IngredientId, decimal Grams, bool Optional = false);

/// <summary>Tarif ve malzeme verisi. Uygulama içine gömülü JSON dosyalarından bir kez yüklenir.</summary>
public sealed class MealCatalog
{
    private static readonly Lazy<MealCatalog> DefaultCatalog = new(() => Load(
        ReadResource("ingredients.json"),
        ReadRecipeResources()));

    public static MealCatalog Default => DefaultCatalog.Value;

    public IReadOnlyDictionary<string, MealIngredient> Ingredients { get; }
    public IReadOnlyDictionary<string, MealRecipe> Recipes { get; }
    /// <summary>Esnek yüklemede atlanan tariflerin sebepleri.</summary>
    public IReadOnlyList<string> Problems { get; private init; } = Array.Empty<string>();

    private MealCatalog(Dictionary<string, MealIngredient> ingredients, Dictionary<string, MealRecipe> recipes)
    {
        Ingredients = ingredients;
        Recipes = recipes;
    }

    public static MealCatalog Load(string ingredientsJson, params string[] recipeJsonFiles)
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var ingredients = (JsonSerializer.Deserialize<List<MealIngredient>>(ingredientsJson, options) ?? new())
            .ToDictionary(item => item.Id, StringComparer.Ordinal);
        var recipes = new Dictionary<string, MealRecipe>(StringComparer.Ordinal);
        foreach (var json in recipeJsonFiles)
        {
            foreach (var recipe in JsonSerializer.Deserialize<List<MealRecipe>>(json, options) ?? new())
            {
                if (!recipes.TryAdd(recipe.Id, recipe))
                    throw new InvalidOperationException($"Tarif kimliği iki kez kullanılmış: {recipe.Id}");
            }
        }

        foreach (var recipe in recipes.Values)
        {
            recipe.SourceItems = recipe.Items.Select(pair => new RecipeItem(
                pair[0].GetString() ?? string.Empty,
                pair[1].GetDecimal(),
                pair.Length > 2 && pair[2].ValueKind == JsonValueKind.String && pair[2].GetString() == "opt")).ToList();
        }

        return Build(ingredients.Values, recipes.Values);
    }

    /// <summary>Malzeme ve tariflerden kataloğu kurar; hesaplanan alanları doldurur ve tutarlılığı denetler.</summary>
    /// <param name="strict">true ise hatalı tarif istisna fırlatır; false ise atlanır ve <see cref="Problems"/> listesine yazılır.</param>
    public static MealCatalog Build(IEnumerable<MealIngredient> ingredientList, IEnumerable<MealRecipe> recipeList, bool strict = true)
    {
        var problems = new List<string>();
        var ingredients = ingredientList.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var recipes = new Dictionary<string, MealRecipe>(StringComparer.Ordinal);
        foreach (var recipe in recipeList)
        {
            if (!recipes.TryAdd(recipe.Id, recipe))
                throw new InvalidOperationException($"Tarif kimliği iki kez kullanılmış: {recipe.Id}");
        }

        if (!strict)
        {
            foreach (var recipe in recipes.Values.ToList())
            {
                try
                {
                    CheckItems(recipe, ingredients);
                    recipe.Ingredients = recipe.SourceItems;
                    RecipeRenderer.Validate(recipe, ingredients);
                }
                catch (InvalidOperationException error)
                {
                    problems.Add(error.Message);
                    recipes.Remove(recipe.Id);
                }
            }
            foreach (var recipe in recipes.Values)
                recipe.Sides = recipe.Sides.Where(recipes.ContainsKey).ToArray();
        }

        foreach (var recipe in recipes.Values)
        {
            CheckItems(recipe, ingredients);
            var items = recipe.SourceItems;
            recipe.Ingredients = items;
            recipe.Allergens = new HashSet<string>();
            RecipeRenderer.Validate(recipe, ingredients);

            foreach (var side in recipe.Sides)
            {
                if (!recipes.ContainsKey(side))
                    throw new InvalidOperationException($"Tarif '{recipe.Id}' bilinmeyen yan yemek içeriyor: {side}");
            }

            decimal protein = 0, kcal = 0, veg = 0;
            var kindGrams = new Dictionary<string, decimal>();
            foreach (var item in items)
            {
                var ingredient = ingredients[item.IngredientId];
                protein += ingredient.Protein * item.Grams / 100m;
                kcal += ingredient.Kcal * item.Grams / 100m;
                if (ingredient.Kind is "veg" or "herb") veg += item.Grams;
                if (ingredient.Kind is "red" or "poultry" or "fish" or "legume" or "egg")
                    kindGrams[ingredient.Kind] = kindGrams.GetValueOrDefault(ingredient.Kind) + item.Grams;
                foreach (var allergen in ingredient.Allergens) recipe.Allergens.Add(allergen);
            }

            recipe.ProteinPerPortion = Math.Round(protein, 1);
            recipe.KcalPerPortion = Math.Round(kcal);
            recipe.VegGramsPerPortion = veg;
            // Et ve balık az gramda bile yemeğin karakterini belirler; önce onlara bak.
            recipe.ProteinKind = new[] { "red", "poultry", "fish" }.FirstOrDefault(kindGrams.ContainsKey)
                ?? kindGrams.OrderByDescending(entry => entry.Value).Select(entry => entry.Key).FirstOrDefault()
                ?? (items.Any(item => ingredients[item.IngredientId].Kind == "dairy") ? "dairy" : "veg");
            recipe.ProteinGroup = recipe.ProteinKind switch
            {
                "poultry" => "tavuk",
                "red" => items.Where(item => item.IngredientId == "kiyma").Sum(item => item.Grams) * 2 >= kindGrams["red"] ? "kiyma" : "et",
                "fish" => "balik",
                "legume" => "bakliyat",
                "egg" => "yumurta",
                _ => "sebze",
            };
            recipe.Base = items.Select(item => item.IngredientId).FirstOrDefault(id => id is "makarna" or "eriste") is not null ? "makarna"
                : items.Any(item => item.IngredientId == "lavas" && item.Grams >= 60) ? "lavas"
                : items.Any(item => item.IngredientId == "pirinc" && item.Grams >= 50) ? "pilav"
                : items.Any(item => item.IngredientId == "bulgur" && item.Grams >= 50) ? "bulgur"
                : items.Any(item => item.IngredientId == "ekmek" && item.Grams >= 80) ? "ekmek"
                : items.Any(item => item.IngredientId == "patates" && item.Grams >= 150) ? "patates"
                : null;
            recipe.IsPescatarian = items.All(item => ingredients[item.IngredientId].Kind is not ("red" or "poultry"));
            recipe.IsVegetarian = recipe.IsPescatarian && items.All(item => ingredients[item.IngredientId].Kind != "fish");
        }

        return new MealCatalog(ingredients, recipes) { Problems = problems };
    }

    private static void CheckItems(MealRecipe recipe, IReadOnlyDictionary<string, MealIngredient> ingredients)
    {
        if (recipe.SourceItems.Count == 0)
            throw new InvalidOperationException($"Tarif '{recipe.Id}' malzemesiz.");
        foreach (var item in recipe.SourceItems)
        {
            if (!ingredients.ContainsKey(item.IngredientId))
                throw new InvalidOperationException($"Tarif '{recipe.Id}' bilinmeyen malzeme içeriyor: {item.IngredientId}");
        }
    }

    private static string[] ReadRecipeResources()
    {
        var assembly = typeof(MealCatalog).Assembly;
        return assembly.GetManifestResourceNames()
            .Where(resource => resource.Contains("MealPlans.Data.recipes", StringComparison.Ordinal) && resource.EndsWith(".json", StringComparison.Ordinal))
            .OrderBy(resource => resource, StringComparer.Ordinal)
            .Select(resource =>
            {
                using var stream = assembly.GetManifestResourceStream(resource)!;
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            })
            .ToArray();
    }

    private static string ReadResource(string fileName)
    {
        var assembly = typeof(MealCatalog).Assembly;
        var name = assembly.GetManifestResourceNames()
            .FirstOrDefault(resource => resource.EndsWith("MealPlans.Data." + fileName, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Gömülü veri bulunamadı: {fileName}");
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
