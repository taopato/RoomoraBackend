using System;

namespace Application.Features.Expenses
{
    // Aynı evde aynı ödeyen, tutar, taksit sayısı ve başlangıç ayıyla aktif bir plan varken yenisi istendiğinde atılır.
    // API bunu 409 ve "duplicatePlan" koduyla döner; istemci kullanıcıya sorup AllowDuplicate=true ile tekrar gönderebilir.
    public sealed class DuplicatePlanException : InvalidOperationException
    {
        public DuplicatePlanException(int existingPlanId, string existingTitle)
            : base($"Bu evde aynı tutar ve taksit sayısıyla \"{existingTitle}\" planı zaten var.")
        {
            ExistingPlanId = existingPlanId;
            ExistingTitle = existingTitle;
        }

        public int ExistingPlanId { get; }
        public string ExistingTitle { get; }
    }
}
