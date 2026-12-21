# TaskFlow API — مدیریت پروژه‌ها و حساب‌های کاربری

[فاز ۳: راه‌اندازی Identity، قرارداد API و وضعیت آزمون‌ها](docs/phase03-deliverables.fa.md)

## فاز ۱ و ۲: مدیریت پروژه‌ها با CQRS و MediatR

این نسخه ایجاد، دریافت، فهرست، ویرایش و حذف پروژه را پیاده‌سازی می‌کند و هر عملیات را به یک
Command/Query مستقل با Handler و Pipeline در لایهٔ Application تبدیل کرده است. احراز هویت و مدیریت
وظایف در این فاز نیستند؛ API را فقط در محیط توسعه اجرا کنید.

## معماری فاز ۲ — CQRS با MediatR

مسیر درخواست:

```text
HTTP Request
    ↓
ProjectsController            (فقط ISender.Send و تبدیل ETag/If-Match و Result به HTTP)
    ↓
ISender (MediatR)
    ↓
Pipeline Behaviors            (ValidationBehavior: اجرای Validatorها و کوتاه‌کردن مسیر روی اولین خطا؛
                               UnitOfWorkBehavior: ذخیره‌سازی درخواست‌های نوشتن و نگاشت خطای هم‌زمانی.
                               ترتیب این دو برای نتیجه بی‌اثر است: نتیجهٔ ناموفق هرگز ذخیره نمی‌شود.)
    ↓
Command / Query Handler       (منطق Use Case، بدون وابستگی به HTTP)
    ↓
IProjectRepository / IProjectReader / IUnitOfWork   (قراردادهای Application)
    ↓
EF Core / SQL Server          (پیاده‌سازی در Infrastructure)
```

ساختار لایهٔ Application:

```text
src/TaskFlow.Application/
  Abstractions/    ICommand, ICommand<TResponse>, IQuery<TResponse>, ICommandHandler, IQueryHandler,
                   IProjectReader, IProjectRepository, IUnitOfWork, IAccountService
  Behaviors/       ValidationBehavior<TRequest,TResponse>, UnitOfWorkBehavior<TRequest,TResponse>
  Common/          Result, Result<T>, Error, ErrorType
  Contracts/       ProjectDto, PagedResult<T>
  Projects/
    Commands/      CreateProject/, UpdateProject/, DeleteProject/  (…Command.cs، …CommandHandler.cs، …CommandValidator.cs)
    Queries/       GetProjectById/, GetProjects/                   (…Query.cs، …QueryHandler.cs، …QueryValidator.cs)
  Auth/            AuthCommand.cs، AuthHandler.cs، AuthValidators.cs، Register/Login/ConfirmEmail/
                   ResendConfirmation/ForgotPassword/ResetPassword
  DependencyInjection.cs  (AddMediatR + Assembly Scanning + دو Behavior + AddValidatorsFromAssembly)
```

- هر Request فقط یک مارکر است (`ICommand`، `ICommand<TResponse>` یا `IQuery<TResponse>`) و Handler آن
  `ICommandHandler`/`IQueryHandler` است؛ هیچ Commandی مجبور نیست خطای هم‌زمانی یا متد ساخت پاسخ را اعلام
  کند. Behaviorها نتیجهٔ ناموفق نوع‌دار را با کمکی‌های ایستای `Result.WithErrors` / `Result<T>.WithErrors`
  و `Result.Failed<TResponse>` می‌سازند، و درخواست نوشتن را از روی اینترفیس
  `ICommand`/`ICommand<TResponse>` تشخیص می‌دهند (نام کلاس نقشی ندارد).
- `UnitOfWorkBehavior` پس از موفقیت Handler یک‌بار `SaveChangesAsync` را اجرا می‌کند و
  `ValidationBehavior` پیش از Handler خطاهای Validator را برمی‌گرداند. هیچ Handler ای `SaveChanges` را
  مستقیم صدا نمی‌زند و هیچ Query ای ذخیره نمی‌شود.
- Controller فقط `ISender` (نه `IMediator`) را می‌شناسد؛ MediatR با Assembly Scanning
  (`RegisterServicesFromAssembly`) ثبت می‌شود و Handlerها بدون Service Locator در DI پیدا می‌شوند.
- نسخهٔ MediatR: **`12.5.0`** با مجوز Apache-2.0. نسخه‌های ۱۳ به بعد مجوز RPL-1.5/تجاری دارند و در این
  پروژه استفاده نشدند؛ بنابراین نیازی به License Key نیست.
- Validation در لایه‌های مسئول مانده است: فرمت ورودی و If-Match در API، قواعد Use Case (Paging و الزام
  If-Match) در Validatorهای Application، Invariantهای دامنه در Domain، قید نهایی در دیتابیس.
  اعتبارسنجی با **FluentValidation** انجام می‌شود: Validatorها از `AbstractValidator<T>` ارث می‌برند و
  `ValidationBehavior` همهٔ `IValidator<TRequest>`ها را موازی اجرا و اولین خطا را با `Result` برمی‌گرداند.
  کدهای خطای پایدار تعریف‌شده با `WithErrorCode` حفظ می‌شوند و خطاهای نوع‌دار مانند پیش‌شرط `428` از طریق
  `WithError`/`WithState` بدون تبدیل به `400` عبور می‌کنند. Commandهای Auth نیز از همین Pipeline عبور می‌کنند.
- جزییات و نمودارها: [تحویلی‌های فاز ۰۲](docs/phase02-deliverables.fa.md) و
  [تصمیم ۰۰۰۳](docs/adr/0003-cqrs-mediatr.md).

## فاز ۳ — Identity و FluentValidation

فاز ۳ حساب کاربری (ثبت‌نام، ورود، تأیید ایمیل، بازنشانی رمز، قفل حساب، Rate Limit) و بازنویسی
اعتبارسنجی روی FluentValidation را اضافه می‌کند. صدور JWT، Refresh Token و مجوزدهی مبتنی بر نقش
مطابق نقشهٔ راه در فازهای بعدی (فاز ۴ به بعد) پیاده‌سازی می‌شوند. معماری اعتبارسنجی، ثبت DI،
راهبرد آزمون‌ها و شواهد اجرا در [تحویلی‌های فاز ۳](docs/phase03-deliverables.fa.md) آمده است.

## پیش‌نیازها

- SDK نسخهٔ `10.0.405` یا patch جدیدتر در همان باند `10.0.4xx` مطابق `global.json`؛ هدف `net10.0` و C# 14.
- SQL Server 2022 محلی یا LocalDB روی ویندوز. EF Core و ابزار محلی `dotnet-ef` نسخهٔ `10.0.16` هستند.
- MediatR نسخهٔ `12.5.0` (Apache-2.0) برای CQRS؛ نسخه‌های ۱۳+ که RPL-1.5/مجوز تجاری دارند استفاده نشده‌اند.
- FluentValidation و `FluentValidation.DependencyInjectionExtensions` نسخهٔ `12.2.0` برای اعتبارسنجی درخواست‌ها؛ بسته‌های Microsoft نسخهٔ `10.0.16` هستند و `dotnet package list --vulnerable --include-transitive` آسیب‌پذیری گزارش نمی‌کند.
- Moq نسخهٔ `4.21.0` (BSD-3-Clause) فقط برای تست‌های لایهٔ Application؛ هیچ وابستگی زمان اجرا اضافه نمی‌کند.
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

- [تحویلی‌های فاز ۰۲ — CQRS و MediatR، نمودارها و مسیر درخواست](docs/phase02-deliverables.fa.md)
- [تصمیم ۰۰۰۳ — انتقال Use Caseها به CQRS با MediatR](docs/adr/0003-cqrs-mediatr.md) و [تصمیم ۰۰۰۱](docs/adr/0001-phase01-project-crud.md) و [قرارداد خواندن پروژه](docs/adr/0002-project-read-contract.fa.md)
- [نمودار وابستگی، ERD، مسیر درخواست و نتایج آزمون این بسته](docs/phase01-deliverables.fa.md)
- [طرح معماری و نقشهٔ فازهای بعد](docs/Architecture.fa.md)
- [نتیجه فاز اول](docs/images/swagger-phase01.png)
