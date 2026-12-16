namespace Application.Features.MealPlans;

/// <summary>Alışveriş listesini, market toplamlarını ve iki markete bölme önerisini hesaplar.</summary>
public static class ShoppingCalculator
{
    private static readonly string[] AisleOrder =
    {
        "Manav", "Kasap", "Şarküteri", "Süt & Kahvaltılık", "Bakliyat & Makarna",
        "Fırın", "Konserve", "Dondurulmuş", "Yağ & Sos", "Tatlı & Pasta", "Kuruyemiş", "Baharat",
    };

    /// <summary>Canlı fiyatı olan kalem oranı bunun altındaysa market "en ucuz" seçilmez.</summary>
    private const decimal MinimumCoverage = 0.6m;

    public static void Fill(
        MealPlanResult result,
        MealCatalog catalog,
        IReadOnlyDictionary<string, decimal> usage,
        IReadOnlyDictionary<string, List<string>> usedIn,
        MarketPriceSnapshot? prices,
        IReadOnlyCollection<string> chosenMarkets)
    {
        var live = prices is { Available: true } ? prices : null;
        var markets = MarketsToCompare(live, chosenMarkets);

        foreach (var (ingredientId, grams) in usage)
        {
            var ingredient = catalog.Ingredients[ingredientId];
            if (ingredient.Free) continue;
            var baseOption = ShoppingMath.Cover(ingredient, grams, ingredient.Price);
            var line = new ShoppingLine
            {
                IngredientId = ingredientId,
                Name = ingredient.Name,
                Aisle = ingredient.Aisle,
                NeededGrams = Math.Round(grams),
                Needed = ShoppingMath.FormatNeed(ingredient, grams),
                Buy = baseOption.Text,
                Staple = ingredient.Staple,
                EstimatedCost = ShoppingMath.Round2(baseOption.Cost),
                UsedIn = usedIn.TryGetValue(ingredientId, out var dishes) ? dishes : new List<string>(),
            };

            var spareGrams = baseOption.BoughtGrams - grams;
            if (!ingredient.Staple && spareGrams >= Math.Max(50, grams * 0.15m))
                line.Spare = ShoppingMath.FormatNeed(ingredient, spareGrams);

            if (live is not null && live.Prices.TryGetValue(ingredientId, out var perMarket))
            {
                foreach (var market in markets)
                {
                    if (perMarket.TryGetValue(market, out var unitPrice))
                        line.MarketCosts[market] = ShoppingMath.Round2(ShoppingMath.Cover(ingredient, grams, unitPrice).Cost);
                }
            }

            result.Shopping.Add(line);
        }

        result.Shopping = result.Shopping
            .OrderBy(line => line.Staple)
            .ThenBy(line => AisleIndex(line.Aisle))
            .ThenBy(line => line.Name, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"), false))
            .ToList();

        var buyable = result.Shopping.Where(line => !line.Staple).ToList();
        var baseTotal = buyable.Sum(line => line.EstimatedCost);

        if (live is not null && markets.Count > 0 && buyable.Count > 0)
        {
            foreach (var market in markets)
            {
                var priced = buyable.Count(line => line.MarketCosts.ContainsKey(market));
                var branch = live.Branches.Where(item => item.Market == market).OrderBy(item => item.DistanceMeters).FirstOrDefault();
                result.Markets.Add(new MarketTotal
                {
                    Market = market,
                    Label = MarketNames.Label(market),
                    Total = ShoppingMath.Round2(buyable.Sum(line => line.MarketCosts.GetValueOrDefault(market, line.EstimatedCost))),
                    PricedLines = priced,
                    EstimatedLines = buyable.Count - priced,
                    BranchName = branch?.Name,
                    BranchDistanceMeters = branch?.DistanceMeters,
                });
            }

            result.Markets = result.Markets
                .Where(market => market.PricedLines > 0)
                .OrderBy(market => market.Total)
                .ToList();

            var minimumPriced = (int)Math.Ceiling(buyable.Count * MinimumCoverage);
            result.BestMarket = result.Markets.FirstOrDefault(market => market.PricedLines >= minimumPriced)
                ?? result.Markets.OrderByDescending(market => market.PricedLines).ThenBy(market => market.Total).FirstOrDefault();

            result.BestSplit = BestSplit(buyable, result.Markets.Select(market => market.Market).ToList(), result.BestMarket);
        }

        if (result.BestMarket is not null)
        {
            result.EstimatedTotal = result.BestMarket.Total;
            result.PriceSource = result.BestMarket.EstimatedLines == 0 ? "live" : "mixed";
            result.PricesCheckedAt = live?.CheckedAt;
        }
        else
        {
            result.EstimatedTotal = ShoppingMath.Round2(baseTotal);
            result.PriceSource = "estimated";
            result.Notes.Add(live is null
                ? "Fiyatlar tahminidir. Konumunu seçersen yakındaki marketlerin güncel fiyatlarıyla hesaplarız."
                : "Seçtiğin bölgedeki marketlerde bu ürünlerin fiyatı bulunamadı; tahmini fiyat gösteriliyor.");
        }
    }

    /// <summary>Plan için 1 kişilik tarif kartı; maliyet planın en ucuz marketine göre.</summary>
    public static RecipeCard Card(MealCatalog catalog, MealRecipe recipe, MealPlanResult result, ICollection<string>? equipment = null)
    {
        var bestMarket = result.BestMarket?.Market;
        decimal UnitPrice(MealIngredient ingredient)
        {
            var line = result.Shopping.FirstOrDefault(entry => entry.IngredientId == ingredient.Id);
            if (bestMarket is not null && line is not null && line.MarketCosts.TryGetValue(bestMarket, out var lineCost) && line.EstimatedCost > 0)
                return ingredient.Price * lineCost / line.EstimatedCost;
            return ingredient.Price;
        }
        return Card(catalog, recipe, 1, RecipeRenderer.PickMethod(recipe, equipment, null), UnitPrice);
    }

    /// <summary>Kişi sayısına ve yapılışa göre ev ölçüleriyle tarif kartı.</summary>
    public static RecipeCard Card(MealCatalog catalog, MealRecipe recipe, int servings, string method, Func<MealIngredient, decimal>? unitPrice = null)
    {
        servings = Math.Clamp(servings, 1, 12);
        decimal cost = 0;
        var items = new List<RecipeCardItem>();
        foreach (var item in recipe.Ingredients)
        {
            var ingredient = catalog.Ingredients[item.IngredientId];
            if (ingredient.Free) continue;
            var price = unitPrice?.Invoke(ingredient) ?? ingredient.Price;
            var divisor = ingredient.Unit == "adet" ? Math.Max(1, ingredient.GramsPerUnit) : 1000m;
            cost += item.Grams / divisor * price;
            var total = item.Grams * servings;
            items.Add(new RecipeCardItem
            {
                IngredientId = item.IngredientId,
                Name = ingredient.Name,
                Grams = total,
                Amount = RecipeRenderer.Format(ingredient, total).List,
                Note = ingredient.Measure.Note,
                Optional = item.Optional,
                Staple = ingredient.Staple,
            });
        }

        return new RecipeCard
        {
            Id = recipe.Id,
            Name = recipe.Name,
            Type = recipe.Type,
            Minutes = RecipeRenderer.MinutesFor(recipe, method),
            Styles = recipe.Styles,
            Soak = recipe.Soak,
            Cuisine = recipe.Cuisine,
            Difficulty = recipe.Difficulty,
            WaitHours = recipe.WaitHours,
            Img = recipe.Img,
            Equip = recipe.Equip,
            Servings = servings,
            Method = method,
            Methods = RecipeRenderer.AvailableMethods(recipe, null)
                .Select(id => new RecipeMethodOption { Id = id, Label = RecipeRenderer.MethodLabel(id), Minutes = RecipeRenderer.MinutesFor(recipe, id) })
                .ToList(),
            ProteinPerPortion = recipe.ProteinPerPortion,
            KcalPerPortion = recipe.KcalPerPortion,
            CostPerPortion = ShoppingMath.Round2(cost),
            Items = items,
            Steps = RecipeRenderer.RenderSteps(recipe, catalog.Ingredients, servings, method).ToArray(),
        };
    }

    private static List<string> MarketsToCompare(MarketPriceSnapshot? live, IReadOnlyCollection<string> chosen)
    {
        if (live is null) return new List<string>();
        var seen = live.Branches.Select(branch => branch.Market)
            .Concat(live.Prices.Values.SelectMany(perMarket => perMarket.Keys))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (chosen.Count == 0) return seen;
        var wanted = chosen.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return seen.Where(wanted.Contains).ToList();
    }

    private static MarketSplit? BestSplit(List<ShoppingLine> buyable, List<string> markets, MarketTotal? single)
    {
        if (single is null || markets.Count < 2) return null;
        MarketSplit? best = null;
        for (var i = 0; i < markets.Count; i++)
        {
            for (var j = i + 1; j < markets.Count; j++)
            {
                var a = markets[i];
                var b = markets[j];
                decimal total = 0;
                var assignment = new Dictionary<string, string>();
                foreach (var line in buyable)
                {
                    var hasA = line.MarketCosts.TryGetValue(a, out var costA);
                    var hasB = line.MarketCosts.TryGetValue(b, out var costB);
                    if (hasA && (!hasB || costA <= costB))
                    {
                        total += costA;
                        assignment[line.IngredientId] = a;
                    }
                    else if (hasB)
                    {
                        total += costB;
                        assignment[line.IngredientId] = b;
                    }
                    else
                    {
                        total += line.EstimatedCost;
                    }
                }

                if (best is null || total < best.Total)
                    best = new MarketSplit { Markets = new List<string> { a, b }, Total = ShoppingMath.Round2(total), Assignment = assignment };
            }
        }

        if (best is null) return null;
        best.Saving = ShoppingMath.Round2(single.Total - best.Total);
        // Küçük tasarruf için iki markete gitmeye değmez.
        return best.Saving >= Math.Max(30m, single.Total * 0.03m) ? best : null;
    }

    private static int AisleIndex(string aisle)
    {
        var index = Array.IndexOf(AisleOrder, aisle);
        return index < 0 ? AisleOrder.Length : index;
    }
}
