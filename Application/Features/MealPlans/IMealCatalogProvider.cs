namespace Application.Features.MealPlans;

/// <summary>Güncel tarif kataloğu. Veritabanından yüklenir, bellekte tutulur, düzenlemeden sonra yenilenir.</summary>
public interface IMealCatalogProvider
{
    MealCatalog Current { get; }

    /// <summary>Kataloğu veritabanından yeniden yükler.</summary>
    Task ReloadAsync(CancellationToken ct = default);
}
