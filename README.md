# Roomora Backend

Roomora'nın ASP.NET Core API'si. Ev arkadaşları ve birlikte seyahat eden gruplar ortak harcamaları kaydeder, fiş kalemlerini paylaşır ve kimin kime ne kadar borçlu olduğunu görebilir. API ayrıca üyelik ve davetleri, düzenli giderleri, taksitleri ve ödeme onaylarını yönetir.

## Mimari

```mermaid
flowchart LR
    Mobile["Roomora Mobile"] --> Api["ASP.NET Core API"]
    Api --> App["Application · MediatR / FluentValidation"]
    App --> Domain["Domain · ev, harcama, fiş, borç kaydı"]
    App --> Repos["Repository arayüzleri"]
    Repos -. "EF Core ile uygulanır" .-> Data["Persistence"]
    Api --> Data
    Data --> Sql[("SQL Server")]
    Api --> Ocr["Roomora OCR · FastAPI"]
```

`EvArkadasim.API` HTTP isteklerini, JWT ile kimlik doğrulamayı ve fiş akışını yönetir. `Application` katmanındaki komut ve sorgu işleyicileri gider ve ödeme kurallarını uygular. `Persistence` veri erişim arayüzlerini EF Core ile gerçekleştirir. `Domain` iş modelini, `Core` ortak altyapıyı barındırır.

Fiş tarandığında API, OCR çıktısını düzenlenebilir fiş kalemleri olarak kaydeder. Kullanıcı kalemleri ev üyelerine atar. Harcamaya dönüştürme sırasında API toplamı ve kalem paylarını doğrular. Fişin harcamaya bağlanması ve borç kayıtlarının oluşturulması aynı veritabanı işleminin parçasıdır.

[Fiş akışı](EvArkadasim.API/Controllers/ReceiptsController.cs) · [Harcama ve borç kayıtları](Application/Features/Expenses/Commands/CreateExpense/CreateExpenseCommandHandler.cs)

## Kullanılanlar

| Alan | Teknoloji |
| --- | --- |
| API | .NET 8, ASP.NET Core, Swagger |
| Uygulama katmanı | MediatR ile CQRS, FluentValidation, AutoMapper |
| Veri | Entity Framework Core 8, SQL Server |
| Kimlik | JWT ve yenileme anahtarı, BCrypt, Google ve Apple ile giriş |
| Yayın | Docker, GitHub Actions, blue-green dağıtım |

## Yerel geliştirme

.NET 8 SDK, SQL Server ve Git gerekir. [Yerel yapılandırma örneğini](EvArkadasim.API/appsettings.Local.example.json) `EvArkadasim.API/appsettings.Local.json` olarak kopyalayın ve bağlantı, JWT, SMTP ve OCR ayarlarını ortamınıza göre doldurun.

```bash
dotnet restore EvArkadasim.sln
dotnet build EvArkadasim.sln
dotnet run --project EvArkadasim.API
```

Geliştirme profilinde Swagger arayüzü `http://localhost:5118/swagger` adresinde açılır. Docker kurulumu için API reposunun kökünde şu komutları çalıştırın. Compose, OCR kaynağını komşu `EvArkadasimOcr` dizininde arar.

```bash
git clone https://github.com/taopato/RoomoraOCR.git ../EvArkadasimOcr
docker compose -f compose.local.yml up --build
```

## Kontroller ve dağıtım

```bash
dotnet run --project Tests/ShareAllocationSmoke
dotnet run --project Tests/ReceiptPartsSmoke
dotnet run --project Tests/ExpenseValidationSmoke
dotnet run --project Tests/MealPlannerSmoke
dotnet run --project Tests/SecuritySmoke
```

Çalışan API üzerinde temel uçtan uca kontrol için [smoke-test.ps1](scripts/smoke-test.ps1) betiği test hesabı, kullanıcı kimliği ve ev kimliği alır. [Dağıtım kılavuzu](docs/DEPLOYMENT.md) veritabanı geçişlerini, blue-green dağıtımı, geri almayı ve yedeklemeyi açıklar.

[Roomora Mobile](https://github.com/taopato/RoomoraMobile) · [Roomora OCR](https://github.com/taopato/RoomoraOCR)
