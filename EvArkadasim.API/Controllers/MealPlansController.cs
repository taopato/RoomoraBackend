using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Application.Features.MealPlans;
using Domain.Entities;
using EvArkadasim.API.Services.MealPlans;
using EvArkadasim.API.Services.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Persistence.Contexts;

namespace EvArkadasim.API.Controllers;

/// <summary>
/// Haftalık yemek planı: tercihler, plan üretme (yapay zekâsız, kural tabanlı), kaydetme,
/// kişisel plan ile ev planını bağlama ve alışveriş listesini Ev Notları'na aktarma.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class MealPlansController : ControllerBase
{
    private const string PersonalScope = "personal";
    private const string HouseScope = "house";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] Styles = { "ev", "pratik", "fit", "dunya", "ekonomik" };
    private static readonly string[] AllergenIds = { "gluten", "milk", "egg", "fish", "nuts", "sesame" };

    private readonly AppDbContext _db;
    private readonly IMarketPriceSource _prices;
    private readonly IPushNotificationService _push;
    private readonly ILogger<MealPlansController> _logger;
    private readonly MealCatalog _catalog;

    public MealPlansController(AppDbContext db, IMarketPriceSource prices, IPushNotificationService push, IMealCatalogProvider catalog, ILogger<MealPlansController> logger)
    {
        _catalog = catalog.Current;
        _db = db;
        _prices = prices;
        _push = push;
        _logger = logger;
    }

    /// <summary>Sihirbaz seçenekleri: sevmediğim listesi için malzemeler, tarzlar, alerjenler, marketler.</summary>
    [HttpGet("options")]
    public IActionResult Options()
    {
        var used = _catalog.Recipes.Values.SelectMany(recipe => recipe.Ingredients.Select(item => item.IngredientId)).ToHashSet();
        var tr = StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), false);
        return Ok(new
        {
            ingredients = _catalog.Ingredients.Values
                .Where(ingredient => used.Contains(ingredient.Id) && !ingredient.Staple)
                .OrderBy(ingredient => ingredient.Name, tr)
                .Select(ingredient => new { ingredient.Id, ingredient.Name, ingredient.Kind, ingredient.Aisle }),
            styles = Styles,
            allergens = AllergenIds,
            markets = MarketNames.Known.Select(market => new { id = market, label = MarketNames.Label(market) }),
            recipeCount = _catalog.Recipes.Values.Count(recipe => recipe.Type != "yan"),
            cuisines = MealVocabulary.Cuisines.Select(item => new
            {
                id = item.Id,
                label = item.Label,
                count = _catalog.Recipes.Values.Count(recipe => recipe.Cuisine == item.Id && recipe.Type != "yan"),
                examples = _catalog.Recipes.Values.Where(recipe => recipe.Cuisine == item.Id && recipe.Type == "ana").Take(3).Select(recipe => recipe.Name),
            }),
            equipment = MealVocabulary.Equipment.Select(item => new { id = item.Id, label = item.Label }),
            proteins = MealVocabulary.Proteins.Select(item => new
            {
                id = item.Id,
                label = item.Label,
                count = _catalog.Recipes.Values.Count(recipe => recipe.Type == "ana" && recipe.ProteinGroup == item.Id),
            }),
            bases = MealVocabulary.Bases.Select(item => new { id = item.Id, label = item.Label }),
            dessertCount = _catalog.Recipes.Values.Count(recipe => recipe.Type == "tatli"),
        });
    }

    /// <summary>Tarif tarama: mutfak, tür, yapılış (airfryer, thermomix…) ve isimle süzülür.</summary>
    [HttpGet("recipes")]
    public async Task<IActionResult> Recipes([FromQuery] string? cuisine, [FromQuery] string? type, [FromQuery] string? method,
        [FromQuery] string? query, [FromQuery] bool fitsMe = true, CancellationToken ct = default)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        var prefs = await LoadPreferencesAsync(userId.Value, ct) ?? DefaultPreferences();
        var tr = CultureInfo.GetCultureInfo("tr-TR");
        var text = query?.Trim().ToLower(tr);
        var list = _catalog.Recipes.Values
            .Where(recipe => string.IsNullOrEmpty(cuisine) || recipe.Cuisine == cuisine)
            .Where(recipe => string.IsNullOrEmpty(type) ? recipe.Type != "yan" : recipe.Type == type)
            .Where(recipe => string.IsNullOrEmpty(method) || RecipeRenderer.AvailableMethods(recipe, null).Contains(method))
            .Where(recipe => string.IsNullOrEmpty(text) || recipe.Name.ToLower(tr).Contains(text)
                || recipe.Ingredients.Any(item => _catalog.Ingredients[item.IngredientId].Name.ToLower(tr).Contains(text)))
            .Where(recipe => !fitsMe || RecipeExplorer.Fits(recipe, prefs, checkEquipment: false))
            .OrderByDescending(recipe => prefs.LikedRecipeIds.Contains(recipe.Id))
            .ThenBy(recipe => recipe.Name, StringComparer.Create(tr, false))
            .Select(recipe => RecipeExplorer.Summary(recipe, prefs.Equipment, prefs))
            .ToList();
        return Ok(new { recipes = list, total = list.Count });
    }

    /// <summary>Kişi sayısı ve yapılışa göre ev ölçüleriyle tarif kartı.</summary>
    [HttpGet("recipes/{id}")]
    public async Task<IActionResult> Recipe(string id, [FromQuery] int servings = 2, [FromQuery] string? method = null, CancellationToken ct = default)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        if (!_catalog.Recipes.TryGetValue(id, out var recipe)) return NotFound(new { message = "Tarif bulunamadı." });
        var prefs = await LoadPreferencesAsync(userId.Value, ct) ?? DefaultPreferences();
        var chosen = method is not null && RecipeRenderer.AvailableMethods(recipe, null).Contains(method)
            ? method
            : RecipeRenderer.PickMethod(recipe, prefs.Equipment, null);
        var card = ShoppingCalculator.Card(_catalog, recipe, servings, chosen);
        return Ok(new
        {
            card,
            liked = prefs.LikedRecipeIds.Contains(id),
            disliked = prefs.DislikedRecipeIds.Contains(id),
            cuisineLabel = MealVocabulary.CuisineLabel(recipe.Cuisine),
        });
    }

    /// <summary>Damak zevki testi: daha önce oylanmamış, çeşitli tarifler.</summary>
    [HttpGet("quiz")]
    public async Task<IActionResult> Quiz([FromQuery] int count = 12, [FromQuery] int? seed = null, CancellationToken ct = default)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        var prefs = await LoadPreferencesAsync(userId.Value, ct) ?? DefaultPreferences();
        var recipes = RecipeExplorer.Quiz(_catalog, prefs, Math.Clamp(count, 1, 30), seed ?? Random.Shared.Next());
        return Ok(new
        {
            recipes = recipes.Select(recipe => new
            {
                summary = RecipeExplorer.Summary(recipe, prefs.Equipment),
                cuisineLabel = MealVocabulary.CuisineLabel(recipe.Cuisine),
                ingredients = recipe.Ingredients.Where(item => !item.Optional)
                    .Select(item => _catalog.Ingredients[item.IngredientId]).Where(ingredient => !ingredient.Staple)
                    .Take(5).Select(ingredient => ingredient.Name),
            }),
            liked = prefs.LikedRecipeIds.Count,
            disliked = prefs.DislikedRecipeIds.Count,
        });
    }

    /// <summary>Tat testi cevapları: like / dislike / clear. Tercihlere kaydedilir.</summary>
    [HttpPost("quiz")]
    public async Task<IActionResult> QuizAnswers([FromBody] QuizAnswersRequest request, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        var prefs = await LoadPreferencesAsync(userId.Value, ct) ?? DefaultPreferences();
        foreach (var (recipeId, answer) in request.Answers.Take(100))
        {
            if (!_catalog.Recipes.ContainsKey(recipeId)) continue;
            prefs.LikedRecipeIds.Remove(recipeId);
            prefs.DislikedRecipeIds.Remove(recipeId);
            if (answer == "like") prefs.LikedRecipeIds.Add(recipeId);
            else if (answer == "dislike") prefs.DislikedRecipeIds.Add(recipeId);
        }
        var clean = Sanitize(prefs);
        await SavePreferencesAsync(userId.Value, clean, ct);
        return Ok(new { liked = clean.LikedRecipeIds.Count, disliked = clean.DislikedRecipeIds.Count, preferences = clean });
    }

    /// <summary>"Bugün ne pişirsem?": eldeki malzemelerle yapılabilecekler ve 1-2 eksikle yapılabilecekler.</summary>
    [HttpPost("suggest")]
    public async Task<IActionResult> Suggest([FromBody] SuggestRequest request, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        var prefs = await LoadPreferencesAsync(userId.Value, ct) ?? DefaultPreferences();
        request.Have = request.Have.Where(_catalog.Ingredients.ContainsKey).Distinct().Take(100).ToList();
        if (request.Have.Count == 0) return BadRequest(new { message = "En az bir malzeme seç." });
        if (request.SavePantry)
        {
            prefs.Pantry = prefs.Pantry.Union(request.Have).ToList();
            await SavePreferencesAsync(userId.Value, Sanitize(prefs), ct);
        }
        var suggestions = RecipeExplorer.Suggest(_catalog, prefs, request);
        // Az malzeme seçilince (dolap listesi de boşsa) hiçbir tarif 2 eksikle çıkmayabiliyor;
        // boş ekran yerine biraz daha alışveriş isteyen en yakın tarifleri göster.
        var widened = false;
        if (suggestions.Count < 3 && request.MaxMissing < 5)
        {
            var wider = RecipeExplorer.Suggest(_catalog, prefs, new SuggestRequest
            {
                Have = request.Have, Servings = request.Servings, Meal = request.Meal, Type = request.Type,
                MaxMinutes = request.MaxMinutes, MaxMissing = 5, Limit = 12,
            });
            if (wider.Count > suggestions.Count)
            {
                suggestions = wider;
                widened = true;
            }
        }
        return Ok(new
        {
            ready = suggestions.Where(item => item.Missing.Count == 0),
            almost = suggestions.Where(item => item.Missing.Count > 0),
            pantry = prefs.Pantry,
            widened,
        });
    }

    [HttpGet("preferences")]
    public async Task<IActionResult> GetPreferences(CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        var stored = await LoadPreferencesAsync(userId.Value, ct);
        return Ok(new { saved = stored is not null, preferences = stored ?? DefaultPreferences() });
    }

    [HttpPut("preferences")]
    public async Task<IActionResult> PutPreferences([FromBody] FoodPreferences preferences, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        KeepOwnedLists(preferences, await LoadPreferencesAsync(userId.Value, ct));
        var clean = Sanitize(preferences);
        await SavePreferencesAsync(userId.Value, clean, ct);
        return Ok(clean);
    }

    /// <summary>"Evde genelde bulunur" listesini değiştirir (boş liste temizler).</summary>
    [HttpPut("pantry")]
    public async Task<IActionResult> PutPantry([FromBody] List<string> pantry, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        var prefs = await LoadPreferencesAsync(userId.Value, ct) ?? DefaultPreferences();
        prefs.Pantry = pantry;
        var clean = Sanitize(prefs);
        await SavePreferencesAsync(userId.Value, clean, ct);
        return Ok(new { pantry = clean.Pantry });
    }

    /// <summary>Ev üyeleri ve ev planında dikkate alınacak sevmedikleri.</summary>
    [HttpGet("house/{houseId:int}/members")]
    public async Task<IActionResult> HouseMembers(int houseId, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        if (!await IsMemberAsync(houseId, userId.Value, ct)) return Forbid();

        var members = await ActiveMembersAsync(houseId, ct);
        var memberIds = members.Select(member => member.Id).ToList();
        var stored = await _db.UserFoodPreferences.AsNoTracking()
            .Where(preference => memberIds.Contains(preference.UserId))
            .ToDictionaryAsync(preference => preference.UserId, ct);

        return Ok(members.Select(member =>
        {
            var preference = stored.TryGetValue(member.Id, out var row) ? Parse(row.DataJson) : null;
            return new
            {
                userId = member.Id,
                name = member.Name,
                hasPreferences = preference is not null,
                diet = preference?.Diet ?? "hepsi",
                allergens = preference?.Allergens ?? new List<string>(),
                dislikes = (preference?.DislikedIngredientIds ?? new List<string>())
                    .Where(_catalog.Ingredients.ContainsKey)
                    .Select(id => new { id, name = _catalog.Ingredients[id].Name }),
            };
        }));
    }

    /// <summary>Konumun yakınındaki market şubeleri (her zincirin en yakını).</summary>
    [HttpGet("branches")]
    public async Task<IActionResult> Branches([FromQuery] double latitude, [FromQuery] double longitude, [FromQuery] int distanceKm = 3, CancellationToken ct = default)
    {
        if (latitude is < 35 or > 43 || longitude is < 25 or > 45)
            return BadRequest(new { message = "Konum Türkiye sınırları içinde olmalı." });
        if (_prices is not MarketFiyatiPriceSource source) return Ok(Array.Empty<object>());
        var branches = await source.GetBranchesAsync(Math.Round(latitude, 2), Math.Round(longitude, 2), Math.Clamp(distanceKm, 1, 10), ct);
        return Ok(branches.Select(branch => new
        {
            branch.Market,
            label = MarketNames.Label(branch.Market),
            branch.Name,
            branch.DistanceMeters,
        }));
    }

    /// <summary>Planı üretir, kaydetmez. Bir öğünü değiştirmek için diğerlerini kilitleyip o öğünü "avoid" ile tekrar çağır.</summary>
    [HttpPost("generate")]
    public async Task<IActionResult> Generate([FromBody] GenerateMealPlanRequest request, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        var context = await BuildContextAsync(userId.Value, request, ct);
        if (context.Error is not null) return context.Error;

        if (request.SavePreferences && request.Preferences is not null)
            await SavePreferencesAsync(userId.Value, context.OwnPreferences, ct);

        var result = await RunPlannerAsync(context, ct);
        return Ok(new
        {
            plan = result,
            scope = context.Scope,
            weekStart = context.WeekStart.ToString("yyyy-MM-dd"),
            participants = context.Participants.Select(member => new { userId = member.Id, name = member.Name }),
            housePlan = context.HousePlan is null ? null : await ToDtoAsync(context.HousePlan, ct),
        });
    }

    /// <summary>Planı kaydeder. Locks tüm öğünleri içerir; sunucu planı aynı seçimlerle yeniden hesaplar.</summary>
    [HttpPost]
    public async Task<IActionResult> Save([FromBody] GenerateMealPlanRequest request, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        var context = await BuildContextAsync(userId.Value, request, ct);
        if (context.Error is not null) return context.Error;

        var result = await RunPlannerAsync(context, ct);
        if (result.Slots.Count == 0) return BadRequest(new { message = "Kaydedilecek öğün yok." });

        if (request.Cooks is { Count: > 0 } && context.Scope == HouseScope)
        {
            var allowed = context.Participants.Select(member => member.Id).ToHashSet();
            foreach (var slot in result.Slots)
            {
                if (request.Cooks.TryGetValue(slot.Key, out var cook))
                    slot.CookUserId = cook is not null && allowed.Contains(cook.Value) ? cook : null;
            }
        }

        var weekStart = context.WeekStart.ToDateTime(TimeOnly.MinValue);
        var existing = context.Scope == HouseScope
            ? await _db.MealPlans.FirstOrDefaultAsync(plan => plan.Scope == HouseScope && plan.HouseId == context.HouseId && plan.WeekStart == weekStart && plan.DeletedAt == null, ct)
            : await _db.MealPlans.FirstOrDefaultAsync(plan => plan.Scope == PersonalScope && plan.OwnerUserId == userId.Value && plan.WeekStart == weekStart && plan.DeletedAt == null, ct);

        var isNew = existing is null;
        var entity = existing ?? new MealPlan
        {
            OwnerUserId = userId.Value,
            Scope = context.Scope,
            WeekStart = weekStart,
            CreatedAt = DateTime.UtcNow,
        };
        entity.HouseId = context.HouseId;
        entity.ParticipantUserIdsJson = JsonSerializer.Serialize(context.Participants.Select(member => member.Id));
        entity.InputJson = JsonSerializer.Serialize(new StoredInput
        {
            Preferences = context.PlanningPreferences,
            Servings = context.Servings,
            Seed = result.Seed,
            Locks = result.Slots.ToDictionary(slot => slot.Key, slot => slot.Leftover ? MealPlanner.LeftoverToken : slot.RecipeId),
        }, Json);
        entity.ResultJson = JsonSerializer.Serialize(result, Json);
        entity.UpdatedAt = DateTime.UtcNow;
        if (isNew) _db.MealPlans.Add(entity);
        await _db.SaveChangesAsync(ct);

        if (isNew && context.Scope == HouseScope)
            await NotifyHousePlanAsync(entity, context, ct);

        return Ok(await ToDtoAsync(entity, ct));
    }

    /// <summary>Haftanın kişisel ve ev planı birlikte (bağlı görünüm).</summary>
    [HttpGet("week")]
    public async Task<IActionResult> Week([FromQuery] int? houseId, [FromQuery] DateTime? weekStart, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        if (houseId is > 0 && !await IsMemberAsync(houseId.Value, userId.Value, ct)) return Forbid();

        var week = MondayOf(weekStart ?? DateTime.UtcNow.AddHours(3)).ToDateTime(TimeOnly.MinValue);
        var personal = await _db.MealPlans.AsNoTracking()
            .FirstOrDefaultAsync(plan => plan.Scope == PersonalScope && plan.OwnerUserId == userId.Value && plan.WeekStart == week && plan.DeletedAt == null, ct);
        var house = houseId is > 0
            ? await _db.MealPlans.AsNoTracking()
                .FirstOrDefaultAsync(plan => plan.Scope == HouseScope && plan.HouseId == houseId && plan.WeekStart == week && plan.DeletedAt == null, ct)
            : null;

        return Ok(new
        {
            weekStart = week.ToString("yyyy-MM-dd"),
            personal = personal is null ? null : await ToDtoAsync(personal, ct),
            house = house is null ? null : await ToDtoAsync(house, ct),
            includesMe = house is not null && ReadIds(house.ParticipantUserIdsJson).Contains(userId.Value),
        });
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        var plan = await _db.MealPlans.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id && item.DeletedAt == null, ct);
        if (plan is null) return NotFound(new { message = "Plan bulunamadı." });
        if (!await CanSeeAsync(plan, userId.Value, ct)) return Forbid();
        return Ok(await ToDtoAsync(plan, ct));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        var plan = await _db.MealPlans.FirstOrDefaultAsync(item => item.Id == id && item.DeletedAt == null, ct);
        if (plan is null) return NotFound(new { message = "Plan bulunamadı." });
        var allowed = plan.Scope == PersonalScope
            ? plan.OwnerUserId == userId.Value
            : plan.HouseId is int houseId && await IsMemberAsync(houseId, userId.Value, ct);
        if (!allowed) return Forbid();
        plan.DeletedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Ok(new { success = true });
    }

    /// <summary>Ev planında bir öğünü kimin pişireceğini değiştirir.</summary>
    [HttpPut("{id:int}/cook")]
    public async Task<IActionResult> SetCook(int id, [FromBody] SetCookRequest request, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        var plan = await _db.MealPlans.FirstOrDefaultAsync(item => item.Id == id && item.DeletedAt == null && item.Scope == HouseScope, ct);
        if (plan?.HouseId is not int houseId) return NotFound(new { message = "Ev planı bulunamadı." });
        if (!await IsMemberAsync(houseId, userId.Value, ct)) return Forbid();

        var participants = ReadIds(plan.ParticipantUserIdsJson);
        if (request.UserId is int cook && !participants.Contains(cook))
            return BadRequest(new { message = "Bu kişi planın katılımcısı değil." });

        var result = JsonSerializer.Deserialize<MealPlanResult>(plan.ResultJson, Json) ?? new MealPlanResult();
        var slot = result.Slots.FirstOrDefault(item => item.Key == request.SlotKey);
        if (slot is null) return NotFound(new { message = "Öğün bulunamadı." });
        slot.CookUserId = request.UserId;
        plan.ResultJson = JsonSerializer.Serialize(result, Json);
        plan.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Ok(await ToDtoAsync(plan, ct));
    }

    /// <summary>Ev planının alışveriş listesini Ev Notları'na yeni bir kategori olarak ekler.</summary>
    [HttpPost("{id:int}/notes")]
    public async Task<IActionResult> ExportToNotes(int id, CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        var plan = await _db.MealPlans.FirstOrDefaultAsync(item => item.Id == id && item.DeletedAt == null, ct);
        if (plan?.HouseId is not int houseId) return NotFound(new { message = "Plan bulunamadı." });
        if (!await IsMemberAsync(houseId, userId.Value, ct)) return Forbid();
        if (plan.Scope != HouseScope && plan.OwnerUserId != userId.Value) return Forbid();

        var result = JsonSerializer.Deserialize<MealPlanResult>(plan.ResultJson, Json) ?? new MealPlanResult();
        var lines = result.Shopping.Where(line => !line.Staple).ToList();
        if (lines.Count == 0) return BadRequest(new { message = "Listede ürün yok." });

        if (plan.NotesSectionId is int previous)
        {
            var old = await _db.HouseNoteSections.FirstOrDefaultAsync(section => section.Id == previous && section.DeletedAt == null, ct);
            if (old is not null) return Ok(new { sectionId = old.Id, title = old.Title, created = false });
        }

        var monday = DateOnly.FromDateTime(plan.WeekStart);
        var tr = CultureInfo.GetCultureInfo("tr-TR");
        var title = $"Market · {monday.ToString("d MMM", tr)}–{monday.AddDays(6).ToString("d MMM", tr)} menüsü";
        if (plan.Scope == PersonalScope) title += " (kişisel)";

        var now = DateTime.UtcNow;
        var section = new HouseNoteSection { HouseId = houseId, Title = title, CreatedByUserId = userId.Value, CreatedAt = now };
        _db.HouseNoteSections.Add(section);
        await _db.SaveChangesAsync(ct);

        var splitMarkets = result.BestSplit?.Assignment;
        foreach (var line in lines)
        {
            var where = splitMarkets is not null && splitMarkets.TryGetValue(line.IngredientId, out var market)
                ? $" · {MarketNames.Label(market)}"
                : string.Empty;
            _db.HouseNoteItems.Add(new HouseNoteItem
            {
                SectionId = section.Id,
                Content = $"{line.Name} — {line.Buy}{where}",
                CreatedByUserId = userId.Value,
                CreatedAt = now,
            });
        }
        plan.NotesSectionId = section.Id;
        await _db.SaveChangesAsync(ct);
        return Ok(new { sectionId = section.Id, title, created = true });
    }

    // ---------------------------------------------------------------- yardımcılar

    private async Task<MealPlanResult> RunPlannerAsync(PlanContext context, CancellationToken ct)
    {
        var planner = new MealPlanner(_catalog);
        var input = new MealPlanInput
        {
            Preferences = context.PlanningPreferences,
            Servings = context.Servings,
            Locks = context.Locks,
            Avoid = context.Avoid,
            ExcludedSlots = context.ExcludedSlots,
            Seed = context.Seed,
            Month = context.WeekStart.AddDays(3).Month,
            RecentRecipeIds = await RecentRecipeIdsAsync(context, ct),
        };

        // Önce tahmini fiyatla plan kur, sonra yalnız listedeki ürünlerin canlı fiyatını çek.
        var draft = planner.Plan(input);
        MarketPriceSnapshot? snapshot = null;
        if (context.PlanningPreferences.Location is { } location)
        {
            var needed = draft.Shopping.Select(line => _catalog.Ingredients[line.IngredientId]).ToList();
            try
            {
                snapshot = await _prices.GetPricesAsync(needed, location, ct);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogWarning(exception, "Market fiyatları alınamadı; tahmini fiyat kullanılacak.");
            }
        }

        input.Seed = draft.Seed;
        input.Locks = draft.Slots.ToDictionary(slot => slot.Key, slot => slot.Leftover ? MealPlanner.LeftoverToken : slot.RecipeId);
        var result = planner.Plan(input, snapshot);
        foreach (var slot in result.Slots)
            slot.Locked = context.Locks.ContainsKey(slot.Key);
        result.Notes.InsertRange(0, context.Notes);

        if (context.Scope == HouseScope)
            MealPlanner.AssignCooks(result, context.Participants.Select(member => member.Id).ToList());
        return result;
    }

    /// <summary>Aynı kişinin (ev planında evin) önceki iki haftasındaki ana yemek ve çorbalar.</summary>
    private async Task<HashSet<string>> RecentRecipeIdsAsync(PlanContext context, CancellationToken ct)
    {
        var week = context.WeekStart.ToDateTime(TimeOnly.MinValue);
        var from = week.AddDays(-14);
        var query = _db.MealPlans.AsNoTracking().Where(plan => plan.DeletedAt == null && plan.WeekStart >= from && plan.WeekStart < week);
        query = context.Scope == HouseScope
            ? query.Where(plan => plan.Scope == HouseScope && plan.HouseId == context.HouseId)
            : query.Where(plan => plan.Scope == PersonalScope && plan.OwnerUserId == context.UserId);
        var recent = new HashSet<string>(StringComparer.Ordinal);
        foreach (var json in await query.Select(plan => plan.ResultJson).ToListAsync(ct))
        {
            try
            {
                var result = JsonSerializer.Deserialize<MealPlanResult>(json, Json);
                foreach (var slot in result?.Slots ?? new()) recent.Add(slot.RecipeId);
            }
            catch (JsonException)
            {
                // Bozuk eski kayıt planı engellemesin.
            }
        }
        return recent;
    }

    private async Task<PlanContext> BuildContextAsync(int userId, GenerateMealPlanRequest request, CancellationToken ct)
    {
        var context = new PlanContext
        {
            UserId = userId,
            Scope = request.Scope == HouseScope ? HouseScope : PersonalScope,
            WeekStart = MondayOf(request.WeekStart ?? DateTime.UtcNow.AddHours(3)),
            Locks = (request.Locks ?? new()).Where(entry => entry.Value == MealPlanner.LeftoverToken || _catalog.Recipes.ContainsKey(entry.Value))
                .ToDictionary(entry => entry.Key, entry => entry.Value),
            Avoid = request.Avoid ?? new(),
            Seed = request.Seed,
        };

        var stored = await LoadPreferencesAsync(userId, ct);
        FoodPreferences own;
        if (request.Preferences is not null)
        {
            KeepOwnedLists(request.Preferences, stored);
            own = Sanitize(request.Preferences);
        }
        else
        {
            own = stored ?? DefaultPreferences();
        }
        context.OwnPreferences = own;

        if (request.HouseId is int houseId and > 0)
        {
            if (!await IsMemberAsync(houseId, userId, ct))
            {
                context.Error = Forbid();
                return context;
            }
            context.HouseId = houseId;
        }

        if (context.Scope == HouseScope)
        {
            if (context.HouseId is null)
            {
                context.Error = BadRequest(new { message = "Ev planı için ev seçilmeli." });
                return context;
            }

            var members = await ActiveMembersAsync(context.HouseId.Value, ct);
            var wanted = request.ParticipantUserIds is { Count: > 0 } ? request.ParticipantUserIds.ToHashSet() : members.Select(member => member.Id).ToHashSet();
            wanted.Add(userId);
            context.Participants = members.Where(member => wanted.Contains(member.Id)).ToList();

            var others = context.Participants.Where(member => member.Id != userId).Select(member => member.Id).ToList();
            var otherPreferences = await _db.UserFoodPreferences.AsNoTracking()
                .Where(preference => others.Contains(preference.UserId))
                .ToListAsync(ct);

            var merged = Clone(own);
            var mergedNames = new List<string>();
            foreach (var row in otherPreferences)
            {
                var preference = Parse(row.DataJson);
                if (preference is null) continue;
                var added = preference.DislikedIngredientIds.Where(id => !merged.DislikedIngredientIds.Contains(id)).ToList();
                merged.DislikedIngredientIds.AddRange(added);
                merged.Allergens = merged.Allergens.Union(preference.Allergens).ToList();
                merged.Diet = StricterDiet(merged.Diet, preference.Diet);
                // Beğeniler toplanır (iki kişi beğendiyse daha çok öne çıkar), sevilmeyen tarif kimse için gelmez.
                merged.LikedRecipeIds.AddRange(preference.LikedRecipeIds.Where(_catalog.Recipes.ContainsKey));
                merged.DislikedRecipeIds = merged.DislikedRecipeIds.Union(preference.DislikedRecipeIds).ToList();
                merged.FavoriteProteins = merged.FavoriteProteins.Union(preference.FavoriteProteins).ToList();
                merged.FavoriteBases = merged.FavoriteBases.Union(preference.FavoriteBases).ToList();
                var name = context.Participants.First(member => member.Id == row.UserId).Name;
                var parts = added.Where(_catalog.Ingredients.ContainsKey).Select(id => _catalog.Ingredients[id].Name.ToLower(CultureInfo.GetCultureInfo("tr-TR"))).ToList();
                if (parts.Count > 0) mergedNames.Add($"{name} ({string.Join(", ", parts.Take(4))}{(parts.Count > 4 ? "…" : "")})");
            }
            if (mergedNames.Count > 0)
                context.Notes.Add("Ev arkadaşlarının sevmedikleri de çıkarıldı: " + string.Join("; ", mergedNames) + ".");
            if (merged.Diet != own.Diet)
                context.Notes.Add(merged.Diet == "vejetaryen" ? "Katılımcılardan biri vejetaryen olduğu için plan etsiz hazırlandı." : "Katılımcılardan biri kırmızı et ve tavuk yemediği için plan buna göre hazırlandı.");

            context.PlanningPreferences = merged;
            context.Servings = Math.Clamp(request.Servings ?? context.Participants.Count, 1, 12);
        }
        else
        {
            var me = await _db.Users.AsNoTracking().Where(user => user.Id == userId)
                .Select(user => new Member(user.Id, (user.FirstName + " " + user.LastName).Trim()))
                .FirstAsync(ct);
            context.Participants = new List<Member> { me };
            context.PlanningPreferences = own;
            context.Servings = Math.Clamp(request.Servings ?? 1, 1, 12);

            // Kişisel planı ev planına bağla: ev planında olduğum öğünleri tekrar planlama.
            if (context.HouseId is int linkedHouse && request.LinkHousePlan)
            {
                var weekStart = context.WeekStart.ToDateTime(TimeOnly.MinValue);
                var housePlan = await _db.MealPlans.AsNoTracking()
                    .FirstOrDefaultAsync(plan => plan.Scope == HouseScope && plan.HouseId == linkedHouse && plan.WeekStart == weekStart && plan.DeletedAt == null, ct);
                if (housePlan is not null && ReadIds(housePlan.ParticipantUserIdsJson).Contains(userId))
                {
                    var houseResult = JsonSerializer.Deserialize<MealPlanResult>(housePlan.ResultJson, Json);
                    if (houseResult is not null)
                    {
                        context.ExcludedSlots = houseResult.Slots.Select(slot => slot.Key).ToHashSet();
                        context.HousePlan = housePlan;
                        if (context.ExcludedSlots.Count > 0)
                            context.Notes.Add($"Ev planındaki {context.ExcludedSlots.Count} öğün kişisel plana eklenmedi; onların alışverişi ev listesinde.");
                    }
                }
            }
        }

        return context;
    }

    private async Task NotifyHousePlanAsync(MealPlan plan, PlanContext context, CancellationToken ct)
    {
        try
        {
            var owner = context.Participants.FirstOrDefault(member => member.Id == plan.OwnerUserId)?.Name ?? "Bir ev arkadaşın";
            var firstName = owner.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? owner;
            foreach (var member in context.Participants.Where(member => member.Id != plan.OwnerUserId))
            {
                await _push.SendAsync(
                    member.Id,
                    "group",
                    "Haftalık ev menüsü hazır",
                    $"{firstName} {WeekPhrase(plan.WeekStart)} ev menüsünü ve market listesini hazırladı.",
                    "Weekly house menu is ready",
                    $"{firstName} planned {WeekPhrase(plan.WeekStart, english: true)} house menu and shopping list.",
                    new { route = "YemekPlaniSonuc", type = "mealPlan", houseId = plan.HouseId, planId = plan.Id },
                    ct);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "Ev menüsü bildirimi gönderilemedi.");
        }
    }

    private async Task<object> ToDtoAsync(MealPlan plan, CancellationToken ct)
    {
        var participantIds = ReadIds(plan.ParticipantUserIdsJson);
        var names = await _db.Users.AsNoTracking()
            .Where(user => participantIds.Contains(user.Id) || user.Id == plan.OwnerUserId)
            .Select(user => new { user.Id, Name = (user.FirstName + " " + user.LastName).Trim() })
            .ToDictionaryAsync(user => user.Id, user => user.Name, ct);
        var input = JsonSerializer.Deserialize<StoredInput>(plan.InputJson, Json);
        return new
        {
            id = plan.Id,
            scope = plan.Scope,
            houseId = plan.HouseId,
            weekStart = plan.WeekStart.ToString("yyyy-MM-dd"),
            ownerUserId = plan.OwnerUserId,
            ownerName = names.GetValueOrDefault(plan.OwnerUserId),
            participants = participantIds.Select(id => new { userId = id, name = names.GetValueOrDefault(id) ?? "Üye" }),
            notesSectionId = plan.NotesSectionId,
            updatedAt = plan.UpdatedAt ?? plan.CreatedAt,
            preferences = input?.Preferences,
            servings = input?.Servings,
            plan = JsonSerializer.Deserialize<MealPlanResult>(plan.ResultJson, Json),
        };
    }

    private async Task<bool> CanSeeAsync(MealPlan plan, int userId, CancellationToken ct) =>
        plan.Scope == PersonalScope
            ? plan.OwnerUserId == userId
            : plan.HouseId is int houseId && await IsMemberAsync(houseId, userId, ct);

    private Task<bool> IsMemberAsync(int houseId, int userId, CancellationToken ct) =>
        _db.HouseMembers.AsNoTracking().AnyAsync(member => member.HouseId == houseId && member.UserId == userId && member.IsActive, ct);

    private Task<List<Member>> ActiveMembersAsync(int houseId, CancellationToken ct) =>
        _db.HouseMembers.AsNoTracking()
            .Where(member => member.HouseId == houseId && member.IsActive && member.User.IsActive)
            .OrderBy(member => member.JoinedDate)
            .Select(member => new Member(member.UserId, (member.User.FirstName + " " + member.User.LastName).Trim()))
            .ToListAsync(ct);

    /// <summary>
    /// Beğenilen/sevilmeyen tarifler ve kiler listesi yalnız tat testi ve kiler uçlarından değişir.
    /// Sihirbaz ya da eski uygulama sürümü tercih gönderirken bu listeler her zaman kayıttakinden alınır;
    /// böylece ekranda açık kalmış eski bir kopya yeni cevapları ezmez.
    /// </summary>
    private static void KeepOwnedLists(FoodPreferences incoming, FoodPreferences? stored)
    {
        incoming.LikedRecipeIds = stored?.LikedRecipeIds ?? new();
        incoming.DislikedRecipeIds = stored?.DislikedRecipeIds ?? new();
        incoming.Pantry = stored?.Pantry ?? new();
    }

    private async Task<FoodPreferences?> LoadPreferencesAsync(int userId, CancellationToken ct)
    {
        var row = await _db.UserFoodPreferences.AsNoTracking().FirstOrDefaultAsync(preference => preference.UserId == userId, ct);
        return row is null ? null : Parse(row.DataJson);
    }

    private async Task SavePreferencesAsync(int userId, FoodPreferences preferences, CancellationToken ct)
    {
        var row = await _db.UserFoodPreferences.FirstOrDefaultAsync(preference => preference.UserId == userId, ct);
        if (row is null)
        {
            row = new UserFoodPreference { UserId = userId };
            _db.UserFoodPreferences.Add(row);
        }
        row.DataJson = JsonSerializer.Serialize(preferences, Json);
        row.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    private FoodPreferences Sanitize(FoodPreferences input)
    {
        var meals = MealSlots.All.ToHashSet();
        var clean = new FoodPreferences
        {
            DislikedIngredientIds = input.DislikedIngredientIds.Where(_catalog.Ingredients.ContainsKey).Distinct().Take(80).ToList(),
            Allergens = input.Allergens.Where(AllergenIds.Contains).Distinct().ToList(),
            Diet = input.Diet is "vejetaryen" or "pesketaryen" ? input.Diet : "hepsi",
            Styles = input.Styles.Where(Styles.Contains).Distinct().ToList(),
            Focus = input.Focus is "protein" or "sebze" ? input.Focus : "dengeli",
            MaxMinutes = Math.Clamp(input.MaxMinutes, 10, 240),
            WeekendMaxMinutes = input.WeekendMaxMinutes is int weekend ? Math.Clamp(weekend, 10, 240) : null,
            WeeklyBudget = input.WeeklyBudget is > 0 ? Math.Min(input.WeeklyBudget.Value, 100000) : null,
            Equipment = input.Equipment.Where(MealVocabulary.IsEquipment).Distinct().ToList(),
            DislikedRecipeIds = input.DislikedRecipeIds.Where(_catalog.Recipes.ContainsKey).Distinct().Take(300).ToList(),
            Cuisines = input.Cuisines.Where(MealVocabulary.IsCuisine).Distinct().Take(5).ToList(),
            DessertsPerWeek = Math.Clamp(input.DessertsPerWeek, 0, MealSlots.DessertDays.Length),
            Pantry = input.Pantry.Where(_catalog.Ingredients.ContainsKey).Distinct().Take(100).ToList(),
            FavoriteProteins = input.FavoriteProteins.Where(MealVocabulary.IsProtein).Distinct().ToList(),
            FavoriteBases = input.FavoriteBases.Where(MealVocabulary.IsBase).Distinct().ToList(),
            TasteSaved = input.TasteSaved,
            AddSides = input.AddSides,
            Leftovers = input.Leftovers,
            Days = input.Days
                .Where(day => day.Day is >= 0 and <= 6)
                .GroupBy(day => day.Day)
                .Select(group => new PlanDay { Day = group.Key, Meals = group.SelectMany(day => day.Meals).Where(meals.Contains).Distinct().ToList() })
                .Where(day => day.Meals.Count > 0)
                .OrderBy(day => day.Day)
                .ToList(),
            Location = input.Location is { } location && location.Latitude is >= 35 and <= 43 && location.Longitude is >= 25 and <= 45
                ? new PlanLocation
                {
                    Latitude = Math.Round(location.Latitude, 3),
                    Longitude = Math.Round(location.Longitude, 3),
                    Label = location.Label?.Trim() is { Length: > 0 } label ? label[..Math.Min(label.Length, 120)] : null,
                    DistanceKm = Math.Clamp(location.DistanceKm, 1, 10),
                }
                : null,
            Markets = input.Markets.Select(market => market.ToLowerInvariant()).Where(MarketNames.Known.Contains).Distinct().ToList(),
        };
        if (clean.Days.Count == 0) clean.Days = DefaultPreferences().Days;
        clean.LikedRecipeIds = input.LikedRecipeIds.Where(id => _catalog.Recipes.ContainsKey(id) && !clean.DislikedRecipeIds.Contains(id)).Distinct().Take(300).ToList();
        return clean;
    }

    private static FoodPreferences DefaultPreferences() => new()
    {
        Days = Enumerable.Range(0, 5).Select(day => new PlanDay { Day = day, Meals = new() { MealSlots.Dinner } }).ToList(),
        MaxMinutes = 45,
        WeekendMaxMinutes = 90,
        Equipment = new() { "firin" },
    };

    private static FoodPreferences Clone(FoodPreferences source) =>
        JsonSerializer.Deserialize<FoodPreferences>(JsonSerializer.Serialize(source, Json), Json)!;

    private static FoodPreferences? Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<FoodPreferences>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Bildirim metni için "bu haftanın" / "gelecek haftanın" (Türkiye saati, UTC+3).</summary>
    private static string WeekPhrase(DateTime weekStart, bool english = false)
    {
        var today = DateTime.UtcNow.AddHours(3).Date;
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var diff = (weekStart.Date - monday).Days;
        return diff switch
        {
            0 => english ? "this week's" : "bu haftanın",
            7 => english ? "next week's" : "gelecek haftanın",
            _ => english ? $"the {weekStart:yyyy-MM-dd} week's" : $"{weekStart.Day}.{weekStart.Month:00} haftasının",
        };
    }

    private static string StricterDiet(string a, string b)
    {
        static int Rank(string diet) => diet switch { "vejetaryen" => 2, "pesketaryen" => 1, _ => 0 };
        return Rank(a) >= Rank(b) ? a : b;
    }

    private static List<int> ReadIds(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<int>>(json) ?? new List<int>();
        }
        catch (JsonException)
        {
            return new List<int>();
        }
    }

    private static DateOnly MondayOf(DateTime date)
    {
        var day = DateOnly.FromDateTime(date.Date);
        var offset = ((int)day.DayOfWeek + 6) % 7;
        return day.AddDays(-offset);
    }

    private int? CurrentUserId()
    {
        var claim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return int.TryParse(claim, out var userId) && userId > 0 ? userId : null;
    }

    private sealed record Member(int Id, string Name);

    private sealed class PlanContext
    {
        public string Scope { get; set; } = PersonalScope;
        public int UserId { get; set; }
        public int? HouseId { get; set; }
        public DateOnly WeekStart { get; set; }
        public List<Member> Participants { get; set; } = new();
        public FoodPreferences OwnPreferences { get; set; } = new();
        public FoodPreferences PlanningPreferences { get; set; } = new();
        public int Servings { get; set; } = 1;
        public Dictionary<string, string> Locks { get; set; } = new();
        public Dictionary<string, List<string>> Avoid { get; set; } = new();
        public HashSet<string> ExcludedSlots { get; set; } = new();
        public int? Seed { get; set; }
        public MealPlan? HousePlan { get; set; }
        public List<string> Notes { get; } = new();
        public IActionResult? Error { get; set; }
    }

    private sealed class StoredInput
    {
        public FoodPreferences? Preferences { get; set; }
        public int Servings { get; set; }
        public int Seed { get; set; }
        public Dictionary<string, string> Locks { get; set; } = new();
    }
}

public sealed class GenerateMealPlanRequest
{
    /// <summary>personal veya house</summary>
    public string Scope { get; set; } = "personal";
    public int? HouseId { get; set; }
    public List<int>? ParticipantUserIds { get; set; }
    public int? Servings { get; set; }
    public DateTime? WeekStart { get; set; }
    /// <summary>Boşsa kayıtlı tercihler kullanılır.</summary>
    public FoodPreferences? Preferences { get; set; }
    public bool SavePreferences { get; set; } = true;
    /// <summary>Kişisel planda ev planındaki öğünleri atla.</summary>
    public bool LinkHousePlan { get; set; } = true;
    public Dictionary<string, string>? Locks { get; set; }
    public Dictionary<string, List<string>>? Avoid { get; set; }
    public int? Seed { get; set; }
    public Dictionary<string, int?>? Cooks { get; set; }
}

public sealed class QuizAnswersRequest
{
    /// <summary>Tarif kimliği → like, dislike ya da clear.</summary>
    public Dictionary<string, string> Answers { get; set; } = new();
}

public sealed class SetCookRequest
{
    public string SlotKey { get; set; } = string.Empty;
    public int? UserId { get; set; }
}
