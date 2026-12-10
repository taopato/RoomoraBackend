using Microsoft.EntityFrameworkCore;
using Persistence.Contexts;
using System.Globalization;

namespace EvArkadasim.API.Services.Notifications;

public sealed class HouseActivityNotificationService
{
    private readonly AppDbContext _db;
    private readonly IPushNotificationService _push;
    private readonly ILogger<HouseActivityNotificationService> _logger;

    public HouseActivityNotificationService(
        AppDbContext db,
        IPushNotificationService push,
        ILogger<HouseActivityNotificationService> logger)
    {
        _db = db;
        _push = push;
        _logger = logger;
    }

    public async Task NotifyExpenseCreatedAsync(
        int houseId, int actorId, int expenseId, string expenseTitle, decimal amount)
    {
        try
        {
            var expense = await _db.Expenses.AsNoTracking()
                .Where(item => item.Id == expenseId && item.IsActive)
                .Select(item => new { item.OdeyenUserId, item.InstallmentCount, item.ParentExpenseId })
                .FirstOrDefaultAsync();
            if (expense is null) return;

            // Taksit ve düzenli planlarda paylar üst kayıtta değil, aylık alt kayıtlarda tutulur
            var affectedUserIds = (await _db.Shares.AsNoTracking()
                    .Where(share => share.PaylasimTutar > 0
                        && (share.ExpenseId == expenseId
                            || (share.Expense.ParentExpenseId == expenseId && share.Expense.IsActive)))
                    .Select(share => share.UserId)
                    .ToListAsync())
                .Concat(await _db.PersonalExpenses.AsNoTracking()
                    .Where(item => item.ExpenseId == expenseId && item.Tutar > 0)
                    .Select(item => item.UserId)
                    .ToListAsync())
                .ToHashSet();
            if (expense.OdeyenUserId > 0) affectedUserIds.Add(expense.OdeyenUserId);
            var installmentCount = expense.ParentExpenseId is null ? expense.InstallmentCount ?? 0 : 0;
            var isPlan = expense.ParentExpenseId is null && await _db.Expenses.AsNoTracking()
                .AnyAsync(item => item.ParentExpenseId == expenseId && item.IsActive);

            var members = await _db.HouseMembers.AsNoTracking()
                .Where(member => member.HouseId == houseId && member.IsActive && member.User.IsActive)
                .Select(member => new { member.UserId, member.User.FirstName, member.User.LastName })
                .ToListAsync();
            var actor = members.FirstOrDefault(member => member.UserId == actorId);
            var actorName = actor is null
                ? "Bir üye"
                : $"{actor.FirstName} {actor.LastName}".Trim();
            var title = string.IsNullOrWhiteSpace(expenseTitle) ? "Harcama" : expenseTitle.Trim();
            if (title.Length > 64) title = title[..64];
            var amountTr = amount.ToString("N2", CultureInfo.GetCultureInfo("tr-TR"));
            var amountEn = amount.ToString("N2", CultureInfo.GetCultureInfo("en-US"));

            var (titleTr, bodyTr, titleEn, bodyEn) = installmentCount > 1
                ? ("Yeni taksitli gider",
                    $"{actorName}, {title} için {installmentCount} taksitli {amountTr} TL plan ekledi.",
                    "New installment plan",
                    $"{actorName} added a {installmentCount}-month plan of {amountEn} TRY for {title}.")
                : isPlan
                    ? ("Yeni düzenli gider",
                        $"{actorName}, {title} için aylık düzenli gider ekledi.",
                        "New recurring expense",
                        $"{actorName} added a monthly recurring expense for {title}.")
                    : ("Yeni harcama",
                        $"{actorName}, {title} için {amountTr} TL harcama ekledi.",
                        "New expense",
                        $"{actorName} added {amountEn} TRY for {title}.");
            // Plan üst kaydının detay ekranı yok; kullanıcıyı planların listelendiği Faturalar sekmesine götür
            object data = isPlan
                ? new { route = "Faturalar", houseId, expenseId }
                : new { route = "HarcamaDetayi", houseId, expenseId };

            foreach (var member in members.Where(member => member.UserId != actorId && affectedUserIds.Contains(member.UserId)))
            {
                await _push.SendAsync(member.UserId, "group", titleTr, bodyTr, titleEn, bodyEn, data: data);
            }
        }
        catch (Exception error)
        {
            _logger.LogWarning(error, "Expense {ExpenseId} was saved but push notification failed", expenseId);
        }
    }

    // Düzenleme/silme öncesi kimlerin payı olduğunu yakalamak için; değişiklikten önce çağrılır
    public async Task<ExpenseSnapshot?> CaptureExpenseAsync(int expenseId)
    {
        var expense = await _db.Expenses.AsNoTracking()
            .Where(item => item.Id == expenseId && item.IsActive)
            .Select(item => new { item.HouseId, item.Description, item.Tutar, item.OdeyenUserId })
            .FirstOrDefaultAsync();
        if (expense is null) return null;
        var users = (await _db.Shares.AsNoTracking()
                .Where(share => share.ExpenseId == expenseId && share.PaylasimTutar > 0)
                .Select(share => share.UserId).ToListAsync())
            .Concat(await _db.PersonalExpenses.AsNoTracking()
                .Where(item => item.ExpenseId == expenseId && item.Tutar > 0)
                .Select(item => item.UserId).ToListAsync())
            .Append(expense.OdeyenUserId)
            .ToHashSet();
        return new ExpenseSnapshot(expenseId, expense.HouseId, expense.Description, expense.Tutar, users);
    }

    // Payı değişen ya da silinen harcamayı, önce veya sonra payı olan herkese bildirir
    public async Task NotifyExpenseChangedAsync(ExpenseSnapshot before, int actorId, bool deleted)
    {
        try
        {
            var after = deleted ? null : await CaptureExpenseAsync(before.ExpenseId);
            var affected = new HashSet<int>(before.UserIds);
            if (after is not null) affected.UnionWith(after.UserIds);

            var members = await _db.HouseMembers.AsNoTracking()
                .Where(member => member.HouseId == before.HouseId && member.IsActive && member.User.IsActive)
                .Select(member => new { member.UserId, member.User.FirstName, member.User.LastName })
                .ToListAsync();
            var actor = members.FirstOrDefault(member => member.UserId == actorId);
            var actorName = actor is null ? "Bir üye" : $"{actor.FirstName} {actor.LastName}".Trim();
            var title = string.IsNullOrWhiteSpace(after?.Title ?? before.Title) ? "Harcama" : (after?.Title ?? before.Title).Trim();
            if (title.Length > 64) title = title[..64];
            var amount = after?.Amount ?? before.Amount;
            var amountTr = amount.ToString("N2", CultureInfo.GetCultureInfo("tr-TR"));
            var amountEn = amount.ToString("N2", CultureInfo.GetCultureInfo("en-US"));
            var amountChanged = after is not null && after.Amount != before.Amount;
            var oldTr = before.Amount.ToString("N2", CultureInfo.GetCultureInfo("tr-TR"));
            var oldEn = before.Amount.ToString("N2", CultureInfo.GetCultureInfo("en-US"));

            var (titleTr, bodyTr, titleEn, bodyEn) = deleted
                ? ("Harcama silindi", $"{actorName}, {title} ({amountTr} TL) kaydını sildi.",
                    "Expense deleted", $"{actorName} deleted {title} ({amountEn} TRY).")
                : amountChanged
                    ? ("Harcama güncellendi", $"{actorName}, {title} tutarını {oldTr} TL'den {amountTr} TL'ye değiştirdi.",
                        "Expense updated", $"{actorName} changed {title} from {oldEn} to {amountEn} TRY.")
                    : ("Harcama güncellendi", $"{actorName}, {title} kaydını güncelledi.",
                        "Expense updated", $"{actorName} updated {title}.");
            object data = deleted
                ? new { route = "MainTabs", houseId = before.HouseId }
                : new { route = "HarcamaDetayi", houseId = before.HouseId, expenseId = before.ExpenseId };

            foreach (var member in members.Where(member => member.UserId != actorId && affected.Contains(member.UserId)))
            {
                await _push.SendAsync(member.UserId, "group", titleTr, bodyTr, titleEn, bodyEn, data: data);
            }
        }
        catch (Exception error)
        {
            _logger.LogWarning(error, "Expense {ExpenseId} change was saved but push notification failed", before.ExpenseId);
        }
    }

    public async Task NotifyScheduledChargeCreatedAsync(
        int houseId, int actorId, IReadOnlyCollection<int> participantIds, string planTitle, decimal monthlyAmount)
    {
        try
        {
            var members = await _db.HouseMembers.AsNoTracking()
                .Where(member => member.HouseId == houseId && member.IsActive && member.User.IsActive)
                .Select(member => new { member.UserId, member.User.FirstName, member.User.LastName })
                .ToListAsync();
            var actor = members.FirstOrDefault(member => member.UserId == actorId);
            var actorName = actor is null ? "Bir üye" : $"{actor.FirstName} {actor.LastName}".Trim();
            var title = string.IsNullOrWhiteSpace(planTitle) ? "Planlı ödeme" : planTitle.Trim();
            if (title.Length > 64) title = title[..64];
            var amountTr = monthlyAmount.ToString("N2", CultureInfo.GetCultureInfo("tr-TR"));
            var amountEn = monthlyAmount.ToString("N2", CultureInfo.GetCultureInfo("en-US"));

            foreach (var member in members.Where(member => member.UserId != actorId && participantIds.Contains(member.UserId)))
            {
                await _push.SendAsync(
                    member.UserId,
                    "bill",
                    "Yeni planlı ödeme",
                    $"{actorName}, {title} için aylık {amountTr} TL planlı ödeme ekledi.",
                    "New scheduled payment",
                    $"{actorName} added a monthly scheduled payment of {amountEn} TRY for {title}.",
                    data: new { route = "Faturalar", houseId });
            }
        }
        catch (Exception error)
        {
            _logger.LogWarning(error, "Scheduled charge in house {HouseId} was saved but push notification failed", houseId);
        }
    }
}

public sealed record ExpenseSnapshot(int ExpenseId, int HouseId, string Title, decimal Amount, IReadOnlySet<int> UserIds);
