namespace Application.Features.MealPlans;

public static class MealSlots
{
    public const string Breakfast = "kahvalti";
    public const string Lunch = "ogle";
    public const string Dinner = "aksam";
    /// <summary>Haftalık tatlı; öğün değil, plana ayrıca eklenir.</summary>
    public const string Dessert = "tatli";
    public static readonly string[] All = { Breakfast, Lunch, Dinner };
    /// <summary>Tatlıların konulduğu günler, sırayla: Cumartesi, Çarşamba, Pazar.</summary>
    public static readonly int[] DessertDays = { 5, 2, 6 };

    public static string Key(int day, string meal) => $"{day}-{meal}";

    public static int Order(string meal) => meal switch
    {
        Breakfast => 0,
        Lunch => 1,
        Dinner => 2,
        _ => 3,
    };
}

/// <summary>Kullanıcının kalıcı yemek tercihleri. Hem kişisel hem ev planında kullanılır.</summary>
public sealed class FoodPreferences
{
    public List<string> DislikedIngredientIds { get; set; } = new();
    /// <summary>gluten, milk, egg, fish, nuts, sesame</summary>
    public List<string> Allergens { get; set; } = new();
    /// <summary>hepsi, vejetaryen, pesketaryen</summary>
    public string Diet { get; set; } = "hepsi";
    /// <summary>ev, pratik, fit, dunya, ekonomik</summary>
    public List<string> Styles { get; set; } = new();
    /// <summary>dengeli, protein, sebze</summary>
    public string Focus { get; set; } = "dengeli";
    public int MaxMinutes { get; set; } = 45;
    public int? WeekendMaxMinutes { get; set; }
    public decimal? WeeklyBudget { get; set; }
    /// <summary>firin, airfryer, thermomix, duduklu, blender, mikser</summary>
    public List<string> Equipment { get; set; } = new() { "firin" };
    /// <summary>Damak zevki testinde beğenilen tarifler. Ev planında birleştirilirken tekrar edebilir (kaç kişi beğendi).</summary>
    public List<string> LikedRecipeIds { get; set; } = new();
    /// <summary>Beğenilmeyen tarifler; bunlar önerilmez.</summary>
    public List<string> DislikedRecipeIds { get; set; } = new();
    /// <summary>Haftada mutlaka görülmek istenen mutfaklar: meksika, italyan, asya, hint, ortadogu, akdeniz, amerikan, sokak, turk.</summary>
    public List<string> Cuisines { get; set; } = new();
    /// <summary>Haftalık tatlı sayısı (0-3).</summary>
    public int DessertsPerWeek { get; set; }
    /// <summary>Evde en çok yenen protein grupları: tavuk, kiyma, et, balik, bakliyat, yumurta, sebze. Plan bunlara ağırlık verir.</summary>
    public List<string> FavoriteProteins { get; set; } = new();
    /// <summary>Sevilen yemek tabanları: pilav, makarna, bulgur, durum (lavaş/ekmek arası), patates.</summary>
    public List<string> FavoriteBases { get; set; } = new();
    /// <summary>Kullanıcı damak zevki tercihlerini (sevdikleri/sevmedikleri) bir kez onayladı; sihirbaz bu adımı tekrar sormaz.</summary>
    public bool TasteSaved { get; set; }
    /// <summary>Evde genelde bulunan malzemeler ("Bugün ne pişirsem" için).</summary>
    public List<string> Pantry { get; set; } = new();
    public bool AddSides { get; set; } = true;
    public bool Leftovers { get; set; }
    public List<PlanDay> Days { get; set; } = new();
    public PlanLocation? Location { get; set; }
    /// <summary>Boşsa yakındaki tüm zincirler karşılaştırılır.</summary>
    public List<string> Markets { get; set; } = new();
}

public sealed class PlanDay
{
    /// <summary>0 = Pazartesi ... 6 = Pazar</summary>
    public int Day { get; set; }
    public List<string> Meals { get; set; } = new();
}

public sealed class PlanLocation
{
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public string? Label { get; set; }
    public int DistanceKm { get; set; } = 3;
}

/// <summary>Planlayıcıya giden, üyelerin tercihleri birleştirilmiş istek.</summary>
public sealed class MealPlanInput
{
    public FoodPreferences Preferences { get; set; } = new();
    public int Servings { get; set; } = 1;
    public Dictionary<string, string> Locks { get; set; } = new();
    public Dictionary<string, List<string>> Avoid { get; set; } = new();
    /// <summary>Ev planında olduğu için kişisel planda atlanacak öğünler.</summary>
    public HashSet<string> ExcludedSlots { get; set; } = new();
    public int? Seed { get; set; }
    /// <summary>Mevsim kontrolü için ay (1-12); verilmezse bugünün ayı.</summary>
    public int? Month { get; set; }
    /// <summary>Son haftaların planlarında çıkan yemekler; her hafta aynı yemek gelmesin diye hafifçe geri itilir.</summary>
    public HashSet<string> RecentRecipeIds { get; set; } = new();
}

public sealed class MealPlanResult
{
    public int Seed { get; set; }
    public int Servings { get; set; }
    public List<PlanSlot> Slots { get; set; } = new();
    public Dictionary<string, RecipeCard> Recipes { get; set; } = new();
    public List<ShoppingLine> Shopping { get; set; } = new();
    public List<MarketTotal> Markets { get; set; } = new();
    public MarketTotal? BestMarket { get; set; }
    public MarketSplit? BestSplit { get; set; }
    public decimal EstimatedTotal { get; set; }
    public decimal? WeeklyBudget { get; set; }
    /// <summary>live, mixed veya estimated</summary>
    public string PriceSource { get; set; } = "estimated";
    public DateTime? PricesCheckedAt { get; set; }
    public List<string> Notes { get; set; } = new();
}

public sealed class PlanSlot
{
    public string Key { get; set; } = string.Empty;
    public int Day { get; set; }
    public string Meal { get; set; } = string.Empty;
    public string RecipeId { get; set; } = string.Empty;
    public string? SideId { get; set; }
    /// <summary>Önceki akşamdan kalan yemek.</summary>
    public bool Leftover { get; set; }
    public bool Locked { get; set; }
    public int? CookUserId { get; set; }
}

public sealed class RecipeCard
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public int Minutes { get; set; }
    public string[] Styles { get; set; } = Array.Empty<string>();
    public bool Soak { get; set; }
    public string Cuisine { get; set; } = "turk";
    public string Difficulty { get; set; } = "kolay";
    public decimal WaitHours { get; set; }
    public bool Img { get; set; }
    /// <summary>Kartın hazırlandığı kişi sayısı; plan kartları 1 kişiliktir.</summary>
    public int Servings { get; set; } = 1;
    /// <summary>Gösterilen yapılış: ocak, firin, airfryer, thermomix, duduklu.</summary>
    public string Method { get; set; } = "ocak";
    public List<RecipeMethodOption> Methods { get; set; } = new();
    public string[] Equip { get; set; } = Array.Empty<string>();
    public decimal ProteinPerPortion { get; set; }
    public decimal KcalPerPortion { get; set; }
    public decimal CostPerPortion { get; set; }
    public List<RecipeCardItem> Items { get; set; } = new();
    public string[] Steps { get; set; } = Array.Empty<string>();
}

public sealed class RecipeCardItem
{
    public string IngredientId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal Grams { get; set; }
    public string Amount { get; set; } = string.Empty;
    /// <summary>Adetle satılan malzemede bir adedin gramı; istemci kişi sayısına göre adet hesaplar.</summary>
    public decimal? GramsPerUnit { get; set; }
    /// <summary>Ev ölçüsü notu: "rendelenmiş", "kıyılmış", "suyu".</summary>
    public string? Note { get; set; }
    public bool Optional { get; set; }
    /// <summary>Tuz, baharat gibi evde bulunan ürün.</summary>
    public bool Staple { get; set; }
}

public sealed class RecipeMethodOption
{
    public string Id { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public int Minutes { get; set; }
}

public sealed class ShoppingLine
{
    public string IngredientId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Aisle { get; set; } = string.Empty;
    /// <summary>Tariflerin toplam ihtiyacı (gram, adet ürünlerde de gram).</summary>
    public decimal NeededGrams { get; set; }
    public string Needed { get; set; } = string.Empty;
    /// <summary>Alınacak miktar, örn. "2 × 500 g".</summary>
    public string Buy { get; set; } = string.Empty;
    /// <summary>Alınan miktarın tarifler için kullanılmayan kısmı.</summary>
    public string? Spare { get; set; }
    public bool Staple { get; set; }
    public decimal EstimatedCost { get; set; }
    /// <summary>Market kodu → bu kalemin o marketteki tutarı (yalnız canlı fiyat bulunanlar).</summary>
    public Dictionary<string, decimal> MarketCosts { get; set; } = new();
    public List<string> UsedIn { get; set; } = new();
}

public sealed class MarketTotal
{
    public string Market { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public decimal Total { get; set; }
    /// <summary>Bu markette canlı fiyatı bulunamayıp tahmini fiyatla hesaplanan kalem sayısı.</summary>
    public int EstimatedLines { get; set; }
    public int PricedLines { get; set; }
    public string? BranchName { get; set; }
    public int? BranchDistanceMeters { get; set; }
}

public sealed class MarketSplit
{
    public List<string> Markets { get; set; } = new();
    public decimal Total { get; set; }
    public decimal Saving { get; set; }
    /// <summary>Kalem → hangi marketten alınacağı.</summary>
    public Dictionary<string, string> Assignment { get; set; } = new();
}

/// <summary>Canlı market fiyatları: malzeme → market → birim fiyat (kg / lt / adet).</summary>
public sealed class MarketPriceSnapshot
{
    public Dictionary<string, Dictionary<string, decimal>> Prices { get; } = new();
    public List<NearbyBranch> Branches { get; } = new();
    public DateTime? CheckedAt { get; set; }
    public bool Available { get; set; }
}

public sealed class NearbyBranch
{
    public string Market { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int DistanceMeters { get; set; }
}

public interface IMarketPriceSource
{
    Task<MarketPriceSnapshot> GetPricesAsync(
        IReadOnlyCollection<MealIngredient> ingredients,
        PlanLocation location,
        CancellationToken cancellationToken);
}

public static class MarketNames
{
    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bim"] = "BİM",
        ["a101"] = "A101",
        ["sok"] = "ŞOK",
        ["migros"] = "Migros",
        ["carrefour"] = "CarrefourSA",
        ["tarim_kredi"] = "Tarım Kredi",
        ["hakmar"] = "Hakmar",
    };

    public static IReadOnlyCollection<string> Known => Labels.Keys;

    public static string Label(string market) =>
        Labels.TryGetValue(market, out var label) ? label : market;
}
