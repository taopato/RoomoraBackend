namespace Domain.Entities;

/// <summary>
/// Kaydedilmiş haftalık yemek planı. Kişisel planın sahibi tek kullanıcıdır; ev planı
/// (Scope = "house") evin seçili üyeleriyle paylaşılır. Plan içeriği JSON olarak saklanır.
/// </summary>
public class MealPlan
{
    public int Id { get; set; }
    public int OwnerUserId { get; set; }
    /// <summary>Ev planında zorunlu; kişisel planda kullanıcının o anki evi (ev planıyla bağlamak için).</summary>
    public int? HouseId { get; set; }
    /// <summary>personal veya house</summary>
    public string Scope { get; set; } = "personal";
    /// <summary>Haftanın pazartesi günü (tarih).</summary>
    public DateTime WeekStart { get; set; }
    public string ParticipantUserIdsJson { get; set; } = "[]";
    /// <summary>Planı yeniden üretmek için gereken girdi: tercihler, kişi sayısı, tohum, kilitler.</summary>
    public string InputJson { get; set; } = "{}";
    public string ResultJson { get; set; } = "{}";
    public int? NotesSectionId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
}
