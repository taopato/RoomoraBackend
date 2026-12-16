using System.Globalization;

namespace Application.Features.MealPlans;

public readonly record struct BuyOption(decimal Cost, decimal BoughtGrams, string Text);

/// <summary>Gram ihtiyacını market paketlerine çevirir ve tutarı hesaplar.</summary>
public static class ShoppingMath
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    /// <param name="unitPrice">kg, lt veya adet başına fiyat.</param>
    public static BuyOption Cover(MealIngredient ingredient, decimal grams, decimal unitPrice)
    {
        if (grams <= 0) return new BuyOption(0, 0, string.Empty);

        if (ingredient.Unit == "adet")
        {
            var perUnit = ingredient.GramsPerUnit > 0 ? ingredient.GramsPerUnit : 100;
            var pieces = (int)Math.Ceiling(grams / perUnit);
            var (count, text) = CoverCounts(pieces, ingredient.Packs, isPieces: true, ingredient.Unit);
            return new BuyOption(count * unitPrice, count * perUnit, text);
        }

        if (ingredient.Loose || ingredient.Packs.Length == 0)
        {
            var step = grams >= 1000 ? 250m : 100m;
            var bought = Math.Max(100m, Math.Ceiling(grams / step) * step);
            return new BuyOption(bought / 1000m * unitPrice, bought, FormatWeight(bought, ingredient.Unit));
        }

        var needed = (int)Math.Ceiling(grams);
        var (total, packText) = CoverCounts(needed, ingredient.Packs, isPieces: false, ingredient.Unit);
        return new BuyOption(total / 1000m * unitPrice, total, packText);
    }

    /// <summary>En az fazlalıkla ihtiyacı karşılayan paket kombinasyonu (eşitlikte daha az paket).</summary>
    private static (int Total, string Text) CoverCounts(int needed, int[] packs, bool isPieces, string unit)
    {
        var sizes = packs.Where(size => size > 0).Distinct().OrderByDescending(size => size).ToArray();
        if (sizes.Length == 0) sizes = new[] { 1 };

        var bestTotal = int.MaxValue;
        var bestPacks = int.MaxValue;
        int[] bestCounts = Array.Empty<int>();
        var counts = new int[sizes.Length];

        void Search(int index, int sum, int packCount)
        {
            if (sum >= needed)
            {
                if (sum < bestTotal || (sum == bestTotal && packCount < bestPacks))
                {
                    bestTotal = sum;
                    bestPacks = packCount;
                    bestCounts = (int[])counts.Clone();
                }
                return;
            }
            if (index == sizes.Length) return;
            var max = (int)Math.Ceiling((needed - sum) / (double)sizes[index]);
            for (var count = max; count >= 0; count--)
            {
                counts[index] = count;
                Search(index + 1, sum + count * sizes[index], packCount + count);
            }
            counts[index] = 0;
        }

        Search(0, 0, 0);

        var parts = new List<string>();
        for (var i = 0; i < sizes.Length; i++)
        {
            if (bestCounts.Length == 0 || bestCounts[i] == 0) continue;
            var label = isPieces
                ? (sizes[i] == 1 ? "adet" : $"{sizes[i]}'li paket")
                : FormatWeight(sizes[i], unit);
            parts.Add(isPieces && sizes[i] == 1 ? $"{bestCounts[i]} adet" : $"{bestCounts[i]} × {label}");
        }
        return (bestTotal, string.Join(" + ", parts));
    }

    public static string FormatWeight(decimal grams, string unit)
    {
        var liquid = unit == "lt";
        if (grams >= 1000)
        {
            var value = Math.Round(grams / 1000m, 2);
            return $"{value.ToString("0.##", Tr)} {(liquid ? "L" : "kg")}";
        }
        return $"{Math.Round(grams).ToString("0", Tr)} {(liquid ? "ml" : "g")}";
    }

    /// <summary>Tarif kartı ve ihtiyaç satırı için okunur miktar.</summary>
    public static string FormatNeed(MealIngredient ingredient, decimal grams)
    {
        if (ingredient.Unit == "adet" && ingredient.GramsPerUnit > 0)
        {
            var pieces = grams / ingredient.GramsPerUnit;
            if (pieces < 0.75m) return ingredient.Kind == "herb" ? "birkaç dal" : $"{Math.Round(grams)} g";
            var rounded = Math.Round(pieces * 2, MidpointRounding.AwayFromZero) / 2;
            return $"{rounded.ToString("0.#", Tr)} adet";
        }
        if (ingredient.Kind == "spice" && grams < 5) return "1 tutam";
        return FormatWeight(grams, ingredient.Unit);
    }

    public static decimal Round2(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
