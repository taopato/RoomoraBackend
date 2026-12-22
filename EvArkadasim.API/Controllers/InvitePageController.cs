using System.Net;
using Application.Features.Invitations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EvArkadasim.API.Controllers;

/// <summary>
/// WhatsApp'tan paylaşılan linkin açtığı sayfa. Bilerek veritabanına bakmaz: kodun geçerli olup
/// olmadığını ya da hangi eve ait olduğunu oturum açmamış kişilere söylemez.
/// </summary>
[ApiController]
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
public class InvitePageController : ControllerBase
{
    private const string AppStoreUrl = "https://apps.apple.com/app/id6800784560";
    private const string PlayStoreUrl = "https://play.google.com/store/apps/details?id=com.taopato.roomora";

    private readonly IConfiguration _configuration;

    public InvitePageController(IConfiguration configuration) => _configuration = configuration;

    [HttpGet("/davet/{code}")]
    public ContentResult Show(string code)
    {
        var inviteCode = InviteCodes.Normalize(code);
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Robots-Tag"] = "noindex";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        if (inviteCode.Length != InviteCodes.Length)
            inviteCode = string.Empty;

        var english = Request.Headers.AcceptLanguage.ToString().TrimStart().StartsWith("en", StringComparison.OrdinalIgnoreCase);
        return Content(Render(inviteCode, english), "text/html; charset=utf-8");
    }

    private string Render(string code, bool en)
    {
        string T(string tr, string english) => WebUtility.HtmlEncode(en ? english : tr);

        var valid = code.Length > 0;
        var assetBase = (_configuration["AppUrls:PublicApiBaseUrl"] ?? "https://api-roomora.takosware.com").TrimEnd('/');
        var logo = WebUtility.HtmlEncode($"{assetBase}/brand/roomora-logo.png");
        // Eski uygulama sürümleri de bu adresi tanır
        var appUrl = $"roomora://davetiye-kabul?token={code}";
        var androidUrl = $"intent://davetiye-kabul?token={code}#Intent;scheme=roomora;package=com.taopato.roomora;" +
            $"S.browser_fallback_url={Uri.EscapeDataString(PlayStoreUrl)};end";
        var title = valid ? T("Roomora'da bir gruba davet edildin", "You're invited to a group on Roomora")
            : T("Bu davet linki eksik görünüyor", "This invitation link looks incomplete");
        var description = T("Kira, fatura ve ortak harcamaları birlikte takip edin. Katılmak için dokun.",
            "Track rent, bills and shared expenses together. Tap to join.");

        var body = valid
            ? $"""
                <p>{T("Roomora yüklüyse davet doğrudan açılır.", "If Roomora is installed, the invitation opens right away.")}</p>
                <a class="button" id="open" href="{WebUtility.HtmlEncode(appUrl)}" data-android="{WebUtility.HtmlEncode(androidUrl)}">{T("Daveti Roomora'da aç", "Open in Roomora")}</a>
                <h2>{T("Roomora yüklü değil mi?", "Don't have Roomora yet?")}</h2>
                <ol>
                  <li>{T("Uygulamayı ücretsiz indir.", "Download the app for free.")}</li>
                  <li>{T("Bu sayfaya dönüp yukarıdaki düğmeye bas ya da girişte \"Davet kodum var\"a dokunup kodu yaz.", "Come back here and tap the button above, or tap \"I have an invite code\" on the sign-in screen.")}</li>
                </ol>
                <div class="code"><span id="code">{code[..4]} {code[4..]}</span>
                <button type="button" id="copy" data-code="{code}" data-done="{T("Kopyalandı", "Copied")}">{T("Kopyala", "Copy")}</button></div>
                """
            : $"<p>{T("Linki gönderen kişiden yeniden paylaşmasını iste.", "Ask the person who sent it to share it again.")}</p>";

        return $$"""
            <!doctype html>
            <html lang="{{(en ? "en" : "tr")}}">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <meta name="color-scheme" content="light">
              <meta name="robots" content="noindex">
              <title>{{title}}</title>
              <meta property="og:type" content="website">
              <meta property="og:site_name" content="Roomora">
              <meta property="og:title" content="{{title}}">
              <meta property="og:description" content="{{description}}">
              <meta property="og:image" content="{{logo}}">
              <style>
                :root { color: #182229; background: #eef4fa; font-family: Inter, -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif; }
                * { box-sizing: border-box; }
                [hidden] { display: none !important; }
                body { margin: 0; padding: 32px 20px; }
                main { width: min(100%, 440px); margin: 0 auto; padding: 28px 22px; border: 1px solid #c0d7ea; border-radius: 16px; background: #fff; }
                img { display: block; width: 72px; height: 72px; object-fit: contain; margin-bottom: 18px; }
                h1 { margin: 0 0 8px; font-size: 25px; line-height: 1.25; }
                h2 { margin: 28px 0 8px; font-size: 17px; }
                p, li { color: #425566; line-height: 1.55; }
                p { margin: 0 0 18px; }
                ol { margin: 0 0 18px; padding-left: 20px; }
                .button, .store { display: block; padding: 15px; border-radius: 12px; text-align: center; font-weight: 700; text-decoration: none; }
                .button { background: #172839; color: #fff; }
                .store { margin-top: 10px; border: 1px solid #c0d7ea; color: #24567f; }
                .code { display: flex; align-items: center; justify-content: space-between; gap: 12px; padding: 12px 12px 12px 16px; border-radius: 12px; background: #eef4fa; }
                .code span { font-size: 22px; font-weight: 800; letter-spacing: 2px; }
                .code button { min-height: 44px; padding: 0 14px; border: 0; border-radius: 10px; background: #24567f; color: #fff; font: inherit; font-weight: 700; }
              </style>
            </head>
            <body>
              <main>
                <img src="{{logo}}" alt="Roomora">
                <h1>{{title}}</h1>
                {{body}}
                <a class="store" id="ios" href="{{AppStoreUrl}}">{{T("App Store'dan indir", "Download on the App Store")}}</a>
                <a class="store" id="android" href="{{PlayStoreUrl}}">{{T("Google Play'den indir", "Get it on Google Play")}}</a>
              </main>
              <script>
                (function () {
                  var ua = navigator.userAgent;
                  var android = /Android/i.test(ua);
                  var ios = /iPhone|iPad|iPod/i.test(ua);
                  var open = document.getElementById('open');
                  if (android) document.getElementById('ios').hidden = true;
                  if (ios) document.getElementById('android').hidden = true;
                  if (android && open) open.href = open.dataset.android;
                  var copy = document.getElementById('copy');
                  if (copy) copy.addEventListener('click', function () {
                    navigator.clipboard.writeText(copy.dataset.code).then(function () { copy.textContent = copy.dataset.done; }).catch(function () {});
                  });
                })();
              </script>
            </body>
            </html>
            """;
    }
}
