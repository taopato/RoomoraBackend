using EvArkadasim.API.Security;
using Microsoft.AspNetCore.RateLimiting;
// EvArkadasim.API/Controllers/PaymentsController.cs
using System;
using System.IO;
using System.Threading.Tasks;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using Application.Services.Repositories;

using Application.Features.Payments.Commands.CreatePayment;
using Application.Features.Payments.Queries.GetPaymentList;
using Application.Features.Payments.Queries.GetPendingPayments;
using Application.Features.Payments.Commands.ApprovePayment;
using Application.Features.Payments.Commands.RejectPayment;
using Application.Features.Payments.Commands.DeletePayment;
using Domain.Enums;
using EvArkadasim.API.Services.Notifications;
using Microsoft.EntityFrameworkCore;
using Persistence.Contexts;

namespace EvArkadasim.API.Controllers
{
    public class CreatePaymentForm
    {
        public int HouseId { get; set; }
        public int BorcluUserId { get; set; }
        public int AlacakliUserId { get; set; }
        public decimal Tutar { get; set; }
        public string? PaymentMethod { get; set; } = "BankTransfer";
        public IFormFile? Dekont { get; set; }
        public DateTime? OdemeTarihi { get; set; }
        public string? Aciklama { get; set; }
        public int? ChargeId { get; set; }
    }

    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class PaymentsController : ControllerBase
    {
        private readonly IMediator _mediator;
        private readonly IWebHostEnvironment _env;
        private readonly IHouseRepository _houseRepository;
        private readonly IPaymentRepository _paymentRepository;
        private readonly IPushNotificationService _pushNotifications;
        private readonly AppDbContext _db;

        public PaymentsController(
            IMediator mediator,
            IWebHostEnvironment env,
            IHouseRepository houseRepository,
            IPaymentRepository paymentRepository,
            IPushNotificationService pushNotifications,
            AppDbContext db)
        {
            _mediator = mediator;
            _env = env;
            _houseRepository = houseRepository;
            _paymentRepository = paymentRepository;
            _pushNotifications = pushNotifications;
            _db = db;
        }

        [HttpPost("CreatePayment")]
        [RequestSizeLimit(MaxDekontBytes)]
        [EnableRateLimiting(RateLimits.Upload)]
        public async Task<IActionResult> CreatePayment([FromForm] CreatePaymentForm form)
        {
            var currentUserId = GetCurrentUserId();
            if (currentUserId is null)
                return Unauthorized();
            if (form.BorcluUserId != currentUserId.Value)
                return Forbid();
            if (form.Tutar <= 0)
                return BadRequest(new { message = "Ödeme tutarı sıfırdan büyük olmalıdır." });
            if (form.BorcluUserId == form.AlacakliUserId)
                return BadRequest(new { message = "Borçlu ve alacaklı aynı kişi olamaz." });
            if (!await _houseRepository.IsActiveMemberAsync(form.HouseId, currentUserId.Value)
                || !await _houseRepository.IsActiveMemberAsync(form.HouseId, form.AlacakliUserId))
                return Forbid();

            var pmRaw = (form.PaymentMethod ?? "BankTransfer").Trim();
            var isCash = pmRaw.Equals("Cash", StringComparison.OrdinalIgnoreCase);
            var isTransfer = pmRaw.Equals("BankTransfer", StringComparison.OrdinalIgnoreCase);

            if (!isCash && !isTransfer)
                return BadRequest("paymentMethod geçersiz. 'Cash' veya 'BankTransfer' olmalı.");

            if (isTransfer && form.Dekont == null)
                return BadRequest("BankTransfer için dekont zorunludur.");

            string dekontUrl = "";
            if (form.Dekont != null)
            {
                // Uzantı istemciden alınmaz; yalnızca doğrulanmış türler kaydedilir
                var extension = (form.Dekont.ContentType ?? string.Empty).ToLowerInvariant() switch
                {
                    "image/jpeg" or "image/jpg" => ".jpg",
                    "image/png" => ".png",
                    "image/webp" => ".webp",
                    "application/pdf" => ".pdf",
                    _ => null
                };
                if (extension is null || form.Dekont.Length == 0 || form.Dekont.Length > MaxDekontBytes
                    || !await HasValidDekontSignatureAsync(form.Dekont, extension))
                    return BadRequest(new { message = "Dekont JPG, PNG, WEBP veya PDF olmalı ve 12 MB'ı geçmemeli." });

                var webRoot = _env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
                var uploadsRoot = Path.Combine(webRoot, "uploads", "payments");
                Directory.CreateDirectory(uploadsRoot);

                var fileName = $"{Guid.NewGuid()}{extension}";
                var physicalPath = Path.Combine(uploadsRoot, fileName);
                await using (var fs = System.IO.File.Create(physicalPath))
                    await form.Dekont.CopyToAsync(fs);

                dekontUrl = $"/uploads/payments/{fileName}";
            }

            var cmd = new CreatePaymentCommand
            {
                HouseId = form.HouseId,
                BorcluUserId = form.BorcluUserId,
                AlacakliUserId = form.AlacakliUserId,
                Tutar = form.Tutar,
                PaymentMethod = isCash ? PaymentMethod.Cash : PaymentMethod.BankTransfer,
                OdemeTarihi = form.OdemeTarihi ?? DateTime.UtcNow,
                Aciklama = form.Aciklama,
                DekontUrl = dekontUrl,
                ChargeId = form.ChargeId
            };

            var result = await _mediator.Send(cmd);
            var senderName = await GetDisplayNameAsync(currentUserId.Value);
            await _pushNotifications.SendAsync(
                form.AlacakliUserId,
                "payment",
                "Yeni ödeme bildirimi",
                $"{senderName}, {form.Tutar:N2} TL ödeme bildirdi. Onayını bekliyor.",
                "New payment report",
                $"{senderName} reported a payment of {form.Tutar:N2} TRY. Please review it.",
                data: new { route = "BekleyenOdemeler", paymentId = result.Id, houseId = form.HouseId },
                ct: HttpContext.RequestAborted);
            return CreatedAtAction(nameof(CreatePayment), new { id = result.Id }, result);
        }

        [HttpGet("GetPayments/{houseId}")]
        public async Task<IActionResult> GetPayments(int houseId)
        {
            var currentUserId = GetCurrentUserId();
            if (currentUserId is null)
                return Unauthorized();
            if (!await _houseRepository.IsActiveMemberAsync(houseId, currentUserId.Value))
                return Forbid();

            var list = await _mediator.Send(new GetPaymentListQuery { HouseId = houseId });
            return Ok(list);
        }

        [HttpGet("GetPendingPayments/{userId:int}")]
        public async Task<IActionResult> GetPendingPayments([FromRoute] int userId)
        {
            var currentUserId = GetCurrentUserId();
            if (currentUserId is null)
                return Unauthorized();
            if (currentUserId.Value != userId)
                return Forbid();

            var result = await _mediator.Send(new GetPendingPaymentsQuery(userId));
            return Ok(result);
        }

        [HttpPost("ApprovePayment/{paymentId:int}")]
        public async Task<IActionResult> ApprovePayment([FromRoute] int paymentId)
        {
            var currentUserId = GetCurrentUserId();
            if (currentUserId is null)
                return Unauthorized();

            var payment = await _paymentRepository.GetByIdAsync(paymentId);
            if (payment is null)
                return NotFound(new { message = "Ödeme bulunamadı." });
            if (payment.AlacakliUserId != currentUserId.Value)
                return Forbid();

            var result = await _mediator.Send(new ApprovePaymentCommand(paymentId));
            var approverName = await GetDisplayNameAsync(currentUserId.Value);
            await _pushNotifications.SendAsync(
                payment.BorcluUserId,
                "payment",
                "Ödeme onaylandı",
                $"{approverName}, {payment.Tutar:N2} TL tutarındaki ödemeni onayladı.",
                "Payment approved",
                $"{approverName} approved your payment of {payment.Tutar:N2} TRY.",
                data: new { route = "Bildirimler", paymentId },
                ct: HttpContext.RequestAborted);
            return Ok(new { success = true, message = "Ödeme başarıyla onaylandı", data = result });
        }

        [HttpPost("RejectPayment/{paymentId:int}")]
        public async Task<IActionResult> RejectPayment([FromRoute] int paymentId)
        {
            var currentUserId = GetCurrentUserId();
            if (currentUserId is null)
                return Unauthorized();

            var payment = await _paymentRepository.GetByIdAsync(paymentId);
            if (payment is null)
                return NotFound(new { message = "Ödeme bulunamadı." });
            if (payment.AlacakliUserId != currentUserId.Value)
                return Forbid();

            var result = await _mediator.Send(new RejectPaymentCommand(paymentId));
            var approverName = await GetDisplayNameAsync(currentUserId.Value);
            await _pushNotifications.SendAsync(
                payment.BorcluUserId,
                "payment",
                "Ödeme reddedildi",
                $"{approverName}, {payment.Tutar:N2} TL tutarındaki ödeme bildirimini reddetti.",
                "Payment rejected",
                $"{approverName} rejected your payment report of {payment.Tutar:N2} TRY.",
                data: new { route = "Bildirimler", paymentId },
                ct: HttpContext.RequestAborted);
            return Ok(new { success = true, message = "Ödeme reddedildi", data = result });
        }

        /// <summary>DELETE /api/Payments/{id} — Soft delete</summary>
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> DeletePayment([FromRoute] int id)
        {
            var currentUserId = GetCurrentUserId();
            if (currentUserId is null)
                return Unauthorized();

            await _mediator.Send(new DeletePaymentCommand(id, currentUserId.Value));
            return Ok(new { success = true, message = "Ödeme silindi." });
        }

        private const int MaxDekontBytes = 12_000_000;

        private static async Task<bool> HasValidDekontSignatureAsync(IFormFile file, string extension)
        {
            var header = new byte[12];
            await using var stream = file.OpenReadStream();
            var read = await stream.ReadAsync(header.AsMemory(0, header.Length));

            return extension switch
            {
                ".jpg" => read >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF,
                ".png" => read >= 8 && header.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
                ".webp" => read >= 12 && header.AsSpan(0, 4).SequenceEqual("RIFF"u8) && header.AsSpan(8, 4).SequenceEqual("WEBP"u8),
                ".pdf" => read >= 5 && header.AsSpan(0, 5).SequenceEqual("%PDF-"u8),
                _ => false
            };
        }

        private int? GetCurrentUserId()
        {
            var value = User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? User.FindFirstValue("sub");
            return int.TryParse(value, out var userId) && userId > 0 ? userId : null;
        }

        private async Task<string> GetDisplayNameAsync(int userId)
        {
            try
            {
                var user = await _db.Users.AsNoTracking()
                    .Where(x => x.Id == userId)
                    .Select(x => new { x.FirstName, x.LastName })
                    .FirstOrDefaultAsync();
                var name = $"{user?.FirstName} {user?.LastName}".Trim();
                return string.IsNullOrWhiteSpace(name) ? "Bir üye" : name;
            }
            catch
            {
                return "Bir üye";
            }
        }
    }
}
