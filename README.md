# TaskFlow API — فاز ۱: مدیریت پروژه‌ها

این نسخه ایجاد، دریافت، فهرست، ویرایش و حذف پروژه را پیاده‌سازی می‌کند. احراز هویت و مدیریت وظایف در این فاز نیستند؛ API را فقط در محیط توسعه اجرا کنید.

## پیش‌نیازها

- SDK نسخهٔ `10.0.405` یا patch جدیدتر در همان باند `10.0.4xx` مطابق `global.json`؛ هدف `net10.0` و C# 14.
- SQL Server 2022 محلی یا LocalDB روی ویندوز. EF Core و ابزار محلی `dotnet-ef` نسخهٔ `10.0.14` هستند.
- دسترسی به NuGet برای بازیابی ابزار و وابستگی‌ها. نسخه‌های بسته‌ها در `Directory.Packages.props` ثبت شده‌اند.

## اجرای محلی از ریشهٔ solution

نمونه برای PowerShell و LocalDB است. اگر SQL Server دیگری دارید، نام سرور و روش احراز هویت را عوض کنید. از حساب محدود توسعه استفاده کنید. مقدار واقعی اتصال را در فایل‌های مخزن قرار ندهید.

```powershell
dotnet --version
dotnet tool restore
dotnet restore TaskFlow.sln
dotnet build TaskFlow.sln -c Release --no-restore

$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet user-secrets set 'ConnectionStrings:TaskFlow' 'Server=(localdb)\MSSQLLocalDB;Database=TaskFlow;Trusted_Connection=True;TrustServerCertificate=True' --project src/TaskFlow.API
dotnet ef database update --project src/TaskFlow.Infrastructure --startup-project src/TaskFlow.API --configuration Release --no-build
dotnet run --project src/TaskFlow.API -c Release --no-build --launch-profile http
```

در Bash برای تعیین محیط از `export ASPNETCORE_ENVIRONMENT=Development` استفاده کنید. به‌جای User Secrets می‌توانید متغیرهای محیطی `ConnectionStrings__TaskFlow` و `ConnectionStrings__TaskFlowTests` را تنظیم کنید. `.env.example` الگو است؛ برنامه `.env` را خودکار نمی‌خواند.

در Development: [Swagger UI](http://localhost:5025/swagger) · [OpenAPI JSON](http://localhost:5025/openapi/v1.json) · [نمونه درخواست‌ها](docs/requests/projects.http)

## دموی CRUD و قرارداد عمومی

1. `POST /api/projects` با `{"name":"Migration","description":"Pilot"}` پاسخ `201`، شناسهٔ پروژه و هدر `Location` می‌دهد. نام پس از trim باید ۱ تا ۱۵۰ نویسه باشد. توضیح اختیاری و حداکثر ۲۰۰۰ نویسه است.
2. آدرس `Location` را با `GET` بخوانید. پاسخ شامل `id`، `name`، `description` و `createdAtUtc` است. مقدار هدر `ETag` را با کوتیشن‌ها کپی کنید. `rowVersion` در JSON عمومی نیست.
3. `GET /api/projects?offset=0&pageSize=20` فیلدهای `items`، `offset`، `pageSize` و `totalCount` را برمی‌گرداند. `offset` تعداد رکوردهای ردشده است، نه شمارهٔ صفحه. پیش‌فرض آن صفر و `pageSize` پیش‌فرض ۲۰ با بازهٔ ۱ تا ۱۰۰ است. ترتیب: `CreatedAtUtc DESC, Id ASC`. برای ۲۰ مورد بعدی `offset=20` بفرستید. کلاینت قدیمی باید `page` را با `offset=(page-1)*pageSize` جایگزین کند.
4. `PUT /api/projects/{id}` با `{"name":"Migration v2","description":null}` و هدر `If-Match` برابر ETag مرحلهٔ دوم، `204` می‌دهد. با نسخهٔ قبلی دوباره ویرایش کنید تا `412` بگیرید. نبود هدر `428` و مقدار غیرقابل‌خواندن `400` می‌دهد.
5. پروژه را دوباره `GET` کنید و ETag تازه را در `If-Match` درخواست `DELETE /api/projects/{id}` بفرستید. نتیجه `204` و دریافت بعدی `404` است.

خطاها با `application/problem+json`، کد پایدار `code` و شناسهٔ `traceId` گزارش می‌شوند. نمونه: `offset=-1` با `400` و `paging.offset.invalid` رد می‌شود.

## آزمون‌ها

بعد از build، در ترمینال دیگری از ریشه اجرا کنید. دو مجموعهٔ اول به SQL Server نیاز ندارند:

```powershell
dotnet test tests/TaskFlow.Domain.Tests -c Release --no-build
dotnet test tests/TaskFlow.Application.Tests -c Release --no-build
dotnet test tests/TaskFlow.API.Tests -c Release --no-build --filter 'FullyQualifiedName~TestDatabaseGuardTests|FullyQualifiedName~OpenApiDocumentTests'
```

**هشدار: تست‌های یکپارچه جدول Projects دیتابیس تست را پاک می‌کنند.** فقط روی نمونهٔ محلی و دورریختنی کار کنید. پیش از اجرای کل مجموعه، در SQL Server یا LocalDB همان نمونه با دستور `CREATE DATABASE TaskFlow_Tests;` یک دیتابیس خالی بسازید. هر دو کلید اتصال باید تنظیم شده باشند. حساب تست را به دیتابیس تست محدود کنید. محافظ، نام دقیق `TaskFlow_Tests` را پیش از migration و پاک‌سازی بررسی می‌کند و اتصال فایل با `AttachDbFilename` مجاز نیست.

```powershell
dotnet user-secrets set 'ConnectionStrings:TaskFlowTests' 'Server=(localdb)\MSSQLLocalDB;Database=TaskFlow_Tests;Trusted_Connection=True;TrustServerCertificate=True' --project src/TaskFlow.API
dotnet test TaskFlow.sln -c Release --no-build
dotnet format TaskFlow.sln --verify-no-changes --no-restore
dotnet package list --project TaskFlow.sln --vulnerable --include-transitive
```

## معماری و شواهد

- [نمودار وابستگی، ERD، مسیر درخواست و نتایج آزمون این بسته](docs/phase01-deliverables.fa.md)
- [تصمیم‌های فاز اول](docs/adr/0001-phase01-project-crud.md) و [قرارداد خواندن پروژه](docs/adr/0002-project-read-contract.fa.md)
- [طرح معماری و نقشهٔ فازهای بعد](docs/Architecture.fa.md)
- [نتیجه فاز اول](docs/images/swagger-phase01.png)
