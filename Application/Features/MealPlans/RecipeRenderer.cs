using System.Globalization;
using System.Text.RegularExpressions;

namespace Application.Features.MealPlans;

/// <summary>
/// Malzemenin evde ölçülme biçimi. Hassas terazi yerine su bardağı (200 ml), yemek kaşığı,
/// çay kaşığı, adet ya da demet kullanılır.
/// </summary>
public sealed class IngredientMeasure
{
    /// <summary>weight, volume, piece, spice, bunch</summary>
    public string Style { get; set; } = "weight";
    /// <summary>Bir su bardağının gramı.</summary>
    public decimal Cup { get; set; }
    /// <summary>Bir yemek kaşığının gramı.</summary>
    public decimal Tbsp { get; set; }
    /// <summary>Bir çay kaşığının gramı.</summary>
    public decimal Tsp { get; set; }
    /// <summary>Bir adet/demet/diş/dilimin gramı.</summary>
    public decimal Piece { get; set; }
    /// <summary>Adedin adı: "orta boy", "diş", "demet", "dilim"; boşsa yalnız sayı yazılır.</summary>
    public string Label { get; set; } = string.Empty;
    /// <summary>Malzeme listesinde miktarın yanına yazılan not: "rendelenmiş", "kıyılmış".</summary>
    public string? Note { get; set; }
    /// <summary>Bölünmez adet (yumurta): en az 1 ve tam sayı gösterilir.</summary>
    public bool Whole { get; set; }
}

/// <summary>Ev ölçüsüyle bir miktar: adımlarda kullanılan metin ve listede gösterilen metin.</summary>
public readonly record struct HouseholdAmount(string Inline, string List, decimal Value, string Unit);

/// <summary>Gramı ev ölçüsüne çevirir ve tarif adımlarındaki miktar yer tutucularını doldurur.</summary>
public static class RecipeRenderer
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    // {id}  {id:0.5}  {su:250}  {su=pirinc*1.5}
    private static readonly Regex Placeholder = new(@"\{([a-z0-9-]+)(?::([0-9.]+))?(?:=([a-z0-9-]+)\*([0-9.]+))?\}", RegexOptions.Compiled);

    public static readonly string[] MethodOrder = { "ocak", "firin", "airfryer", "thermomix", "duduklu" };

    public static string MethodLabel(string method) => method switch
    {
        "firin" => "Fırında",
        "airfryer" => "Airfryer ile",
        "thermomix" => "Thermomix ile",
        "duduklu" => "Düdüklü tencerede",
        _ => "Ocakta",
    };

    /// <summary>Tarifin ana ve alternatif yapılışlarından hangilerinin bu ekipmanla yapılabildiği.</summary>
    public static List<string> AvailableMethods(MealRecipe recipe, ICollection<string>? equipment)
    {
        var list = new List<string>();
        if (equipment is null || recipe.Equip.All(equipment.Contains)) list.Add(recipe.MainMethod);
        foreach (var method in recipe.Methods.Keys.OrderBy(key => Array.IndexOf(MethodOrder, key)))
        {
            if (list.Contains(method)) continue;
            if (equipment is null || method == "ocak" || equipment.Contains(method)) list.Add(method);
        }
        return list;
    }

    public static bool CanMake(MealRecipe recipe, ICollection<string> equipment) => AvailableMethods(recipe, equipment).Count > 0;

    /// <summary>İstenen yapılış uygunsa onu, değilse ekipmana uyan ilk yapılışı seçer.</summary>
    public static string PickMethod(MealRecipe recipe, ICollection<string>? equipment, string? wanted)
    {
        var all = AvailableMethods(recipe, null);
        if (wanted is not null && all.Contains(wanted)) return wanted;
        var possible = AvailableMethods(recipe, equipment);
        // Kullanıcının özel ekipmanı varsa (airfryer, thermomix) onu öne çıkar.
        return possible.FirstOrDefault(method => method is "airfryer" or "thermomix" or "duduklu" && method != recipe.MainMethod && equipment?.Contains(method) == true)
            ?? possible.FirstOrDefault()
            ?? recipe.MainMethod;
    }

    public static string[] StepsFor(MealRecipe recipe, string method) =>
        method != recipe.MainMethod && recipe.Methods.TryGetValue(method, out var alternative) ? alternative.Steps : recipe.Steps;

    public static int MinutesFor(MealRecipe recipe, string method) =>
        method != recipe.MainMethod && recipe.Methods.TryGetValue(method, out var alternative) && alternative.Minutes is int minutes ? minutes : recipe.Minutes;

    /// <summary>Tarif adımlarını kişi sayısına göre ev ölçüleriyle yazar.</summary>
    public static List<string> RenderSteps(MealRecipe recipe, IReadOnlyDictionary<string, MealIngredient> ingredients, int servings, string method)
    {
        var grams = recipe.Ingredients.GroupBy(item => item.IngredientId).ToDictionary(group => group.Key, group => group.Sum(item => item.Grams) * servings);
        return StepsFor(recipe, method).Select(step => Capitalize(Placeholder.Replace(step, match => Fill(match, grams, ingredients, servings)))).ToList();
    }

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>Yer tutucuyla başlayan cümleler ("yarım orta boy soğanı…") büyük harfle başlasın.</summary>
    private static string Capitalize(string step) => SentenceStart.Replace(step, match => match.Groups[1].Value + match.Groups[2].Value.ToUpper(Turkish));

    private static readonly Regex SentenceStart = new(@"(^|[.!?]\s+)(\p{Ll})", RegexOptions.Compiled);

    private static string Fill(Match match, Dictionary<string, decimal> grams, IReadOnlyDictionary<string, MealIngredient> ingredients, int servings)
    {
        var id = match.Groups[1].Value;
        var number = match.Groups[2].Success ? decimal.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) : (decimal?)null;
        if (match.Groups[3].Success)
        {
            // Su miktarı, ölçülen malzemenin gösterilen bardak/kaşık değerine oranla verilir;
            // böylece "1 su bardağı pirince 1,5 su bardağı su" oranı yuvarlamayla bozulmaz.
            var source = ingredients[match.Groups[3].Value];
            var ratio = decimal.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture);
            var shown = Format(source, grams.GetValueOrDefault(match.Groups[3].Value));
            return shown.Unit switch
            {
                "cup" => Cups(shown.Value * ratio) + " su bardağı",
                "tbsp" => Spoons(shown.Value * ratio) + " yemek kaşığı",
                _ => Format(ingredients[id], grams.GetValueOrDefault(match.Groups[3].Value) * ratio).Inline,
            };
        }
        if (id == "su" && number is decimal mlPerPortion)
            return Format(ingredients["su"], mlPerPortion * servings).Inline;
        var total = grams.GetValueOrDefault(id) * (number ?? 1m);
        return Format(ingredients[id], total).Inline;
    }

    /// <summary>Yükleme sırasında tarif adımlarındaki yer tutucuların geçerli olduğunu denetler.</summary>
    public static void Validate(MealRecipe recipe, IReadOnlyDictionary<string, MealIngredient> ingredients)
    {
        var steps = recipe.Steps.Concat(recipe.Methods.Values.SelectMany(method => method.Steps));
        var own = recipe.Ingredients.Select(item => item.IngredientId).ToHashSet();
        foreach (var step in steps)
        {
            foreach (Match match in Placeholder.Matches(step))
            {
                var id = match.Groups[1].Value;
                if (id == "su" && (match.Groups[2].Success || match.Groups[3].Success))
                {
                    if (match.Groups[3].Success && !own.Contains(match.Groups[3].Value))
                        throw new InvalidOperationException($"Tarif '{recipe.Id}' adımında tarifte olmayan malzeme: {match.Groups[3].Value}");
                    continue;
                }
                if (!own.Contains(id))
                    throw new InvalidOperationException($"Tarif '{recipe.Id}' adımında tarifte olmayan malzeme: {id}");
            }
            if (step.Contains('{') && Placeholder.Replace(step, string.Empty).Contains('{'))
                throw new InvalidOperationException($"Tarif '{recipe.Id}' adımında hatalı yer tutucu: {step}");
        }
        foreach (var key in recipe.Methods.Keys)
        {
            if (!MethodOrder.Contains(key))
                throw new InvalidOperationException($"Tarif '{recipe.Id}' bilinmeyen yapılış içeriyor: {key}");
        }
    }

    /// <summary>Gramı malzemenin ev ölçüsüne çevirir.</summary>
    public static HouseholdAmount Format(MealIngredient ingredient, decimal grams)
    {
        var m = ingredient.Measure;
        switch (m.Style)
        {
            case "volume":
                return VolumeOrSpoon(m, grams);
            case "spice":
            {
                var tsp = m.Tsp > 0 ? grams / m.Tsp : 0;
                if (m.Tbsp > 0 && tsp >= 2.75m) return Spoon(grams / m.Tbsp, "yemek kaşığı", "tbsp");
                if (tsp >= 0.75m) return Spoon(tsp, "çay kaşığı", "tsp");
                if (tsp >= 0.35m) return new HouseholdAmount("yarım çay kaşığı", "yarım çay kaşığı", 0.5m, "tsp");
                return new HouseholdAmount("1 tutam", "1 tutam", 1, "pinch");
            }
            case "piece":
            {
                var pieces = m.Piece > 0 ? grams / m.Piece : 0;
                if (m.Whole && pieces > 0) pieces = Math.Max(1, Math.Round(pieces, MidpointRounding.AwayFromZero));
                if (pieces < 0.35m && m.Tbsp > 0) return VolumeOrSpoon(m, grams);
                var count = Pieces(pieces);
                var inline = m.Label.Length > 0 ? $"{count} {m.Label}" : count;
                var list = m.Label.Length > 0 ? $"{count} {m.Label}" : $"{count} adet";
                return new HouseholdAmount(inline, list, RoundPieces(pieces), "piece");
            }
            case "bunch":
            {
                var bunches = m.Piece > 0 ? grams / m.Piece : 0;
                if (bunches >= 0.4m || m.Tbsp <= 0)
                {
                    var count = Pieces(bunches);
                    return new HouseholdAmount($"{count} {m.Label}", $"{count} {m.Label}", RoundPieces(bunches), "piece");
                }
                return Spoon(grams / m.Tbsp, "yemek kaşığı", "tbsp");
            }
            default:
            {
                var text = Weight(grams, ingredient.Unit == "lt");
                return new HouseholdAmount(text, text, grams, "g");
            }
        }
    }

    private static HouseholdAmount VolumeOrSpoon(IngredientMeasure m, decimal grams)
    {
        var tbsp = m.Tbsp > 0 ? grams / m.Tbsp : 0;
        if (m.Cup > 0 && (m.Tbsp <= 0 || tbsp > 4.25m) && grams / m.Cup >= 0.25m)
        {
            var cups = grams / m.Cup;
            var text = Cups(cups) + " su bardağı";
            return new HouseholdAmount(text, text, RoundCups(cups), "cup");
        }
        if (m.Tbsp > 0 && tbsp >= 0.75m) return Spoon(tbsp, "yemek kaşığı", "tbsp");
        var tspGrams = m.Tsp > 0 ? m.Tsp : m.Tbsp / 3;
        var tsp = tspGrams > 0 ? grams / tspGrams : 0;
        if (tsp >= 0.75m) return Spoon(tsp, "çay kaşığı", "tsp");
        if (tsp >= 0.35m) return new HouseholdAmount("yarım çay kaşığı", "yarım çay kaşığı", 0.5m, "tsp");
        if (grams <= 0) return new HouseholdAmount("biraz", "biraz", 0, "pinch");
        return new HouseholdAmount("1 tutam", "1 tutam", 1, "pinch");
    }

    private static HouseholdAmount Spoon(decimal count, string unitName, string unit)
    {
        var text = Spoons(count) + " " + unitName;
        return new HouseholdAmount(text, text, RoundHalf(count), unit);
    }

    public static decimal RoundHalf(decimal value) => Math.Max(0.5m, Math.Round(value * 2, MidpointRounding.AwayFromZero) / 2);

    private static string Number(decimal value) => value.ToString("0.#", Tr);

    /// <summary>Kaşık sayısı: yarım, 1, 1,5, 2...</summary>
    public static string Spoons(decimal value)
    {
        var rounded = RoundHalf(value);
        return rounded == 0.5m ? "yarım" : Number(rounded);
    }

    public static decimal RoundCups(decimal cups) => cups switch
    {
        < 0.3m => 0.25m,
        < 0.42m => 1m / 3,
        < 0.6m => 0.5m,
        < 0.71m => 2m / 3,
        < 0.88m => 0.75m,
        _ => Math.Round(cups * 2, MidpointRounding.AwayFromZero) / 2,
    };

    /// <summary>Su bardağı: çeyrek, 1/3, yarım, 2/3, 3/4, 1, 1,5...</summary>
    public static string Cups(decimal cups) => RoundCups(cups) switch
    {
        0.25m => "çeyrek",
        0.5m => "yarım",
        0.75m => "3/4",
        var value when value == 1m / 3 => "1/3",
        var value when value == 2m / 3 => "2/3",
        var value => Number(value),
    };

    private static decimal RoundPieces(decimal pieces) => pieces switch
    {
        < 0.375m => 0.25m,
        < 0.75m => 0.5m,
        // "2,5 biber" yerine 3 biber: ikiden sonra tam sayı.
        >= 1.75m => Math.Round(pieces, MidpointRounding.AwayFromZero),
        _ => Math.Round(pieces * 2, MidpointRounding.AwayFromZero) / 2,
    };

    public static string Pieces(decimal pieces) => RoundPieces(pieces) switch
    {
        0.25m => "çeyrek",
        0.5m => "yarım",
        var value => Number(value),
    };

    public static string Weight(decimal grams, bool liquid)
    {
        if (grams >= 1000)
            return $"{Math.Round(grams / 1000m, 2).ToString("0.##", Tr)} {(liquid ? "L" : "kg")}";
        var step = grams < 30 ? 1m : grams < 100 ? 5m : grams < 300 ? 10m : 25m;
        var rounded = Math.Max(step, Math.Round(grams / step, MidpointRounding.AwayFromZero) * step);
        return $"{rounded.ToString("0", Tr)} {(liquid ? "ml" : "g")}";
    }
}
