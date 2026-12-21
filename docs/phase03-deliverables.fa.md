# فاز ۳ — حساب کاربری، Identity و اعتبارسنجی FluentValidation

شاخه `feature/p03-identity` از `develop` در `a6aa760` ایجاد شده است. این سند وضعیت **شاخهٔ کاری** را
نشان می‌دهد و انتشار رسمی نیست. مرجع معماری کلی `docs/Architecture.fa.md` و مرجع تکلیف
`TaskFlow Internship Project Brief.pdf` است.

## ۱. وضعیت کلی

این فاز سه محور دارد: (۱) لایهٔ Identity برای حساب کاربری، (۲) بازنویسی اعتبارسنجی روی
FluentValidation، و (۳) قرارداد HTTP حساب کاربری. بخشی از کار هنوز ناتمام است؛ در ادامه هر قابلیت
به‌صراحت در یکی از چهار دستهٔ **پیاده‌سازی‌شده**، **آزمون‌شده**، **ناقص** و **پیاده‌سازی‌نشده** آمده است.

### پیاده‌سازی‌شده
- موجودیت حساب `ApplicationUser` و پروفایل `UserProfile` با Invariantهای دامنه.
- سرویس `AccountService` (پیاده‌سازی `IAccountService`) و `AccountMail` (پیاده‌سازی `IAccountMail`).
- ثبت‌نام اتمی: تراکنش پایگاه‌داده، ساخت هم‌زمان `ApplicationUser` و `UserProfile`، و مدیریت
  ایمیل تکراری بدون افشای وجود حساب.
- شش Endpoint زیر `POST /api/auth/`: `register`، `login`، `confirm-email`، `resend-confirmation`،
  `forgot-password`، `reset-password`.
- سیاست رمز عبور Identity: طول ۱۲ تا 256، حروف کوچک و بزرگ لاتین، رقم و نشانه.
- قفل حساب پس از ۵ تلاش ناموفق به مدت ۱۵ دقیقه (`Lockout.MaxFailedAccessAttempts` و
  `DefaultLockoutTimeSpan`).
- الزام تأیید ایمیل (`SignIn.RequireConfirmedEmail`) و توکن تأیید تا ۲۴ ساعت؛ توکن بازنشانی رمز تا یک ساعت.
- Rate Limit مشترک ۳۰ درخواست در دقیقه برای هر IP در هر نمونه با پاسخ `429`.
- شش نقش Identity در Migration `20261221053758_AddIdentity` seed می‌شوند (اما تخصیص نمی‌یابند؛ پایین‌تر).
- بازنویسی اعتبارسنجی روی FluentValidation `AbstractValidator<T>` و `ValidationBehavior` جدید.

### آزمون‌شده
- ۲۴ تست `TaskFlow.Domain.Tests` (بدون SQL).
- ۶۹ تست `TaskFlow.Application.Tests` (بدون SQL): شامل `ValidationBehaviorTests`، تست Validatorها،
  `AuthValidatorTests`، `AuthHandlerTests`، `ResultTests`.
- ۱۱ تست غیر-SQL در `TaskFlow.API.Tests`: `TestDatabaseGuardTests` (۱۰) و `OpenApiDocumentTests` (۱).
- گردش کامل حساب کاربری در `AuthApiTests` روی SQL Server (نیازمند دیتابیس `TaskFlow_Tests`): ثبت‌نام،
  ورود ناموفق/موفق، تأیید ایمیل، بازنشانی رمز، رد توکن تکراری و قفل حساب.

### ناقص
- `ValidationBehavior` فیلد `failure.ErrorCode` را دور می‌ریزد و کد خطا را با الگوی
  `"{RequestName}.{PropertyName}"` می‌سازد؛ بنابراین کدهای پایدار مستندشدهٔ `paging.offset.invalid`،
  `paging.page_size.invalid` و `project.if_match.required` جای خود را به کدهایی مانند
  `GetProjectsQuery.Offset` می‌دهند.
- Validatorهای `UpdateProject` و `DeleteProject` هنگام نبود هدر `If-Match` خطای `ErrorType.Validation`
  (پاسخ `400`) تولید می‌کنند، نه `428 PreconditionRequired` مستندشده در قرارداد فاز ۰۲.
- Commandهای Auth از `ValidationBehavior` عبور نمی‌کنند؛ `AuthHandler` خودش با `AuthValidator` تزریق‌شده
  شکل درخواست را بررسی می‌کند.

### پیاده‌سازی‌نشده
- صدور JWT / Access Token: `login` فقط صحت اعتبارنامهٔ حساب فعال و تأییدشده را بررسی می‌کند و پاسخ
  `204` می‌دهد؛ هیچ توکن یا نشستی ساخته نمی‌شود.
- Refresh Token.
- Logout و ابطال توکن.
- مجوزدهی مبتنی بر نقش یا Permission روی Endpointها؛ نقش‌ها فقط seed شده‌اند و تخصیص یا بررسی نمی‌شوند.
- Endpointهای محافظت‌شده (`[Authorize]`) و منابع دارای مالکیت.

## ۲. معماری اعتبارسنجی — FluentValidation

معماری قدیمی (`TaskFlow.Application.Abstractions.IValidator` سفارشی) حذف شد. اکنون اعتبارسنجی روی
FluentValidation انجام می‌شود:

```text
src/TaskFlow.Application/
  Abstractions/    ICommand, ICommand<TResponse>, IQuery<TResponse>, ICommandHandler, IQueryHandler,
                   IProjectReader, IProjectRepository, IUnitOfWork, IAccountService
  Behaviors/       ValidationBehavior<TRequest,TResponse>, UnitOfWorkBehavior<TRequest,TResponse>
  Common/          Result, Result<T>, Error, ErrorType
  Auth/            AuthCommand.cs, AuthHandler.cs, AuthValidator.cs, Register/Login/ConfirmEmail/
                   ResendConfirmation/ForgotPassword/ResetPassword
  Projects/
    Commands/      CreateProject/, UpdateProject/, DeleteProject/  (…Command.cs، …CommandHandler.cs، …CommandValidator.cs)
    Queries/       GetProjectById/, GetProjects/                   (…Query.cs، …QueryHandler.cs، …QueryValidator.cs)
  ApplicationAssemblyReference.cs
  DependencyInjection.cs  (AddMediatR + دو Behavior + AddValidatorsFromAssembly)
```

- **Validatorها** از `AbstractValidator<T>` ارث می‌برند: `DeleteProjectCommandValidator`،
  `UpdateProjectCommandValidator`، `GetProjectsQueryValidator` و `AuthValidator`.
- **`ValidationBehavior<TRequest,TResponse>`** اکنون `IEnumerable<FluentValidation.IValidator<TRequest>>`
  را تزریق می‌کند. برای هر درخواست، همهٔ Validatorها را به‌صورت موازی با `Task.WhenAll` و
  `ValidateAsync` اجرا می‌کند. هر خطا به `Error.Validation(code: "{RequestName}.{PropertyName}",
  message: failure.ErrorMessage)` نگاشت می‌شود، کدها با `DistinctBy` یکتا می‌شوند و در صورت وجود خطا،
  Pipeline با اولین خطا از طریق کمکی‌های ایستای جدید `Result.WithErrors` و `Result<T>.WithErrors`
  کوتاه می‌شود. درخواستی که هیچ Validatorی ندارد بدون اعتبارسنجی مستقیم به Handler می‌رود.
- **ثبت در DI** (`TaskFlow.Application.DependencyInjection.AddApplication`):
  `services.AddScoped<Auth.AuthValidator>()` و
  `services.AddValidatorsFromAssembly(ApplicationAssemblyReference.Assembly, includeInternalTypes: true)`
  (از `FluentValidation.DependencyInjectionExtensions`). MediatR همچنان دو Behavior باز را به همین
  ترتیب ثبت می‌کند: `UnitOfWorkBehavior` سپس `ValidationBehavior`.
- **Auth**: `AuthHandler` شکل درخواست را خودش با `AuthValidator` تزریق‌شده بررسی می‌کند (خطای
  `auth.invalid_request`). Commandهای Auth از `ValidationBehavior` عبور نمی‌کنند.

## ۳. اجرا

SDK را مطابق `global.json` نصب کنید. طبق README اتصال‌های مستقل پروژه و تست را در User Secrets
تنظیم کنید. از پایگاه داده پشتیبان بگیرید. Migration جدید `20261221053758_AddIdentity` فقط جدول‌های
Identity و UserProfiles، ایندکس‌ها و شش نقش را اضافه می‌کند و Projects را تغییر نمی‌دهد. ثبت‌نام عمومی
نقشی تخصیص نمی‌دهد.

```sh
dotnet tool restore
dotnet restore TaskFlow.sln
dotnet build TaskFlow.sln --no-restore
dotnet ef database update --project src/TaskFlow.Infrastructure --startup-project src/TaskFlow.API
dotnet test TaskFlow.sln --no-build
```

> توجه: در وضعیت فعلی شاخهٔ کاری، `dotnet restore` به دلیل ناسازگاری نسخهٔ بسته‌ها شکست می‌خورد
> (بخش «محدودیت‌ها» را ببینید). پیش از build، آن ناسازگاری باید در `Directory.Packages.props` برطرف شود.

برای ایمیل، `Smtp:Host`، `Smtp:Port` (پیش‌فرض ۵۸۷)، `Smtp:Username`، `Smtp:Password` و `Smtp:From` را در
User Secrets یا متغیرهای محیطی با جداکنندهٔ `__` تنظیم کنید. سرور باید STARTTLS داشته باشد. کلیدهای
Data Protection باید پایدار، محافظت‌شده و بین نمونه‌های سرویس مشترک باشند. توکن در متن ایمیل می‌آید؛ آن
را در بدنهٔ JSON بفرستید، نه در URL یا لاگ. ارسال پس از ثبت حساب انجام می‌شود. خطای SMTP ثبت می‌شود
اما پاسخ عمومی تغییر نمی‌کند؛ برای ارسال دوباره درخواست جدید لازم است.

## ۴. قرارداد HTTP

همهٔ درخواست‌ها `POST /api/auth/` با بدنهٔ JSON و فیلد `email` هستند:

- `register`: همراه `displayName`، `password` و `department` اختیاری؛ `202` برای درخواست معتبر، حتی اگر
  حساب موجود باشد.
- `resend-confirmation` و `forgot-password`: فقط ایمیل؛ پاسخ عمومی `202`.
- `confirm-email`: همراه `token` معتبر تا ۲۴ ساعت؛ موفقیت `204`.
- `reset-password`: همراه `token` معتبر تا یک ساعت و `newPassword`؛ موفقیت `204`.
- `login`: همراه `password`؛ موفقیت `204` و شکست اعتبارنامه `401`. ورود فقط صحت اعتبارنامهٔ حساب فعال و
  تأییدشده را بررسی می‌کند و JWT یا نشست نمی‌سازد.

رمز جدید باید ۱۲ تا 256 کاراکتر و شامل حروف کوچک و بزرگ لاتین، رقم و نشانه باشد. پس از ۵ تلاش ناموفق،
حساب ۱۵ دقیقه قفل می‌شود. خطای ورودی `400` و عبور از سقف مشترک ۳۰ درخواست در دقیقه برای هر IP در هر
نمونه `429` است. پشت پروکسی، IP واقعی را فقط از پروکسی مورد اعتماد دریافت کنید. ارسال هم‌زمان SMTP
ممکن است زمان پاسخ را متفاوت کند؛ پاسخ یکسان به معنی زمان پاسخ یکسان نیست.

خطاها با `application/problem+json`، کد پایدار `code` و شناسهٔ `traceId` گزارش می‌شوند. توجه: خطاهای
اعتبارسنجی FluentValidation با کد `"{RequestName}.{PropertyName}"` و وضعیت `400` برمی‌گردند (بخش
«محدودیت‌ها»).

## ۵. احراز هویت و مجوزدهی — وضعیت واقعی

| موضوع | وضعیت | شاهد |
|---|---|---|
| ثبت‌نام و پروفایل | پیاده‌سازی‌شده | `AccountService.RegisterAsync`، `UserProfile` |
| ورود با اعتبارنامهٔ معتبر/نامعتبر | پیاده‌سازی‌شده (بدون توکن) | `AccountService.LoginAsync` |
| هش و بررسی رمز | پیاده‌سازی‌شده (Identity) | `PasswordValidators`، `CheckPasswordSignInAsync` |
| تولید Access Token / JWT | پیاده‌سازی‌نشده | — |
| Claimهای JWT | پیاده‌سازی‌نشده | — |
| انقضای توکن | پیاده‌سازی‌نشده | — |
| Refresh Token | پیاده‌سازی‌نشده | — |
| Logout / ابطال توکن | پیاده‌سازی‌نشده | — |
| قفل حساب پس از تلاش ناموفق | پیاده‌سازی‌شده | `Lockout.MaxFailedAccessAttempts = 5` |
| مجوزدهی مبتنی بر نقش/Permission | پیاده‌سازی‌نشده | نقش‌ها فقط seed شده‌اند |
| پاسخ‌های `401`/`403`/`404` | `401` برای اعتبارنامهٔ نامعتبر؛ `403`/`404` در Auth وجود ندارد | `AuthController.Execute` |
| مالکیت منبع و محدودیت دسترسی | پیاده‌سازی‌نشده | — |

## ۶. راهبرد آزمون‌ها

| پروژه | تعداد | نیاز به SQL | پوشش |
|---|---|---|---|
| `tests/TaskFlow.Domain.Tests` | ۲۴ | ندارد | `Project`، `ProjectName`، `UserProfile` |
| `tests/TaskFlow.Application.Tests` | ۶۹ | ندارد | Handlerها، `ValidationBehavior`، Validatorها، `AuthValidator`، `AuthHandler`، `Result`، `UnitOfWorkBehavior` |
| `tests/TaskFlow.API.Tests` (غیر-SQL) | ۱۱ | ندارد | `TestDatabaseGuardTests` (۱۰)، `OpenApiDocumentTests` (۱) |
| `tests/TaskFlow.API.Tests` (SQL) | ۱۸ | دارد (`TaskFlow_Tests`) | `ProjectsApiTests` (۱۴)، `AuthApiTests` (۱)، `MediatRRegistrationTests` (۳) |

`MediatRRegistrationTests` تأیید می‌کند که `ISender`، همهٔ Handlerها، دو Behavior و Validatorهای
FluentValidation در Composition Root ثبت شده‌اند.

## ۷. شواهد اعتبارسنجی

در یک کپی ایزوله (با هم‌ترازکردن نسخهٔ بسته و غیرفعال‌کردن NuGetAudit) این نتایج به‌دست آمد:

- `TaskFlow.Domain.Tests`: ۲۴ از ۲۴ پاس.
- `TaskFlow.Application.Tests`: ۶۹ از ۶۹ پاس.
- `TaskFlow.API.Tests` غیر-SQL: ۱۱ از ۱۱ پاس (`OpenApiDocumentTests` نیازمند غیرفعال‌کردن ارائه‌دهندهٔ
  Windows EventLog به دلیل محدودیت Sandbox بود).

آزمون‌های یکپارچهٔ SQL Server در این محیط **اجرا نشدند** (SQL Server/LocalDB در دسترس نبود). این نتایج
جایگزین اجرای Migration و تست‌های SQL Server یا بررسی تحویل واقعی ایمیل با SMTP نیست.

## ۸. محدودیت‌ها و نقص‌های شناخته‌شدهٔ تولید

این موارد در کد تولیدی وجود دارند و در این بازآرایی **اصلاح نشدند**؛ برای رفع آن‌ها تصمیم جداگانه لازم است:

1. **شکست NuGet (NU1109):** `Directory.Packages.props` نسخهٔ `FluentValidation` را `12.1.1` ثابت کرده،
   اما `FluentValidation.DependencyInjectionExtensions` نسخهٔ `12.2.0` به `FluentValidation >= 12.2.0`
   نیاز دارد؛ بنابراین `dotnet restore` در مخزن شکست می‌خورد.
2. **هشدارهای Audit (NU1902/NU1903):** روی `Microsoft.AspNetCore.Identity.EntityFrameworkCore` و
   `Microsoft.Extensions.Identity.Core` نسخهٔ `10.0.14`، که زیر `TreatWarningsAsErrors` به خطا تبدیل می‌شوند.
3. **از دست رفتن کد خطا:** `ValidationBehavior` فیلد `failure.ErrorCode` را دور می‌ریزد؛ کدهای پایدار
   مستندشده (`paging.offset.invalid`، `paging.page_size.invalid`، `project.if_match.required`) با
   `"{RequestName}.{PropertyName}"` جایگزین می‌شوند.
4. **وضعیت `If-Match`:** نبود هدر در Update/Delete اکنون `400` می‌دهد، نه `428 PreconditionRequired`.
5. **آزمون‌های SQL Server:** در این محیط اجرا نشدند.
6. **تحویل واقعی ایمیل:** با SMTP واقعی تأیید نشده است.
