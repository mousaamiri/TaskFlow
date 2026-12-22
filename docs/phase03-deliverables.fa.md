# فاز ۳ — حساب کاربری، Identity و اعتبارسنجی FluentValidation

> **یادداشت:** این سند وضعیت فاز ۳ را ثبت می‌کند؛ تغییرات فاز ۴ (صدور و اعتبارسنجی Bearer/JWT) در [تحویلی‌های فاز ۴](phase04-deliverables.fa.md) آمده است.

شاخه `feature/p03-identity` از `develop` در `a6aa760` ایجاد شده است. این سند وضعیت **شاخهٔ کاری** را
نشان می‌دهد و انتشار رسمی نیست. مرجع معماری کلی `docs/Architecture.fa.md` و مرجع تکلیف
`TaskFlow Internship Project Brief.pdf` است.

## ۱. وضعیت کلی

این فاز سه محور دارد: (۱) لایهٔ Identity برای حساب کاربری، (۲) بازنویسی اعتبارسنجی روی
FluentValidation، و (۳) قرارداد HTTP حساب کاربری. همهٔ اقلام دامنهٔ فاز ۳ پیاده‌سازی و آزمون شده‌اند؛
قابلیت‌های امنیتی فازهای بعد (JWT، Refresh Token، مجوزدهی) مطابق نقشهٔ راه هنوز پیاده‌سازی نشده‌اند و
در پایان همین بخش فهرست شده‌اند.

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
- ۷۵ تست `TaskFlow.Application.Tests` (بدون SQL): شامل `ValidationBehaviorTests`، تست Validatorها،
  `AuthValidatorTests`، `AuthHandlerTests`، `ResultTests` و `UnitOfWorkBehaviorTests`.
- ۱۱ تست غیر-SQL در `TaskFlow.API.Tests`: `TestDatabaseGuardTests` (۱۰) و `OpenApiDocumentTests` (۱).
- ۱۸ تست SQL در `TaskFlow.API.Tests` روی دیتابیس تازهٔ `TaskFlow_Tests` با Migration واقعی:
  `ProjectsApiTests` (۱۴)، `AuthApiTests` (۱) و `MediatRRegistrationTests` (۳). گردش کامل حساب کاربری
  شامل ثبت‌نام، ورود ناموفق/موفق، تأیید ایمیل، بازنشانی رمز، رد توکن تکراری و قفل حساب آزمون می‌شود.

### اصلاحات تکمیلی فاز ۳ (رفع نقص‌های قبلی)
- `ValidationBehavior` کد خطای اعلام‌شده با `WithErrorCode` را حفظ می‌کند
  (`paging.offset.invalid`، `paging.page_size.invalid`، `project.if_match.required`) و فقط برای کدهای
  پیش‌فرض FluentValidation به الگوی `"{RequestName}.{PropertyName}"` برمی‌گردد.
- نبود هدر `If-Match` در Update/Delete دوباره `428 PreconditionRequired` با کد
  `project.if_match.required` می‌دهد؛ Validator خطای نوع‌دار را با `WithError`/`WithState` منتقل می‌کند.
- Commandهای Auth از `ValidationBehavior` عبور می‌کنند؛ برای هر Command یک Validator مستقل
  (`RegisterValidator`، `LoginValidator`، ...) ثبت شده و `AuthHandler` فقط به `IAccountService` واگذار می‌کند.
- نسخه‌های بسته هم‌تراز شدند: `FluentValidation` و `FluentValidation.DependencyInjectionExtensions` هر دو
  `12.2.0` و بسته‌های Microsoft `10.0.16`؛ `dotnet restore` و Audit بدون هشدار و بدون آسیب‌پذیری‌اند.
- تست‌های SQL در یک Collection غیرموازی با یک Fixture مشترک اجرا می‌شوند تا Migration هم‌زمان روی یک
  دیتابیس رخ ندهد.

### خارج از دامنهٔ فاز ۳ (فازهای بعد)
- صدور JWT / Access Token: `login` فقط صحت اعتبارنامهٔ حساب فعال و تأییدشده را بررسی می‌کند و پاسخ
  `204` می‌دهد؛ هیچ توکن یا نشستی ساخته نمی‌شود (فاز ۴).
- Refresh Token (فاز ۴).
- Logout و ابطال توکن (فاز ۴).
- مجوزدهی مبتنی بر نقش یا Permission روی Endpointها؛ نقش‌ها فقط seed شده‌اند و تخصیص یا بررسی نمی‌شوند (فاز ۶).
- Endpointهای محافظت‌شده (`[Authorize]`) و منابع دارای مالکیت (فازهای ۶ و ۸).

## ۲. معماری اعتبارسنجی — FluentValidation

معماری قدیمی (`TaskFlow.Application.Abstractions.IValidator` سفارشی) حذف شد. اکنون اعتبارسنجی روی
FluentValidation انجام می‌شود:

```text
src/TaskFlow.Application/
  Abstractions/    ICommand, ICommand<TResponse>, IQuery<TResponse>, ICommandHandler, IQueryHandler,
                   IProjectReader, IProjectRepository, IUnitOfWork, IAccountService
  Behaviors/       ValidationBehavior<TRequest,TResponse>, UnitOfWorkBehavior<TRequest,TResponse>
  Common/          Result, Result<T>, Error, ErrorType
  Auth/            AuthCommand.cs، AuthHandler.cs، AuthValidators.cs، Register/Login/ConfirmEmail/
                   ResendConfirmation/ForgotPassword/ResetPassword
  ApplicationAssemblyReference.cs
  DependencyInjection.cs  (AddMediatR + دو Behavior + AddValidatorsFromAssembly)
```

- **Validatorها** از `AbstractValidator<T>` ارث می‌برند: `UpdateProjectCommandValidator`،
  `DeleteProjectCommandValidator`، `GetProjectsQueryValidator` و شش Validator حساب کاربری
  (`RegisterValidator`، `LoginValidator`، `ConfirmEmailValidator`، `ResendConfirmationValidator`،
  `ForgotPasswordValidator`، `ResetPasswordValidator`).
- **`ValidationBehavior<TRequest,TResponse>`** اکنون `IEnumerable<FluentValidation.IValidator<TRequest>>`
  را تزریق می‌کند. برای هر درخواست، همهٔ Validatorها را به‌صورت موازی با `Task.WhenAll` و
  `ValidateAsync` اجرا می‌کند. اولین خطا با `Result.Failed<TResponse>` به نتیجهٔ ناموفق تبدیل می‌شود:
  - اگر Validator خطای نوع‌دار را با `WithState` (کمکی `WithError`) همراه کرده باشد، همان `Error` با نوع
    خودش (مثلاً `PreconditionRequired` برای `428`) برگردانده می‌شود.
  - وگرنه `Error.Validation` با کد اعلام‌شده در `WithErrorCode` ساخته می‌شود؛ فقط کدهای پیش‌فرض
    FluentValidation (نام PropertyValidator مانند `NotEmptyValidator`) به `"{RequestName}.{PropertyName}"`
    تبدیل می‌شوند.
  درخواستی که هیچ Validatorی ندارد بدون اعتبارسنجی مستقیم به Handler می‌رود.
- **ثبت در DI** (`TaskFlow.Application.DependencyInjection.AddApplication`):
  `services.AddValidatorsFromAssembly(ApplicationAssemblyReference.Assembly, includeInternalTypes: true)`
  (از `FluentValidation.DependencyInjectionExtensions`). MediatR همچنان دو Behavior باز را به همین
  ترتیب ثبت می‌کند: `UnitOfWorkBehavior` سپس `ValidationBehavior`.
- **Auth**: همهٔ Commandهای Auth از `ValidationBehavior` عبور می‌کنند و قواعد مشترک در
  `AuthValidationRules` با کد `auth.invalid_request` تعریف شده‌اند. `AuthHandler` فقط Request را به
  `IAccountService` واگذار می‌کند.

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

> نسخه‌های بسته هم‌تراز شده‌اند (`FluentValidation` و `FluentValidation.DependencyInjectionExtensions`
> هر دو `12.2.0` و بسته‌های Microsoft `10.0.16`)، بنابراین `dotnet restore` و `dotnet build` با
> `TreatWarningsAsErrors` بدون هشدار موفق می‌شوند.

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

خطاها با `application/problem+json`، کد پایدار `code` و شناسهٔ `traceId` گزارش می‌شوند. کدهای اعلام‌شده
توسط Validatorها (مانند `paging.offset.invalid`، `paging.page_size.invalid` و
`project.if_match.required`) حفظ می‌شوند؛ کدهای پیش‌فرض FluentValidation به الگوی
`"{RequestName}.{PropertyName}"` تبدیل می‌شوند و خطای نامعتبر Auth همیشه `auth.invalid_request` است.
نبود `If-Match` در Update/Delete پاسخ `428 PreconditionRequired` با کد `project.if_match.required` است.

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
| `tests/TaskFlow.Application.Tests` | ۷۵ | ندارد | Handlerها، `ValidationBehavior`، Validatorها، `AuthValidators`، `AuthHandler`، `Result`، `UnitOfWorkBehavior` |
| `tests/TaskFlow.API.Tests` (غیر-SQL) | ۱۱ | ندارد | `TestDatabaseGuardTests` (۱۰)، `OpenApiDocumentTests` (۱) |
| `tests/TaskFlow.API.Tests` (SQL) | ۱۸ | دارد (`TaskFlow_Tests`) | `ProjectsApiTests` (۱۴)، `AuthApiTests` (۱)، `MediatRRegistrationTests` (۳) |

همهٔ تست‌های SQL در Collection واحد `SqlCollection` با یک `TaskFlowApiFactory` مشترک و
`DisableParallelization = true` اجرا می‌شوند تا Migrationها با هم رقابت نکنند. `MediatRRegistrationTests`
تأیید می‌کند که `ISender`، همهٔ Handlerها، دو Behavior و Validatorهای FluentValidation (شامل شش
Validator حساب کاربری) در Composition Root ثبت شده‌اند.

## ۷. شواهد اعتبارسنجی

اجرا در مخزن اصلی روی SDK `10.0.405`:

- `dotnet restore TaskFlow.sln`: موفق، بدون هشدار Audit.
- `dotnet build TaskFlow.sln -c Release --no-restore`: موفق، ۰ Warning و ۰ Error.
- `dotnet test TaskFlow.sln -c Release --no-build`:
  - `TaskFlow.Domain.Tests`: ۲۴ از ۲۴ پاس.
  - `TaskFlow.Application.Tests`: ۷۵ از ۷۵ پاس.
  - `TaskFlow.API.Tests`: ۲۹ از ۲۹ پاس (۱۱ غیر-SQL و ۱۸ SQL).
- `dotnet format TaskFlow.sln --verify-no-changes --no-restore`: موفق.
- `dotnet package list --project TaskFlow.sln --vulnerable --include-transitive`: بدون آسیب‌پذیری.
- تست‌های SQL روی دیتابیس اختصاصی و تازهٔ `TaskFlow_Tests` در LocalDB با اجرای واقعی هر دو Migration
  (`InitialProjects` و `AddIdentity`) اجرا شدند.

تحویل واقعی ایمیل با SMTP واقعی در این محیط بررسی نشده است؛ تست یکپارچه `IAccountMail` را با نمونهٔ
تستی جایگزین می‌کند.

## ۸. وضعیت نقص‌های قبلی و محدودیت باقی‌مانده

نقص‌های گزارش‌شدهٔ قبلی همگی برطرف و با تست پوشش داده شدند:

1. **NuGet (NU1109):** نسخهٔ `FluentValidation` به `12.2.0` هم‌تراز شد و `restore` موفق است.
2. **Audit (NU1902/NU1903):** بسته‌های Microsoft به `10.0.16` ارتقا یافتند؛ Audit بدون هشدار و بدون
   آسیب‌پذیری است.
3. **کد خطا:** `ValidationBehavior` کد اعلام‌شده را حفظ می‌کند و تست‌های واحد و یکپارچه آن را تأیید می‌کنند.
4. **`If-Match`:** نبود هدر در Update/Delete پاسخ `428` با کد `project.if_match.required` می‌دهد.
5. **آزمون‌های SQL Server:** اجرا شدند و هر ۱۸ تست SQL پاس شدند.
6. **اعتبارسنجی Auth:** Commandهای Auth از `ValidationBehavior` عبور می‌کنند و `AuthHandler` فقط واگذارکننده است.

تنها محدودیت محیطی باقی‌مانده، تأیید تحویل واقعی ایمیل با یک سرور SMTP واقعی است.
