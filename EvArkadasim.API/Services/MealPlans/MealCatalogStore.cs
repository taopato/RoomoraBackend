using System.Globalization;
using Application.Features.MealPlans;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Persistence.Contexts;

namespace EvArkadasim.API.Services.MealPlans;

/// <summary>Tarif kataloğu ile veritabanı satırları arasındaki dönüşüm ve ilk aktarım.</summary>
public static class MealCatalogStore
{
    private static string Join(IEnumerable<string> values, string separator = ",") => string.Join(separator, values.Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value.Trim()));
    private static string[] Split(string? value, char separator = ',') =>
        string.IsNullOrWhiteSpace(value) ? Array.Empty<string>() : value.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static MealIngredientRow ToRow(MealIngredient source, MealIngredientRow? row = null)
    {
        row ??= new MealIngredientRow { Id = source.Id };
        row.Name = source.Name;
        row.Kind = source.Kind;
        row.Aisle = source.Aisle;
        row.Unit = source.Unit;
        row.GramsPerUnit = source.GramsPerUnit;
        row.Packs = Join(source.Packs.Select(pack => pack.ToString(CultureInfo.InvariantCulture)));
        row.Loose = source.Loose;
        row.Price = source.Price;
        row.Protein = source.Protein;
        row.Kcal = source.Kcal;
        row.ShelfDays = source.ShelfDays;
        row.Allergens = Join(source.Allergens);
        row.Staple = source.Staple;
        row.Free = source.Free;
        row.Season = Join(source.Season.Select(month => month.ToString(CultureInfo.InvariantCulture)));
        row.MeasureStyle = source.Measure.Style;
        row.MeasureCup = source.Measure.Cup;
        row.MeasureTbsp = source.Measure.Tbsp;
        row.MeasureTsp = source.Measure.Tsp;
        row.MeasurePiece = source.Measure.Piece;
        row.MeasureLabel = source.Measure.Label;
        row.MeasureNote = source.Measure.Note;
        row.MeasureWhole = source.Measure.Whole;
        row.SearchQuery = source.Search.Q;
        row.SearchCategories = Join(source.Search.Cat, ";");
        row.SearchMust = Join(source.Search.Must, ";");
        row.SearchNot = Join(source.Search.Not, ";");
        row.UpdatedAt = DateTime.UtcNow;
        return row;
    }

    public static MealIngredient FromRow(MealIngredientRow row) => new()
    {
        Id = row.Id,
        Name = row.Name,
        Kind = row.Kind,
        Aisle = row.Aisle,
        Unit = row.Unit,
        GramsPerUnit = row.GramsPerUnit,
        Packs = Split(row.Packs).Select(value => int.Parse(value, CultureInfo.InvariantCulture)).ToArray(),
        Loose = row.Loose,
        Price = row.Price,
        Protein = row.Protein,
        Kcal = row.Kcal,
        ShelfDays = row.ShelfDays,
        Allergens = Split(row.Allergens),
        Staple = row.Staple,
        Free = row.Free,
        Season = Split(row.Season).Select(value => int.Parse(value, CultureInfo.InvariantCulture)).ToArray(),
        Measure = new IngredientMeasure
        {
            Style = row.MeasureStyle,
            Cup = row.MeasureCup,
            Tbsp = row.MeasureTbsp,
            Tsp = row.MeasureTsp,
            Piece = row.MeasurePiece,
            Label = row.MeasureLabel,
            Note = row.MeasureNote,
            Whole = row.MeasureWhole,
        },
        Search = new MarketSearchRule
        {
            Q = row.SearchQuery,
            Cat = Split(row.SearchCategories, ';'),
            Must = Split(row.SearchMust, ';'),
            Not = Split(row.SearchNot, ';'),
        },
    };

    /// <summary>Tarifi satırlara çevirir. Var olan satır verilirse malzeme, adım ve yapılışları yenilenir.</summary>
    public static MealRecipeRow ToRow(MealRecipe source, MealRecipeRow? row = null)
    {
        row ??= new MealRecipeRow { Id = source.Id, CreatedAt = DateTime.UtcNow };
        row.Name = source.Name;
        row.Type = source.Type;
        row.Cuisine = source.Cuisine;
        row.Difficulty = source.Difficulty;
        row.Minutes = source.Minutes;
        row.WaitHours = source.WaitHours;
        row.Meals = Join(source.Meals);
        row.Styles = Join(source.Styles);
        row.Equip = Join(source.Equip);
        row.Sides = Join(source.Sides);
        row.Keeps = source.Keeps;
        row.Soak = source.Soak;
        row.Img = source.Img;
        row.UpdatedAt = DateTime.UtcNow;

        row.Items.Clear();
        var order = 0;
        foreach (var item in source.SourceItems)
            row.Items.Add(new MealRecipeItemRow { RecipeId = source.Id, IngredientId = item.IngredientId, Grams = item.Grams, Optional = item.Optional, SortOrder = order++ });

        row.Steps.Clear();
        order = 0;
        foreach (var text in source.Steps)
            row.Steps.Add(new MealRecipeStepRow { RecipeId = source.Id, Method = string.Empty, SortOrder = order++, Text = text });
        row.Methods.Clear();
        foreach (var (method, alternative) in source.Methods)
        {
            row.Methods.Add(new MealRecipeMethodRow { RecipeId = source.Id, Method = method, Minutes = alternative.Minutes });
            order = 0;
            foreach (var text in alternative.Steps)
                row.Steps.Add(new MealRecipeStepRow { RecipeId = source.Id, Method = method, SortOrder = order++, Text = text });
        }
        return row;
    }

    public static MealRecipe FromRow(MealRecipeRow row) => new()
    {
        Id = row.Id,
        Name = row.Name,
        Type = row.Type,
        Cuisine = row.Cuisine,
        Difficulty = row.Difficulty,
        Minutes = row.Minutes,
        WaitHours = row.WaitHours,
        Meals = Split(row.Meals),
        Styles = Split(row.Styles),
        Equip = Split(row.Equip),
        Sides = Split(row.Sides),
        Keeps = row.Keeps,
        Soak = row.Soak,
        Img = row.Img,
        SourceItems = row.Items.OrderBy(item => item.SortOrder).Select(item => new RecipeItem(item.IngredientId, item.Grams, item.Optional)).ToList(),
        Steps = row.Steps.Where(step => step.Method.Length == 0).OrderBy(step => step.SortOrder).Select(step => step.Text).ToArray(),
        Methods = row.Methods.ToDictionary(
            method => method.Method,
            method => new RecipeMethod
            {
                Minutes = method.Minutes,
                Steps = row.Steps.Where(step => step.Method == method.Method).OrderBy(step => step.SortOrder).Select(step => step.Text).ToArray(),
            }),
    };

    /// <summary>
    /// Uygulamayla gelen tarif ve malzemelerden veritabanında olmayanları ekler. Var olanlara
    /// (sonradan düzenlenmiş ya da pasife alınmış olsa bile) dokunmaz.
    /// </summary>
    public static (int Ingredients, int Recipes) SeedMissing(AppDbContext db)
    {
        var seed = MealCatalog.Default;
        var knownIngredients = db.MealIngredients.Select(row => row.Id).ToHashSet(StringComparer.Ordinal);
        var knownRecipes = db.MealRecipes.Select(row => row.Id).ToHashSet(StringComparer.Ordinal);

        var newIngredients = seed.Ingredients.Values.Where(item => !knownIngredients.Contains(item.Id)).ToList();
        foreach (var ingredient in newIngredients)
            db.MealIngredients.Add(ToRow(ingredient));
        if (newIngredients.Count > 0) db.SaveChanges();

        var newRecipes = seed.Recipes.Values.Where(recipe => !knownRecipes.Contains(recipe.Id)).ToList();
        foreach (var recipe in newRecipes)
            db.MealRecipes.Add(ToRow(recipe));
        if (newRecipes.Count > 0) db.SaveChanges();
        return (newIngredients.Count, newRecipes.Count);
    }

    public static async Task<MealCatalog?> LoadAsync(AppDbContext db, CancellationToken ct)
    {
        var ingredients = await db.MealIngredients.AsNoTracking().Where(row => row.IsActive).ToListAsync(ct);
        if (ingredients.Count == 0) return null;
        var recipes = await db.MealRecipes.AsNoTracking()
            .Where(row => row.IsActive)
            .Include(row => row.Items)
            .Include(row => row.Steps)
            .Include(row => row.Methods)
            .AsSplitQuery()
            .ToListAsync(ct);
        return MealCatalog.Build(ingredients.Select(FromRow), recipes.Select(FromRow), strict: false);
    }

    /// <summary>Kataloğun değişip değişmediğini anlamak için ucuz bir damga.</summary>
    public static async Task<string> StampAsync(AppDbContext db, CancellationToken ct)
    {
        var recipe = await db.MealRecipes.MaxAsync(row => (DateTime?)row.UpdatedAt, ct);
        var ingredient = await db.MealIngredients.MaxAsync(row => (DateTime?)row.UpdatedAt, ct);
        var count = await db.MealRecipes.CountAsync(row => row.IsActive, ct);
        return $"{recipe:O}|{ingredient:O}|{count}";
    }
}

/// <summary>Kataloğu bellekte tutar; veritabanı boşsa ya da okunamazsa gömülü kataloğu kullanır.</summary>
public sealed class MealCatalogProvider : IMealCatalogProvider
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<MealCatalogProvider> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private MealCatalog? _current;
    private string? _stamp;

    public MealCatalogProvider(IServiceScopeFactory scopes, ILogger<MealCatalogProvider> logger)
    {
        _scopes = scopes;
        _logger = logger;
    }

    public MealCatalog Current
    {
        get
        {
            if (_current is null) ReloadAsync().GetAwaiter().GetResult();
            return _current ?? MealCatalog.Default;
        }
    }

    public async Task ReloadAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var stamp = await MealCatalogStore.StampAsync(db, ct);
            var catalog = await MealCatalogStore.LoadAsync(db, ct);
            if (catalog is null)
            {
                _current ??= MealCatalog.Default;
                return;
            }
            foreach (var problem in catalog.Problems)
                _logger.LogWarning("Tarif atlandı: {Problem}", problem);
            _current = catalog;
            _stamp = stamp;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogWarning(error, "Tarif kataloğu veritabanından yüklenemedi; gömülü katalog kullanılıyor.");
            _current ??= MealCatalog.Default;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Başka bir sunucu örneğinde yapılan düzenlemeleri yakalamak için damgayı kontrol eder.</summary>
    public async Task RefreshIfChangedAsync(CancellationToken ct)
    {
        using (var scope = _scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var stamp = await MealCatalogStore.StampAsync(db, ct);
            if (stamp == _stamp && _current is not null) return;
        }
        await ReloadAsync(ct);
    }
}

/// <summary>Her iki dakikada kataloğun değişip değişmediğine bakar.</summary>
public sealed class MealCatalogRefresher : BackgroundService
{
    private readonly MealCatalogProvider _provider;
    private readonly ILogger<MealCatalogRefresher> _logger;

    public MealCatalogRefresher(MealCatalogProvider provider, ILogger<MealCatalogRefresher> logger)
    {
        _provider = provider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(2));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await _provider.RefreshIfChangedAsync(stoppingToken);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                _logger.LogWarning(error, "Tarif kataloğu yenilenemedi.");
            }
        }
    }
}
