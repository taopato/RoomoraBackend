using Domain.Entities;

namespace Application.Services.Repositories;

public interface IInvitationRepository
{
    Task<Invitation> AddAsync(Invitation invitation);
    Task<List<Invitation>> GetByUserIdAsync(int userId);
    Task<Invitation?> GetByCodeAsync(string code);
    Task UpdateAsync(Invitation invitation);
    /// <summary>Evin, verilen andan sonra da geçerli olan paylaşılabilir daveti.</summary>
    Task<Invitation?> GetSharedAsync(int houseId, DateTime validAfter);
    Task RevokeSharedAsync(int houseId);

}
