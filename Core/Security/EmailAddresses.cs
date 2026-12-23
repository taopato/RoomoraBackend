namespace Core.Security;

/// <summary>
/// E-postanın tek yazılış biçimi. Veritabanının Türkçe harmanlaması farklı yazılmış adresleri
/// (ör. tam genişlikli "ｖ" ile "v", sondaki boşluk) aynı sayar; sayaçlar ve aramalar bu yüzden
/// yalnızca burada normalleştirilmiş adresle çalışır.
/// </summary>
public static class EmailAddresses
{
    private const int MaxLength = 254;

    /// <summary>Küçük harfli, düz ASCII adres; geçersizse null.</summary>
    public static string? TryNormalize(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxLength) return null;
        foreach (var character in trimmed)
            if (character is <= ' ' or > '~') return null;

        var at = trimmed.IndexOf('@');
        if (at <= 0 || at != trimmed.LastIndexOf('@') || at == trimmed.Length - 1) return null;
        return trimmed.ToLowerInvariant();
    }

    public static string Normalize(string? value) =>
        TryNormalize(value) ?? throw new InvalidOperationException("Geçerli bir e-posta adresi yaz.");
}
