namespace Application.Features.Invitations.Dtos;

public class CreateInviteLinkRequestDto
{
    /// <summary>true ise eski link iptal edilir ve yenisi üretilir.</summary>
    public bool Renew { get; set; }
}

public class InviteLinkDto
{
    public string Code { get; set; } = string.Empty;
    public string Link { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
}
