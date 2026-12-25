# TaskFlow توضیح معماری پروژه

> **به‌روزرسانی فاز ۳:** یادداشت‌های اعتبارسنجی این سند مربوط به فاز ۰۲ است؛ از فاز ۳ اعتبارسنجی با FluentValidation (`AbstractValidator<T>`) و `ValidationBehavior` جدید انجام می‌شود. وضعیت فعلی در [تحویلی‌های فاز ۳](phase03-deliverables.fa.md) آمده است.

> **به‌روزرسانی فاز ۴:** صدور و اعتبارسنجی JWT پیاده‌سازی شد: امضای نامتقارن **RS256** با `kid` و الگوریتم مجاز محدود، Issuer=`TaskFlow`، Audience=`TaskFlow.API`، عمر Access Token **۶۰۰ ثانیه (۱۰ دقیقه)**، Clock Skew **۳۰ ثانیه** (سمت اعتبارسنجی) و `iat`/`nbf`/`exp` از `TimeProvider`، `MapInboundClaims=false` و `NameClaimType=sub`/`RoleClaimType=role` (صدور فعلی claim نام/نقش ندارد). پاسخ `login` اکنون `200` با `{ accessToken, tokenType, expiresAtUtc }` است و `GET /api/me` با `[Authorize]` محافظت می‌شود. **AccessVersion به‌صراحت به تعویق افتاد** (بدون enforcement/claim/ستون/Migration)؛ توکن‌ها Stateless و تا پیش از `exp` غیرقابل‌ابطال‌اند. جزئیات در [تحویلی‌های فاز ۴](phase04-deliverables.fa.md) و تصمیم‌های ۰۰۰۴ تا ۰۰۰۷.

> **به‌روزرسانی فاز ۵:** Claimهای کاربر، نقش و سفارشی پیاده‌سازی شد. `CustomClaimTypes`/`ClaimPolicy`/`ClaimAggregator` در Application سیاست allowlist، حذف تکرار و تعارض را تعریف می‌کنند؛ `UserClaimsProvider` در Infrastructure از `UserManager.GetClaimsAsync`، `UserManager.GetRolesAsync` و `RoleManager.GetClaimsAsync` می‌خواند و `UserProfile.DisplayName` را برای `name` به کار می‌برد. `email_verified` از `EmailConfirmed` تولید می‌شود. `TokenSubject` اکنون نقش‌ها و Claimهای تأییدشده را حمل می‌کند و `JwtTokenService` فقط Claimهای `ApprovedClaimTypes` را کپی می‌کند؛ `sub`/`jti`/`iss`/`aud`/`exp`/`nbf`/`iat`/`role`/`access_version` قابل override نیستند. `NameClaimType` به `name` تغییر کرد و `JwtOptionsValidator` آن را با `RoleClaimType=role` بررسی می‌کند. `SubjectClaimValidator` در `OnTokenValidated` نبود/تکرار/نامعتبر/`Guid.Empty` بودن `sub` را با `401` رد می‌کند. `ICurrentUser` در Application و `CurrentUser` در API (Scoped، `IHttpContextAccessor`) قرار دارد و `GET /api/me` با `GetCurrentUserQuery` پاسخ `{ userId, userName, isAuthenticated, roles, claims }` می‌دهد. **فاز ۵ هیچ Migration یا جدول جدیدی ندارد.** جزئیات در [تحویلی‌های فاز ۵](phase05-deliverables.fa.md) و [تصمیم ۰۰۰۸](adr/0008-claims-and-current-user.md).

> **به‌روزرسانی فاز ۸:** Access Version و اعتبارسنجی تازگی پیاده‌سازی شد. `ApplicationUser.AccessVersion` (bigint، `NOT NULL`، مقدار اولیه `1`) و Migration `AddUserAccessVersion` اضافه شد؛ JWT claim `access_version` را حمل می‌کند؛ `AccessStateValidationMiddleware` وضعیت زندهٔ حساب و نسخه را در هر درخواست محافظت‌شده بررسی می‌کند و توکن کهنه/حساب غیرفعال را `401` می‌دهد؛ خطای دیتابیس `500` است؛ هر تغییر دسترسی مؤثر نسخه را در همان تراکنش افزایش می‌دهد. یادداشت‌های «به تعویق افتاد» در به‌روزرسانی‌های فاز ۴/۶/۷ مربوط به زمان خود هستند و اکنون با فاز ۸ جایگزین شده‌اند. جزئیات در [تحویلی‌های فاز ۸](phase08-deliverables.fa.md) و [تصمیم ۰۰۱۲](adr/0012-access-versioning-and-jwt-freshness.md).

****پروژه TaskFlow – فاز اول****

این پروژه با هدف پیاده‌سازی یک سیستم مدیریت وظایف طراحی شده است. ساختار و قابلیت‌های آن متناسب با نیازهای پروژه در نظر گرفته شده‌اند.

## ۱. هدف و مرز سامانه

یک API شرکتی برای پروژه، عضویت و کارهای واگذارشده می‌سازیم. پرسش کلیدی برای هر درخواست این است: «کدام حساب معتبر، با کدام قابلیت، روی کدام رکورد و در چه وضعیتی حق انجام این عملیات را دارد؟» نمایش یا پنهان‌کردن دکمه در کلاینت هیچ نقشی در پاسخ ندارد.

معماری یک **مونولیت ماژولار با Clean Architecture**، یک فرایند API و یک SQL Server است. تراکنش محلی برای تغییر کار و ثبت ردپا کافی است. CQRS جداسازی مدل و مسیر خواندن از نوشتن است، نه الزام دو پایگاه داده، message broker یا Event Sourcing. هزینهٔ handler و pipeline بیشتر را در برابر آزمون‌پذیری و شفافیت هر عملیات می‌پذیریم.

**دامنهٔ قطعی:** تمام انتخاب‌های اختیاری بریف نیز اجرا می‌شوند: CQRS و MediatR، مجوز استثنایی UserPermission، پیاده‌سازی واقعی 2FA، Docker، رویداد دامنه برای رخدادهای معنادار و دموهای هر مرحله. این تصمیم ترتیب آموزش را عوض نمی‌کند.

## ۲. ساختار و وابستگی

```text
TaskFlow/
  TaskFlow.sln
  .editorconfig
  global.json
  Directory.Build.props
  Directory.Packages.props
  README.md
  docs/                       Architecture.fa.md, adr/, images/, requests/
  src/
    TaskFlow.Domain/          Projects/, Tasks/, Common/, Events/
    TaskFlow.Application/     Abstractions/, Behaviors/, Features/, Contracts/
    TaskFlow.Infrastructure/  Persistence/, Identity/, Security/, Mail/
    TaskFlow.API/             Controllers/, Authorization/, Middleware/, Program.cs
  tests/
    TaskFlow.Domain.Tests/
    TaskFlow.Application.Tests/
    TaskFlow.API.Tests/
```

در Solution Explorer، پوشهٔ مجازی `Solution Items` چهار فایل ریشه را نمایش می‌دهد. آن‌ها را به زیرپوشهٔ فیزیکی منتقل نکنید: SDK از مسیر اجرای فرمان و MSBuild و NuGet از مسیر پروژه به بالا جست‌وجو می‌کنند. پوشهٔ هم‌سطح `src` والد پروژه‌ها نیست. تنظیمات از ریشه اجرا و در CI نیز از همان مسیر خوانده شوند.

```mermaid
flowchart LR
 API[TaskFlow.API] --> App[TaskFlow.Application]
 API --> Infra[TaskFlow.Infrastructure]
 Infra --> App
 Infra --> Domain[TaskFlow.Domain]
 App --> Domain
```

فلش یعنی ProjectReference، نه جهت عبور درخواست. Domain هیچ مرجع پروژه‌ای ندارد؛ EF، HTTP، Identity و MediatR وارد آن نمی‌شوند. Application فقط به Domain وابسته است و مالک use case، DTO، interface، اعتبارسنجی و تصمیم تجاری است. Infrastructure پیاده‌ساز قراردادهاست. API فقط Application و Infrastructure را برای ترکیب DI می‌شناسد؛ Controller حق استفاده از DbContext یا UserManager ندارد. در CI فهرست referenceها و استفادهٔ ممنوع از namespaceها کنترل شود.

**وضعیت پیاده‌سازی‌شدهٔ فاز ۰۲:** ساختار واقعی Application به‌جای پوشهٔ نمونهٔ `Features/` از
`Abstractions/`، `Behaviors/`، `Common/`، `Contracts/` و `Projects/Commands|Queries` استفاده می‌کند؛ یک
Command/Query و یک Handler برای هر Use Case، دو Behavior مشترک (`ValidationBehavior` و
`UnitOfWorkBehavior`) و Validatorهای سطح Use Case برای قواعد Paging و الزام If-Match.

- **مسئولیت واحد:** تغییر شکل پاسخ HTTP نباید موجودیت را تغییر دهد. تغییر provider نباید handler را بازنویسی کند.
- **باز برای توسعه:** requirement یا handler تازه جای گسترش زنجیرهٔ شرط نقش‌ها در Controller را می‌گیرد.
- **جانشینی و تفکیک رابط‌ها:** رفتار not-found، لغو و خطای همزمانی برای پیاده‌سازی‌های واقعی و تست یکسان باشد. `IProjectReader` را از `IProjectRepository` نویسنده جدا کنید؛ `IQueryable` یا entity رهگیری‌شده را به API ندهید.
- **وارونگی وابستگی:** Application قراردادهای `ICurrentUser`، `IUnitOfWork`، `IPermissionService` و `IResourceAccess` را تعریف می‌کند. زمان با `TimeProvider` تزریق می‌شود. lifetime مربوط به DbContext و مصرف‌کنندگان آن scoped است. singleton نباید scoped را نگه دارد.

## ۳. محیط ساخت و نسخه‌ها

.NET SDK پایه `10.0.405` با latestPatch در همان feature band، هدف `net10.0`، زبان C# 14، nullable و تحلیل‌گرهای فعال. `.editorconfig` قالب‌بندی؛ `Directory.Build.props` تنظیمات کامپایل؛ `Directory.Packages.props` تنها منبع نسخهٔ PackageReferenceهاست. نسخه‌های اولیه فهرست انتخابی‌اند؛ تعریف PackageVersion به معنی نصب نیست. فقط در فاز مصرف reference اضافه شود. SDK و runtime یک شماره‌گذاری ندارند. نسخه‌های resolve‌شده، SQL Server، ابزار EF و نسخهٔ Docker را در README ثبت کنید. سازگاری، مجوز تجاری MediatR و advisories در restore واقعی بررسی شوند. کلید مجوز نیز secret است.

هنگام ایجاد پروژه‌ها از قالب‌های `classlib`، `webapi --use-controllers` و `xunit` با `--no-restore` استفاده کنید. نسخه‌های داخل csproj تولیدشده را پیش از restore به مدیریت مرکزی منتقل، موارد تکراری و نمونه‌های قالب را حذف و پروژه‌ها را به همین `.sln` اضافه کنید. `Design` و test runner خصوصی باشند. برای CI تکرارپذیر، پس از restore موفق lock fileها را ثبت و در CI از locked mode استفاده کنید. بسته‌های Identity، JWT و MediatR را به‌خاطر وجود در props زودتر وارد نکنید.

## ۴. مدل دادهٔ هدف

```mermaid
erDiagram
    AspNetUsers ||--o| UserProfile : has
    AspNetUsers ||--o{ AspNetUserRoles : receives
    AspNetRoles ||--o{ AspNetUserRoles : assigned
    AspNetUsers ||--o{ AspNetUserClaims : carries
    AspNetRoles ||--o{ AspNetRoleClaims : carries
    AspNetRoles ||--o{ RolePermission : grants
    Permission ||--o{ RolePermission : mapped
    AspNetUsers ||--o{ UserPermission : exception
    Permission ||--o{ UserPermission : permits
    AspNetUsers ||--o{ ProjectMember : joins
    Project ||--o{ ProjectMember : contains
    Project ||--o{ TaskItem : owns
    ProjectMember o|--o{ TaskItem : assigned
    AspNetUsers ||--o{ RefreshToken : opens
    AspNetUsers o|--o{ AuditLog : acts
```

این ERD منطقی است. جدول‌های استاندارد login، token و claim را خود Identity مدیریت می‌کند. فاز ۱ فقط Project دارد. از فاز ۳، `ApplicationUser` و نقش‌ها با کلید Guid در Infrastructure و یک `IdentityDbContext` شامل DbSetهای کسب‌وکار قرار می‌گیرند. تغییر base class نباید Project یا دادهٔ آن را از نو ایجاد کند. در Domain فقط شناسهٔ کاربر نگهداری می‌شود.

| مدل | داده و قید اصلی | تصمیم چرخهٔ عمر |
|---|---|---|
| Project | Id، Name پس از trim بین ۱ و ۱۵۰، Description اختیاری تا ۲۰۰۰، CreatedAtUtc از سرور، RowVersion | زمان ایجاد تغییرناپذیر؛ حذف پروژهٔ دارای وابسته با 409 |
| UserProfile | UserId یکتای FK، DisplayName، Department | وضعیت فعال بودن از حساب خوانده شود؛ پروفایل منبع مجوز نیست |
| ProjectMember | کلید مرکب ProjectId و UserId، نوع مسئولیت محلی، IsActive، JoinedAtUtc | سازنده در همان تراکنش مدیر محلی می‌شود؛ خروج آخرین مدیر بدون جانشین ممنوع |
| TaskItem | Id، ProjectId، Title، Description، Status، AssigneeId اختیاری، CreatedBy، DueAtUtc، RowVersion | FK مرکب پروژه و مسئول به عضویت؛ فعال بودن عضو در use case کنترل شود |
| Permission | Id، Code یکتای پایدار مثل Tasks.Update، Description | کد ناشناخته هرگز مجاز نیست |
| RolePermission | RoleId و PermissionId کلید مرکب | رابطهٔ صریح مرجع مجوز نقش است |
| UserPermission | UserId، PermissionId، GrantedBy، Reason، ExpiresAtUtc، RevokedAtUtc | اعطای موقت مثبت با دلیل و انقضای الزامی؛ یک اعطای لغونشده برای هر زوج؛ قبل از تمدید قبلی بسته شود |
| RefreshToken | Id، UserId، FamilyId، TokenHash یکتا، CreatedAt، ExpiresAt، RevokedAt، ReplacedById، ConcurrencyStamp | یک‌بارمصرف، حفظ زنجیره تا پایان پنجرهٔ تشخیص استفادهٔ مجدد |
| AuditLog | Id، ActorId اختیاری، Action، ResourceType/Id، Outcome، OccurredAtUtc، TraceId | فقط افزودنی، دسترسی محدود، سیاست نگهداری و پاک‌سازی مصوب |

همهٔ زمان‌ها UTC با `DateTimeOffset`، کلیدها سمت سرور، قیود و طول‌ها در Fluent API همسو با Domain. وضعیت کار `Todo → InProgress → Done`؛ بازگشایی توسط مدیر یا سرپرست مجاز با دلیل. تغییر مسئول فقط به عضو فعال همان پروژه؛ قبل از غیرفعال‌کردن عضو، کارهای باز را منتقل یا بدون مسئول کنید. از حذف آبشاری تاریخچه بپرهیزید. ایندکس‌های `(UserId, IsActive, ProjectId)` برای عضویت، `(ProjectId, AssigneeId, Status)` برای کارها، `(FamilyId, RevokedAt)` برای نشست و `(ResourceType, ResourceId, OccurredAtUtc)` برای audit بررسی شوند.

`ProjectName` یک value object است؛ وضعیت نامعتبر نسازید. `TaskAssigned` و `TaskCompleted` رویدادهای سادهٔ Domain هستند. Application واکنش درون‌تراکنشی مانند ثبت سابقه را هماهنگ می‌کند؛ برای اعلان بیرونی، پیام outbox را در همان تراکنش ذخیره و با مصرف‌کنندهٔ idempotent پس از commit ارسال کنید. شکست ارسال ایمیل نباید نتیجهٔ تراکنش موفق را به شکست کاذب تبدیل کند.

## ۵. مسیر درخواست و CQRS

**مثال فاز اول:** درخواست `POST /api/projects` با `{"name":"Migration","description":"Pilot"}` وارد middleware خطا و شناسهٔ رهگیری می‌شود. مدل HTTP فقط name و description را می‌پذیرد. Controller آن را به ورودی use case می‌نگارد. Application ورودی را بررسی و زمان و شناسه را تأمین می‌کند؛ Domain فاصله‌های ابتدا و انتها و قواعد نام را اعمال می‌کند. پیاده‌سازی `IProjectRepository` در Infrastructure با EF موجودیت را اضافه می‌کند؛ `IUnitOfWork` یک‌بار ذخیره می‌کند. خروجی شناسه به API برمی‌گردد؛ API با `201` و Location پاسخ می‌دهد. اگر نام خالی باشد پیش از SQL با 400 خاتمه می‌یابد. در این فاز کاربر یا JWT فرضی نسازید. دسترسی فقط در محیط توسعهٔ ایزوله باشد.

**از فاز دوم:** همان قرارداد HTTP، ولی Controller فقط `ISender.Send` را با CancellationToken صدا می‌زند. نمونهٔ مسیر `Features/Projects/Create/{CreateProjectCommand,Handler,Validator,Result}.cs` است. ثبت MediatR از assembly لایهٔ Application در composition root انجام می‌شود. رفتارهای مشترک از بیرون به داخل: رهگیری پاک‌سازی‌شده، اعتبارسنجی، مجوز کلی در فاز امنیت، تراکنش فقط برای command، handler و کنترل رکورد پیش از تغییر. منبع را در همان واحد کار بارگذاری کنید؛ هنگام رقابت با تغییر عضویت، دسترسی را نزدیک نوشتن با قید یا isolation مناسب بازبینی کنید. یک مالک برای SaveChanges و commit تعیین کنید؛ handler و pipeline هر دو ذخیره نکنند.

- Commands: `CreateProject`، `UpdateProject`، `DeleteProject`، `AssignTask`، `ChangeTaskStatus`؛ ورودی محدود به فیلدهای مجاز، نه bind مستقیم entity. نتیجه شناسه یا نتیجهٔ عملیات است.
- Queries: `GetProjectById`، `ListProjects`، `GetMyTasks`؛ projection مستقیم به DTO، `AsNoTracking`، فیلتر دسترسی در SQL پیش از شمارش، مرتب‌سازی پایدار با کلید ثانویه Id، صفحه‌بندی پیش‌فرض ۲۰ و سقف ۱۰۰. خواندن نباید تغییر پنهانی دامنه ایجاد کند.
- Controller، validator و Domain جای هم را نمی‌گیرند. قالب ورودی در API، قواعد use case و دسترسی در Application، invariant همیشگی در Domain، قید نهایی و کنترل رقابت در SQL. خطای قابل انتظار با نتیجهٔ نوع‌دار، خطای پیش‌بینی‌نشده با exception handler مرکزی.

**یادداشت پیاده‌سازی فاز ۰۲:** Controller واسط `ISender` را تزریق می‌کند، Request را به Command/Query نگاشت می‌کند و تبدیل ETag/If-Match و نگاشت `Result` به `application/problem+json` را همان‌جا انجام می‌دهد. Request‌ها فقط مارکر `ICommand`/`IQuery` هستند؛ `ValidationBehavior` پیش از Handler قواعد Use Case را اعمال می‌کند و `UnitOfWorkBehavior` تنها مالک `SaveChangesAsync` است، درخواست نوشتن را از روی اینترفیس `ICommand`/`ICommand<TResponse>` تشخیص می‌دهد و تعارض هم‌زمانی را به نتیجهٔ ناموفق نگاشت می‌کند. ساخت نتیجهٔ ناموفق نوع‌دار در Behaviorها از کمکی داخلی `Result.Failed<TResponse>` روی همان factory پاسخ انجام می‌شود. Handlerها هیچ وابستگی به `HttpContext` و کد وضعیت ندارند؛ MediatR از assembly لایهٔ Application در composition root ثبت می‌شود. جزئیات در `docs/adr/0003-cqrs-mediatr.md`.

### نگاشت اشیاء با Mapster (فاز ۰۷)

نگاشت‌های دستی تکراری (`From` روی Responseها، `PagedResult<...>` و Commandها) با Mapster جایگزین شدند.
`ApplicationMappingConfig` (Domain→DTO و `PagedResult`) در `src/TaskFlow.Application/Common/Mapping/` و
`ApiMappingConfig` (DTO→Response و Request→Command) در `src/TaskFlow.API/Mapping/` قرار دارند.
`TypeAdapterConfig` به‌صورت singleton از اسکن `IRegister`ها ساخته می‌شود و `GlobalSettings` سراسری استفاده
نمی‌شود. `RowVersion` هرگز در Response ظاهر نمی‌شود؛ `ETag` فقط با `ETagHelper.Format` ساخته می‌شود و
شناسه‌های مسیر/`ExpectedRowVersion` با `Ignore` از body جدا و صریحاً با `with` روی Command گذاشته می‌شوند.
Mapster وارد Domain و Infrastructure نمی‌شود؛ projectionهای EF Core دستی می‌مانند تا ترجمهٔ SQL و فیلتر
دسترسی سمت SQL قطعی بماند. جزئیات در `docs/adr/0011-adopt-mapster-for-explicit-object-mapping.md`.

## ۶. قرارداد HTTP

| روش و مسیر فاز ۱ | موفقیت | شکست نمونه |
|---|---|---|
| POST /api/projects | 201، `{id}` و Location | نام نامعتبر 400 |
| GET /api/projects | 200، `items`، `offset` (پیش‌فرض ۰)، `pageSize` (پیش‌فرض ۲۰)، `totalCount` | offset منفی یا pageSize خارج از ۱ تا ۱۰۰: 400 |
| GET /api/projects/{id} | 200، `ProjectResponse` و هدر `ETag`؛ در هیچ پاسخ عمومی `rowVersion` وجود ندارد | نبود 404 |
| PUT /api/projects/{id} | 204، جایگزینی فیلدهای قابل ویرایش | نبود 404؛ نسخهٔ کهنه 412 |
| DELETE /api/projects/{id} | 204 | نبود 404؛ وابستگی 409 |

برای PUT و DELETE مقدار `If-Match` از ETag آخرین GET لازم است؛ نبود آن 428. نسخه بر پایهٔ rowversion است؛ اعتبارسنجی آن جای مجوز را نمی‌گیرد. در دمو پس از PUT دوباره GET کنید. خطاها `application/problem+json` با status، title، code پایدار، traceId و در صورت نیاز errors فیلدی؛ بدون stack trace، SQL یا دادهٔ حساس. 401 هویت غایب یا نامعتبر، 403 هویت معتبر فاقد دسترسی، 404 رکورد ناموجود، 429 محدودیت نرخ، 500 پیام عمومی. در OpenAPI نوع ورودی، نمونهٔ بی‌خطر، headerها و همهٔ پاسخ‌ها را مستند کنید. Swagger UI فقط توسعه یا پشت مجوز مشخص.

مسیرهای بعدی: زیر `/api/auth` ثبت‌نام، تأیید ایمیل، ورود، challenge مرحلهٔ دوم، فراموشی و بازنشانی رمز، refresh و logout؛ `/api/me` برای claims مجاز؛ `/api/admin` برای نقش، مجوز و چرخهٔ حساب؛ `/api/projects/{projectId}/members` و `/api/projects/{projectId}/tasks/{taskId}` برای منابع. شناسهٔ task باید واقعاً زیرمجموعهٔ project داخل مسیر باشد. تخصیص، تغییر وضعیت و تغییر نقش endpoint و DTO جدا دارند.

## ۷. مدل امنیت و تصمیم دسترسی

Authentication اعتبار هویت را اثبات می‌کند؛ claim گزاره‌ای از صادرکننده است، role مجموعهٔ مسئولیت، permission توانایی انجام عملیات، policy ترکیب requirementها و resource همان رکوردی است که تصمیم دربارهٔ آن گرفته می‌شود. داشتن `Tasks.Update` به‌تنهایی مجوز تغییر همهٔ کارها نیست.

| نقش | مجوز پایهٔ پیشنهادی | مرز |
|---|---|---|
| SuperAdmin | مدیریت سراسری، نقش ممتاز و استثناها | دسترسی سراسری فقط با policy صریح، 2FA و audit؛ محافظت از آخرین حساب ممتاز |
| Admin | Users.Manage و Roles.Assign برای نقش عادی، نگاشت مجوزهای مجاز | بدون ارتقای خود یا اعطای دسترسی ممتاز؛ بدون دسترسی خودکار به کارها |
| ProjectManager | Projects.Create/Read/Update/Delete، Members.Manage، Tasks.Create/Read/Assign/Update | به جز ایجاد، فقط پروژه‌ای که در آن مدیر فعال است |
| TeamLeader | Projects.Read، Tasks.Read/Create/Assign/Update | فقط پروژهٔ تحت سرپرستی فعال، بدون مدیریت نقش سراسری |
| Employee | Projects.Read، Tasks.Read، Tasks.Update | فقط پروژهٔ عضو و کار محول‌شده به خودش؛ تغییر فقط وضعیت مجاز |
| Viewer | Projects.Read و Tasks.Read | فقط خواندن در پروژه‌های عضو؛ بدون نوشتن |

نقش‌های Identity سراسری‌اند؛ مسئولیت محلی عضویت سقف دسترسی به آن پروژه است. نقش Viewer در عضویت محلی حتی با مجوز مستقیم حق نوشتن ندارد. در ترکیب نقش‌های سراسری، اجتماع مجوزها اعمال می‌شود؛ Viewer سراسری مجوز نوشتن اضافه نمی‌کند. ثبت‌نام عمومی هیچ نقش ممتاز یا عضویتی نمی‌گیرد. seed نقش‌ها و کدها idempotent است؛ حساب اولیه با bootstrap کنترل‌شده و بدون رمز ثابت ایجاد می‌شود.

**الگوریتم نهایی:** ابتدا JWT و حساب فعال و نسخهٔ امنیتی جاری را بررسی کنید. سپس مجوزهای RolePermission نقش‌های جاری را با UserPermission منقضی‌نشده و لغونشده ترکیب کنید. سطح مدیریتی ممتاز را از مسیر استثنا ندهید. اگر قابلیت وجود ندارد، رد کنید. سپس scope محلی، عضویت، مالکیت، فیلدهای قابل تغییر و وضعیت را اعمال کنید. استثنای سراسری فقط در policy تعریف‌شده است. هر حالت تعریف‌نشده رد می‌شود. فهرست، شمارش و جزئیات همگی همین دامنهٔ دید را دارند.

`IAuthorizationPolicyProvider` نام‌هایی مانند `Permission:Tasks.Update` را به requirement معتبر تبدیل می‌کند؛ policyهای عادی را به provider پیش‌فرض می‌سپارد. کد ناشناخته fail closed است. handlerهای ASP.NET در API قرار دارند و از سرویس تصمیم Application استفاده می‌کنند. برای رکورد، پس از load، آداپتور `IResourceAccess` در لایهٔ بیرونی با `IAuthorizationService.AuthorizeAsync` و resource واقعی تصمیم می‌گیرد. ورودی غیروب نیز باید همین قید را رعایت کند. سیاست پیش‌فرض در فاز امنیت authenticated است؛ anonymous فقط برای مسیرهای عمومی مشخص. ترتیب pipeline: خطای مرکزی، HTTPS، routing، CORS محدود، authentication، کنترل نرخ وابسته به هویت، authorization، endpoint. برای ورود عمومی نیز محدودیت مستقل لازم است.

**نمونه:** کارمند الف عضو پروژه است و `Tasks.Update` دارد. اگر کار به ب تعلق دارد، خروجی 403 و داده بدون تغییر است. اگر کار به الف تعلق دارد، فقط گذار مجاز وضعیت پذیرفته می‌شود. userId ارسالی درخواست، هویت اقدام‌کننده نیست؛ شناسه از `sub` معتبر استخراج می‌شود.

### وضعیت پیاده‌سازی فاز ۶ (RBAC)

- شش نقش مدیریتی (`SuperAdmin`، `Admin`، `ProjectManager`، `TeamLeader`، `Employee`، `Viewer`) و ۱۵ Permission پایدار در `RbacCatalog` تعریف شده‌اند و Migration `AddRbac` کاتالوگ و نگاشت‌های پیش‌فرض را seed می‌کند.
- سقف هر نقش تغییرناپذیر است؛ نگاشت `RolePermission` فقط می‌تواند درون سقف باریک شود و هرگز آن را گسترش نمی‌دهد. `Admin` و `SuperAdmin` به‌طور خودکار Permission تجاری نمی‌گیرند و `SuperAdmin` wildcard نیست.
- Grant موقت `UserPermission` فقط برای Permissionهای غیرمدیریتی، با دلیل، انقضای UTC در آینده و عمر محدود (`Rbac:MaxGrantLifetimeDays`) است؛ تاریخچه با ابطال/بستن حفظ می‌شود و حذف فیزیکی ندارد. در هر لحظه حداکثر یک Grant باز برای هر `(UserId, PermissionId)` وجود دارد.
- تصمیم دسترسی در مرز Application با `[RequiresPermission]` و `AuthorizationBehavior` از وضعیت زندهٔ پایگاه‌داده گرفته می‌شود؛ Claimهای JWT مبنای مجوز نیستند. `/api/projects` و `/api/admin/**` محافظت‌شده‌اند و `/api/me/permissions` قابلیت سراسری فعلی را برمی‌گرداند.
- محدودیت آگاهانهٔ فاز ۶: policy پویا/`IAuthorizationPolicyProvider`، مجوز رکورد (`IResourceAccess`)، عضویت/مالکیت، Step-up واقعی (TOTP)، `access_version` و audit کامل به فازهای ۰۷ تا ۱۰ موکول شده‌اند. در فاز ۶ تصمیم فقط «قابلیت سراسری» است و `IPrivilegedAssurance` تولیدی همیشه رد می‌کند. (policy پویا و مجوز رکورد در فاز ۰۷ و `access_version` در فاز ۰۸ پیاده‌سازی شدند.)
- جزئیات در [تحویلی‌های فاز ۶](phase06-deliverables.fa.md) و [تصمیم ۰۰۰۹](adr/0009-rbac-roles-permissions-grants.md).

### وضعیت پیاده‌سازی فاز ۷ (Policy پویا و مجوز مبتنی بر منبع)

- `PermissionPolicyProvider` (singleton) نام دقیق `Permission:<canonical-code>` را به policy واقعی ASP.NET (احراز هویت + `PermissionRequirement`) نگاشت می‌کند؛ کد ناشناخته/خالی/بدشکل/غیرcanonical داخل پیشوند fail-closed است و سایر نام‌ها و `Default`/`Fallback` به provider استاندارد تفویض می‌شوند. تصمیم کاربر کش نمی‌شود؛ handlerها scoped و از `IPermissionService` زندهٔ فاز ۰۶ استفاده می‌کنند.
- `ResourceAccessAdapter` (پیاده‌سازی `IResourceAccess` در API) پس از بارگذاری رکورد واقعی سمت سرور با `IAuthorizationService.AuthorizeAsync` و `ResourceAuthorizationResource` تصمیم می‌گیرد؛ `ResourceAuthorizationHandler` به `ResourceAccessRules.Decide` تکیه می‌کند و آداپتور را دوباره صدا نمی‌زند. بدون هویت مورد اعتماد، deny.
- `ResourceAccessRules` تنها محل ماتریس «مسئولیت محلی × عملیات × رابطه» است: `Viewer` محلی سقف سخت است و حتی با grant نمی‌نویسد؛ `Admin`/`SuperAdmin` بدون عضویت و قابلیت تجاری bypass ندارند؛ `Employee` فقط کارهای `AssigneeId == actor` را می‌بیند/وضعیت‌شان را عوض می‌کند (نه بر پایهٔ `CreatedBy`)؛ غیرعضو/عضو غیرفعال `404` می‌گیرد.
- `ProjectMember` (کلید مرکب `ProjectId, UserId`، `Responsibility`، `IsActive`، `JoinedAtUtc`، `RowVersion`) و `TaskItem` (`Status`، `AssigneeId` اختیاری، `CreatedBy` از actor، `DueAtUtc`، دلیل بازگشایی، `RowVersion`) با Migration `AddProjectMembersAndTasks` اضافه شدند. سازندهٔ پروژه در همان واحد کار `ProjectManager` فعال محلی می‌شود؛ حذف پروژه عضویت‌ها را cascade می‌کند و وجود کار `409 project.has_tasks` است.
- هم‌زمانی: هر نوشتن پروژه‌محور در تراکنش قفل اپلیکیشن `sp_getapplock` با منبع `TaskFlow:Project:{projectId:N}` می‌گیرد؛ `UnitOfWorkBehavior` تنها مالک `SaveChangesAsync` و commit/rollback است. تغییر کار یا عضو، از جمله فعال‌سازی مجدد عضو غیرفعال با POST، به `If-Match` با ETag فعلی نیاز دارد (`428` در نبود، `412` برای نسخهٔ کهنه)؛ ایجاد عضو جدید به آن نیاز ندارد.
- `ETag` از فاز ۰۲ کدگذاری Base64 مقدار `rowversion` است؛ `If-Match` فقط یک Base64 با یا بدون کوتیشن می‌پذیرد و wildcard یا فهرست پشتیبانی نمی‌شود. `rowVersion` خام در DTO عمومی نیست.
- مسیرهای عضو و کار زیر `/api/projects/{projectId}` و `GET /api/me/tasks` اضافه شدند؛ عضویت فعال و فیلتر مسئول کار برای `Employee` داخل خود SQL خواندن اعمال می‌شوند تا تغییر هم‌زمان عضویت کارها، اعضا یا شمارش را افشا نکند. پاسخ `201` افزودن عضو، `Location` مجموعهٔ اعضا را برمی‌گرداند، چون GET تک‌عضو در فاز ۰۷ وجود ندارد.
- محدودیت آگاهانه (زمان فاز ۷): `access_version`، ابطال فوری JWT، refresh/session/TOTP و audit جامع خارج از دامنه‌اند؛ لغو عضویت دسترسی رکورد را با همان JWT از بین می‌برد، نه خود توکن. **در فاز ۸ این محدودیت برداشته شد** (به بخش «وضعیت پیاده‌سازی فاز ۸» نگاه کنید).
- جزئیات در [تحویلی‌های فاز ۷](phase07-deliverables.fa.md) و [تصمیم ۰۰۱۰](adr/0010-resource-authorization-and-dynamic-policies.md).

### وضعیت پیاده‌سازی فاز ۸ (Access Version، تازگی JWT و سازگاری مجوز)

- **ذخیره‌سازی:** `ApplicationUser.AccessVersion` (`long`، `NOT NULL`، `HasDefaultValue(1)`) و Migration `20261222191532_AddUserAccessVersion` (ستون `bigint NOT NULL DEFAULT 1`؛ `Down` حذف). افزایش با `ExecuteUpdateAsync` و `AccessVersion = AccessVersion + 1` به‌همراه `ConcurrencyStamp` جدید در همان تراکنش انجام می‌شود.
- **Claim:** `JwtTokenService` claim `access_version` را از `TokenSubject` با نمایش canonical صادر می‌کند؛ در `ReservedClaimTypes` است و در `ApprovedClaimTypes`/`ExposedClaimTypes` نیست. `AccessVersionClaimValidator.TryRead` دقیقاً یک عدد صحیح مثبت canonical را می‌پذیرد.
- **اعتبارسنجی:** `OnTokenValidated` فقط شکل `sub` و `access_version` را بررسی می‌کند. `AccessStateValidationMiddleware` (پس از `UseAuthentication`، پیش از `UseAuthorization`) وضعیت زندهٔ `Id`/`AccessVersion`/`IsActive`/`EmailConfirmed` را با projection بدون tracking می‌خواند و توکن کهنه/حساب غیرفعال/تأییدنشده را با `401` + `WWW-Authenticate: Bearer` رد می‌کند. خطای دیتابیس به `ExceptionHandlingMiddleware` می‌رسد و `500 server.error` بدون افشای جزئیات می‌دهد. endpointهای `[AllowAnonymous]` از این بررسی مستثنا هستند.
- **ابطال اتمیک:** نقش کاربر (`RbacStore`)، Permission نقش (`IncrementRoleMembersAsync` برای همهٔ اعضا)، Grant مستقیم (`CreateGrantAsync`/`RevokeGrantAsync` با قفل `TaskFlow:Grant:{userId:N}:{permissionId:N}`)، عضویت پروژه (handlerها + قفل پروژه)، ایجاد/حذف پروژه، بازنشانی رمز (`AccountService.ResetAsync`) و Bootstrap (`RbacBootstrap`) همگی در یک تراکنش نسخه را افزایش می‌دهند. `AccountStatusService.SetActiveAsync` وضعیت/نسخه/`ConcurrencyStamp` را در یک دستور SQL تغییر می‌دهد و برای وضعیت بدون تغییر نسخه را افزایش نمی‌دهد؛ غیرفعال‌سازی با قفل `TaskFlow:SuperAdmin` و محافظ آخرین SuperAdmin (`rbac.last_superadmin`) انجام می‌شود.
- **انقضای Grant:** نسخه را افزایش نمی‌دهد؛ `PermissionService` در لحظهٔ تصمیم‌گیری فقط Grantهای لغونشده و منقضی‌نشده را مؤثر می‌داند (`403` با JWT معتبر).
- **ورود:** `AccountService.LoginAsync` در هر تلاش کاربر را reload می‌کند تا hash رمز و نسخه از یک ردیف خوانده شوند، رمز را با همان hash بررسی می‌کند و فقط با نسخهٔ بدون تغییر پس از بارگذاری Claimها توکن صادر می‌کند (حداکثر ۳ تلاش، fail-closed).
- **قرارداد HTTP:** `401` برای هویت/تازگی نامعتبر، `403` برای نبود مجوز/Grant منقضی، `404` برای رکورد نامرئی تحت policy منبع، `500` برای خطای زیرساخت.
- **محدودیت‌ها:** ابطال در زمان پذیرش درخواست است، نه لغو درخواست‌های در حال اجرا؛ توکن‌های پیش از فاز ۸ نیازمند ورود مجدد؛ refresh/session/TOTP همچنان خارج از دامنه؛ endpoint غیرفعال‌سازی حساب هنوز وجود ندارد (سرویس `IAccountStatusService` آماده است).
- جزئیات، ماتریس ابطال، نمودارها و پرسش‌های مربی در [تحویلی‌های فاز ۸](phase08-deliverables.fa.md) و [تصمیم ۰۰۱۲](adr/0012-access-versioning-and-jwt-freshness.md).

## ۸. حساب، توکن و نشست

1. **Identity:** UserManager، RoleManager و SignInManager مسئول حساب و اعتبارسنجی‌اند. هش اختصاصی ممنوع. رمز قوی، lockout محدود، تأیید ایمیل، token provider استاندارد و بازنشانی با لینک محدود به زمان. پاسخ بازیابی برای ایمیل موجود و ناموجود یکسان باشد. Data Protection keys به‌صورت محافظت‌شده و پایدار میان replicaها مشترک باشند.
2. **ورود:** بعد از اعتبارسنجی رمز، فعال بودن، تأیید ایمیل و در صورت فعال بودن 2FA، نقش‌ها و claimها از منبع معتبر بارگذاری می‌شوند. تا تکمیل challenge کوتاه‌عمر، access یا refresh صادر نشود. TOTP با Identity، تأیید راه‌اندازی، کدهای بازیابی یک‌بارمصرف و فرایند بازیابی ممیزی‌شده؛ برای مدیران اجباری.
3. **JWT:** header نوع الگوریتم و kid، payload شامل `sub`، `jti`، `iss`، `aud`، `iat`، `exp`، نقش‌ها و نسخهٔ دسترسی؛ signature تضمین اصالت است نه محرمانگی. claims کاربر، نقش و claim سفارشی با allowlist و حذف تکرار درج شوند. اطلاعات شخصی حساس، security stamp خام و secrets ممنوع. الگوریتم ثابت مجاز، کلید معتبر، امضا، issuer، audience، lifetime و skew محدود بررسی شوند. `MapInboundClaims` و نام role claim را صریح تنظیم کنید. کلید امضای خصوصی در vault؛ چرخش با نگهداری کلید عمومی قبلی تا پایان عمر توکن‌های معتبر.
4. **تازگی:** access پیشنهادی ۱۰ دقیقه. هنگام تغییر عضویت، نقش، grant، غیرفعال‌سازی یا reset، نسخهٔ دسترسی کاربران متأثر را تغییر دهید و cache مرتبط را باطل کنید. نسخه و وضعیت حساب در هر درخواست با منبع جاری تطبیق داده شود؛ تغییر security stamp به‌تنهایی JWT را باطل نمی‌کند. انقضای grant حین اعتبار JWT نیز سمت سرور بررسی شود.
5. **Refresh:** مقدار تصادفی رمزنگاری‌شده حداقل ۳۲ بایت، ذخیرهٔ فقط digest، انقضای مطلق خانواده مثلاً ۱۴ روز. در تراکنش اتمیک فقط یک درخواست می‌تواند توکن فعال را مصرف و جانشین ثبت کند. استفادهٔ دوباره از توکن مصرف‌شده: ابطال خانواده، ثبت رویداد و الزام ورود مجدد. ابطال باید پیش از بازگشت خطا commit شود. کلاینت refresh همزمان را سری کند. logout نشست را باطل کند؛ برای خروج فوری شناسهٔ نشست access نیز بررسی شود. خروج از همهٔ دستگاه‌ها و reset شامل revocation همهٔ خانواده‌ها باشد.
6. **انتقال:** TLS اجباری؛ برای مرورگر refresh در cookie با HttpOnly، Secure، SameSite متناسب و محدودیت Path؛ کنترل CSRF روی عملیات cookie‌محور، CORS فقط origin مجاز. access با Bearer و بدون ثبت در URL. رمز، token، cookie، کلید، کد 2FA و header حساس در لاگ، trace، تصویر دمو یا فایل نمونه وارد نشوند.

### وضعیت پیاده‌سازی فاز ۹ (نشست، چرخش Refresh و ابطال)

- **مدل داده:** دو جدول `RefreshSessions` (خانوادهٔ نشست؛ `Id` همان `sid`) و `RefreshTokens` (اعضای خانواده با `TokenHash` یکتا، `ConsumedAtUtc`، `RevokedAtUtc` و `ReplacedById`) با Migration `20261223053737_AddRefreshTokens`. FKهای مرکب مالکیت (`SessionId, UserId`) و زنجیرهٔ جانشین (`ReplacedById, SessionId`) و قیدهای CHECK (`ReplacedBy_Consumed`، `ReplacedBy_NotSelf`) یکپارچگی را در سطح دیتابیس تضمین می‌کنند.
- **`sid` در JWT:** `JwtTokenService` claim `sid` را از `TokenSubject.SessionId` به‌صورت canonical `N` صادر می‌کند؛ در `ReservedClaimTypes` است و بیرون از allowlist. `SessionIdClaimValidator` شکل آن را در `OnTokenValidated` بررسی می‌کند و `AccessStateValidationMiddleware` اعتبار نشست (`SessionUserId == sub`، `RevokedAtUtc == null`، `ExpiresAtUtc > now`، `AccessVersionAtLogin == access_version`) را با projection بدون tracking بررسی می‌کند. JWT فاقد `sid` رد می‌شود و توکن‌های پیش از فاز ۰۹ نیازمند ورود مجدد هستند.
- **چرخش اتمیک:** `SessionService` تراکنش خود را مدیریت می‌کند و با قفل کاربر و خانواده سریال می‌کند؛ مصرف شرطی (`ConsumedAtUtc IS NULL`) فقط یک برنده می‌دهد، جانشین با همان `ExpiresAtUtc` خانواده ساخته می‌شود و `LastRotatedAtUtc`/`ReplacedById` ثبت می‌شوند. توکن مصرف‌شده در خانوادهٔ فعال → **reuse** → ابطال کل خانواده (`reuse_detected`) پیش از commit و بازگشت `401` عمومی. خطای زیرساخت reuse تلقی نمی‌شود و به `500` می‌رسد.
- **cookie و CSRF:** refresh فقط در cookie با نام `__Secure-tf_refresh`، `HttpOnly`، `Secure` (اجباری)، `SameSite` قابل‌تنظیم (پیش‌فرض `Lax`)، `Path=/api/auth` و `Expires = انقضای مطلق خانواده` تحویل می‌شود. `login`/`refresh`/`logout` با antiforgery (`X-CSRF-TOKEN` + cookie `__Secure-tf_csrf`) محافظت می‌شوند و خطای آن `400 auth.csrf_invalid` است. CORS با policy `Spa` و originهای صریح `https` از `Cors:AllowedOrigins` (بدون wildcard، اعتبارسنجی در startup). همهٔ پاسخ‌های `/api/auth/*` با `no-store` هستند.
- **endpointها:** `POST /api/auth/login` (قرارداد پاسخ حفظ شد؛ refresh فقط در cookie)، `POST /api/auth/refresh`، `POST /api/auth/logout` (idempotent، `204`)، `POST /api/auth/logout-all` (Bearer؛ همهٔ خانواده‌ها + افزایش `AccessVersion`، `204`) و `GET /api/auth/csrf`.
- **ماتریس ابطال:** logout نشست جاری (فقط خانوادهٔ جاری، بدون افزایش نسخه)؛ logout-all (همهٔ خانواده‌ها + افزایش نسخه)؛ password reset و غیرفعال‌سازی حساب (همهٔ خانواده‌ها در همان تراکنش + افزایش نسخه)؛ تغییر نقش/Permission/Grant/عضویت (افزایش نسخهٔ موجود؛ عدم تطابق `AccessVersionAtLogin`)؛ reuse (فقط خانوادهٔ جاری)؛ انقضای نشست؛ انقضای Grant (JWT معتبر، مجوز `403`). فعال‌سازی مجدد حساب نشست قدیمی را زنده نمی‌کند.
- **تنظیمات:** `Refresh:FamilyAbsoluteLifetimeDays` (پیش‌فرض `14`، بازهٔ `1..30`) و `RefreshCookie:Name/Path/SameSite/Secure` و `Cors:AllowedOrigins`؛ همه غیرحساس و در startup اعتبارسنجی می‌شوند.
- **محدودیت‌ها:** هیچ job پاک‌سازی پس‌زمینه‌ای اضافه نشد؛ کلاینت باید refresh را single-flight کند؛ پاسخ گم‌شده پس از چرخش موفق، retry بعدی را به reuse و ورود مجدد می‌کشد؛ ابطال در زمان پذیرش درخواست است نه لغو درخواست‌های در حال اجرا.
- جزئیات، ماتریس، نمودارها و پرسش‌های مربی در [تحویلی‌های فاز ۹](phase09-deliverables.fa.md) و [تصمیم ۰۰۱۳](adr/0013-refresh-token-rotation-and-sessions.md).

### وضعیت پیاده‌سازی فاز ۱۰ (سخت‌سازی هویت: 2FA، Recovery، Audit، غیرفعال‌سازی و چرخهٔ نشست)

- **ورود دومرحله‌ای:** `POST /api/auth/login` برای حساب بدون 2FA قرارداد فاز ۰۹ را حفظ می‌کند (`status: "authenticated"`)؛ برای حساب دارای 2FA یا مدیر فاقد عامل هیچ access/refresh/cookie/نشستی صادر نمی‌کند و فقط یک `TwoFactorChallenge` کوتاه‌عمر (۵ دقیقه، حداکثر ۵ تلاش) با `status: "requiresTwoFactor"` یا `"requiresEnrollment"` می‌دهد. تکمیل با `POST /api/auth/login/2fa` (TOTP یا recovery code) انجام می‌شود؛ challenge هرگز Bearer نیست.
- **TOTP و Recovery:** روی `AuthenticatorTokenProvider` و API استاندارد Identity (`VerifyTwoFactorTokenAsync`، `GenerateNewTwoFactorRecoveryCodesAsync`، `RedeemTwoFactorRecoveryCodeAsync`)؛ حلقهٔ ۵ digest آخرین کدهای پذیرفته‌شده (`LastAcceptedTwoFactorCodeHashes`) که هر تکرار عضو حلقه را بی‌قید زمان رد می‌کند (پنجرهٔ ۹۰ ثانیه فقط برای ستون قدیمی تک‌هش)؛ کلید در انتظار تأیید ۱۵ دقیقه با `IDataProtector`؛ مصرف recovery code چرخش stamp + `AccessVersion + 1` + ابطال همهٔ نشست‌ها/challengeها.
- **سیاست مدیران:** `TwoFactorPolicy.IsMandatory` از نقش‌های زندهٔ پایگاه‌داده: `SuperAdmin`/`Admin` اجباری، سایر نقش‌ها (از جمله `ProjectManager`) اختیاری. `IPrivilegedAssurance` پیاده‌سازی `SessionTwoFactorAssurance` است: نشست ممتاز باید `TwoFactorVerifiedAtLogin` داشته باشد؛ نشست‌های ممتاز v0.9.0 بدون اثبات 2FA در access و refresh رد می‌شوند.
- **غیرفعال‌سازی/فعال‌سازی:** `POST /api/admin/users/{userId}/deactivate` و `/reactivate` با `[RequiresPermission(Users.Manage)]`، `RbacRules.CanManageTarget`، منع self-operation و step-up برای هدف ممتاز؛ `AccountStatusService.SetActiveAsync` در یک تراکنش `AccessVersion + 1`، چرخش `SecurityStamp`، ابطال همهٔ نشست‌ها و مصرف challengeهای باز را انجام می‌دهد؛ idempotent؛ محافظت از آخرین SuperAdmin با قفل `TaskFlow:SuperAdmin`.
- **Audit:** جدول `AuditLogs` (`Id, ActorId?, Action, ResourceType, ResourceId, Outcome, OccurredAtUtc, TraceId`) با واژگان ثابت `AuditActions`؛ `AuditLogSaveChangesInterceptor` + trigger `TR_AuditLogs_AppendOnly` (INSTEAD OF UPDATE/DELETE) فقط‌افزودنی؛ موفق هم‌تراکنش (fail-closed)، ردشده مستقل.
- **پاک‌سازی نشست:** `SessionCleanupOptions` (`Enabled=true`, `RetentionDays=30`, `IntervalHours=24`, `BatchSize=500`) + `SessionCleanupHostedService` (`BackgroundService`) نشست‌های منقضی‌شده پس از پایان retention را دسته‌ای حذف می‌کند؛ نشست فعال، Audit و کاربران دست‌نخورده می‌مانند.
- **بازیابی اضطراری:** فقط CLI (`--emergency-recovery-2fa <email> --reason <text>`) با تأیید تعاملی، هویت اپراتور از OS، بدون endpoint HTTP؛ مجوز ثبت مجدد یک‌بارمصرف ۳۰ دقیقه‌ای.
- **محدودیت‌ها:** Frontend واقعی طبق DECISION 01 خارج از دامنه است؛ CI در `.github/workflows/ci.yml` پیاده‌سازی شد؛ CD/Deployment خارج از دامنه است.
- جزئیات، ماتریس گذار وضعیت، ۴۰ مورد مستند و ۱۱ دمو در [تحویلی‌های فاز ۱۰](phase10-deliverables.fa.md)، [تصمیم ۰۰۱۴](adr/0014-phase10-identity-hardening.md) و [ماتریس ردیابی فاز ۱۰](phase10-traceability.fa.md).

### وضعیت پیاده‌سازی فاز ۱۱ (آزمون‌های خودکار امنیت و ماتریس مجوز)

- **ماتریس خودکار:** `SecurityMatrixCases`/`SecurityMatrixTests` (Application) ۶۲۴ ردیف با شناسهٔ پایدار `P11-M-<Role>-<Operation>-<Relationship>` را روی ۸ نقش (شش نقش سراسری + بدون‌نقش + ناشناس) × ۱۱ عملیات × روابط مرتبط پوشش می‌دهد. انتظارات (`ExpectedCeilings`، `OperationPermission`، `ExpectedLocalDecision`) مستقل و دست‌نویس‌اند و از production تولید نمی‌شوند؛ کنترل‌های خودکار یکتایی شناسه، پوشش کامل enum، برابری مجموعهٔ الزامی، اجتماع نقش‌ها، تقدم ناشناس و «Admin بدون قابلیت کسب‌وکار» را تضمین می‌کنند.
- **شش حوزهٔ Brief:** Authentication و Token Validation (ورود تا `me`، امضا/issuer/audience/lifetime، `sub`/`access_version`/`sid`، ابطال پس از تغییر دسترسی)، Claims (allowlist و عدم افشا)، Permissions (قابلیت سراسری + Grant)، Ownership (عضویت/مالکیت کار/سمت محلی) و Failure Cases (401/403/404، عدم تغییر DB، Audit رد) هر یک به تست اجراشده نگاشت شده‌اند (جدول شش‌حوزه‌ای در تحویلی‌های فاز ۱۱).
- **دو معیار پذیرش با شاهد HTTP + SQL:** عدم نشت فهرست (پروژه/کار/عضو با صفحه‌بندی، `totalCount`، جست‌وجو، ترتیب و جزئیات ۴۰۴) و عدم تغییر DB هنگام رد (snapshot قبل/بعد با scope تازه و `AsNoTracking` + موفقیت متناظر) در `tests/TaskFlow.API.Tests/Phase11/*`.
- **مرزهای دسترسی روی HTTP:** اجتماع نقش‌های سراسری؛ عضو محلی بدون قابلیت سراسری (`403 auth.forbidden` در گیت قابلیت)؛ قابلیت بدون عضویت (`404 project.not_found`)؛ `ProjectManager` سراسری محدود به سمت محلی/عضویت (عضو محلی Employee → `403 resource.forbidden`، غیرعضو → `404`)؛ سقف سخت Viewer محلی حتی با قابلیت‌های مدیریتی سراسری (`403 resource.forbidden` روی فهرست اعضا/ویرایش/حذف)؛ ناشناس `401`.
- **اصلاح محصول:** جست‌وجوی نام پروژه در `ProjectReader.ListAsync` با `SqlQuery<Guid>` پارامتری (`CHARINDEX({term}, [p].[Name]) > 0`) و محدود به عضویت فعال (`EXISTS ... UserId = {actorId} AND IsActive = 1`)؛ عضویت، ترتیب (`CreatedAtUtc DESC, Id ASC`)، صفحه‌بندی و `totalCount` در LINQ حفظ شده و schema/قرارداد تغییر نکرده است.
- **نتیجهٔ آزمون‌ها:** ۱۵۴۳ تست موفق (Domain 143، Application 989، API 400، Architecture 11)، بدون شکست/Skip؛ smoke واقعی HTTPS ۱۴/۱۴.
- جزئیات، ماتریس ردیابی، شواهد شش حوزه و روش اجرا در [تحویلی‌های فاز ۱۱](phase11-deliverables.fa.md).

### وضعیت پیاده‌سازی فاز ۱۲ (آمادگی تولید و دموی نهایی)

- **اعتبارسنجی پیکربندی در startup:** `ConnectionStringGuard` + `ConnectionStringOptionsValidator` با `ValidateOnStart`
  (و guard دفاعی هنگام ساخت DbContext) نبود/خالی/نامعتبر بودن `ConnectionStrings:TaskFlow` (از جمله `AttachDbFilename`)
  و گزینه‌های JWT را پیش از پذیرش درخواست متوقف می‌کنند؛ پیام خطا فقط نام کلید را می‌گوید و مقدار را بازتاب نمی‌دهد.
  اعتبارسنجی نحوی است تا سرور موقتاً غیرقابل‌دسترس با پیکربندی نامعتبر اشتباه نشود.
- **سلامت:** `GET /health/live` (فقط زنده بودن فرایند، بدون DB) و `GET /health/ready` (وابسته به اتصال DB؛ ۲۰۰/۵۰۳)
  عمومی و حداقلی (`{"status":"Healthy"|"Unhealthy"}`) با `IHealthCheck` سفارشی (`DatabaseReadinessHealthCheck`،
  `SELECT 1` با timeout ۵ ثانیه) و بدون بستهٔ NuGet جدید؛ بدون افشای connection string/SQL/سرور/استثنا.
- **خطا، لاگ و audit:** پاسخ ۵۰۰ در Production عمومی است و `traceId` پاسخ با `TraceId` لاگ/audit منطبق است؛ لاگ
  درخواست متد، route template، status، duration و traceId را ثبت می‌کند؛ آزمون‌های redaction نشان می‌دهند رمز،
  توکن، کوکی، کد 2FA/recovery، ایمیل و connection string در لاگ تشخیصی و `AuditLogs` نشت نمی‌کنند و audit از لاگ
  تشخیصی جداست.
- **Docker و Compose:** `Dockerfile` موجود (sdk `10.0.405` → aspnet `10.0.16`، کاربر non-root) بدون تغییر؛
  `compose.yaml` توسعه با پروژهٔ `taskflow-dev`، SQL Server روی `127.0.0.1:14331` با volume پایدار، API روی
  `127.0.0.1:18080`، DNS سرویس `sqlserver,1433`، `depends_on: service_healthy`، healthcheck و migration
  کنترل‌شدهٔ تک‌نمونه در Development (`Database__MigrateOnStartup=true`). CI فقط گام اعتبارسنجی `compose.yaml` را
  افزود؛ CD/Deployment خارج از دامنه است.
- **عملیات و دمو:** [راهنمای عملیات](operations-runbook.fa.md)، [تصمیم ۰۰۱۵](adr/0015-phase12-production-readiness.md)،
  [نمونهٔ درخواست‌ها](requests/phase12-final-demo.http) و دموی نهایی HTTPS (۳۰/۳۰) در
  [تحویلی‌های فاز ۱۲](phase12-deliverables.fa.md).
- **نتیجهٔ آزمون‌ها:** ۱۵۶۶ تست موفق (Domain 143، Application 989، API 423، Architecture 11)، بدون شکست/Skip.

## ۹. برنامهٔ اجرا و پذیرش

هر مرحله باید با نمایش قابلیت، مرور کد، توضیح تصمیم و نمایش حداقل یک شکست کنترل‌شده تمام شود. تست هم‌زمان با توسعه آغاز می‌شود، نه در فاز ۱۱.

| فاز | خروجی قابل نمایش | شاهد منفی |
|---|---|---|
| ۰۱ | چهار پروژه، سه پروژهٔ تست، DI، SQL، migration، CRUD، OpenAPI، logging و خطای مرکزی | نام سفید 400 و نبود 404؛ بدون Identity/JWT |
| ۰۲ | انتقال پنج use case به CQRS/MediatR، DTO، validator و pipeline | ورودی نامعتبر handler نویسنده را اجرا نمی‌کند |
| ۰۳ | Identity، ثبت‌نام، ورود، تأیید ایمیل، reset و lockout | حساب قفل‌شده وارد نمی‌شود |
| ۰۴ | صدور و اعتبارسنجی Bearer و تشریح اجزای JWT | issuer اشتباه یا انقضا 401 |
| ۰۵ | user/role/custom claims و مقایسه با ClaimsPrincipal در me | نبود sub معتبر 401 |
| ۰۶ | شش نقش، نگاشت permission، grant موقت، کنترل مدیریت | ارتقای خود یا grant منقضی رد می‌شود |
| ۰۷ | policy پویا، عضویت و مالکیت، API کار و عضو | دسترسی بین پروژه‌ها و تغییر کار دیگری رد می‌شود |
| ۰۸ | مسیر کامل ورود تا تصمیم رکورد، تست تغییر نقش | JWT قدیمی پس از لغو دسترسی پذیرفته نمی‌شود |
| ۰۹ | چرخش نشست، logout، ابطال و تشخیص reuse (پیاده‌سازی‌شده در فاز ۰۹) | مصرف مجدد و رقابت دو refresh |
| ۱۰ | TOTP، بازیابی، stamp، audit و deactivation | حساب غیرفعال حتی با نشست قبلی رد می‌شود |
| ۱۱ | ماتریس خودکار نقش × عملیات × رابطهٔ کاربر با رکورد | آزمون عدم نشت فهرست و تغییر نکردن DB در رد دسترسی |
| ۱۲ | Docker، CI، راهنمای عملیات، rollout و دموی نهایی | پیکربندی ناقص startup را متوقف می‌کند |

**وضعیت فاز ۰۹:** پیاده‌سازی شد — خانوادهٔ نشست، Refresh Token چرخشی یک‌بارمصرف، تشخیص reuse، claim `sid`، cookie امن + CSRF، logout/logout-all و ماتریس ابطال (reset/غیرفعال‌سازی/تغییر دسترسی). شاهد منفی: مصرف مجدد توکن مصرف‌شده و رقابت دو refresh هم‌زمان، هر دو خانواده را باطل می‌کنند. جزئیات در [تحویلی‌های فاز ۹](phase09-deliverables.fa.md).

**وضعیت فاز ۱۰:** پیاده‌سازی شد — TOTP و Recovery Code با Identity، challenge کوتاه‌عمر و یک‌بارمصرف، الزام 2FA برای `Admin`/`SuperAdmin`، Audit فقط‌افزودنی، غیرفعال‌سازی/فعال‌سازی حساب با ابطال همهٔ نشست‌ها/challengeها، بازیابی اضطراری CLI و Cleanup پس‌زمینهٔ نشست‌ها. شاهد منفی: حساب غیرفعال حتی با JWT و refresh معتبر قبلی رد می‌شود. جزئیات در [تحویلی‌های فاز ۱۰](phase10-deliverables.fa.md).

**وضعیت فاز ۱۱:** پیاده‌سازی شد — ماتریس خودکار نقش × عملیات × رابطه (۶۲۴ ردیف)، آزمون‌های HTTP/SQL عدم نشت فهرست و عدم تغییر DB هنگام رد، مرزهای دسترسی (از جمله سقف محلی در برابر قابلیت سراسری) و اصلاح جست‌وجوی نام پروژه. شاهد منفی: Employee روی کار دیگری `403 resource.forbidden` و DB بدون تغییر؛ Viewer محلی با قابلیت سراسری مدیریت هم `403 resource.forbidden`. جزئیات در [تحویلی‌های فاز ۱۱](phase11-deliverables.fa.md).

**وضعیت فاز ۱۲:** پیاده‌سازی شد — اعتبارسنجی پیکربندی در startup، endpointهای سلامت liveness/readiness، Compose توسعهٔ ایزوله با volume پایدار و health check، گیت حداقلی `compose config` در CI، راهنمای عملیات و دموی نهایی HTTPS. شاهد منفی: پیکربندی نامعتبر/ناقص startup را متوقف می‌کند؛ در قطع SQL، `live` سالم (۲۰۰) و `ready` ناموفق (۵۰۳) است و پس از بازیابی به ۲۰۰ برمی‌گردد. جزئیات در [تحویلی‌های فاز ۱۲](phase12-deliverables.fa.md).

**تحویل دقیق فاز ۱:** آدرس repository و تاریخچهٔ معنادار، README قابل اجرای clean checkout، نمودار وابستگی و ERD اولیه، تصویر Swagger و مجموعهٔ درخواست‌های پاک‌سازی‌شده، نتیجهٔ تست‌ها و توضیح یک‌صفحه‌ای مسیر درخواست و وابستگی‌ها. اجرای واقعی ایجاد، دریافت، فهرست، ویرایش و حذف روی schema ساخته‌شده با migration ضروری است.

## ۱۰. راهنمای عملیات و کیفیت

دستورهای زیر برای **پس از ایجاد پروژه‌ها و manifest ابزار EF** هستند. connection string با کلید `ConnectionStrings:TaskFlow` در User Secrets پروژهٔ API یا `ConnectionStrings__TaskFlow` محیط تأمین شود. برای CI از secret store استفاده کنید. `appsettings` فقط مقادیر عمومی داشته باشد.

```sh
dotnet --version
dotnet tool restore
dotnet restore TaskFlow.sln
dotnet build TaskFlow.sln -c Release --no-restore
dotnet ef migrations add InitialProjects --project src/TaskFlow.Infrastructure --startup-project src/TaskFlow.API --output-dir Persistence/Migrations
dotnet ef database update --project src/TaskFlow.Infrastructure --startup-project src/TaskFlow.API
dotnet test TaskFlow.sln -c Release --no-build
dotnet run --project src/TaskFlow.API
```

فرمان `migrations add` فقط هنگام تألیف تغییر schema اجرا می‌شود، نه در هر checkout. بعد از تولید migration و پیش از تست `--no-build` دوباره Release را build کنید. migrationها و snapshot جزو محصول‌اند. از EnsureCreated به جای migration استفاده نکنید. در انتشار، SQL idempotent را بازبینی، روی نسخهٔ مشابه تمرین و با دسترسی مجزای استقرار اعمال کنید. startup سرویس نباید همزمان از چند replica پایگاه تولید را تغییر دهد. قبل از تغییر مخرب backup و آزمون بازیابی؛ برای تغییر ناسازگار ابتدا ستون تازه، انتقال داده و در انتشار بعدی حذف قدیمی. rollback برنامه فقط با schema سازگار انجام شود.

### راهبرد آزمون

- Domain.Tests: نام خالی، مرز ۱۵۰ و ۱۵۱، مقداردهی زمان، گذار وضعیت و رویداد. مستقل از DB و HTTP.
- Application.Tests: handler، رفتار validation، مجوز، عدم ذخیره در شکست، ساعت کنترل‌شده و propagation لغو. برای ترکیب نقش و عضویت از Theory استفاده شود.
- API.Tests: `WebApplicationFactory` و SQL Server مجزا با migration واقعی، دادهٔ مستقل برای تست‌ها و پاک‌سازی ایمن. EF InMemory شاهد درستی FK یا rowversion نیست. جریان امنیت نهایی با JWT امضاشدهٔ تست و validation واقعی اجرا شود؛ bypass عمومی پذیرفته نیست.
- حداقل سناریوی یکپارچه: ساخت پروژه، GET با Location، دریافت ETag، PUT، رد نسخهٔ کهنه، GET مجدد، DELETE، تأیید 404. در فازهای امنیت همین آزمون برای مدیر مجاز، عضو غیرمجاز و درخواست ناشناس تکرار شود. نتیجه فقط status نیست؛ DB، audit و عدم افشای اطلاعات را هم کنترل کنید.

### Git Flow و انتشار

`feature/*` از develop و به develop؛ `release/*` از develop به main و بازگردانی به develop؛ `hotfix/*` از main به main و همگام‌سازی با develop و release فعال. تگ SemVer روی main، PR اجباری، CI سبز، ممنوعیت push مستقیم به شاخهٔ محافظت‌شده. CI شامل restore قفل‌شده، build Release، format، آزمون معماری، unit و integration، بررسی dependency و secret، اعتبار migration و ساخت image است. هر تغییر قرارداد باید OpenAPI، تست و README را همراه داشته باشد.

Dockerfile چندمرحله‌ای با SDK برای publish و ASP.NET runtime برای اجرای non-root؛ نسخهٔ image کنترل‌شده، `.dockerignore` محدودکنندهٔ context، بدون کپی اسرار یا فایل محلی. Compose توسعه شامل API، SQL Server با volume پایدار، health check و اجرای کنترل‌شدهٔ migration است. نام میزبان SQL داخل شبکه نام سرویس است نه localhost. readiness به اتصال DB وابسته است؛ liveness فقط زنده بودن فرایند را نشان می‌دهد. پاسخ health عمومی جزئیات داخلی ندهد.

**پیاده‌سازی فاز ۱۲:** endpointهای عمومی `/health/live` و `/health/ready` (بدون افشای جزئیات داخلی)، `compose.yaml` با پروژهٔ `taskflow-dev` و DNS سرویس `sqlserver,1433`، و راهنمای گام‌به‌گام عملیات/rollout/backup/rollback در [operations-runbook.fa.md](operations-runbook.fa.md) مستند شده‌اند.

لاگ ساخت‌یافته با traceId، route template، status و duration؛ شاخص‌های latency، خطای 5xx، شکست ورود، lockout، رد دسترسی و reuse پایش شوند. audit با لاگ تشخیصی متفاوت است: رخدادهای حساس موفق همراه تغییر ذخیره شوند و رخدادهای ردشده بدون اتکا به تراکنش rollback‌شده ثبت شوند. پس از انتشار smoke test، بررسی نرخ خطا و در صورت نقض معیارهای مصوب بازگشت به نسخهٔ سازگار انجام شود.
