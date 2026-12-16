namespace Domain.Entities;

/// <summary>Kullanıcının yemek tercihleri (sevmedikleri, alerjiler, süre, bütçe, konum...). JSON olarak saklanır.</summary>
public class UserFoodPreference
{
    public int UserId { get; set; }
    public string DataJson { get; set; } = "{}";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
