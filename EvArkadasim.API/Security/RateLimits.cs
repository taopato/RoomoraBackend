using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace EvArkadasim.API.Security;

/// <summary>Bir istemcinin sunucuyu, posta kutularını veya fiş okumayı boğmasını engelleyen sınırlar.</summary>
public static class RateLimits
{
    /// <summary>Giriş ve kod doğrulama: IP başına.</summary>
    public const string SignIn = "sign-in";
    /// <summary>E-posta gönderen girişsiz uçlar: IP başına.</summary>
    public const string PublicMail = "public-mail";
    /// <summary>E-posta ile davet: kullanıcı başına.</summary>
    public const string Invite = "invite";
    /// <summary>Dosya yükleme ve fiş okuma: kullanıcı başına.</summary>
    public const string Upload = "upload";

    public static IServiceCollection AddRoomoraRateLimits(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
                await context.HttpContext.Response.WriteAsJsonAsync(
                    new { message = "Çok fazla istek gönderildi. Biraz bekleyip tekrar dene." }, cancellationToken);

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
                http.Request.Path.StartsWithSegments("/health")
                    ? RateLimitPartition.GetNoLimiter("health")
                    : Window($"all:{Caller(http)}", 400, TimeSpan.FromMinutes(1)));
            options.AddPolicy(SignIn, http => Window($"sign-in:{Client(http)}", 40, TimeSpan.FromMinutes(1)));
            options.AddPolicy(PublicMail, http => Window($"mail:{Client(http)}", 15, TimeSpan.FromMinutes(10)));
            options.AddPolicy(Invite, http => Window($"invite:{Caller(http)}", 20, TimeSpan.FromHours(1)));
            options.AddPolicy(Upload, http => Window($"upload:{Caller(http)}", 30, TimeSpan.FromMinutes(5)));
        });

    public static string Client(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static string Caller(HttpContext http) =>
        http.User.FindFirstValue(ClaimTypes.NameIdentifier) is { Length: > 0 } userId ? $"user:{userId}" : $"ip:{Client(http)}";

    private static RateLimitPartition<string> Window(string key, int permits, TimeSpan window) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permits,
            Window = window,
            QueueLimit = 0
        });
}
