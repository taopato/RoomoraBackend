using Application.Features.Invitations.Dtos;
using Application.Services.Repositories;
using Domain.Entities;
using MediatR;
using Microsoft.Extensions.Configuration;

namespace Application.Features.Invitations.Commands.CreateInviteLink;

public class CreateInviteLinkCommandHandler : IRequestHandler<CreateInviteLinkCommand, InviteLinkDto>
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);
    // Bitmek üzere olan link yeniden paylaşılmasın
    private static readonly TimeSpan MinimumRemaining = TimeSpan.FromDays(2);

    private readonly IInvitationRepository _invitationRepository;
    private readonly string _webBaseUrl;

    public CreateInviteLinkCommandHandler(IInvitationRepository invitationRepository, IConfiguration configuration)
    {
        _invitationRepository = invitationRepository;
        _webBaseUrl = (configuration["AppUrls:WebBaseUrl"] ?? "https://roomora.takosware.com").TrimEnd('/');
    }

    public async Task<InviteLinkDto> Handle(CreateInviteLinkCommand request, CancellationToken cancellationToken)
    {
        if (request.Renew)
        {
            await _invitationRepository.RevokeSharedAsync(request.HouseId);
        }
        else
        {
            var current = await _invitationRepository.GetSharedAsync(request.HouseId, DateTime.UtcNow.Add(MinimumRemaining));
            if (current is not null)
                return ToDto(current);
        }

        var now = DateTime.UtcNow;
        var invitation = await _invitationRepository.AddAsync(new Invitation
        {
            Email = string.Empty,
            HouseId = request.HouseId,
            Token = InviteCodes.Create(),
            SentAt = now,
            ExpiresAt = now.Add(Lifetime),
            Status = InviteCodes.SharedStatus
        });
        return ToDto(invitation);
    }

    private InviteLinkDto ToDto(Invitation invitation) => new()
    {
        Code = invitation.Token,
        Link = $"{_webBaseUrl}/davet/{invitation.Token}",
        ExpiresAt = DateTime.SpecifyKind(invitation.ExpiresAt!.Value, DateTimeKind.Utc)
    };
}
