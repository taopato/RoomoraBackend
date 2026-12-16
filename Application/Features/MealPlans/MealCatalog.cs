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

public sealed class MealRecipe
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    /// <summary>kahvalti, ana, corba, yan</summary>
    public string Type { get; set; } = "ana";
    public string[] Meals { get; set; } = Array.Empty<string>();
    public int Minutes { get; set; }
    public string[] Styles { get; set; } = Array.Empty<string>();
    public bool Keeps { get; set; }
    public bool Soak { get; set; }
    public string[] Equip { get; set; } = Array.Empty<string>();
    public string[] Sides { get; set; } = Array.Empty<string>();
    /// <summary>[malzemeId, porsiyon başına gram]</summary>
    public List<JsonElement[]> Items { get; set; } = new();
    public string[] Steps { get; set; } = Array.Empty<string>();

    [JsonIgnore] public IReadOnlyList<RecipeItem> Ingredients { get; internal set; } = Array.Empty<RecipeItem>();
    [JsonIgnore] public decimal ProteinPerPortion { get; internal set; }
    [JsonIgnore] public decimal KcalPerPortion { get; internal set; }
    [JsonIgnore] public decimal VegGramsPerPortion { get; internal set; }
    /// <summary>Ana protein kaynağı: red, poultry, fish, legume, egg, dairy, veg.</summary>
    [JsonIgnore] public string ProteinKind { get; internal set; } = "veg";
    /// <summary>Yemeğin tabanı (makarna, pilav, bulgur, lavas); aynı tabanın haftada çok tekrarını önlemek için.</summary>
    [JsonIgnore] public string? Base { get; internal set; }
    [JsonIgnore] public bool IsAnimalMain => ProteinKind is "red" or "poultry" or "fish";
    [JsonIgnore] public bool IsVegetarian { get; internal set; }
    [JsonIgnore] public bool IsPescatarian { get; internal set; }
    [JsonIgnore] public HashSet<string> Allergens { get; internal set; } = new();
}

public sealed record RecipeItem(string IngredientId, decimal Grams);

/// <summary>Tarif ve malzeme verisi. Uygulama içine gömülü JSON dosyalarından bir kez yüklenir.</summary>
public sealed class MealCatalog
{
    private static readonly Lazy<MealCatalog> DefaultCatalog = new(() => Load(
        ReadResource("ingredients.json"),
        ReadResource("recipes.json")));

    public static MealCatalog Default => DefaultCatalog.Value;

    public IReadOnlyDictionary<string, MealIngredient> Ingredients { get; }
    public IReadOnlyDictionary<string, MealRecipe> Recipes { get; }

    private MealCatalog(Dictionary<string, MealIngredient> ingredients, Dictionary<string, MealRecipe> recipes)
    {
        Ingredients = ingredients;
        Recipes = recipes;
    }

    public static MealCatalog Load(string ingredientsJson, string recipesJson)
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var ingredients = (JsonSerializer.Deserialize<List<MealIngredient>>(ingredientsJson, options) ?? new())
            .ToDictionary(item => item.Id, StringComparer.Ordinal);
        var recipes = (JsonSerializer.Deserialize<List<MealRecipe>>(recipesJson, options) ?? new())
            .ToDictionary(item => item.Id, StringComparer.Ordinal);

        foreach (var recipe in recipes.Values)
        {
            var items = new List<RecipeItem>();
            foreach (var pair in recipe.Items)
            {
                var id = pair[0].GetString() ?? string.Empty;
                if (!ingredients.ContainsKey(id))
                    throw new InvalidOperationException($"Tarif '{recipe.Id}' bilinmeyen malzeme içeriyor: {id}");
                items.Add(new RecipeItem(id, pair[1].GetDecimal()));
            }
            recipe.Ingredients = items;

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
            recipe.Base = items.Select(item => item.IngredientId).FirstOrDefault(id => id is "makarna" or "eriste") is not null ? "makarna"
                : items.Any(item => item.IngredientId == "lavas" && item.Grams >= 60) ? "lavas"
                : items.Any(item => item.IngredientId == "pirinc" && item.Grams >= 50) ? "pilav"
                : items.Any(item => item.IngredientId == "bulgur" && item.Grams >= 50) ? "bulgur"
                : null;
            recipe.IsPescatarian = items.All(item => ingredients[item.IngredientId].Kind is not ("red" or "poultry"));
            recipe.IsVegetarian = recipe.IsPescatarian && items.All(item => ingredients[item.IngredientId].Kind != "fish");
        }

        return new MealCatalog(ingredients, recipes);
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
