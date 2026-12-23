// EvArkadasim.API/Controllers/AuthController.cs
using Application.Features.Auths.Commands.AppleLogin;
using Application.Features.Auths.Commands.GoogleLogin;
using Application.Features.Auths.Commands.Login;
using Application.Features.Auths.Commands.ResetPassword;
using Application.Features.Auths.Commands.SendVerificationCode;
using Application.Features.Auths.Commands.VerifyCodeAndRegister;
using Application.Features.Auths.Dtos;
using Application.Services.Repositories;
using Google.Apis.Auth;
using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using Microsoft.EntityFrameworkCore;
using Persistence.Contexts;
using Core.Security;
using Core.Security.JWT;
using EvArkadasim.API.Security;
using Domain.Entities;
using System.Security.Cryptography;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http;
using System.Text.Json;

namespace EvArkadasim.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private readonly IMediator _mediator;
        private readonly IConfiguration _configuration;
        private readonly AppDbContext _dbContext;
        private readonly ITokenHelper _tokenHelper;
        private static readonly HttpClient _httpClient = new HttpClient();
        private readonly SignInThrottle _throttle;
        private readonly IVerificationCodeRepository _verificationCodes;

        public AuthController(
            IMediator mediator,
            IConfiguration configuration,
            AppDbContext dbContext,
            ITokenHelper tokenHelper,
            SignInThrottle throttle,
            IVerificationCodeRepository verificationCodes)
        {
            _mediator = mediator;
            _configuration = configuration;
            _dbContext = dbContext;
            _tokenHelper = tokenHelper;
            _throttle = throttle;
            _verificationCodes = verificationCodes;
        }

        // A) Sadece kod doğrulama (reset akışı için)
        [HttpPost("VerifyCodeForReset")]
        [EnableRateLimiting(RateLimits.SignIn)]
        public async Task<IActionResult> VerifyCodeForReset(
            [FromBody] VerifyCodeRequestDto dto)
        {
            var cmd = new VerifyCodeAndRegisterCommand
            {
                Email = EmailAddresses.Normalize(dto.Email),
                Code = dto.Code?.Trim() ?? string.Empty,
                FullName = null!,     // handler’da fullname==null ise bu kod akışına girer
                Password = string.Empty
            };
            if (!_throttle.TryBeginCode(cmd.Email))
                return await CodeAttemptsExceededAsync(cmd.Email);
            var res = await _mediator.Send(cmd);
            _throttle.CodeAccepted(cmd.Email);
            return Ok(res);
        }

        // B) Kayıt veya kodla kayıt akışı
        [HttpPost("VerifyCodeAndRegister")]
        [EnableRateLimiting(RateLimits.SignIn)]
        public async Task<IActionResult> VerifyCodeAndRegister(
            [FromBody] VerifyCodeAndRegisterRequestDto dto)
        {
            var cmd = new VerifyCodeAndRegisterCommand
            {
                Email = EmailAddresses.Normalize(dto.Email),
                Code = dto.Code?.Trim() ?? string.Empty,
                FullName = dto.FullName?.Trim(),
                Password = dto.Password,
                InvitationToken = dto.InvitationToken?.Trim()
            };
            // Deneme sınırı yalnızca doğrulama kodu akışında uygulanır
            var usesCode = string.IsNullOrEmpty(cmd.InvitationToken);
            if (usesCode && !_throttle.TryBeginCode(cmd.Email))
                return await CodeAttemptsExceededAsync(cmd.Email);
            var res = await _mediator.Send(cmd);
            if (usesCode)
                _throttle.CodeAccepted(cmd.Email);
            if (res.Id.HasValue && !string.IsNullOrWhiteSpace(res.Token))
            {
                var refreshToken = CreateRefreshToken(res.Id.Value);
                _dbContext.RefreshTokens.Add(refreshToken.Entity);
                await _dbContext.SaveChangesAsync();
                res.RefreshToken = refreshToken.RawToken;
            }
            return Ok(res);
        }

        // C) Şifre sıfırlama (yeni şifreyi set eder)
        [HttpPost("ResetPassword")]
        [EnableRateLimiting(RateLimits.SignIn)]
        public async Task<IActionResult> ResetPassword(
            [FromBody] ResetPasswordRequestDto dto)
        {
            var cmd = new ResetPasswordCommand
            {
                Email = EmailAddresses.Normalize(dto.Email),
                Code = dto.Code?.Trim() ?? string.Empty,
                NewPassword = dto.NewPassword
            };
            if (!_throttle.TryBeginCode(cmd.Email))
                return await CodeAttemptsExceededAsync(cmd.Email);
            var res = await _mediator.Send(cmd);
            _throttle.CodeAccepted(cmd.Email);
            // Şifre değişince açık oturumlar kapatılır
            await RevokeRefreshTokensByEmailAsync(cmd.Email);
            return Ok(res);
        }

        [HttpPost("SendVerificationCode")]
        [EnableRateLimiting(RateLimits.PublicMail)]
        public async Task<IActionResult> SendVerificationCode(
    [FromBody] SendVerificationCodeRequestDto dto)
        {
            var email = EmailAddresses.Normalize(dto.Email);
            if (!_throttle.TryBeginCodeSend(email))
                return StatusCode(StatusCodes.Status429TooManyRequests,
                    new { message = "Yeni kod istemek için 60 saniye beklemelisin." });

            try
            {
                var res = await _mediator.Send(
                    new SendVerificationCodeCommand
                    {
                        Email = email,
                        Purpose = dto.Purpose?.Trim().ToLowerInvariant() ?? "register"
                    });
                return Ok(res);
            }
            catch
            {
                // Kod gönderilemediyse kullanıcı beklemeden tekrar deneyebilsin
                _throttle.CodeSendFailed(email);
                throw;
            }
        }

        [HttpPost("Login")]
        [EnableRateLimiting(RateLimits.SignIn)]
        public async Task<IActionResult> Login([FromBody] LoginRequestDto dto)
        {
            var email = EmailAddresses.Normalize(dto.Email);
            var client = RateLimits.Client(HttpContext);
            if (!_throttle.TryBeginLogin(email, client))
                return StatusCode(StatusCodes.Status429TooManyRequests,
                    new { message = "Çok fazla hatalı giriş denemesi yapıldı. 15 dakika sonra tekrar dene ya da şifreni yenile." });

            try
            {
                var result = await _mediator.Send(new LoginCommand
                {
                    Email = email,
                    Password = dto.Password
                });
                _throttle.LoginSucceeded(email, client);
                return Ok(await AttachRefreshTokenAsync(result));
            }
            catch (UnauthorizedAccessException ex)
            {
                return Unauthorized(new { message = ex.Message });
            }
        }

        [HttpPost("GoogleLogin")]
        [EnableRateLimiting(RateLimits.SignIn)]
        public async Task<IActionResult> GoogleLogin([FromBody] GoogleLoginRequestDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.IdToken))
                return BadRequest("IdToken zorunlu.");

            var clientIds = _configuration
                .GetSection("GoogleAuth:ClientIds")
                .Get<string[]>() ?? Array.Empty<string>();

            if (clientIds.Length == 0)
                return StatusCode(500, "Google ClientId tanımlı değil.");

            GoogleJsonWebSignature.Payload payload;
            try
            {
                payload = await GoogleJsonWebSignature.ValidateAsync(
                    dto.IdToken,
                    new GoogleJsonWebSignature.ValidationSettings
                    {
                        Audience = clientIds
                    });
            }
            catch
            {
                return Unauthorized("Geçersiz Google token.");
            }

            if (string.IsNullOrWhiteSpace(payload.Email))
                return Unauthorized("Google e-posta bilgisi alınamadı.");
            if (payload.EmailVerified != true)
                return Unauthorized("Google e-posta adresi doğrulanmamış.");

            var fullName = payload.Name;
            if (string.IsNullOrWhiteSpace(fullName))
            {
                var combined = $"{payload.GivenName} {payload.FamilyName}".Trim();
                fullName = string.IsNullOrWhiteSpace(combined) ? payload.Email : combined;
            }

            var result = await _mediator.Send(new GoogleLoginCommand
            {
                Email = payload.Email,
                FullName = fullName ?? payload.Email
            });

            return Ok(await AttachRefreshTokenAsync(result));
        }

        [HttpPost("AppleLogin")]
        [EnableRateLimiting(RateLimits.SignIn)]
        public async Task<IActionResult> AppleLogin([FromBody] AppleLoginRequestDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.IdentityToken))
                return BadRequest("IdentityToken zorunlu.");

            var bundleId = _configuration["AppleAuth:BundleId"];
            if (string.IsNullOrWhiteSpace(bundleId))
                return StatusCode(500, "Apple BundleId tanımlı değil.");

            JwtSecurityToken jwtToken;
            try
            {
                var handler = new JwtSecurityTokenHandler();
                jwtToken = handler.ReadJwtToken(dto.IdentityToken);

                var keysJson = await _httpClient.GetStringAsync("https://appleid.apple.com/auth/keys");
                var jwks = new JsonWebKeySet(keysJson);
                var signingKey = jwks.Keys.FirstOrDefault(k => k.Kid == jwtToken.Header.Kid);
                if (signingKey == null)
                    return Unauthorized("Apple imza anahtarı bulunamadı.");

                var validationParameters = new TokenValidationParameters
                {
                    ValidIssuer = "https://appleid.apple.com",
                    ValidAudience = bundleId,
                    IssuerSigningKey = signingKey,
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                };

                handler.ValidateToken(dto.IdentityToken, validationParameters, out _);
            }
            catch
            {
                return Unauthorized("Geçersiz Apple token.");
            }

            var email = jwtToken.Claims.FirstOrDefault(c => c.Type == "email")?.Value;
            if (string.IsNullOrWhiteSpace(email))
                return Unauthorized("Apple e-posta bilgisi alınamadı.");

            var result = await _mediator.Send(new AppleLoginCommand
            {
                Email = email,
                FullName = dto.FullName ?? email
            });

            return Ok(await AttachRefreshTokenAsync(result));
        }

        [HttpPost("Refresh")]
        public async Task<IActionResult> Refresh([FromBody] RefreshSessionRequest dto)
        {
            if (string.IsNullOrWhiteSpace(dto.RefreshToken))
                return Unauthorized(new { message = "Oturum yenileme anahtarı geçersiz." });

            var tokenHash = HashToken(dto.RefreshToken);
            var stored = await _dbContext.RefreshTokens
                .Include(token => token.User)
                .FirstOrDefaultAsync(token => token.TokenHash == tokenHash);

            if (stored is null || !stored.IsActive || !stored.User.IsActive)
                return Unauthorized(new { message = "Oturumun süresi doldu. Lütfen yeniden giriş yap." });

            stored.RevokedAt = DateTime.UtcNow;
            var replacement = CreateRefreshToken(stored.UserId);
            stored.ReplacedByTokenHash = replacement.Entity.TokenHash;
            _dbContext.RefreshTokens.Add(replacement.Entity);
            await _dbContext.SaveChangesAsync();

            return Ok(ToLoginResponse(stored.User, replacement.RawToken));
        }

        [HttpPost("Logout")]
        public async Task<IActionResult> Logout([FromBody] RefreshSessionRequest dto)
        {
            if (!string.IsNullOrWhiteSpace(dto.RefreshToken))
            {
                var tokenHash = HashToken(dto.RefreshToken);
                var stored = await _dbContext.RefreshTokens
                    .FirstOrDefaultAsync(token => token.TokenHash == tokenHash && token.RevokedAt == null);
                if (stored is not null)
                {
                    stored.RevokedAt = DateTime.UtcNow;
                    await _dbContext.SaveChangesAsync();
                }
            }
            return NoContent();
        }

        private async Task<LoginResponseDto> AttachRefreshTokenAsync(LoginResponseDto response)
        {
            var created = CreateRefreshToken(response.Id);
            _dbContext.RefreshTokens.Add(created.Entity);
            await _dbContext.SaveChangesAsync();
            response.RefreshToken = created.RawToken;
            return response;
        }

        private LoginResponseDto ToLoginResponse(User user, string refreshToken)
        {
            var accessToken = _tokenHelper.CreateToken(user);
            return new LoginResponseDto
            {
                Id = user.Id,
                Email = user.Email,
                FullName = $"{user.FirstName} {user.LastName}".Trim(),
                PhoneNumber = user.PhoneNumber,
                Iban = user.Iban,
                ProfileImageUrl = user.ProfileImageUrl,
                Token = accessToken.Token,
                RefreshToken = refreshToken
            };
        }

        private static (RefreshToken Entity, string RawToken) CreateRefreshToken(int userId)
        {
            var rawToken = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(64));
            return (
                new RefreshToken
                {
                    UserId = userId,
                    TokenHash = HashToken(rawToken),
                    CreatedAt = DateTime.UtcNow,
                    ExpiresAt = DateTime.UtcNow.AddDays(90)
                },
                rawToken
            );
        }

        // Sınır dolunca bekleyen kod da silinir; tahmin edilen kod sonradan işe yaramaz.
        private async Task<IActionResult> CodeAttemptsExceededAsync(string email)
        {
            await _verificationCodes.DeleteByEmailAsync(email);
            return StatusCode(StatusCodes.Status429TooManyRequests,
                new { message = "Çok fazla hatalı kod denemesi yapıldı. 15 dakika sonra yeni kod isteyip tekrar dene." });
        }

        private Task<int> RevokeRefreshTokensByEmailAsync(string email) =>
            _dbContext.RefreshTokens
                .Where(token => token.User.Email == email && token.RevokedAt == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(token => token.RevokedAt, DateTime.UtcNow));

        private static string HashToken(string token) =>
            Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));
    }

    public sealed class RefreshSessionRequest
    {
        public string RefreshToken { get; set; } = string.Empty;
    }
}
