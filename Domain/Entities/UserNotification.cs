namespace Domain.Entities;

/// <summary>
/// Kullanıcıya gönderilen (ya da cihazı olmadığı için gönderilemeyen) bildirimin uygulama içi kaydı.
/// Bildirimler ekranındaki "Son hareketler" listesi buradan okunur.
/// </summary>
public class UserNotification
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public int? HouseId { get; set; }
    public string Category { get; set; } = "group";
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string TitleEn { get; set; } = string.Empty;
    public string BodyEn { get; set; } = string.Empty;
    public string? DataJson { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReadAt { get; set; }
}
