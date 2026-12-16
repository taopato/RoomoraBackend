using System.Net;
using System.Text;
using System.Text.Json;
using Application.Features.MealPlans;
using Microsoft.Extensions.Caching.Memory;

namespace EvArkadasim.API.Services.MealPlans;

/// <summary>
/// TÜBİTAK Market Fiyatı (marketfiyati.org.tr) herkese açık arama servisinden market fiyatlarını okur.
/// Servisi yormamak için sonuçlar önbelleğe alınır, aynı anda en fazla 3 istek gider ve servis
/// erişimi reddederse (403/418/429) bir süre hiç istek gönderilmez; o durumda plan tahmini fiyatla çalışır.
/// </summary>
public sealed class MarketFiyatiPriceSource : IMarketPriceSource
{
    public const string BaseUrl = "https://api.marketfiyati.org.tr";
    private static readonly SemaphoreSlim Gate = new(3, 3);
    private static readonly TimeSpan PriceTtl = TimeSpan.FromHours(12);
    private static readonly TimeSpan EmptyTtl = TimeSpan.FromHours(6);
    private static readonly TimeSpan BranchTtl = TimeSpan.FromHours(12);
    private static readonly TimeSpan BlockPause = TimeSpan.FromMinutes(20);
    private static readonly TimeSpan OverallBudget = TimeSpan.FromSeconds(25);
    private static long _blockedUntilTicks;

    private readonly HttpClient _http;
    private readonly IMemoryCache _cache;
    private readonly ILogger<MarketFiyatiPriceSource> _logger;

    public MarketFiyatiPriceSource(HttpClient http, IMemoryCache cache, ILogger<MarketFiyatiPriceSource> logger)
    {
        _http = http;
        _cache = cache;
        _logger = logger;
    }

    private static bool Blocked => DateTime.UtcNow.Ticks < Interlocked.Read(ref _blockedUntilTicks);

    public async Task<MarketPriceSnapshot> GetPricesAsync(
        IReadOnlyCollection<MealIngredient> ingredients,
        PlanLocation location,
        CancellationToken cancellationToken)
    {
        var snapshot = new MarketPriceSnapshot();
        if (!IsValid(location)) return snapshot;

        var distance = Math.Clamp(location.DistanceKm, 1, 10);
        var latitude = Math.Round(location.Latitude, 2);
        var longitude = Math.Round(location.Longitude, 2);

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(OverallBudget);

        var branches = await GetBranchesAsync(latitude, longitude, distance, budget.Token);
        snapshot.Branches.AddRange(branches);

        var tasks = ingredients
            .Where(ingredient => !ingredient.Staple && !string.IsNullOrWhiteSpace(ingredient.Search.Q))
            .Select(async ingredient =>
            {
                var prices = await GetIngredientPricesAsync(ingredient, latitude, longitude, distance, budget.Token);
                return (ingredient.Id, prices);
            })
            .ToList();

        foreach (var (id, prices) in await Task.WhenAll(tasks))
        {
            if (prices is { Count: > 0 }) snapshot.Prices[id] = prices;
        }

        snapshot.Available = snapshot.Prices.Count > 0;
        snapshot.CheckedAt = DateTime.UtcNow;
        return snapshot;
    }

    public async Task<IReadOnlyList<NearbyBranch>> GetBranchesAsync(double latitude, double longitude, int distanceKm, CancellationToken cancellationToken)
    {
        var key = $"mf:branches:{latitude:F2}:{longitude:F2}:{distanceKm}";
        if (_cache.TryGetValue(key, out List<NearbyBranch>? cached) && cached is not null) return cached;

        var body = new Dictionary<string, object>
        {
            ["latitude"] = latitude,
            ["longitude"] = longitude,
            ["distance"] = distanceKm,
        };
        using var document = await PostAsync("/api/v2/nearest", body, cancellationToken);
        if (document is null) return Array.Empty<NearbyBranch>();

        var branches = new List<NearbyBranch>();
        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in document.RootElement.EnumerateArray())
            {
                var market = Text(item, "marketName");
                if (string.IsNullOrWhiteSpace(market)) continue;
                branches.Add(new NearbyBranch
                {
                    Market = market.ToLowerInvariant(),
                    Name = Text(item, "sellerName"),
                    DistanceMeters = item.TryGetProperty("distance", out var d) && d.TryGetDouble(out var meters) ? (int)Math.Round(meters) : 0,
                });
            }
        }

        var nearestPerMarket = branches
            .GroupBy(branch => branch.Market)
            .Select(group => group.OrderBy(branch => branch.DistanceMeters).First())
            .OrderBy(branch => branch.DistanceMeters)
            .ToList();
        _cache.Set(key, nearestPerMarket, BranchTtl);
        return nearestPerMarket;
    }

    private async Task<Dictionary<string, decimal>?> GetIngredientPricesAsync(
        MealIngredient ingredient, double latitude, double longitude, int distanceKm, CancellationToken cancellationToken)
    {
        var key = $"mf:price:{ingredient.Id}:{latitude:F2}:{longitude:F2}:{distanceKm}";
        if (_cache.TryGetValue(key, out Dictionary<string, decimal>? cached)) return cached;

        var body = new Dictionary<string, object>
        {
            ["keywords"] = ingredient.Search.Q,
            ["pages"] = 0,
            ["size"] = 60,
            ["latitude"] = latitude,
            ["longitude"] = longitude,
            ["distance"] = distanceKm,
        };
        if (ingredient.Search.Cat.Length > 0) body["main_category"] = ingredient.Search.Cat;

        using var document = await PostAsync("/api/v2/search", body, cancellationToken);
        if (document is null) return null;

        var products = new List<MarketProduct>();
        if (document.RootElement.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in content.EnumerateArray())
            {
                var product = new MarketProduct
                {
                    Title = Text(item, "title"),
                    MainCategory = Text(item, "main_category"),
                };
                if (item.TryGetProperty("productDepotInfoList", out var offers) && offers.ValueKind == JsonValueKind.Array)
                {
                    foreach (var offer in offers.EnumerateArray())
                    {
                        product.Offers.Add(new MarketOffer
                        {
                            Market = Text(offer, "marketAdi").ToLowerInvariant(),
                            UnitPrice = Text(offer, "unitPrice"),
                            UnitPriceValue = offer.TryGetProperty("unitPriceValue", out var value) && value.TryGetDecimal(out var number) ? number : 0,
                        });
                    }
                }
                products.Add(product);
            }
        }

        var prices = MarketOfferMatcher.Pick(ingredient, products);
        _cache.Set(key, prices, prices.Count > 0 ? PriceTtl : EmptyTtl);
        return prices;
    }

    private async Task<JsonDocument?> PostAsync(string path, Dictionary<string, object> body, CancellationToken cancellationToken)
    {
        if (Blocked) return null;

        try
        {
            await Gate.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return null;
        }

        try
        {
            if (Blocked) return null;
            using var request = new HttpRequestMessage(HttpMethod.Post, BaseUrl + path)
            {
                Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
            };
            using var response = await _http.SendAsync(request, cancellationToken);
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests or (HttpStatusCode)418)
            {
                Interlocked.Exchange(ref _blockedUntilTicks, DateTime.UtcNow.Add(BlockPause).Ticks);
                _logger.LogWarning("Market Fiyatı isteği reddedildi ({Status}); {Minutes} dakika tahmini fiyat kullanılacak.", (int)response.StatusCode, BlockPause.TotalMinutes);
                return null;
            }
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogInformation("Market Fiyatı {Path} {Status} döndü.", path, (int)response.StatusCode);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException)
        {
            _logger.LogInformation("Market Fiyatı {Path} isteği tamamlanamadı: {Message}", path, exception.Message);
            return null;
        }
        finally
        {
            Gate.Release();
        }
    }

    private static bool IsValid(PlanLocation? location) =>
        location is not null
        && location.Latitude is >= 35 and <= 43
        && location.Longitude is >= 25 and <= 45;

    private static string Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
}
