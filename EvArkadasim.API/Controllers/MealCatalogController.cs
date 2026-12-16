using System.Globalization;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Application.Features.MealPlans;
using Domain.Entities;
using EvArkadasim.API.Services.MealPlans;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Persistence.Contexts;

namespace EvArkadasim.API.Controllers;

/// <summary>
/// Tarif kataloğu yönetimi. Tarifler ve malzemeler veritabanında tutulur; yöneticiler
/// (AppAdmins tablosu) uygulamadaki "Tarif Yönetimi" ekranından ekler ve düzenler.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class MealCatalogController : ControllerBase
{
    public static readonly string[] Types = { "kahvalti", "ana", "corba", "yan", "tatli" };
    public static readonly string[] Cuisines = { "turk", "italyan", "meksika", "asya", "hint", "ortadogu", "akdeniz", "amerikan", "sokak" };
    public static readonly string[] Meals = { "kahvalti", "ogle", "aksam", "tatli" };
    public static readonly string[] StyleIds = { "ev", "pratik", "fit", "dunya", "ekonomik" };
    public static readonly string[] EquipmentIds = { "firin", "airfryer", "thermomix", "duduklu", "blender", "mikser" };
    public static readonly string[] Kinds = { "red", "poultry", "fish", "egg", "dairy", "legume", "grain", "veg", "herb", "fruit", "fat", "nut", "spice", "other" };
    public static readonly string[] Aisles = { "Manav", "Kasap", "Şarküteri", "Süt & Kahvaltılık", "Bakliyat & Makarna", "Fırın", "Konserve", "Dondurulmuş", "Yağ & Sos", "Tatlı & Pasta", "Kuruyemiş", "Baharat", "Diğer" };
    public static readonly string[] MeasureStyles = { "weight", "volume", "piece", "spice", "bunch" };
    private static readonly string[] AllergenIds = { "gluten", "milk", "egg", "fish", "nuts", "sesame" };
    private static readonly Regex Slug = new("^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.Compiled);
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    private readonly AppDbContext _db;
    private readonly IMealCatalogProvider _provider;

    public MealCatalogController(AppDbContext db, IMealCatalogProvider provider)
    {
        _db = db;
        _provider = provider;
    }

    [HttpGet("admin/me")]
    public async Task<IActionResult> Me(CancellationToken ct) => Ok(new { isAdmin = await IsAdminAsync(ct) });

    /// <summary>Formlar için seçenek listeleri.</summary>
    [HttpGet("admin/options")]
    public async Task<IActionResult> AdminOptions(CancellationToken ct)
    {
        if (!await IsAdminAsync(ct)) return Forbid();
        return Ok(new
        {
            types = Types,
            cuisines = Cuisines,
            meals = Meals,
            styles = StyleIds,
            equipment = EquipmentIds,
            methods = RecipeRenderer.MethodOrder,
            kinds = Kinds,
            aisles = Aisles,
            measureStyles = MeasureStyles,
            allergens = AllergenIds,
            units = new[] { "kg", "lt", "adet" },
        });
    }

    [HttpGet("admin/ingredients")]
    public async Task<IActionResult> Ingredients(CancellationToken ct)
    {
        if (!await IsAdminAsync(ct)) return Forbid();
        var rows = await _db.MealIngredients.AsNoTracking().ToListAsync(ct);
        return Ok(rows.OrderBy(row => row.Name, StringComparer.Create(Tr, false)).Select(row => new
        {
            row.Id,
            row.Name,
            row.Kind,
            row.Aisle,
            row.Unit,
            row.Price,
            row.Staple,
            row.IsActive,
            measure = MealCatalogStore.FromRow(row).Measure,
        }));
    }

    [HttpGet("admin/ingredients/{id}")]
    public async Task<IActionResult> Ingredient(string id, CancellationToken ct)
    {
        if (!await IsAdminAsync(ct)) return Forbid();
        var row = await _db.MealIngredients.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id, ct);
        if (row is null) return NotFound(new { message = "Malzeme bulunamadı." });
        var source = MealCatalogStore.FromRow(row);
        return Ok(new { ingredient = source, isActive = row.IsActive });
    }

    /// <summary>Malzeme ekler ya da günceller.</summary>
    [HttpPut("admin/ingredients/{id}")]
    public async Task<IActionResult> SaveIngredient(string id, [FromBody] IngredientEdit body, CancellationToken ct)
    {
        if (!await IsAdminAsync(ct)) return Forbid();
        var source = body.Ingredient;
        source.Id = id.Trim().ToLowerInvariant();
        var error = ValidateIngredient(source);
        if (error is not null) return BadRequest(new { message = error });

        var row = await _db.MealIngredients.FirstOrDefaultAsync(item => item.Id == source.Id, ct);
        if (row is null)
        {
            row = MealCatalogStore.ToRow(source);
            _db.MealIngredients.Add(row);
        }
        else
        {
            MealCatalogStore.ToRow(source, row);
        }
        row.IsActive = body.IsActive ?? row.IsActive;
        await _db.SaveChangesAsync(ct);
        await _provider.ReloadAsync(ct);
        return Ok(new { ingredient = MealCatalogStore.FromRow(row), isActive = row.IsActive });
    }

    [HttpGet("admin/recipes")]
    public async Task<IActionResult> Recipes([FromQuery] string? query, CancellationToken ct)
    {
        if (!await IsAdminAsync(ct)) return Forbid();
        var rows = await _db.MealRecipes.AsNoTracking()
            .Select(row => new { row.Id, row.Name, row.Type, row.Cuisine, row.Minutes, row.IsActive, row.Source, row.UpdatedAt, Items = row.Items.Count })
            .ToListAsync(ct);
        var needle = query?.Trim().ToLower(Tr);
        var loaded = _provider.Current.Recipes;
        return Ok(rows
            .Where(row => string.IsNullOrEmpty(needle) || row.Name.ToLower(Tr).Contains(needle) || row.Id.Contains(needle))
            .OrderBy(row => row.Name, StringComparer.Create(Tr, false))
            .Select(row => new
            {
                row.Id,
                row.Name,
                row.Type,
                row.Cuisine,
                row.Minutes,
                row.IsActive,
                row.Source,
                row.UpdatedAt,
                row.Items,
                // Aktif olduğu halde katalogda yoksa tarif hatalı demektir.
                broken = row.IsActive && !loaded.ContainsKey(row.Id),
            }));
    }

    [HttpGet("admin/recipes/{id}")]
    public async Task<IActionResult> Recipe(string id, CancellationToken ct)
    {
        if (!await IsAdminAsync(ct)) return Forbid();
        var row = await _db.MealRecipes.AsNoTracking()
            .Include(item => item.Items).Include(item => item.Steps).Include(item => item.Methods)
            .AsSplitQuery()
            .FirstOrDefaultAsync(item => item.Id == id, ct);
        if (row is null) return NotFound(new { message = "Tarif bulunamadı." });
        return Ok(ToEdit(MealCatalogStore.FromRow(row), row.IsActive));
    }

    /// <summary>Kaydetmeden tarifin uygulamada nasıl görüneceğini gösterir.</summary>
    [HttpPost("admin/recipes/preview")]
    public async Task<IActionResult> Preview([FromBody] RecipeEdit body, [FromQuery] int servings = 2, [FromQuery] string? method = null, CancellationToken ct = default)
    {
        if (!await IsAdminAsync(ct)) return Forbid();
        var (recipe, error) = BuildRecipe(body, _provider.Current);
        if (error is not null) return BadRequest(new { message = error });
        var catalog = _provider.Current;
        return Ok(ShoppingCalculator.Card(catalog, recipe!, servings, RecipeRenderer.PickMethod(recipe!, null, method)));
    }

    /// <summary>Tarif ekler ya da günceller.</summary>
    [HttpPut("admin/recipes/{id}")]
    public async Task<IActionResult> SaveRecipe(string id, [FromBody] RecipeEdit body, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (!await IsAdminAsync(ct)) return Forbid();
        body.Id = id.Trim().ToLowerInvariant();
        var (recipe, error) = BuildRecipe(body, _provider.Current);
        if (error is not null) return BadRequest(new { message = error });

        await using var transaction = await _db.Database.BeginTransactionAsync(ct);
        var row = await _db.MealRecipes.FirstOrDefaultAsync(item => item.Id == body.Id, ct);
        if (row is null)
        {
            row = MealCatalogStore.ToRow(recipe!);
            row.Source = "admin";
            _db.MealRecipes.Add(row);
        }
        else
        {
            await _db.MealRecipeItems.Where(item => item.RecipeId == row.Id).ExecuteDeleteAsync(ct);
            await _db.MealRecipeSteps.Where(item => item.RecipeId == row.Id).ExecuteDeleteAsync(ct);
            await _db.MealRecipeMethods.Where(item => item.RecipeId == row.Id).ExecuteDeleteAsync(ct);
            MealCatalogStore.ToRow(recipe!, row);
        }
        row.IsActive = body.IsActive ?? true;
        row.UpdatedByUserId = userId;
        await _db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await _provider.ReloadAsync(ct);
        return Ok(ToEdit(recipe!, row.IsActive));
    }

    /// <summary>Tarifi pasife alır (silmez; geri açılabilir).</summary>
    [HttpDelete("admin/recipes/{id}")]
    public async Task<IActionResult> DisableRecipe(string id, CancellationToken ct)
    {
        if (!await IsAdminAsync(ct)) return Forbid();
        var row = await _db.MealRecipes.FirstOrDefaultAsync(item => item.Id == id, ct);
        if (row is null) return NotFound(new { message = "Tarif bulunamadı." });
        row.IsActive = false;
        row.UpdatedAt = DateTime.UtcNow;
        row.UpdatedByUserId = CurrentUserId();
        await _db.SaveChangesAsync(ct);
        await _provider.ReloadAsync(ct);
        return Ok(new { success = true });
    }

    private static RecipeEdit ToEdit(MealRecipe recipe, bool isActive) => new()
    {
        Id = recipe.Id,
        Name = recipe.Name,
        Type = recipe.Type,
        Cuisine = recipe.Cuisine,
        Difficulty = recipe.Difficulty,
        Minutes = recipe.Minutes,
        WaitHours = recipe.WaitHours,
        Meals = recipe.Meals.ToList(),
        Styles = recipe.Styles.ToList(),
        Equip = recipe.Equip.ToList(),
        Sides = recipe.Sides.ToList(),
        Keeps = recipe.Keeps,
        Soak = recipe.Soak,
        Img = recipe.Img,
        IsActive = isActive,
        Items = recipe.SourceItems.Select(item => new RecipeEditItem { IngredientId = item.IngredientId, Grams = item.Grams, Optional = item.Optional }).ToList(),
        Steps = recipe.Steps.ToList(),
        Methods = recipe.Methods.Select(entry => new RecipeEditMethod { Method = entry.Key, Minutes = entry.Value.Minutes, Steps = entry.Value.Steps.ToList() }).ToList(),
    };

    private static (MealRecipe? Recipe, string? Error) BuildRecipe(RecipeEdit body, MealCatalog catalog)
    {
        if (string.IsNullOrWhiteSpace(body.Id) || !Slug.IsMatch(body.Id) || body.Id.Length > 80)
            return (null, "Kimlik küçük harf, rakam ve tire içermeli (örn. tavuk-sote).");
        var name = body.Name?.Trim() ?? string.Empty;
        if (name.Length is < 2 or > 150) return (null, "Tarif adı 2-150 karakter olmalı.");
        if (!Types.Contains(body.Type)) return (null, "Tarif türü geçersiz.");
        if (!Cuisines.Contains(body.Cuisine)) return (null, "Mutfak geçersiz.");
        var meals = body.Meals.Distinct().ToList();
        if (body.Type == "tatli") meals = new List<string> { "tatli" };
        if (meals.Count == 0 || meals.Any(meal => !Meals.Contains(meal))) return (null, "En az bir öğün seç.");
        if (body.Minutes is < 1 or > 600) return (null, "Süre 1-600 dakika olmalı.");
        if (body.Items.Count is 0 or > 40) return (null, "Tarifin 1-40 malzemesi olmalı.");
        foreach (var item in body.Items)
        {
            if (!catalog.Ingredients.ContainsKey(item.IngredientId)) return (null, $"Bilinmeyen malzeme: {item.IngredientId}");
            if (item.Grams is <= 0 or > 3000) return (null, $"{catalog.Ingredients[item.IngredientId].Name} için gram 0-3000 arasında olmalı.");
        }
        var steps = body.Steps.Select(step => step?.Trim() ?? string.Empty).Where(step => step.Length > 0).ToList();
        if (steps.Count is 0 or > 25 || steps.Any(step => step.Length > 1000)) return (null, "Tarifin 1-25 adımı olmalı (her biri en fazla 1000 karakter).");

        var recipe = new MealRecipe
        {
            Id = body.Id,
            Name = name,
            Type = body.Type,
            Cuisine = body.Cuisine,
            Difficulty = body.Difficulty is "orta" ? "orta" : "kolay",
            Minutes = body.Minutes,
            WaitHours = Math.Clamp(body.WaitHours, 0, 72),
            Meals = meals.ToArray(),
            Styles = body.Styles.Where(StyleIds.Contains).Distinct().ToArray(),
            Equip = body.Equip.Where(EquipmentIds.Contains).Distinct().ToArray(),
            Sides = body.Sides.Where(side => side != body.Id && catalog.Recipes.TryGetValue(side, out var sideRecipe) && sideRecipe.Type == "yan").Distinct().ToArray(),
            Keeps = body.Keeps,
            Soak = body.Soak,
            Img = body.Img,
            SourceItems = body.Items.Select(item => new RecipeItem(item.IngredientId, Math.Round(item.Grams, 1), item.Optional)).ToList(),
            Steps = steps.ToArray(),
        };
        foreach (var method in body.Methods)
        {
            if (!RecipeRenderer.MethodOrder.Contains(method.Method) || method.Method == recipe.MainMethod) return (null, $"Yapılış geçersiz: {method.Method}");
            var methodSteps = method.Steps.Select(step => step?.Trim() ?? string.Empty).Where(step => step.Length > 0).ToArray();
            if (methodSteps.Length == 0) continue;
            recipe.Methods[method.Method] = new RecipeMethod { Minutes = method.Minutes is > 0 and <= 600 ? method.Minutes : null, Steps = methodSteps };
        }

        try
        {
            // Tek başına kurulabildiğini (hesaplanan alanlar dahil) dene; yan yemekler yukarıda denetlendi.
            var sides = recipe.Sides;
            recipe.Sides = Array.Empty<string>();
            MealCatalog.Build(catalog.Ingredients.Values, new[] { recipe });
            recipe.Sides = sides;
        }
        catch (InvalidOperationException exception)
        {
            return (null, exception.Message.Replace($"Tarif '{recipe.Id}' adımında", "Adımda"));
        }
        return (recipe, null);
    }

    private static string? ValidateIngredient(MealIngredient source)
    {
        if (!Slug.IsMatch(source.Id) || source.Id.Length > 60) return "Kimlik küçük harf, rakam ve tire içermeli (örn. hindistan-cevizi).";
        if (string.IsNullOrWhiteSpace(source.Name) || source.Name.Length > 120) return "Malzeme adı gerekli.";
        if (!Kinds.Contains(source.Kind)) return "Malzeme türü geçersiz.";
        if (!Aisles.Contains(source.Aisle)) return "Reyon geçersiz.";
        if (source.Unit is not ("kg" or "lt" or "adet")) return "Birim kg, lt ya da adet olmalı.";
        if (source.Unit == "adet" && source.GramsPerUnit <= 0) return "Adetle satılan malzemede bir adedin gramı gerekli.";
        if (source.Price < 0 || source.Price > 100000) return "Fiyat geçersiz.";
        if (!MeasureStyles.Contains(source.Measure.Style)) return "Ölçü biçimi geçersiz.";
        var m = source.Measure;
        if (source.Measure.Style == "volume" && m.Cup <= 0 && m.Tbsp <= 0) return "Hacimle ölçülen malzemede su bardağı ya da yemek kaşığı gramı gerekli.";
        if (source.Measure.Style is "piece" or "bunch" && m.Piece <= 0) return "Adetle ölçülen malzemede bir adedin gramı gerekli.";
        if (source.Measure.Style == "spice" && m.Tsp <= 0) return "Baharatta çay kaşığı gramı gerekli.";
        source.Allergens = source.Allergens.Where(AllergenIds.Contains).Distinct().ToArray();
        source.Season = source.Season.Where(month => month is >= 1 and <= 12).Distinct().ToArray();
        source.Name = source.Name.Trim();
        source.Search ??= new MarketSearchRule();
        if (string.IsNullOrWhiteSpace(source.Search.Q)) source.Search.Q = source.Name.ToLower(Tr);
        return null;
    }

    private async Task<bool> IsAdminAsync(CancellationToken ct)
    {
        var userId = CurrentUserId();
        return userId is int id && await _db.AppAdmins.AsNoTracking().AnyAsync(admin => admin.UserId == id, ct);
    }

    private int? CurrentUserId()
    {
        var claim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return int.TryParse(claim, out var userId) && userId > 0 ? userId : null;
    }
}

public sealed class IngredientEdit
{
    public MealIngredient Ingredient { get; set; } = new();
    public bool? IsActive { get; set; }
}

public sealed class RecipeEdit
{
    public string Id { get; set; } = string.Empty;
    public string? Name { get; set; }
    public string Type { get; set; } = "ana";
    public string Cuisine { get; set; } = "turk";
    public string Difficulty { get; set; } = "kolay";
    public int Minutes { get; set; }
    public decimal WaitHours { get; set; }
    public List<string> Meals { get; set; } = new();
    public List<string> Styles { get; set; } = new();
    public List<string> Equip { get; set; } = new();
    public List<string> Sides { get; set; } = new();
    public bool Keeps { get; set; }
    public bool Soak { get; set; }
    public bool Img { get; set; }
    public bool? IsActive { get; set; }
    public List<RecipeEditItem> Items { get; set; } = new();
    public List<string> Steps { get; set; } = new();
    public List<RecipeEditMethod> Methods { get; set; } = new();
}

public sealed class RecipeEditItem
{
    public string IngredientId { get; set; } = string.Empty;
    public decimal Grams { get; set; }
    public bool Optional { get; set; }
}

public sealed class RecipeEditMethod
{
    public string Method { get; set; } = string.Empty;
    public int? Minutes { get; set; }
    public List<string> Steps { get; set; } = new();
}
