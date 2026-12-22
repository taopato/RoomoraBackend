using System.Security.Cryptography;
using Domain.Entities;

namespace Application.Features.Invitations;

/// <summary>
/// WhatsApp gibi uygulamalardan paylaşılan, kişiye bağlı olmayan davet kodları.
/// Bu davetlerde Email boştur; süresi dolana ya da yenilenene kadar birden çok kişi kullanabilir.
/// </summary>
public static class InviteCodes
{
    public const string SharedStatus = "Shared";
    public const string RevokedStatus = "Revoked";
    public const int Length = 8;

    // Elle yazarken karışan karakterler (0/O, 1/I/L) bilerek yok
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    public static string Create() => RandomNumberGenerator.GetString(Alphabet, Length);

    /// <summary>"abcd-2345" ve "ABCD 2345" gibi yazımları kayıtlı biçime çevirir.</summary>
    public static string Normalize(string? value) =>
        new string((value ?? string.Empty).Where(char.IsAsciiLetterOrDigit).ToArray()).ToUpperInvariant();

    public static bool IsShared(Invitation invitation) =>
        string.Equals(invitation.Status, SharedStatus, StringComparison.OrdinalIgnoreCase);
}
