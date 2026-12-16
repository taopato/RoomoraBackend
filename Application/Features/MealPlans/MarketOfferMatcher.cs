namespace Application.Features.MealPlans;

public sealed class MarketProduct
{
    public string Title { get; set; } = string.Empty;
    public string? MainCategory { get; set; }
    public List<MarketOffer> Offers { get; set; } = new();
}

public sealed class MarketOffer
{
    public string Market { get; set; } = string.Empty;
    /// <summary>"825,00 ₺/Kg" gibi birim fiyat metni.</summary>
    public string UnitPrice { get; set; } = string.Empty;
    public decimal UnitPriceValue { get; set; }
}

/// <summary>Market Fiyatı arama sonucundan bir malzemenin market başına birim fiyatını seçer.</summary>
public static class MarketOfferMatcher
{
    public static Dictionary<string, decimal> Pick(MealIngredient ingredient, IEnumerable<MarketProduct> products)
    {
        var rule = ingredient.Search;
        var categories = rule.Cat.Select(Normalize).ToHashSet();
        var must = rule.Must.Select(entry => entry.Split('|').Select(Normalize).Where(text => text.Length > 0).ToArray()).ToList();
        var not = rule.Not.Select(Normalize).Where(text => text.Length > 0).ToList();
        var expectedUnit = ingredient.Unit;

        var perMarket = new Dictionary<string, List<decimal>>(StringComparer.OrdinalIgnoreCase);
        foreach (var product in products)
        {
            var title = Normalize(product.Title);
            if (categories.Count > 0 && !categories.Contains(Normalize(product.MainCategory ?? string.Empty))) continue;
            if (!must.All(options => options.Any(title.Contains))) continue;
            if (not.Any(title.Contains)) continue;

            foreach (var offer in product.Offers)
            {
                if (offer.UnitPriceValue <= 0 || string.IsNullOrWhiteSpace(offer.Market)) continue;
                if (UnitOf(offer.UnitPrice) != expectedUnit) continue;
                if (!perMarket.TryGetValue(offer.Market, out var list)) perMarket[offer.Market] = list = new List<decimal>();
                list.Add(offer.UnitPriceValue);
            }
        }

        var all = perMarket.Values.SelectMany(list => list).OrderBy(value => value).ToList();
        if (all.Count == 0) return new Dictionary<string, decimal>();
        var median = all[all.Count / 2];
        // Yanlış eşleşen çok ucuz ürünler (ör. 100 g'lık çeşni) sonucu bozmasın.
        var floor = median * 0.4m;

        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var (market, values) in perMarket)
        {
            var pick = values.Where(value => value >= floor).DefaultIfEmpty(0).Min();
            if (pick > 0) result[market] = Math.Round(pick, 2);
        }
        return result;
    }

    /// <summary>"93,33 ₺/Kg" → "kg"; "4,83 ₺/Adet" → "adet"; "99,90 ₺/Lt" → "lt".</summary>
    public static string UnitOf(string unitPrice)
    {
        var slash = unitPrice.LastIndexOf('/');
        var unit = Normalize(slash >= 0 ? unitPrice[(slash + 1)..] : unitPrice);
        return unit switch
        {
            "kg" or "kilo" => "kg",
            "lt" or "l" or "litre" => "lt",
            "adet" or "ad" => "adet",
            _ => unit,
        };
    }

    public static string Normalize(string value) =>
        value.Replace('I', 'ı').Replace('İ', 'i').ToLowerInvariant().Replace("i̇", "i").Trim();
}
