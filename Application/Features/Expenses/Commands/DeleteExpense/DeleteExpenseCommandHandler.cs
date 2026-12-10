using MediatR;
using Microsoft.EntityFrameworkCore;
using Application.Services.Repositories;

namespace Application.Features.Expenses.Commands.DeleteExpense
{
    public class DeleteExpenseCommandHandler : IRequestHandler<DeleteExpenseCommand, Unit>
    {
        private readonly IExpenseRepository _expenseRepo;
        private readonly ILedgerLineRepository _ledgerRepo;

        public DeleteExpenseCommandHandler(IExpenseRepository expenseRepo, ILedgerLineRepository ledgerRepo)
        {
            _expenseRepo = expenseRepo;
            _ledgerRepo = ledgerRepo;
        }

        public async Task<Unit> Handle(DeleteExpenseCommand request, CancellationToken ct)
        {
            var e = await _expenseRepo.GetByIdAsync(request.ExpenseId)
                    ?? throw new KeyNotFoundException("Expense not found");

            // Taksitli/düzenli plan ana kaydı silinirse tüm aktif taksitleri de birlikte kapanır;
            // aksi halde çocuk taksitler borç yazmaya devam ederdi.
            var children = await _expenseRepo.Query()
                .Where(child => child.ParentExpenseId == e.Id && child.IsActive)
                .ToListAsync(ct);
            var expenseIds = children.Select(child => child.Id).Append(e.Id).ToList();

            var paidLines = await _ledgerRepo.GetListAsync(
                line => line.ExpenseId.HasValue && expenseIds.Contains(line.ExpenseId.Value) && line.IsActive && line.PaidAmount > 0m,
                ct);
            if (paidLines.Any())
            {
                throw new InvalidOperationException(children.Count > 0
                    ? "Bu planın ödemesi yapılmış taksitleri olduğu için plan silinemez. Ödenmemiş taksitleri tek tek silebilirsin."
                    : "Bu harcamaya ait ödeme bulunduğu için kayıt silinemez.");
            }

            var now = DateTime.UtcNow;
            foreach (var item in children.Append(e))
            {
                // SOFT DELETE
                item.IsActive = false;
                item.UpdatedAt = now;
                await _expenseRepo.UpdateAsync(item);
            }
            await _expenseRepo.SaveChangesAsync();

            // Ledger satırlarını da pasif yap (varsa)
            foreach (var id in expenseIds)
                await _ledgerRepo.SoftDeleteByExpenseIdAsync(id, ct);
            await _ledgerRepo.SaveChangesAsync();

            return Unit.Value;
        }
    }
}
