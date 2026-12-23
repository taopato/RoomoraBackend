using Microsoft.Extensions.Caching.Memory;

namespace EvArkadasim.API.Security;

/// <summary>
/// Şifre ve doğrulama kodu denemelerini hesap başına sayar. Adresler <see cref="Core.Security.EmailAddresses"/>
/// ile normalleştirilmiş gelmelidir. Deneme önce sayılır, sonra yapılır; paralel istekler sınırı aşamaz.
/// </summary>
public sealed class SignInThrottle(IMemoryCache cache)
{
    public const int MaxCodeAttempts = 5;
    public const int MaxLoginAttemptsPerClient = 10;
    public const int MaxLoginAttemptsPerAccount = 50;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan CodeCooldown = TimeSpan.FromSeconds(60);
    private readonly object _gate = new();

    public bool TryBeginCode(string email) => TryCount(CodeKey(email), MaxCodeAttempts);

    public void CodeAccepted(string email) => cache.Remove(CodeKey(email));

    public bool TryBeginCodeSend(string email)
    {
        lock (_gate)
        {
            if (cache.TryGetValue(SendKey(email), out _)) return false;
            cache.Set(SendKey(email), true, CodeCooldown);
            return true;
        }
    }

    public void CodeSendFailed(string email) => cache.Remove(SendKey(email));

    /// <summary>
    /// Aynı istemci bir hesapta 10, tüm istemciler birlikte 50 kez deneyebilir (15 dakikada).
    /// Hesap sınırı yüksek: başkası, yalnızca yanlış şifre deneyerek hesabın sahibini kolayca kilitleyemesin.
    /// </summary>
    public bool TryBeginLogin(string email, string client)
    {
        lock (_gate)
        {
            if (Read(ClientKey(email, client)) >= MaxLoginAttemptsPerClient) return false;
            if (Read(AccountKey(email)) >= MaxLoginAttemptsPerAccount) return false;
            Increase(ClientKey(email, client));
            Increase(AccountKey(email));
            return true;
        }
    }

    // Hesap sayacı sıfırlanmaz; sahibinin girişi, süren bir saldırıya yeni deneme hakkı vermesin.
    public void LoginSucceeded(string email, string client) => cache.Remove(ClientKey(email, client));

    private bool TryCount(string key, int limit)
    {
        lock (_gate)
        {
            if (Read(key) >= limit) return false;
            Increase(key);
            return true;
        }
    }

    private int Read(string key) => cache.TryGetValue(key, out Counter? counter) ? counter!.Value : 0;

    // Pencere ilk denemede başlar ve uzamaz; sürekli deneyen biri hesabı süresiz kilitli tutamaz.
    private void Increase(string key)
    {
        if (cache.TryGetValue(key, out Counter? counter)) counter!.Value++;
        else cache.Set(key, new Counter { Value = 1 }, Window);
    }

    private static string CodeKey(string email) => $"code-attempt:{email}";
    private static string SendKey(string email) => $"code-send:{email}";
    private static string AccountKey(string email) => $"login:{email}";
    private static string ClientKey(string email, string client) => $"login:{email}|{client}";

    private sealed class Counter
    {
        public int Value { get; set; }
    }
}
