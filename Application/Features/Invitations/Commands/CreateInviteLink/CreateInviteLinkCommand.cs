using Application.Features.Invitations.Dtos;
using MediatR;

namespace Application.Features.Invitations.Commands.CreateInviteLink;

public class CreateInviteLinkCommand : IRequest<InviteLinkDto>
{
    public int HouseId { get; set; }
    public bool Renew { get; set; }
}
