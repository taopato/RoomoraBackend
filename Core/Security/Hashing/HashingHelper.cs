using System;
using System.Security.Cryptography;
using System.Text;

namespace Core.Security.Hashing
{
    /// <summary>
    /// Şifreler PBKDF2 ile saklanır: "pbkdf2-sha512$tur$salt$hash".
    /// Eski "salt:hash" (tek tur HMACSHA512) kayıtlar okunmaya devam eder ve ilk girişte yenilenir.
    /// </summary>
    public static class HashingHelper
    {
        private const string Scheme = "pbkdf2-sha512";
        private const int Iterations = 210_000;
        private const int SaltBytes = 16;
        private const int HashBytes = 32;

        // Hesap bulunamadığında da aynı iş yapılır; yanıt süresi hesabın varlığını ele vermez.
        private static readonly Lazy<string> DecoyHash = new(() => CreatePasswordHash(Guid.NewGuid().ToString("N")));

        public static string CreatePasswordHash(string password)
        {
            var salt = RandomNumberGenerator.GetBytes(SaltBytes);
            var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA512, HashBytes);
            return $"{Scheme}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
        }

        public static bool VerifyPasswordHash(string? password, string? stored)
        {
            if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(stored)) return false;
            try
            {
                return stored.StartsWith(Scheme + "$", StringComparison.Ordinal)
                    ? VerifyCurrent(password, stored)
                    : VerifyLegacy(password, stored);
            }
            catch (FormatException)
            {
                return false;
            }
        }

        public static bool NeedsRehash(string stored) =>
            !stored.StartsWith($"{Scheme}${Iterations}$", StringComparison.Ordinal);

        public static void VerifyDecoy(string? password) =>
            VerifyPasswordHash(string.IsNullOrEmpty(password) ? "-" : password, DecoyHash.Value);

        private static bool VerifyCurrent(string password, string stored)
        {
            var parts = stored.Split('$');
            if (parts.Length != 4 || !int.TryParse(parts[1], out var iterations) || iterations <= 0) return false;
            var expected = Convert.FromBase64String(parts[3]);
            if (expected.Length == 0) return false;
            var actual = Rfc2898DeriveBytes.Pbkdf2(
                password, Convert.FromBase64String(parts[2]), iterations, HashAlgorithmName.SHA512, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }

        private static bool VerifyLegacy(string password, string stored)
        {
            var parts = stored.Split(':', 2);
            if (parts.Length != 2) return false;
            using var hmac = new HMACSHA512(Convert.FromBase64String(parts[0]));
            var actual = hmac.ComputeHash(Encoding.UTF8.GetBytes(password));
            return CryptographicOperations.FixedTimeEquals(actual, Convert.FromBase64String(parts[1]));
        }
    }
}
