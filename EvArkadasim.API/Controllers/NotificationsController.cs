using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Persistence.Contexts;

namespace EvArkadasim.API.Controllers;

/// <summary>Kullanıcının uygulama içi bildirim geçmişi (Bildirimler ekranı).</summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class NotificationsController : ControllerBase
{
    private readonly AppDbContext _db;

    public NotificationsController(AppDbContext db) => _db = db;

    [HttpGet("mine")]
    public async Task<IActionResult> Mine([FromQuery] int? houseId, [FromQuery] int take = 50, CancellationToken ct = default)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        take = Math.Clamp(take, 1, 100);

        var query = _db.UserNotifications.AsNoTracking().Where(x => x.UserId == userId.Value);
        if (houseId is > 0)
            query = query.Where(x => x.HouseId == null || x.HouseId == houseId);

        var items = await query
            .OrderByDescending(x => x.CreatedAt)
            .Take(take)
            .Select(x => new
            {
                x.Id,
                x.HouseId,
                x.Category,
                x.Title,
                x.Body,
                x.TitleEn,
                x.BodyEn,
                x.DataJson,
                x.CreatedAt,
                IsRead = x.ReadAt != null,
            })
            .ToListAsync(ct);
        var unread = await _db.UserNotifications.AsNoTracking()
            .CountAsync(x => x.UserId == userId.Value && x.ReadAt == null, ct);

        return Ok(new { items, unread });
    }

    [HttpPost("mine/read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
    {
        var userId = CurrentUserId();
        if (userId is null) return Unauthorized();
        var now = DateTime.UtcNow;
        await _db.UserNotifications
            .Where(x => x.UserId == userId.Value && x.ReadAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.ReadAt, now), ct);
        return NoContent();
    }

    private int? CurrentUserId()
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return int.TryParse(raw, out var id) && id > 0 ? id : null;
    }
}
