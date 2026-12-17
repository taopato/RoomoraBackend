namespace Application.Features.MealPlans;

/// <summary>
/// Haftalık menüyü kural tabanlı bir optimizasyonla (benzetimli tavlama) kurar.
/// Yapay zekâ ya da dış servis kullanmaz: sabit tarif veritabanından, kesin elemelerden
/// (sevilmeyen malzeme, alerji, diyet, ekipman, süre) sonra bütçe, çeşitlilik, israf ve
/// tercih puanlarını dengeleyen bir plan seçer. Aynı tohum (seed) aynı planı verir.
/// </summary>
public sealed class MealPlanner
{
    public const string LeftoverToken = "@leftover";

    private readonly MealCatalog _catalog;

    public MealPlanner(MealCatalog catalog) => _catalog = catalog;

    public MealPlanResult Plan(MealPlanInput input, MarketPriceSnapshot? prices = null)
    {
        var prefs = input.Preferences;
        var servings = Math.Clamp(input.Servings, 1, 12);
        var seed = input.Seed ?? Random.Shared.Next(1, int.MaxValue);
        var notes = new List<string>();

        var slots = prefs.Days
            .Where(day => day.Day is >= 0 and <= 6)
            .SelectMany(day => day.Meals.Where(meal => MealSlots.All.Contains(meal)).Distinct().Select(meal => (day.Day, Meal: meal)))
            .Distinct()
            .Where(slot => !input.ExcludedSlots.Contains(MealSlots.Key(slot.Day, slot.Meal)))
            .OrderBy(slot => slot.Day).ThenBy(slot => MealSlots.Order(slot.Meal))
            .Select(slot => new SlotState(slot.Day, slot.Meal))
            .ToList();

        // Haftalık tatlılar öğünlerden bağımsız olarak belirli günlere eklenir.
        foreach (var day in MealSlots.DessertDays.Take(Math.Clamp(prefs.DessertsPerWeek, 0, MealSlots.DessertDays.Length)))
        {
            if (!input.ExcludedSlots.Contains(MealSlots.Key(day, MealSlots.Dessert)))
                slots.Add(new SlotState(day, MealSlots.Dessert));
        }
        slots = slots.OrderBy(slot => slot.Day).ThenBy(slot => MealSlots.Order(slot.Meal)).ToList();

        var disliked = prefs.DislikedIngredientIds.ToHashSet(StringComparer.Ordinal);
        var allergens = prefs.Allergens.ToHashSet(StringComparer.Ordinal);
        var equipment = prefs.Equipment.ToHashSet(StringComparer.Ordinal);
        var styles = prefs.Styles.ToHashSet(StringComparer.Ordinal);
        var dislikedRecipes = prefs.DislikedRecipeIds.ToHashSet(StringComparer.Ordinal);

        bool PassesHardRules(MealRecipe recipe) =>
            !dislikedRecipes.Contains(recipe.Id)
            && recipe.Ingredients.All(item => !disliked.Contains(item.IngredientId))
            && !recipe.Allergens.Overlaps(allergens)
            && RecipeRenderer.CanMake(recipe, equipment)
            && prefs.Diet switch
            {
                "vejetaryen" => recipe.IsVegetarian,
                "pesketaryen" => recipe.IsPescatarian,
                _ => true,
            };

        var (favoriteProteins, favoriteBases) = Favorites(_catalog, prefs);

        var sideFor = new Dictionary<string, string?>();
        string? SideFor(MealRecipe recipe)
        {
            if (!prefs.AddSides || recipe.Type != "ana") return null;
            if (sideFor.TryGetValue(recipe.Id, out var cached)) return cached;
            var options = recipe.Sides.Select(id => _catalog.Recipes[id]).Where(PassesHardRules).ToList();
            // Pilav, bulgur ve sade makarna garnitürde birbirinin yerine geçer; sevilen taban varsa onu koy.
            if (favoriteBases.Count > 0 && options.Any(side => GrainSides.Contains(side.Id)))
            {
                var favorite = GrainSides
                    .Select(id => _catalog.Recipes.GetValueOrDefault(id))
                    .FirstOrDefault(side => side is not null && favoriteBases.Contains(MealVocabulary.BaseGroup(side.Base) ?? "") && PassesHardRules(side));
                if (favorite is not null) options.Insert(0, favorite);
            }
            var chosen = options.FirstOrDefault()?.Id;
            sideFor[recipe.Id] = chosen;
            return chosen;
        }

        var relaxedTime = false;
        foreach (var slot in slots)
        {
            var key = slot.Key;
            var limit = slot.Meal == MealSlots.Dessert ? Math.Max(prefs.MaxMinutes, 60)
                : slot.Day >= 5 ? prefs.WeekendMaxMinutes ?? prefs.MaxMinutes : prefs.MaxMinutes;
            var avoid = input.Avoid.TryGetValue(key, out var avoidList) ? avoidList.ToHashSet() : new HashSet<string>();

            List<string> Candidates(int? minuteLimit) => _catalog.Recipes.Values
                .Where(recipe => recipe.Type != "yan" && recipe.Meals.Contains(slot.Meal))
                .Where(recipe => minuteLimit is null || BestMinutes(recipe, equipment) <= minuteLimit)
                .Where(recipe => !avoid.Contains(recipe.Id))
                .Where(PassesHardRules)
                .Select(recipe => recipe.Id)
                .ToList();

            slot.Candidates = Candidates(limit > 0 ? limit : null);
            if (slot.Candidates.Count < 2)
            {
                var relaxed = Candidates(null);
                if (relaxed.Count > slot.Candidates.Count)
                {
                    slot.Candidates = relaxed;
                    relaxedTime = true;
                }
            }

            if (prefs.Leftovers && slot.Meal == MealSlots.Lunch && slots.Any(other => other.Day == slot.Day - 1 && other.Meal == MealSlots.Dinner))
                slot.Candidates.Add(LeftoverToken);

            if (input.Locks.TryGetValue(key, out var locked)
                && (locked == LeftoverToken || _catalog.Recipes.ContainsKey(locked)))
            {
                slot.Locked = true;
                slot.Choice = locked;
            }
        }

        if (relaxedTime)
            notes.Add("Seçtiğin süreye uyan yeterli tarif olmayan öğünlerde süre sınırı esnetildi.");

        var empty = slots.Where(slot => !slot.Locked && slot.Candidates.Count == 0).ToList();
        if (empty.Count > 0)
        {
            notes.Add("Tercihlerine uyan tarif bulunamayan öğünler plandan çıkarıldı. Sevmediğin malzeme ya da alerji listesini gevşetmeyi deneyebilirsin.");
            slots.RemoveAll(empty.Contains);
        }

        var rng = new Random(seed);
        foreach (var slot in slots.Where(slot => !slot.Locked))
            slot.Choice = slot.Candidates[rng.Next(slot.Candidates.Count)];

        var scorer = new PlanScorer(_catalog, prefs, styles, servings, slots, SideFor, input.Month ?? DateTime.UtcNow.Month, favoriteProteins, favoriteBases, input.RecentRecipeIds);
        var current = scorer.Score();
        var best = current;
        var bestChoices = slots.Select(slot => slot.Choice).ToArray();
        var free = slots.Where(slot => !slot.Locked).ToList();

        if (free.Count > 0)
        {
            var iterations = 2500 + 250 * slots.Count;
            const double startTemperature = 30, endTemperature = 0.3;
            for (var i = 0; i < iterations; i++)
            {
                var temperature = startTemperature * Math.Pow(endTemperature / startTemperature, i / (double)iterations);
                var a = free[rng.Next(free.Count)];
                var previousA = a.Choice;
                SlotState? b = null;
                string? previousB = null;

                if (rng.NextDouble() < 0.3)
                {
                    var partners = free.Where(slot => slot != a && slot.Meal == a.Meal && slot.Candidates.Contains(a.Choice)).ToList();
                    if (partners.Count > 0)
                    {
                        b = partners[rng.Next(partners.Count)];
                        if (!a.Candidates.Contains(b.Choice)) b = null;
                    }
                }

                if (b is not null)
                {
                    previousB = b.Choice;
                    (a.Choice, b.Choice) = (b.Choice, a.Choice);
                }
                else
                {
                    a.Choice = a.Candidates[rng.Next(a.Candidates.Count)];
                }

                var next = scorer.Score();
                if (next <= current || rng.NextDouble() < Math.Exp((current - next) / temperature))
                {
                    current = next;
                    if (next < best)
                    {
                        best = next;
                        bestChoices = slots.Select(slot => slot.Choice).ToArray();
                    }
                }
                else
                {
                    a.Choice = previousA;
                    if (b is not null) b.Choice = previousB!;
                }
            }
        }

        for (var i = 0; i < slots.Count; i++) slots[i].Choice = bestChoices[i];

        var result = new MealPlanResult { Seed = seed, Servings = servings, WeeklyBudget = prefs.WeeklyBudget, Notes = notes };
        var usage = new Dictionary<string, decimal>();
        var usedIn = new Dictionary<string, List<string>>();

        foreach (var slot in slots)
        {
            var recipe = scorer.Resolve(slot);
            if (recipe is null) continue;
            var leftover = slot.Choice == LeftoverToken;
            var side = leftover ? scorer.ResolveSide(slot) : SideFor(recipe);
            result.Slots.Add(new PlanSlot
            {
                Key = slot.Key,
                Day = slot.Day,
                Meal = slot.Meal,
                RecipeId = recipe.Id,
                SideId = side,
                Leftover = leftover,
                Locked = slot.Locked,
            });

            foreach (var dish in new[] { recipe.Id, side }.Where(id => id is not null).Select(id => _catalog.Recipes[id!]))
            {
                foreach (var item in dish.Ingredients)
                {
                    usage[item.IngredientId] = usage.GetValueOrDefault(item.IngredientId) + item.Grams * servings;
                    if (!usedIn.TryGetValue(item.IngredientId, out var list)) usedIn[item.IngredientId] = list = new List<string>();
                    if (!list.Contains(dish.Name)) list.Add(dish.Name);
                }
            }
        }

        ShoppingCalculator.Fill(result, _catalog, usage, usedIn, prices, prefs.Markets);

        foreach (var recipeId in result.Slots.SelectMany(slot => new[] { slot.RecipeId, slot.SideId }).Where(id => id is not null).Distinct())
            result.Recipes[recipeId!] = ShoppingCalculator.Card(_catalog, _catalog.Recipes[recipeId!], result, equipment);

        var soaked = result.Slots
            .Where(slot => !slot.Leftover && _catalog.Recipes[slot.RecipeId].Soak)
            .Select(slot => $"{_catalog.Recipes[slot.RecipeId].Name} ({DayName(slot.Day)})")
            .ToList();
        if (soaked.Count > 0)
            notes.Add("Bir gece önceden ıslatmayı unutma: " + string.Join(", ", soaked) + ".");

        if (prefs.WeeklyBudget is > 0 && result.EstimatedTotal > prefs.WeeklyBudget)
            notes.Add($"Plan bütçenin {ShoppingMath.Round2(result.EstimatedTotal - prefs.WeeklyBudget.Value):0} TL üzerinde. Bazı öğünleri değiştirerek ya da \"Ekonomik\" tarzını seçerek düşürebilirsin.");

        return result;
    }

    private static readonly string[] GrainSides = { "pirinc-pilavi", "bulgur-pilavi", "makarna-sade" };

    /// <summary>
    /// Evde en çok yenen protein ve taban grupları. Kullanıcı seçtiyse o; seçmediyse tat testinde
    /// beğendiği ana yemeklerden çıkarılır (bir gruptan en az 2 ve beğenilerin en az üçte biri).
    /// </summary>
    public static (HashSet<string> Proteins, HashSet<string> Bases) Favorites(MealCatalog catalog, FoodPreferences prefs)
    {
        var proteins = prefs.FavoriteProteins.Where(MealVocabulary.IsProtein).ToHashSet(StringComparer.Ordinal);
        var bases = prefs.FavoriteBases.Where(MealVocabulary.IsBase).ToHashSet(StringComparer.Ordinal);
        var liked = prefs.LikedRecipeIds
            .Select(id => catalog.Recipes.GetValueOrDefault(id))
            .Where(recipe => recipe is { Type: "ana" })
            .Select(recipe => recipe!)
            .ToList();
        if (liked.Count >= 3)
        {
            if (proteins.Count == 0)
                foreach (var group in liked.GroupBy(recipe => recipe.ProteinGroup).Where(group => group.Count() >= 2 && group.Count() * 3 >= liked.Count))
                    proteins.Add(group.Key);
            if (bases.Count == 0)
                foreach (var group in liked.Where(recipe => recipe.Base is not null).GroupBy(recipe => MealVocabulary.BaseGroup(recipe.Base)!).Where(group => group.Count() >= 2 && group.Count() * 3 >= liked.Count))
                    bases.Add(group.Key);
        }
        return (proteins, bases);
    }

    /// <summary>Kullanıcının ekipmanıyla yapılabilen en kısa yapılışın süresi.</summary>
    private static int BestMinutes(MealRecipe recipe, ICollection<string> equipment) =>
        RecipeRenderer.AvailableMethods(recipe, equipment).Select(method => RecipeRenderer.MinutesFor(recipe, method)).DefaultIfEmpty(recipe.Minutes).Min();

    /// <summary>Ev planında öğle ve akşam yemeklerini katılımcılar arasında sırayla paylaştırır.</summary>
    public static void AssignCooks(MealPlanResult result, IReadOnlyList<int> participantUserIds)
    {
        if (participantUserIds.Count == 0) return;
        var index = 0;
        foreach (var slot in result.Slots.OrderBy(slot => slot.Day).ThenBy(slot => MealSlots.Order(slot.Meal)))
        {
            if (slot.Leftover || slot.Meal == MealSlots.Breakfast)
            {
                slot.CookUserId = null;
                continue;
            }
            slot.CookUserId = participantUserIds[index % participantUserIds.Count];
            index++;
        }
    }

    public static string DayName(int day) => day switch
    {
        0 => "Pazartesi",
        1 => "Salı",
        2 => "Çarşamba",
        3 => "Perşembe",
        4 => "Cuma",
        5 => "Cumartesi",
        _ => "Pazar",
    };

    internal sealed class SlotState
    {
        public SlotState(int day, string meal)
        {
            Day = day;
            Meal = meal;
            Key = MealSlots.Key(day, meal);
        }

        public int Day { get; }
        public string Meal { get; }
        public string Key { get; }
        public List<string> Candidates { get; set; } = new();
        public string Choice { get; set; } = string.Empty;
        public bool Locked { get; set; }
    }

    private sealed class PlanScorer
    {
        private readonly MealCatalog _catalog;
        private readonly FoodPreferences _prefs;
        private readonly HashSet<string> _styles;
        private readonly int _servings;
        private readonly List<SlotState> _slots;
        private readonly Func<MealRecipe, string?> _sideFor;
        private readonly Dictionary<(string, int), BuyOption> _coverCache = new();
        private readonly Dictionary<string, decimal> _need = new();
        private readonly Dictionary<string, int> _repeats = new();
        private readonly Dictionary<string, int> _bases = new();
        private readonly Dictionary<string, int> _kinds = new();
        private readonly Dictionary<string, int> _cuisines = new();
        private readonly Dictionary<string, int> _likes;
        private readonly HashSet<string> _wantedCuisines;
        private readonly Dictionary<string, bool> _outOfSeason = new();
        private readonly int _month;
        private readonly HashSet<string> _favoriteProteins;
        private readonly HashSet<string> _favoriteBases;
        private readonly HashSet<string> _recent;

        public PlanScorer(MealCatalog catalog, FoodPreferences prefs, HashSet<string> styles, int servings, List<SlotState> slots, Func<MealRecipe, string?> sideFor, int month, HashSet<string> favoriteProteins, HashSet<string> favoriteBases, HashSet<string> recent)
        {
            _recent = recent;
            _favoriteProteins = favoriteProteins;
            _favoriteBases = favoriteBases;
            _likes = prefs.LikedRecipeIds.GroupBy(id => id).ToDictionary(group => group.Key, group => group.Count());
            _wantedCuisines = prefs.Cuisines.ToHashSet(StringComparer.Ordinal);
            _month = month;
            _catalog = catalog;
            _prefs = prefs;
            _styles = styles;
            _servings = servings;
            _slots = slots;
            _sideFor = sideFor;
        }

        public MealRecipe? Resolve(SlotState slot)
        {
            if (slot.Choice != LeftoverToken)
                return _catalog.Recipes.TryGetValue(slot.Choice, out var recipe) ? recipe : null;
            var dinner = _slots.FirstOrDefault(other => other.Day == slot.Day - 1 && other.Meal == MealSlots.Dinner);
            if (dinner is null || dinner.Choice == LeftoverToken) return null;
            return _catalog.Recipes.TryGetValue(dinner.Choice, out var previous) ? previous : null;
        }

        public string? ResolveSide(SlotState slot)
        {
            var recipe = Resolve(slot);
            return recipe is null ? null : _sideFor(recipe);
        }

        public double Score()
        {
            _need.Clear();
            _repeats.Clear();
            _bases.Clear();
            _kinds.Clear();
            _cuisines.Clear();
            double penalty = 0;
            var redMeatMeals = 0;
            var mainMeals = 0;
            var animalMains = 0;
            string? previousDinnerKind = null;
            var previousDinnerDay = -9;
            var lunchKindByDay = new Dictionary<int, string>();

            foreach (var slot in _slots)
            {
                var recipe = Resolve(slot);
                if (recipe is null)
                {
                    penalty += 500; // Kalan yemek seçildi ama önceki akşam uygun değil.
                    continue;
                }

                var leftover = slot.Choice == LeftoverToken;
                if (leftover && !recipe.Keeps) penalty += 500;

                AddNeed(recipe);
                var side = _sideFor(recipe);
                if (side is not null) AddNeed(_catalog.Recipes[side]);

                if (!leftover)
                {
                    var count = _repeats[recipe.Id] = _repeats.GetValueOrDefault(recipe.Id) + 1;
                    if (count > 1) penalty += recipe.Type == "kahvalti" ? 12 : 70;
                }
                else if (_prefs.Leftovers)
                {
                    penalty -= 6;
                }

                if (!leftover && _likes.TryGetValue(recipe.Id, out var likes))
                    penalty -= 6 * Math.Min(likes, 3);
                // Geçen haftalarda çıkan yemek bu hafta da gelmesin (sevilen yemek yine gelebilir).
                if (!leftover && recipe.Type is "ana" or "corba" && _recent.Contains(recipe.Id)) penalty += 12;
                if (OutOfSeason(recipe)) penalty += 25;

                if (recipe.Type == "tatli") continue;

                if (_styles.Count > 0 && !recipe.Styles.Any(_styles.Contains))
                    penalty += recipe.Type == "kahvalti" ? 6 : 15;

                if (recipe.Type != "kahvalti")
                {
                    if (!leftover)
                    {
                        _cuisines[recipe.Cuisine] = _cuisines.GetValueOrDefault(recipe.Cuisine) + 1;
                        if (_wantedCuisines.Count > 0)
                        {
                            if (_wantedCuisines.Contains(recipe.Cuisine)) penalty -= 5;
                            else if (recipe.Cuisine != "turk") penalty += 6;
                        }
                    }

                    if (slot.Meal == MealSlots.Dinner && recipe.Type == "corba") penalty += 6;
                    if (recipe.ProteinKind == "red" && !leftover) redMeatMeals++;
                    var favoriteProtein = _favoriteProteins.Contains(recipe.ProteinGroup);
                    if (!leftover)
                    {
                        mainMeals++;
                        _kinds[recipe.ProteinGroup] = _kinds.GetValueOrDefault(recipe.ProteinGroup) + 1;
                        if (recipe.IsAnimalMain) animalMains++;
                        var dishBase = MealVocabulary.BaseGroup(recipe.Base ?? (side is not null ? _catalog.Recipes[side].Base : null));
                        if (dishBase is not null) _bases[dishBase] = _bases.GetValueOrDefault(dishBase) + 1;

                        // Evde en çok yenenler öne çıksın; seçilmeyen et/balık (ör. ton balığı) geri plana düşsün.
                        if (recipe.Type == "ana" && _favoriteProteins.Count > 0)
                            penalty += favoriteProtein ? -9 : recipe.IsAnimalMain ? 8 : 3;
                        if (dishBase is not null && _favoriteBases.Contains(dishBase)) penalty -= 4;
                    }

                    switch (_prefs.Focus)
                    {
                        case "protein":
                            penalty += (double)Math.Max(0, 30 - recipe.ProteinPerPortion) * 1.2;
                            break;
                        case "sebze":
                            penalty -= (double)recipe.VegGramsPerPortion / 100 * 3;
                            if (recipe.ProteinKind is "red" or "poultry") penalty += 10;
                            break;
                    }

                    if (slot.Meal == MealSlots.Dinner)
                    {
                        if (previousDinnerKind == recipe.ProteinGroup && previousDinnerDay == slot.Day - 1 && recipe.ProteinGroup != "sebze")
                            penalty += favoriteProtein ? 3 : 10;
                        previousDinnerKind = recipe.ProteinGroup;
                        previousDinnerDay = slot.Day;
                        if (!leftover && lunchKindByDay.TryGetValue(slot.Day, out var lunchKind) && lunchKind == recipe.ProteinGroup && lunchKind != "sebze")
                            penalty += favoriteProtein ? 3 : 8;
                    }
                    else if (!leftover)
                    {
                        lunchKindByDay[slot.Day] = recipe.ProteinGroup;
                    }
                }
                else if (_prefs.Focus == "protein")
                {
                    penalty += (double)Math.Max(0, 18 - recipe.ProteinPerPortion) * 0.8;
                }
            }

            var redMeatLimit = _favoriteProteins.Contains("kiyma") || _favoriteProteins.Contains("et") ? 5 : 3;
            if (redMeatMeals > redMeatLimit) penalty += (redMeatMeals - redMeatLimit) * 10;

            // Seçilen her mutfaktan haftada en az bir yemek olsun (yeterli öğün varsa).
            if (_wantedCuisines.Count > 0 && mainMeals >= _wantedCuisines.Count + 1)
            {
                foreach (var cuisine in _wantedCuisines)
                    if (!_cuisines.ContainsKey(cuisine)) penalty += 18;
            }

            // Aynı taban (makarna, pilav, bulgur, lavaş) haftada ikiden fazla gelmesin; sevilen tabanda dörde kadar olur.
            foreach (var (dishBase, count) in _bases)
            {
                var limit = _favoriteBases.Contains(dishBase) ? 4 : 2;
                if (count > limit) penalty += (count - limit) * 12;
            }

            if (mainMeals > 0)
            {
                // Tek bir protein grubu haftayı domine etmesin; evde en çok yenen grupta yarısına kadar olur.
                var share = (int)Math.Ceiling(mainMeals / 3.0);
                var favoriteShare = (int)Math.Ceiling(mainMeals * (_favoriteProteins.Count == 1 ? 0.55 : 0.45));
                foreach (var (group, count) in _kinds)
                {
                    var limit = _favoriteProteins.Contains(group) ? favoriteShare : share;
                    if (count > limit) penalty += (count - limit) * 8;
                }

                // Dengeli bir "hepsi" diyetinde haftada birkaç et, tavuk ya da balık olsun.
                if (_prefs.Diet == "hepsi" && _prefs.Focus != "sebze")
                {
                    var wanted = (int)Math.Floor(mainMeals / 3.0);
                    if (animalMains < wanted) penalty += (wanted - animalMains) * 10;
                }
            }

            decimal cost = 0, waste = 0;
            foreach (var (ingredientId, grams) in _need)
            {
                var ingredient = _catalog.Ingredients[ingredientId];
                if (ingredient.Staple) continue;
                var bucket = (int)Math.Ceiling(grams / 10m);
                if (!_coverCache.TryGetValue((ingredientId, bucket), out var option))
                    _coverCache[(ingredientId, bucket)] = option = ShoppingMath.Cover(ingredient, bucket * 10m, ingredient.Price);
                cost += option.Cost;
                if (ingredient.ShelfDays <= 7 && option.BoughtGrams > grams)
                    waste += (option.BoughtGrams - grams) / PriceDivisor(ingredient) * ingredient.Price;
            }

            var costWeight = _styles.Contains("ekonomik") ? 0.05
                : _prefs.WeeklyBudget is > 0 ? 0.02
                : 0.01;
            penalty += (double)cost * costWeight + (double)waste * 0.02;
            if (_prefs.WeeklyBudget is > 0 && cost > _prefs.WeeklyBudget)
                penalty += (double)(cost - _prefs.WeeklyBudget.Value) * 0.15;

            return penalty;
        }

        private bool OutOfSeason(MealRecipe recipe)
        {
            if (_outOfSeason.TryGetValue(recipe.Id, out var cached)) return cached;
            var result = recipe.Ingredients.Any(item => !item.Optional
                && _catalog.Ingredients[item.IngredientId].Season is { Length: > 0 } season
                && !season.Contains(_month));
            _outOfSeason[recipe.Id] = result;
            return result;
        }

        private static decimal PriceDivisor(MealIngredient ingredient) =>
            ingredient.Unit == "adet" ? Math.Max(1, ingredient.GramsPerUnit) : 1000m;

        private void AddNeed(MealRecipe recipe)
        {
            foreach (var item in recipe.Ingredients)
                _need[item.IngredientId] = _need.GetValueOrDefault(item.IngredientId) + item.Grams * _servings;
        }
    }
}
