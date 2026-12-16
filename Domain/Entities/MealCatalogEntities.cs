namespace Domain.Entities;

// Yemek planlayıcısının tarif ve malzeme kataloğu. Liste alanları okunur olsun diye
// virgülle ayrılmış metin olarak tutulur (örn. Meals = "ogle,aksam").

/// <summary>Malzeme: market fiyatı, besin değeri ve ev ölçüsü bilgisi.</summary>
public class MealIngredientRow
{
    /// <summary>Kısa kimlik, örn. "kiyma", "domates".</summary>
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    /// <summary>red, poultry, fish, egg, dairy, legume, grain, veg, herb, fruit, fat, nut, spice, other</summary>
    public string Kind { get; set; } = "other";
    /// <summary>Alışveriş listesindeki reyon: Manav, Kasap, Süt &amp; Kahvaltılık...</summary>
    public string Aisle { get; set; } = "Diğer";
    /// <summary>Fiyat birimi: kg, lt, adet.</summary>
    public string Unit { get; set; } = "kg";
    public decimal GramsPerUnit { get; set; }
    /// <summary>Paket boyları, örn. "500,1000" (kg/lt için gram, adet için adet).</summary>
    public string Packs { get; set; } = string.Empty;
    public bool Loose { get; set; }
    /// <summary>Tahmini fiyat (TL / birim). Canlı fiyat bulunamazsa kullanılır.</summary>
    public decimal Price { get; set; }
    public decimal Protein { get; set; }
    public decimal Kcal { get; set; }
    public int ShelfDays { get; set; } = 30;
    /// <summary>gluten, milk, egg, fish, nuts, sesame (virgülle).</summary>
    public string Allergens { get; set; } = string.Empty;
    public bool Staple { get; set; }
    public bool Free { get; set; }
    /// <summary>Mevsim ayları, örn. "4,5,6,7".</summary>
    public string Season { get; set; } = string.Empty;

    /// <summary>weight, volume, piece, spice, bunch</summary>
    public string MeasureStyle { get; set; } = "weight";
    public decimal MeasureCup { get; set; }
    public decimal MeasureTbsp { get; set; }
    public decimal MeasureTsp { get; set; }
    public decimal MeasurePiece { get; set; }
    public string MeasureLabel { get; set; } = string.Empty;
    public string? MeasureNote { get; set; }
    public bool MeasureWhole { get; set; }

    /// <summary>Market Fiyatı arama kelimesi.</summary>
    public string SearchQuery { get; set; } = string.Empty;
    /// <summary>Kategori adları, ";" ile.</summary>
    public string SearchCategories { get; set; } = string.Empty;
    /// <summary>Ürün adında geçmesi gerekenler, ";" ile; bir kuralda seçenekler "|" ile.</summary>
    public string SearchMust { get; set; } = string.Empty;
    /// <summary>Ürün adında geçmemesi gerekenler, ";" ile.</summary>
    public string SearchNot { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Tarif.</summary>
public class MealRecipeRow
{
    /// <summary>Kısa kimlik, örn. "mercimek-corbasi".</summary>
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    /// <summary>kahvalti, ana, corba, yan, tatli</summary>
    public string Type { get; set; } = "ana";
    /// <summary>turk, italyan, meksika, asya, hint, ortadogu, akdeniz, amerikan, sokak</summary>
    public string Cuisine { get; set; } = "turk";
    /// <summary>kolay, orta</summary>
    public string Difficulty { get; set; } = "kolay";
    public int Minutes { get; set; }
    public decimal WaitHours { get; set; }
    /// <summary>Hangi öğünlerde: "kahvalti,ogle,aksam" ya da "tatli".</summary>
    public string Meals { get; set; } = string.Empty;
    /// <summary>ev, pratik, fit, dunya, ekonomik</summary>
    public string Styles { get; set; } = string.Empty;
    /// <summary>Ana yapılışın gerektirdiği ekipman: firin, airfryer, blender...</summary>
    public string Equip { get; set; } = string.Empty;
    /// <summary>Önerilen yan yemek tarif kimlikleri.</summary>
    public string Sides { get; set; } = string.Empty;
    /// <summary>Ertesi güne saklanabilir mi?</summary>
    public bool Keeps { get; set; }
    /// <summary>Bir gece önceden ıslatma gerekiyor mu?</summary>
    public bool Soak { get; set; }
    public bool Img { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>seed (uygulamayla gelen) ya da admin (sonradan eklenen).</summary>
    public string Source { get; set; } = "seed";
    public int? UpdatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public List<MealRecipeItemRow> Items { get; set; } = new();
    public List<MealRecipeStepRow> Steps { get; set; } = new();
    public List<MealRecipeMethodRow> Methods { get; set; } = new();
}

/// <summary>Tarifin malzemesi: 1 kişilik gram.</summary>
public class MealRecipeItemRow
{
    public int Id { get; set; }
    public string RecipeId { get; set; } = string.Empty;
    public string IngredientId { get; set; } = string.Empty;
    public decimal Grams { get; set; }
    /// <summary>Süs/isteğe bağlı malzeme.</summary>
    public bool Optional { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>Tarif adımı. Method boşsa ana yapılış, doluysa o ekipmanla yapılış (airfryer, thermomix...).</summary>
public class MealRecipeStepRow
{
    public int Id { get; set; }
    public string RecipeId { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    /// <summary>Adım metni. {malzeme} yer tutucusu kişi sayısına göre ev ölçüsüne çevrilir.</summary>
    public string Text { get; set; } = string.Empty;
}

/// <summary>Alternatif yapılışın süresi.</summary>
public class MealRecipeMethodRow
{
    public string RecipeId { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;
    public int? Minutes { get; set; }
}

/// <summary>Yönetici kullanıcı (tarif kataloğunu düzenleyebilir).</summary>
public class AppAdmin
{
    public int UserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
