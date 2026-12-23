using System.Security.Cryptography;
using System.Text;
using Core.Security;
using Core.Security.Hashing;
using EvArkadasim.API.Security;
using EvArkadasim.API.Services.Receipts;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

// Harmanlamanın eşit saydığı yazılışlar tek adrese iner ya da reddedilir
Assert(EmailAddresses.TryNormalize(" Victim@GMAIL.com ") == "victim@gmail.com", "büyük harf ve boşluk");
Assert(EmailAddresses.TryNormalize("ｖictim@gmail.com") is null, "tam genişlikli harf");
Assert(EmailAddresses.TryNormalize("vict\u200Bim@gmail.com") is null, "görünmez karakter");
Assert(EmailAddresses.TryNormalize("vıctim@gmail.com") is null, "noktasız ı");
Assert(EmailAddresses.TryNormalize("a@x.com,b@y.com") is null, "iki alıcı");
Assert(EmailAddresses.TryNormalize("a@x.com\r\nBcc:b@y.com") is null, "başlık ekleme");
Assert(EmailAddresses.TryNormalize(null) is null && EmailAddresses.TryNormalize("@x") is null && EmailAddresses.TryNormalize("a@") is null, "eksik adres");

// Şifre özeti: yeni biçim ve eski kayıtların okunması
var hash = HashingHelper.CreatePasswordHash("Dogru-Sifre1!");
Assert(HashingHelper.VerifyPasswordHash("Dogru-Sifre1!", hash) && !HashingHelper.NeedsRehash(hash), "yeni özet");
Assert(!HashingHelper.VerifyPasswordHash("dogru-Sifre1!", hash), "yanlış şifre");
using (var hmac = new HMACSHA512())
{
    var legacy = $"{Convert.ToBase64String(hmac.Key)}:{Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes("Eski-Sifre1!")))}";
    Assert(HashingHelper.VerifyPasswordHash("Eski-Sifre1!", legacy) && HashingHelper.NeedsRehash(legacy), "eski özet");
    Assert(!HashingHelper.VerifyPasswordHash("Eski-Sifre2!", legacy), "eski özet, yanlış şifre");
}
foreach (var broken in new[] { "", "bozuk", "pbkdf2-sha512$210000$!$!", "pbkdf2-sha512$210000$$", "::" })
    Assert(!HashingHelper.VerifyPasswordHash("x", broken), $"bozuk özet: {broken}");

// Deneme sınırları
var throttle = new SignInThrottle(new MemoryCache(new MemoryCacheOptions()));
var accepted = 0;
Parallel.For(0, 200, _ => { if (throttle.TryBeginCode("a@x.com")) Interlocked.Increment(ref accepted); });
Assert(accepted == SignInThrottle.MaxCodeAttempts, $"paralel kod denemesi: {accepted}");
Assert(throttle.TryBeginCode("b@x.com"), "başka hesap etkilenmez");
Assert(throttle.TryBeginCodeSend("a@x.com") && !throttle.TryBeginCodeSend("a@x.com"), "kod gönderme aralığı");

accepted = Enumerable.Range(0, 30).Count(_ => throttle.TryBeginLogin("a@x.com", "1.1.1.1"));
Assert(accepted == SignInThrottle.MaxLoginAttemptsPerClient, "aynı istemci");
Assert(throttle.TryBeginLogin("a@x.com", "2.2.2.2"), "hesabın sahibi başka adresten girebilir");
throttle.LoginSucceeded("a@x.com", "2.2.2.2");
accepted = Enumerable.Range(0, 200).Count(i => throttle.TryBeginLogin("a@x.com", $"3.3.3.{i}"));
Assert(accepted == SignInThrottle.MaxLoginAttemptsPerAccount - SignInThrottle.MaxLoginAttemptsPerClient - 1, "dağıtık deneme");

// Fiş görüntüsü depodaki ayarlarla yalnız kendi okuma servisimize gider; okunamasa da dışarı çıkmaz
var settings = new ConfigurationBuilder()
    .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"))
    .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.Production.json"))
    .Build();
var ocrHost = new Uri(settings["ReceiptOcr:PythonServiceUrl"]!).Host;
foreach (var ocrStatus in new[] { System.Net.HttpStatusCode.OK, System.Net.HttpStatusCode.ServiceUnavailable })
{
    var hosts = new List<string>();
    using var http = new HttpClient(new RecordingHandler(hosts, ocrStatus));
    var receipt = await new ReceiptOcrService(http, settings).ExtractAsync(new MemoryStream([1, 2, 3]), "fis.jpg");
    Assert(hosts.Count > 0 && hosts.All(host => host == ocrHost), "fiş dışarı gitti: " + string.Join(", ", hosts));
    Assert(receipt.Items.Count == 0 && receipt.TotalAmount is null, "okunamayan fiş boş döner");
}

Console.WriteLine("Security smoke tests passed.");

static void Assert(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

sealed class RecordingHandler(List<string> hosts, System.Net.HttpStatusCode status) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        hosts.Add(request.RequestUri!.Host);
        return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("{\"raw_text\":\"\",\"items\":[]}", Encoding.UTF8, "application/json") });
    }
}
