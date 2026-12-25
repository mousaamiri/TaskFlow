# TaskFlow API — مدیریت پروژه‌ها و حساب‌های کاربری

[فاز ۱۲: آمادگی تولید و دموی نهایی](docs/phase12-deliverables.fa.md)

[فاز ۱۱: آزمون‌های خودکار امنیت و ماتریس مجوز](docs/phase11-deliverables.fa.md)

[فاز ۱۰: سخت‌سازی هویت (2FA، Recovery، Audit، غیرفعال‌سازی و چرخهٔ نشست)](docs/phase10-deliverables.fa.md)

[فاز ۹: چرخش Refresh Token و مدیریت نشست](docs/phase09-deliverables.fa.md)

[فاز ۸: جریان امنیتی سرتاسری (Access Versioning، تازگی JWT و سازگاری مجوز)](docs/phase08-deliverables.fa.md)

[فاز ۷: Policy پویا و مجوز مبتنی بر منبع (عضویت پروژه و مالکیت کار)](docs/phase07-deliverables.fa.md)

[فاز ۶: RBAC، نقش‌ها، Permissionها، نگاشت نقش و Grant موقت](docs/phase06-deliverables.fa.md)

[فاز ۵: Claimها، تجمیع امن و Current User](docs/phase05-deliverables.fa.md)

[فاز ۴: صدور و اعتبارسنجی Bearer (JWT با RS256)](docs/phase04-deliverables.fa.md)

[فاز ۳: راه‌اندازی Identity، قرارداد API و وضعیت آزمون‌ها](docs/phase03-deliverables.fa.md)

## رابط کاربری (Frontend)

رابط کاربری TaskFlow در یک مخزن مستقل توسعه داده می‌شود
و از طریق APIهای این پروژه با سامانه ارتباط برقرار می‌کند.

- **[TaskFlow.UI — مخزن رابط کاربری](https://github.com/mousaamiri/TaskFlow.UI)**

این مخزن شامل پیاده‌سازی Backend و API سامانه است.
رابط کاربری چرخه توسعه، نسخه‌گذاری و انتشار مستقلی دارد
و اجرای Backend به آن وابسته نیست.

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
                   IProjectReader, IProjectRepository, IUnitOfWork, IAccountService, ITokenService
  Behaviors/       ValidationBehavior<TRequest,TResponse>, UnitOfWorkBehavior<TRequest,TResponse>
  Common/          Result, Result<T>, Error, ErrorType
  Contracts/       ProjectDto, PagedResult<T>, AccessToken, TokenSubject
  Projects/
    Commands/      CreateProject/, UpdateProject/, DeleteProject/  (…Command.cs، …CommandHandler.cs، …CommandValidator.cs)
    Queries/       GetProjectById/, GetProjects/                   (…Query.cs، …QueryHandler.cs، …QueryValidator.cs)
  Auth/            AuthCommand.cs، AuthHandler.cs، AuthValidators.cs، Register/Login/ConfirmEmail/
                   ResendConfirmation/ForgotPassword/ResetPassword
  DependencyInjection.cs  (AddMediatR + Assembly Scanning + دو Behavior + AddValidatorsFromAssembly)

src/TaskFlow.Infrastructure/Security/
  JwtOptions, JwtSigningKey, JwtKeyMaterial, JwtTokenService, JwtOptionsValidator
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
اعتبارسنجی روی FluentValidation را اضافه می‌کند. Refresh Token، Logout و مجوزدهی مبتنی بر نقش
مطابق نقشهٔ راه در فازهای بعدی پیاده‌سازی می‌شوند. معماری اعتبارسنجی، ثبت DI،
راهبرد آزمون‌ها و شواهد اجرا در [تحویلی‌های فاز ۳](docs/phase03-deliverables.fa.md) آمده است.

## فاز ۴ — صدور و اعتبارسنجی Bearer (JWT با RS256)

فاز ۴ پس از ورود موفق یک Access Token امضاشده با **RS256** صادر می‌کند و آن را در درخواست‌های بعدی
اعتبارسنجی می‌نماید. پاسخ `login` از `204` به **`200`** با بدنهٔ
`{ "accessToken": "...", "tokenType": "Bearer", "expiresAtUtc": "..." }` تغییر کرد. Endpoint
محافظت‌شدهٔ `GET /api/me` با `[Authorize]` فقط هویت authenticated را بررسی می‌کند و `{ "userId": "..." }`
برمی‌گرداند؛ نبود یا نامعتبر بودن توکن `401` با `application/problem+json` و کد `auth.unauthorized`
می‌دهد. Issuer=`TaskFlow`، Audience=`TaskFlow.API`، عمر توکن ۶۰۰ ثانیه (۱۰ دقیقه) و Clock Skew ۳۰ ثانیه
است. توکن‌ها Stateless هستند و تا پیش از `exp` قابل ابطال نیستند (Logout و Revocation در فاز ۴ وجود ندارند). **AccessVersion به‌صراحت به تعویق افتاد**؛ هیچ claim/ستون/Migration برای آن اضافه نشد. جزئیات،
نمودارها و سناریوهای منفی در [تحویلی‌های فاز ۴](docs/phase04-deliverables.fa.md) و تصمیم‌های
[۰۰۰۴](docs/adr/0004-jwt-strategy-and-token-generation.md)،
[۰۰۰۵](docs/adr/0005-signing-keys-and-secret-management.md)،
[۰۰۰۶](docs/adr/0006-lifetime-claims-issuer-audience.md) و
[۰۰۰۷](docs/adr/0007-bearer-validation-and-authentication-pipeline.md) آمده است.

> **به‌روزرسانی فاز ۸:** Access Version و اعتبارسنجی تازگی اضافه شد؛ توکن‌ها دیگر تا `exp` غیرقابل‌ابطال
> نیستند و پس از تغییر دسترسی مؤثر، توکن قدیمی `401` می‌گیرد. جزئیات در [فاز ۸](#فاز-۸--جریان-امنیتی-سرتاسری-access-versioning-تازگی-jwt-و-سازگاری-مجوز).

## فاز ۵ — Claimها، تجمیع امن و Current User

فاز ۵ مسیر کامل «هویت معتبر → Claim → JWT → `ClaimsPrincipal` → `HttpContext.User` → `/api/me`» را
پیاده‌سازی می‌کند. Claimهای کاربر از `AspNetUserClaims`، عضویت نقش‌ها از `AspNetUserRoles`، Claimهای نقش
از `AspNetRoleClaims` و Claimهای سفارشی (`email_verified` از `EmailConfirmed` و `name` از
`UserProfile.DisplayName`) از وضعیت معتبر سرور خوانده و با allowlist، حذف تکرار و قواعد تعارض تجمیع
می‌شوند. Claimهای امنیتی/کنترل‌شده توسط صادرکننده (`sub`، `jti`، `iss`، `aud`، `exp`، `nbf`، `iat`،
`role`، `name`، `email_verified`، `access_version`) هرگز از Claimهای ذخیره‌شده override نمی‌شوند.
`MapInboundClaims=false`، `NameClaimType=name` و `RoleClaimType=role` صریحاً تنظیم و اعتبارسنجی
می‌شوند و `sub` باید دقیقاً یک `Guid` معتبر و مخالف `Guid.Empty` باشد وگرنه `401` برمی‌گردد.
`ICurrentUser`/`CurrentUser` فقط اطلاعات تأییدشده را به Application می‌دهند و `GET /api/me` اکنون
`{ userId, userName, isAuthenticated, roles, claims }` برمی‌گرداند. **فاز ۵ هیچ Migration یا جدول جدیدی
نیاز ندارد.** جزئیات، نمودارها، ۲۷ پرسش آموزشی و دموی دستی در
[تحویلی‌های فاز ۵](docs/phase05-deliverables.fa.md) و [تصمیم ۰۰۰۸](docs/adr/0008-claims-and-current-user.md)
آمده است.

## فاز ۶ — RBAC، نقش‌ها، Permissionها و Grant موقت

فاز ۶ کنترل دسترسی مبتنی بر نقش را با شش نقش مدیریتی (`SuperAdmin`، `Admin`، `ProjectManager`،
`TeamLeader`، `Employee`، `Viewer`)، کاتالوگ ۱۵ Permission پایدار، نگاشت `RolePermission` با سقف
تغییرناپذیر هر نقش و Grant موقت `UserPermission` پیاده‌سازی می‌کند. تصمیم دسترسی در مرز Application با
`[RequiresPermission]` و `AuthorizationBehavior` و از **وضعیت زندهٔ پایگاه‌داده** گرفته می‌شود؛ نقش‌ها و
Claimهای داخل JWT هرگز مبنای مجوز نیستند. `/api/projects` اکنون احراز هویت و Permission لازم دارد و
`GET /api/me/permissions` قابلیت‌های سراسری فعلی کاربر را برمی‌گرداند. مسیرهای مدیریتی زیر `/api/admin`
قرار دارند و همه با `[Authorize]` محافظت می‌شوند. Migration جدید `AddRbac` جدول‌های `Permissions`،
`RolePermissions` و `UserPermissions` را می‌سازد و کاتالوگ و نگاشت‌های پیش‌فرض را seed می‌کند. Bootstrap
یک‌بارهٔ `SuperAdmin` فقط از طریق CLI و برای حساب تأییدشدهٔ موجود انجام می‌شود. جزئیات، ماتریس نقش‌ها،
نمودارها و دموی دستی در [تحویلی‌های فاز ۶](docs/phase06-deliverables.fa.md) و
[تصمیم ۰۰۰۹](docs/adr/0009-rbac-roles-permissions-grants.md) آمده است.

## فاز ۷ — Policy پویا و مجوز مبتنی بر منبع (عضویت پروژه و مالکیت کار)

فاز ۷ کنترل دسترسی را از «قابلیت سراسری» به «رکورد واقعی» می‌برد. `PermissionPolicyProvider` نام دقیق
`Permission:<canonical-code>` را به policy واقعی ASP.NET (احراز هویت + `PermissionRequirement`) تبدیل
می‌کند و نام‌های ناشناخته/بدشکل را fail-closed رد می‌کند. پس از بارگذاری رکورد سمت سرور،
`ResourceAccessAdapter` با `IAuthorizationService.AuthorizeAsync` و `ResourceAccessRules` تصمیم می‌گیرد.
`ProjectMember` عضویت و مسئولیت محلی (`ProjectManager`، `TeamLeader`، `Employee`، `Viewer`) را نگه
می‌دارد و سقف سخت دسترسی به همان پروژه است؛ `Admin`/`SuperAdmin` بدون عضویت و قابلیت تجاری bypass
ندارند و `Viewer` محلی حتی با grant نمی‌نویسد. `TaskItem` با `AssigneeId` و `CreatedBy` (از actor) اضافه
شد؛ کارمند فقط کارهای واگذارشده به خود را می‌بیند/وضعیت‌شان را عوض می‌کند و تغییر کار همکار `403` است.
مسیرهای عضو و کار زیر `/api/projects/{projectId}` و `GET /api/me/tasks` اضافه شدند؛ تغییر کار و عضو
`If-Match` الزامی دارد (`428`/`412`) و همهٔ نوشتن‌های پروژه‌محور با قفل اپلیکیشن `sp_getapplock` و
`RowVersion` محافظت می‌شوند. Migration تازه `AddProjectMembersAndTasks` جدول‌های `ProjectMembers` و
`TaskItems` را می‌سازد. جزئیات، ماتریس، ERD، توالی، انتقال پروژه‌های قبلی و دموی مربی در
[تحویلی‌های فاز ۷](docs/phase07-deliverables.fa.md) و
[تصمیم ۰۰۱۰](docs/adr/0010-resource-authorization-and-dynamic-policies.md) آمده است.

## فاز ۸ — جریان امنیتی سرتاسری (Access Versioning، تازگی JWT و سازگاری مجوز)

فاز ۸ مسیر کامل «ورود → Claim → JWT → اعتبارسنجی → تازگی → مجوز → رکورد» را می‌بندد و تضمین می‌کند
**توکن قدیمی پس از تغییر دسترسی دیگر پذیرفته نشود**. `ApplicationUser.AccessVersion` (bigint، `NOT NULL`،
مقدار اولیه `1`) اضافه شد و Migration `AddUserAccessVersion` آن را می‌سازد. `JwtTokenService` claim
`access_version` را به‌صورت canonical صادر می‌کند؛ این claim سرورمحور است و از Claimهای ذخیره‌شده/ورودی
کلاینت قابل override نیست. `AccessStateValidationMiddleware` پس از احراز هویت و پیش از مجوز، وضعیت زندهٔ
کاربر (`AccessVersion`، `IsActive`، `EmailConfirmed`) را با projection کوچک و بدون tracking می‌خواند و
توکن کهنه/حساب غیرفعال/تأییدنشده را با `401` + `WWW-Authenticate: Bearer` رد می‌کند؛ خطای دیتابیس به
`500 server.error` بدون افشای جزئیات می‌رسد (نه `401` جعلی). هر تغییر دسترسی مؤثر — نقش کاربر، Permission
یک نقش (همهٔ اعضا)، Grant مستقیم، عضویت پروژه، ایجاد/حذف پروژه، بازنشانی رمز، وضعیت حساب و Bootstrap —
در **همان تراکنش** نسخه را با `AccessVersion + 1` (و `ConcurrencyStamp` جدید) افزایش می‌دهد. انقضای Grant
نسخه را افزایش نمی‌دهد و در لحظهٔ تصمیم‌گیری سمت سرور اعمال می‌شود (`403` با JWT معتبر). ورود با
snapshot consistency (reload کاربر، بررسی رمز و نسخه از یک ردیف، حداکثر ۳ تلاش) توکن ناسازگار صادر
نمی‌کند. جزئیات، ماتریس ابطال، نمودارها، ۲۲ پرسش آموزشی و دموی مربی در
[تحویلی‌های فاز ۸](docs/phase08-deliverables.fa.md) و
[تصمیم ۰۰۱۲](docs/adr/0012-access-versioning-and-jwt-freshness.md) آمده است.

> **سازگاری:** توکن‌های صادرشده پیش از استقرار فاز ۸ (فاقد `access_version`) با `401` رد می‌شوند و نیازمند
> ورود مجدد هستند. `refresh token`، logout، session و TOTP همچنان خارج از دامنه‌اند.

## فاز ۹ — چرخش Refresh Token و مدیریت نشست

فاز ۹ نشست بلندمدت را با **خانوادهٔ نشست**، **Refresh Token چرخشی یک‌بارمصرف** و **تشخیص reuse** اضافه
می‌کند. دو جدول `RefreshSessions` (خانواده) و `RefreshTokens` (اعضای خانواده) با Migration
`20261223053737_AddRefreshTokens` ساخته می‌شوند؛ FKهای مرکب مالکیت و زنجیرهٔ جانشین (`ReplacedById`) و
قیدهای CHECK در سطح دیتابیس یکپارچگی را تضمین می‌کنند. JWT اکنون claim `sid` (شناسهٔ canonical نشست) را
حمل می‌کند و `AccessStateValidationMiddleware` علاوه بر `access_version` و وضعیت حساب، اعتبار نشست را
نیز بررسی می‌کند. `SessionService` چرخش را در تراکنش خودش و با قفل کاربر و خانواده انجام می‌دهد؛ استفادهٔ
دوباره از توکن مصرف‌شده کل خانواده را پیش از بازگشت `401` باطل می‌کند. endpointهای `POST /api/auth/login`،
`POST /api/auth/refresh`، `POST /api/auth/logout`، `POST /api/auth/logout-all` و `GET /api/auth/csrf` اضافه
شدند. Refresh فقط در cookie امن (`HttpOnly`، `Secure` اجباری، `SameSite=Lax` پیش‌فرض، `Path=/api/auth`)
تحویل می‌شود و عملیات cookie‌محور با هدر `X-CSRF-TOKEN` محافظت می‌شوند. جزئیات، ماتریس ابطال، نمودارها و
پرسش‌های مربی در [تحویلی‌های فاز ۹](docs/phase09-deliverables.fa.md) و
[تصمیم ۰۰۱۳](docs/adr/0013-refresh-token-rotation-and-sessions.md) آمده است.

> **سازگاری:** توکن‌های صادرشده پیش از استقرار فاز ۹ (فاقد `sid`) با `401` رد می‌شوند و نیازمند ورود مجدد
> هستند. TOTP/MFA و endpoint مدیریتی غیرفعال‌سازی حساب همچنان خارج از دامنه‌اند.

### پیش‌نیازها و نسخه‌ها (فاز ۹)

- همان پیش‌نیازهای solution: SDK `10.0.405` (باند `10.0.4xx`)، `net10.0`/C# 14، SQL Server 2022 یا
  LocalDB، ابزار محلی `dotnet-ef` نسخهٔ `10.0.16`، و دسترسی NuGet.
- فاز ۹ بستهٔ NuGet جدیدی اضافه نکرده است؛ بسته‌های موجود (MediatR `12.5.0`، FluentValidation `12.2.0`،
  `Microsoft.AspNetCore.Authentication.JwtBearer` `10.0.16`، Mapster `10.0.16`) دست‌نخورده‌اند.
- کلیدهای غیرحساس پیکربندی (بدون مقدار حساس): `Refresh:FamilyAbsoluteLifetimeDays` (پیش‌فرض `14`، بازهٔ
  `1..30`)، `RefreshCookie:Name` (`__Secure-tf_refresh`)، `RefreshCookie:Path` (`/api/auth`)،
  `RefreshCookie:SameSite` (`Lax`)، `RefreshCookie:Secure` (`true`) و `Cors:AllowedOrigins` (فهرست
  originهای صریح `https`، پیش‌فرض خالی). همهٔ آن‌ها در `appsettings.json` و `.env.example` آمده‌اند؛
  `RefreshCookie:Secure=false` یا `Cors:AllowedOrigins` نامعتبر در startup رد می‌شود.

### restore، migration، اجرا و آزمون (فاز ۹)

```powershell
dotnet restore TaskFlow.sln
dotnet build TaskFlow.sln -c Release --no-restore
dotnet ef database update --project src/TaskFlow.Infrastructure --startup-project src/TaskFlow.API --configuration Release --no-build
dotnet run --project src/TaskFlow.API -c Release --no-build --launch-profile http
dotnet test TaskFlow.sln -c Release --no-build
```

Migration تازه `20261223053737_AddRefreshTokens` است؛ ارتقا از `v0.8.0` داده‌های موجود را حفظ می‌کند و
کاربران فعلی فقط باید دوباره وارد شوند. `Down` جدول‌های `RefreshTokens`/`RefreshSessions` را حذف می‌کند و
نشست‌های تازه را از بین می‌برد. نتیجهٔ دقیق آزمون‌ها و دروازه‌های کیفیت در گزارش نهایی فاز ۹ ثبت می‌شود.

## فاز ۱۰ — سخت‌سازی هویت (2FA، Recovery، Audit، غیرفعال‌سازی و چرخهٔ نشست)

فاز ۱۰ ورود دومرحله‌ای با **TOTP**، **کدهای بازیابی یک‌بارمصرف**، **الزام 2FA برای `Admin`/`SuperAdmin`**،
**Audit امنیتی فقط‌افزودنی**، **غیرفعال‌سازی/فعال‌سازی حساب**، **بازیابی اضطراری CLI** و **پاک‌سازی پس‌زمینهٔ
نشست‌های منقضی** را اضافه می‌کند. `TwoFactorService` روی provider استاندارد Identity
(`AuthenticatorTokenProvider`) و API استاندارد Recovery Code بنا شده است؛ هیچ الگوریتم TOTP/هش/رمزنگاری
اختصاصی نوشته نشد. `POST /api/auth/login` برای حساب بدون 2FA قرارداد فاز ۰۹ را حفظ می‌کند؛ برای حساب دارای
2FA یا مدیر فاقد عامل، **هیچ** access/refresh/cookie/نشست صادر نمی‌کند و فقط یک **challenge** کوتاه‌عمر
می‌دهد. `AccountStatusService` غیرفعال‌سازی/فعال‌سازی را در یک تراکنش با افزایش `AccessVersion`، چرخش
`SecurityStamp`، ابطال همهٔ نشست‌ها و مصرف challengeهای باز انجام می‌دهد. Audit امنیتی فقط‌افزودنی است:
interceptor برنامه (`AuditLogSaveChangesInterceptor`) + trigger پایگاه‌داده (`TR_AuditLogs_AppendOnly`)
هر UPDATE/DELETE را رد می‌کنند. `SessionCleanupHostedService` (`BackgroundService`) نشست‌های منقضی‌شده پس از
مهلت نگهداری (پیش‌فرض ۳۰ روز) را دسته‌ای پاک می‌کند؛ Audit و کاربران هرگز حذف نمی‌شوند. بازیابی اضطراری مدیر
فقط از طریق CLI (`--emergency-recovery-2fa`) و بدون endpoint HTTP ممکن است. حساب غیرفعال حتی با نشست قبلی
رد می‌شود. جزئیات کامل (۴۰ مورد مستند و ۱۱ دمو)، قراردادهای کلاینت آینده، ماتریس گذار وضعیت و ماتریس ردیابی در
[تحویلی‌های فاز ۱۰](docs/phase10-deliverables.fa.md)، [تصمیم ۰۰۱۴](docs/adr/0014-phase10-identity-hardening.md)
و [ماتریس ردیابی فاز ۱۰](docs/phase10-traceability.fa.md) آمده است. مجموعهٔ درخواست‌ها:
[phase10-identity-hardening.http](docs/requests/phase10-identity-hardening.http).

> **سازگاری:** نشست‌های صادرشده پیش از استقرار فاز ۱۰ (بدون اثبات 2FA) برای حساب‌های ممتاز با `401` رد
> می‌شوند و نیازمند ورود مجدد و ثبت عامل هستند. `Admin`/`SuperAdmin` فاقد 2FA فقط `requiresEnrollment`
> می‌گیرند، نه نشست. حساب‌های غیرفعال حتی با JWT/refresh معتبر قبلی رد می‌شوند.

### پیش‌نیازها و نسخه‌ها (فاز ۱۰)

- همان پیش‌نیازهای solution: SDK `10.0.405` (باند `10.0.4xx`)، `net10.0`/C# 14، SQL Server 2022 یا
  LocalDB، ابزار محلی `dotnet-ef` نسخهٔ `10.0.16`، و دسترسی NuGet.
- فاز ۱۰ بستهٔ NuGet جدیدی اضافه نکرده است؛ بسته‌های موجود دست‌نخورده‌اند.
- کلیدهای غیرحساس پیکربندی (بدون مقدار حساس): بخش `SessionCleanup`
  (`Enabled=true`, `RetentionDays=30`, `IntervalHours=24`, `BatchSize=500`) و `DataProtection:KeysPath`.
  همهٔ آن‌ها در `appsettings.json` و `.env.example` آمده‌اند.
- **Migration‌ها:** `20261223115911_AddPhase10IdentityHardening` (جدول‌های `AuditLogs` و
  `TwoFactorChallenges`، ستون‌های `AspNetUsers`، `RefreshSessions.TwoFactorVerifiedAtLogin` و trigger
  `TR_AuditLogs_AppendOnly`) و `20261223150827_AddPhase10ReplayRing` (ستون
  `AspNetUsers.LastAcceptedTwoFactorCodeHashes` (`nvarchar(324)`) برای تشخیص replay کد TOTP).

### restore، migration، اجرا و آزمون (فاز ۱۰)

```powershell
dotnet restore TaskFlow.sln
dotnet build TaskFlow.sln -c Release --no-restore
dotnet ef database update --project src/TaskFlow.Infrastructure --startup-project src/TaskFlow.API --configuration Release --no-build
dotnet run --project src/TaskFlow.API -c Release --no-build --launch-profile http
dotnet test TaskFlow.sln -c Release --no-build
```

ارتقا از `v0.9.0` دادهٔ موجود را حفظ می‌کند؛ نشست‌های قدیمی `TwoFactorVerifiedAtLogin = 0` می‌گیرند و
نشست‌های ممتاز v0.9.0 بدون اثبات 2FA رد می‌شوند (شاهد: `Phase10MigrationUpgradeTests`). مسیر بازگشت
(`Down`) هر دو migration نیز اجرا و بررسی می‌شود. برای Bootstrap اولیهٔ `SuperAdmin`:
`dotnet run --project src/TaskFlow.API -- --bootstrap-superadmin <email>`.

## فاز ۱۱ — آزمون‌های خودکار امنیت و ماتریس مجوز

فاز ۱۱ پوشش آزمون امنیتی را سیستماتیک می‌کند و هر شش حوزهٔ الزامی Brief را با شاهد اجراشده قفل می‌کند:
**Authentication**، **Claims**، **Token Validation**، **Permissions**، **Ownership** و **Failure Cases**.
سه محور مستقلِ **نقش سراسری**، **Permission مؤثر** و **سمت عضویت محلی** در یک ماتریس خودکار
(`SecurityMatrixCases`/`SecurityMatrixTests`، ۶۲۴ ردیف با شناسهٔ پایدار `P11-M-<Role>-<Operation>-<Relationship>`)
پوشش داده می‌شوند؛ انتظارات مستقل و دست‌نویس‌اند و از production تولید نمی‌شوند. دو معیار اصلی پذیرش با شاهد
HTTP + SQL اثبات می‌شوند: **عدم نشت فهرست** (پروژه/کار/عضو با صفحه‌بندی، `totalCount`، جست‌وجو، ترتیب و
جزئیات ۴۰۴) و **عدم تغییر DB هنگام رد** (snapshot قبل/بعد با scope تازه و `AsNoTracking` + موفقیت متناظر).
یک اصلاح واقعی محصول در `ProjectReader` نیز انجام شد: جست‌وجوی `GET /api/projects?search=` روی نام پروژه
(که value object با value converter است) قبلاً ۵۰۰ می‌داد و اکنون با `CHARINDEX` پارامتری‌شده و محدود به
عضویت فعال درست کار می‌کند. جزئیات، ماتریس ردیابی، شواهد شش حوزه و smoke واقعی HTTPS در
[تحویلی‌های فاز ۱۱](docs/phase11-deliverables.fa.md) و مجموعهٔ درخواست‌ها در
[phase11-security-matrix.http](docs/requests/phase11-security-matrix.http) آمده است.

> **سازگاری:** فاز ۱۱ قرارداد عمومی API، schema، migration، `Directory.Packages.props`، workflowها و
> `.gitignore` را تغییر نمی‌دهد و بستهٔ NuGet جدیدی اضافه نمی‌کند. تنها تغییر سورس، اصلاح جست‌وجوی نام پروژه
> در `ProjectReader` است که رفتار مورد انتظار قرارداد فاز ۱ (`search` روی نام/توضیح) را بازمی‌گرداند.

### پیش‌نیازها و نسخه‌ها (فاز ۱۱)

- همان پیش‌نیازهای solution: SDK `10.0.405` (باند `10.0.4xx`)، `net10.0`/C# 14، SQL Server 2022 یا
  LocalDB، ابزار محلی `dotnet-ef` نسخهٔ `10.0.16`، و دسترسی NuGet.
- فاز ۱۱ بستهٔ NuGet جدیدی اضافه نکرده و migration یا کلید پیکربندی تازه‌ای ندارد.
- **SQL ایزوله برای آزمون‌ها:** آزمون‌های یکپارچه/HTTP روی یک instance و DB موقتِ همین اجرا اجرا می‌شوند
  (مثلاً LocalDB `TaskFlowPhase11` با DB `TaskFlow_Tests`) و با متغیرهای محیطی
  `ConnectionStrings__TaskFlowTests` و `ConnectionStrings__TaskFlow` به همان instance/DB اشاره می‌کنند؛
  هیچ DB موجودی reset یا خالی نمی‌شود. مقادیر واقعی اتصال در مخزن قرار نمی‌گیرند.

### restore، اجرا و آزمون (فاز ۱۱)

```powershell
dotnet restore TaskFlow.sln --locked-mode
dotnet build TaskFlow.sln -c Release --no-restore
dotnet test TaskFlow.sln -c Release --no-build --no-restore
dotnet format TaskFlow.sln --verify-no-changes --no-restore
```

اجرای سریع فقط دسته‌های فاز ۱۱:

```powershell
dotnet test tests/TaskFlow.Application.Tests/TaskFlow.Application.Tests.csproj -c Release --no-build --no-restore --filter "FullyQualifiedName~SecurityMatrixTests"
dotnet test tests/TaskFlow.API.Tests/TaskFlow.API.Tests.csproj -c Release --no-build --no-restore --filter "FullyQualifiedName~Phase11"
```

روش کامل اجرای smoke واقعی HTTPS و مشاهدهٔ اثر DB در
[تحویلی‌های فاز ۱۱](docs/phase11-deliverables.fa.md) آمده است.

## فاز ۱۲ — آمادگی تولید و دموی نهایی

فاز ۱۲ سامانه را برای اجرای قابل‌بازبینی در محیط تازه آماده می‌کند: اعتبارسنجی پیکربندی در startup، endpointهای
سلامت، Compose توسعه، مستندات عملیات و دموی نهایی HTTPS. هیچ schema، migration، بستهٔ NuGet، قرارداد عمومی API یا
مدل مجوزی تغییر نکرد.

- **اعتبارسنجی پیکربندی در startup:** `ConnectionStringGuard` + `ConnectionStringOptionsValidator` با
  `ValidateOnStart` (و guard دفاعی هنگام ساخت DbContext) نبود/خالی/نامعتبر بودن `ConnectionStrings:TaskFlow`
  (از جمله `AttachDbFilename`) و گزینه‌های JWT را پیش از پذیرش درخواست متوقف می‌کنند؛ پیام خطا فقط نام کلید را
  می‌گوید. رشتهٔ معتبر با سرور موقتاً غیرقابل‌دسترس باعث شکست startup نمی‌شود.
- **سلامت:** `GET /health/live` (فقط زنده بودن فرایند، بدون DB) و `GET /health/ready` (وابسته به اتصال DB؛
  ۲۰۰ سالم / ۵۰۳ ناسالم) عمومی و حداقلی (`{"status":"Healthy"|"Unhealthy"}`) و بدون افشای connection string/SQL/
  سرور/استثنا. پیاده‌سازی با `IHealthCheck` سفارشی روی `TaskFlowDbContext` و بدون بستهٔ NuGet جدید.
- **خطا، لاگ و audit:** پاسخ ۵۰۰ در Production عمومی است و `traceId` آن با `TraceId` لاگ منطبق است؛ لاگ درخواست
  متد، route template، status، duration و traceId را ثبت می‌کند. آزمون‌های redaction نشان می‌دهند رمز، توکن،
  کوکی، کد 2FA/recovery، ایمیل و connection string در لاگ تشخیصی و `AuditLogs` نشت نمی‌کنند و audit از لاگ
  تشخیصی جداست.
- **Docker و Compose:** `Dockerfile` موجود (sdk `10.0.405` → aspnet `10.0.16`، کاربر non-root `uid=1654`) بدون
  تغییر؛ `compose.yaml` توسعه با پروژهٔ `taskflow-dev`، SQL Server روی `127.0.0.1:14331` با volume پایدار
  (کلید Compose: `taskflow-dev-sql-data`؛ نام واقعی Docker: `taskflow-dev_taskflow-dev-sql-data`)، API روی
  `127.0.0.1:18080`، DNS سرویس `sqlserver,1433`، `depends_on: service_healthy`،
  healthcheck و migration کنترل‌شدهٔ تک‌نمونه در Development (`Database__MigrateOnStartup=true`).
- **CI:** سه job موجود دست‌نخورده؛ فقط گام «Validate compose configuration» (`docker compose config --quiet`) به
  `docker-build` افزوده شد؛ بدون CD یا secret جدید.
- **عملیات:** [راهنمای عملیات](docs/operations-runbook.fa.md) شامل پیش‌بررسی، پشتیبان‌گیری/بازیابی، ترتیب migration
  و rollout، smoke، پایش، معیار توقف پیشنهادی و تصمیم بازگشت؛ [تصمیم ۰۰۱۵](docs/adr/0015-phase12-production-readiness.md).

### پیش‌نیازها و نسخه‌ها (فاز ۱۲)

- همان پیش‌نیازهای solution: SDK `10.0.405`، `net10.0`/C# 14، SQL Server 2022 یا LocalDB، `dotnet-ef 10.0.16`،
  Docker `29.10.1` و Docker Compose `v5.8.1`.
- فاز ۱۲ بستهٔ NuGet، migration یا کلید پیکربندی اجباری تازه‌ای اضافه نکرده است. متغیرهای Compose در
  `.env.example` فقط placeholder دارند: `TASKFLOW_SQL_PASSWORD`، `TASKFLOW_JWT_ACTIVE_KEY_ID`،
  `TASKFLOW_JWT_SIGNING_KEY_0_KID`، `TASKFLOW_JWT_SIGNING_KEY_0_PRIVATE_KEY_PEM`،
  `TASKFLOW_JWT_SIGNING_KEY_0_PUBLIC_KEY_PEM`.
- **SQL ایزوله:** آزمون‌ها و دمو فقط روی instance/DB موقتِ همین اجرا اجرا می‌شوند؛ هیچ DB موجودی reset یا خالی
  نمی‌شود.

### restore، اجرا و آزمون (فاز ۱۲)

```powershell
dotnet restore TaskFlow.sln --locked-mode
dotnet build TaskFlow.sln -c Release --no-restore
dotnet test TaskFlow.sln -c Release --no-build --no-restore
dotnet format TaskFlow.sln --verify-no-changes --no-restore
dotnet tool restore
dotnet ef migrations has-pending-model-changes --project src/TaskFlow.Infrastructure --startup-project src/TaskFlow.API --configuration Release --no-build
dotnet package list --project TaskFlow.sln --vulnerable --include-transitive
```

اجرای فقط دستهٔ فاز ۱۲:

```powershell
dotnet test tests/TaskFlow.API.Tests/TaskFlow.API.Tests.csproj -c Release --no-build --no-restore --filter "FullyQualifiedName~Phase12"
```

اجرای محلی با Compose (پس از تنظیم placeholderها در `.env` محلی یا محیط شل):

```powershell
docker compose -f compose.yaml up -d --build
docker compose -f compose.yaml ps
# GET http://127.0.0.1:18080/health/live و /health/ready
docker compose -f compose.yaml down
```

روش کامل دموی نهایی HTTPS (۳۰/۳۰ بررسی) و شواهد در [تحویلی‌های فاز ۱۲](docs/phase12-deliverables.fa.md) و
نمونهٔ درخواست‌ها در [phase12-final-demo.http](docs/requests/phase12-final-demo.http) آمده است.

## نگاشت اشیاء با Mapster (فاز ۷)

نگاشت‌های دستی تکراری (`From` روی Responseها، ساخت دستی `PagedResult<...>` و Commandها) با **Mapster**
جایگزین شدند. پیکربندی‌ها صریح‌اند: `ApplicationMappingConfig` (Domain→DTO و `PagedResult`) در
`src/TaskFlow.Application/Common/Mapping/` و `ApiMappingConfig` (DTO→Response و Request→Command) در
`src/TaskFlow.API/Mapping/`. `TypeAdapterConfig` به‌صورت singleton از اسکن `IRegister`ها ساخته می‌شود و
`GlobalSettings` استفاده نمی‌شود. `RowVersion` هرگز در Response ظاهر نمی‌شود (`ETag` فقط با
`ETagHelper.Format` ساخته می‌شود) و شناسه‌های مسیر/`ExpectedRowVersion` هرگز از body نگاشت نمی‌شوند؛
Controller آن‌ها را صریحاً با `with` روی Command قرار می‌دهد. projectionهای EF Core در Infrastructure
عمداً دستی ماندند. جزئیات در [تصمیم ۰۰۱۱](docs/adr/0011-adopt-mapster-for-explicit-object-mapping.md).

## پیش‌نیازها

- SDK نسخهٔ `10.0.405` یا patch جدیدتر در همان باند `10.0.4xx` مطابق `global.json`؛ هدف `net10.0` و C# 14.
- SQL Server 2022 محلی یا LocalDB روی ویندوز. EF Core و ابزار محلی `dotnet-ef` نسخهٔ `10.0.16` هستند.
- MediatR نسخهٔ `12.5.0` (Apache-2.0) برای CQRS؛ نسخه‌های ۱۳+ که RPL-1.5/مجوز تجاری دارند استفاده نشده‌اند.
- FluentValidation و `FluentValidation.DependencyInjectionExtensions` نسخهٔ `12.2.0` برای اعتبارسنجی درخواست‌ها؛ بسته‌های Microsoft نسخهٔ `10.0.16` هستند و `dotnet package list --vulnerable --include-transitive` آسیب‌پذیری گزارش نمی‌کند.
- احراز هویت JWT با `Microsoft.AspNetCore.Authentication.JwtBearer` نسخهٔ `10.0.16` و
  `Microsoft.IdentityModel.JsonWebTokens` / `Microsoft.IdentityModel.Tokens` نسخهٔ `8.19.2`؛ کلیدهای امضا
  در مخزن نیستند.
- فرستندهٔ SMTP برای ایمیل تأیید و بازنشانی رمز: بخش `Smtp` (`Host`، `Port` پیش‌فرض ۵۸۷، `Username`، `Password`، `From`) در User Secrets یا متغیر محیطی؛ بدون آن توکن تأیید ایمیل ارسال نمی‌شود.
- Moq نسخهٔ `4.21.0` (BSD-3-Clause) فقط برای تست‌های لایهٔ Application؛ هیچ وابستگی زمان اجرا اضافه نمی‌کند.
- پیکربندی RBAC: کلید غیرحساس `Rbac:MaxGrantLifetimeDays` (پیش‌فرض ۳۰، بازهٔ مجاز ۱ تا ۳۶۵) در `appsettings.json`
  یا متغیر محیطی `Rbac__MaxGrantLifetimeDays`. فاز ۶ هیچ بستهٔ NuGet جدیدی اضافه نکرده است.
- فاز ۷ بسته‌های `Mapster` و `Mapster.DependencyInjection` نسخهٔ `10.0.16` (MIT) را برای نگاشت اشیاء
  اضافه می‌کند ([تصمیم ۰۰۱۱](docs/adr/0011-adopt-mapster-for-explicit-object-mapping.md))؛ کلید پیکربندی تازه‌ای ندارد و Migration تازه `AddProjectMembersAndTasks` است.
- دسترسی به NuGet برای بازیابی ابزار و وابستگی‌ها. نسخه‌های بسته‌ها در `Directory.Packages.props` ثبت شده‌اند.
- CI و Docker: GitHub Actions روی `ubuntu-latest` با SQL Server `mcr.microsoft.com/mssql/server:2022-CU28-GDR1-ubuntu-22.04`، ایمیج‌های `mcr.microsoft.com/dotnet/sdk:10.0.405` و `mcr.microsoft.com/dotnet/aspnet:10.0.16`، و Docker Engine 29.10.1 (محلی).
- فاز ۱۰ کلیدهای غیرحساس `SessionCleanup` (`Enabled`, `RetentionDays=30`, `IntervalHours=24`, `BatchSize=500`) و `DataProtection:KeysPath` و Migration‌های `AddPhase10IdentityHardening`/`AddPhase10ReplayRing` را اضافه می‌کند؛ بستهٔ NuGet جدیدی ندارد.
- فاز ۱۱ بستهٔ NuGet، migration یا کلید پیکربندی تازه‌ای ندارد؛ آزمون‌های یکپارچه روی SQL موقت ایزوله اجرا می‌شوند (بخش فاز ۱۱).
- فاز ۱۲ بستهٔ NuGet، migration یا کلید اجباری تازه‌ای ندارد؛ متغیرهای Compose در `.env.example` فقط placeholder
  هستند و endpointهای `/health/live` و `/health/ready` بدون احراز هویت و حداقلی‌اند (بخش فاز ۱۲).

## اجرای محلی از ریشهٔ solution

نمونه برای PowerShell و LocalDB است. اگر SQL Server دیگری دارید، نام سرور و روش احراز هویت را عوض کنید. از حساب محدود توسعه استفاده کنید. مقدار واقعی اتصال را در فایل‌های مخزن قرار ندهید.

```powershell
dotnet --version
dotnet tool restore
dotnet restore TaskFlow.sln
dotnet build TaskFlow.sln -c Release --no-restore

$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet user-secrets set 'ConnectionStrings:TaskFlow' 'Server=(localdb)\MSSQLLocalDB;Database=TaskFlow;Trusted_Connection=True;TrustServerCertificate=True' --project src/TaskFlow.API
# پیش از اجرا، بخش «پیکربندی JWT و کلید امضا (فاز ۴)» را یک‌بار اجرا کنید؛ نبود کلید امضا startup را متوقف می‌کند.
dotnet ef database update --project src/TaskFlow.Infrastructure --startup-project src/TaskFlow.API --configuration Release --no-build
dotnet run --project src/TaskFlow.API -c Release --no-build --launch-profile http
```

برنامه پیش از پذیرش درخواست، connection string و گزینه‌های JWT را اعتبارسنجی می‌کند؛ بدون کلید امضای معتبر (بخش بعدی) `dotnet run` در startup با پیامی که فقط نام کلید را می‌گوید متوقف می‌شود. در Bash برای تعیین محیط از `export ASPNETCORE_ENVIRONMENT=Development` استفاده کنید. به‌جای User Secrets می‌توانید متغیرهای محیطی `ConnectionStrings__TaskFlow` و `ConnectionStrings__TaskFlowTests` را تنظیم کنید. `.env.example` الگو است؛ برنامه `.env` را خودکار نمی‌خواند.

### پیکربندی JWT و کلید امضا (فاز ۴)

بخش `Jwt` در `appsettings.json` فقط مقادیر غیرحساس دارد (`Issuer`، `Audience`،
`AccessTokenLifetimeSeconds=600`، `ClockSkewSeconds=30`، `ActiveKeyId`، `MapInboundClaims=false`،
`NameClaimType=name`، `RoleClaimType=role`، `IncludeErrorDetails=false`). **هیچ کلید خصوصی یا عمومی
واقعی در مخزن نیست.** `NameClaimType`/`RoleClaimType` نقشه‌برداری `ClaimsPrincipal` را تعیین می‌کنند؛ از فاز ۵
توکن `name`، `role` و Claimهای تأییدشده را نیز حمل می‌کند و `JwtOptionsValidator` این دو مقدار را با
ثابت‌های متمرکز بررسی می‌کند. یک جفت کلید RSA ۲۰۴۸ بیتی بسازید و فقط در User Secrets یا متغیر محیطی قرار دهید:

```powershell
$rsa = [System.Security.Cryptography.RSA]::Create(2048)
$priv = $rsa.ExportPkcs8PrivateKeyPem()
$pub  = $rsa.ExportSubjectPublicKeyInfoPem()
dotnet user-secrets set 'Jwt:SigningKeys:0:Kid' 'taskflow-dev-1' --project src/TaskFlow.API
dotnet user-secrets set 'Jwt:SigningKeys:0:Algorithm' 'RS256' --project src/TaskFlow.API
dotnet user-secrets set 'Jwt:SigningKeys:0:PrivateKeyPem' $priv --project src/TaskFlow.API
dotnet user-secrets set 'Jwt:SigningKeys:0:PublicKeyPem' $pub --project src/TaskFlow.API
dotnet user-secrets set 'Jwt:SigningKeys:0:IsActive' 'true' --project src/TaskFlow.API
```

در محیط عملیاتی همین مقادیر را با متغیرهای محیطی (جداکنندهٔ `__`، مانند
`Jwt__SigningKeys__0__PrivateKeyPem`) یا یک secret store تأمین کنید. `JwtOptionsValidator` با
`ValidateOnStart` پیکربندی نامعتبر را پیش از سرویس‌دهی رد می‌کند: نبود Issuer/Audience/کلید، کلید نامعتبر/کوتاه‌تر از ۲۰۴۸ بیت، نبود یا تعدد کلید فعال، عدم تطابق `ActiveKeyId`، `Kid` تکراری، الگوریتم غیر `RS256`، عدم تطابق جفت‌کلید عمومی/خصوصی کلید فعال، وجود کلید خصوصی در PEM عمومی، `MapInboundClaims=true`، `IncludeErrorDetails=true` و بازهٔ نامعتبر عمر/skew. PEM با `\n` تحت‌اللفظی نیز نرمال‌سازی می‌شود تا مقادیر سبک `.env` کار کنند. `.env.example` فقط placeholder دارد.

در Development: [Swagger UI](http://localhost:5025/swagger) · [OpenAPI JSON](http://localhost:5025/openapi/v1.json) · [نمونه درخواست‌ها](docs/requests/projects.http)

## دموی ورود و Bearer (فاز ۴)

1. `POST /api/auth/register` و سپس `POST /api/auth/confirm-email` را اجرا کنید (یا از حساب تأییدشدهٔ
   موجود استفاده کنید). تأیید ایمیل و بازنشانی رمز به فرستندهٔ SMTP نیاز دارند (بخش `Smtp`؛ جزئیات در تحویلی‌های فاز ۳).
2. `POST /api/auth/login` با `{ "email": "...", "password": "..." }` پاسخ `200` و بدنهٔ
   `{ "accessToken": "...", "tokenType": "Bearer", "expiresAtUtc": "..." }` می‌دهد. اعتبارنامهٔ نامعتبر
   `401` با `application/problem+json` و کد `auth.denied` است.
3. `GET /api/me` را با هدر `Authorization: Bearer <accessToken>` بخوانید؛ پاسخ `200` و
   `{ "userId": "...", "userName": "...", "isAuthenticated": true, "roles": [...], "claims": [...] }` است
   (جزئیات در فاز ۵). بدون توکن یا با توکن نامعتبر/منقضی/دست‌کاری‌شده `401` با
   `application/problem+json` و کد `auth.unauthorized` می‌گیرید.
4. از فاز ۶ مسیرهای `/api/projects` احراز هویت و Permission لازم دارند: بدون توکن `401` و با توکن معتبرِ
   بدون دسترسی `403` برمی‌گردد. مسیرهای `/api/auth` همچنان عمومی‌اند. نمونهٔ کامل درخواست‌ها (شامل
   سناریوهای منفی) در [docs/requests/auth.http](docs/requests/auth.http) است.

## دموی RBAC و Grant موقت (فاز ۶)

1. یک حساب تأییدشدهٔ موجود بسازید (ثبت‌نام + تأیید ایمیل). سپس یک‌بار `SuperAdmin` را با CLI bootstrap
   فعال کنید (بدون رمز پیش‌فرض و بدون Endpoint عمومی):

   ```powershell
   dotnet run --project src/TaskFlow.API -c Release --no-build -- --bootstrap-superadmin operator@example.com
   ```

   اجرای دوباره با کد `bootstrap.already_initialized` رد می‌شود؛ حساب باید فعال و تأییدشده باشد.
2. با آن حساب وارد شوید (`POST /api/auth/login`) و توکن را در `Authorization: Bearer <accessToken>` بگذارید.
   `GET /api/admin/roles` شش نقش و `GET /api/admin/permissions` پانزده Permission را نشان می‌دهد.
3. با `PUT /api/admin/users/{userId}/roles/{roleId}` نقش عادی (مثلاً `Viewer`) را به یک کاربر عادی بدهید و
   با `DELETE` همان مسیر آن را بردارید. تصمیم‌ها بلافاصله با همان توکن قبلی تغییر می‌کنند.
4. `GET /api/me/permissions` قابلیت‌های سراسری فعلی کاربر را برمی‌گرداند و با Snapshot نقش‌ها در `/api/me`
   یکی نیست.
5. Grant موقت با `POST /api/admin/users/{userId}/grants` (`permissionCode`، `reason`، `expiresAtUtc` با
   Offset صفر و در آینده) ساخته می‌شود. در فاز ۶ Step-up واقعی وجود نداشت و پیاده‌سازی تولیدی
   `IPrivilegedAssurance` همیشه رد می‌کرد؛ از فاز ۱۰ `IPrivilegedAssurance` واقعی
   (`SessionTwoFactorAssurance`) ثبت شده و این مسیر فقط با نشستی که پس از تکمیل 2FA ساخته شده مجاز است
   (وگرنه `403 privileged.step_up_required`). سناریوی کامل در `RbacGrantApiTests` با آداپتور تستی هم
   پوشش داده شده است. نمونهٔ درخواست‌ها در
   [docs/requests/phase06-rbac.http](docs/requests/phase06-rbac.http) است.

## دموی عضویت پروژه و مجوز کار (فاز ۷)

1. سه حساب تأییدشده بسازید (مدیر، کارمند، غیرعضو). با `SuperAdmin` نقش سراسری `ProjectManager` را به مدیر
   و `Employee` را به کارمند بدهید.
2. مدیر با `POST /api/projects` دو پروژهٔ `P` و `Q` می‌سازد؛ سازنده در هر دو `ProjectManager` فعال محلی
   می‌شود.
3. مدیر کارمند را با `POST /api/projects/{P}/members` (`responsibility=Employee`) فقط به `P` اضافه می‌کند.
4. مدیر در `P` دو کار می‌سازد: `TaskA` واگذار به کارمند و `TaskB` بی‌مسئول؛ و در `Q` کار `TaskQ` را.
5. کارمند با `GET /api/projects/{P}/tasks/{TaskA}` و `ETag` را می‌گیرد و با
   `PUT .../tasks/{TaskA}/status` وضعیت را عوض می‌کند → `204`.
6. کارمند `TaskB` را با `ETag` معتبر تغییر می‌دهد → `403` و داده/نسخه ثابت؛ `GET .../P/tasks/{TaskQ}` →
   `404`؛ فهرست/جست‌وجو/`totalCount` فقط `TaskA` را نشان می‌دهد.
7. غیرعضو با `GET /api/projects/{P}` → `404`. مدیر ابتدا `TaskA` را با ETag تازه تکمیل و سپس کارمند را غیرفعال می‌کند؛ همان JWT کارمند دیگر به `P`
   دسترسی ندارد (`404`) ولی `GET /api/me` همچنان `200` است.

نمونهٔ کامل درخواست‌ها (شامل `428`/`412` و `409`) در
[docs/requests/phase07-resource-authorization.http](docs/requests/phase07-resource-authorization.http) است.

## دموی Access Version و تازگی JWT (فاز ۸)

1. پیش‌نیاز: کاربر عادی نباید از قبل نقش `roleId` را داشته باشد (وگرنه `409`) و برای مرحلهٔ عضویت باید
   عضو فعال `projectId` باشد. برای غیرفعال‌سازی عضویت از توکن `ProjectManager` استفاده کنید (`Admin`
   مجوز bypass عضویت ندارد). برای دیکود JWT از اسکریپت PowerShell داخل فایل HTTP استفاده کنید و توکن را
   هرگز به سایت‌های بیرونی نسپارید.
2. با کاربر عادی `POST /api/auth/login` بزنید و `accessToken` را در `jwtA` بگذارید؛ در payload، claim
   `access_version` (مثلاً `"1"`) را ببینید.
3. `GET /api/me` و `GET /api/projects/{id}` با `jwtA` → `200`.
4. با مدیر نقش یا Permission نقش کاربر را عوض کنید (`PUT /api/admin/users/{id}/roles/{roleId}` یا
   `DELETE /api/admin/roles/{roleId}/permissions/{code}`؛ نقش‌های seed شده همهٔ Permissionهای سقف خود را
   دارند، پس `PUT` کدِ از قبل نگاشت‌شده `409` می‌دهد و `DELETE` مسیر قابل اجراست).
5. همان `jwtA` را دوباره بفرستید → `401 auth.unauthorized` (نه `403`).
6. ورود مجدد → `jwtB` با `access_version` جدید؛ `/api/me` → `200` و عملیات بدون مجوز → `403`.
7. عضویت پروژه را غیرفعال کنید → `jwtB` کهنه می‌شود (`401`)؛ ورود مجدد → `404` محلی.
8. Grant موقت بسازید و زمان را از انقضا بگذرانید → JWT معتبر (`/api/me` 200) اما عملیات `403`.
   توجه: از فاز ۱۰ ساخت Grant به نشست تأییدشده با 2FA نیاز دارد (`SessionTwoFactorAssurance`)؛ در نبود آن
   `403 privileged.step_up_required` می‌دهد. سناریوی کامل در `RbacGrantApiTests` با آداپتور تستی پوشش داده شده است.

نمونهٔ کامل درخواست‌ها در
[docs/requests/phase08-end-to-end-security.http](docs/requests/phase08-end-to-end-security.http) است.

## دموی چرخش Refresh Token و مدیریت نشست (فاز ۹)

1. پیش‌نیاز: API در Development با کلید امضای RS256 معتبر و دیتابیس مهاجرت‌شده اجرا شود؛ یک کاربر
   تأییدشدهٔ عادی موجود باشد. چون cookie با `Secure` صادر می‌شود، در مرورگر باید روی HTTPS باشد؛ در
   REST client محلی کوکی را دستی در هدر `Cookie` بفرستید و `Secure` را غیرفعال نکنید.
2. `GET /api/auth/csrf` → مقدار `csrfToken` را در متغیر `csrfToken` بگذارید (cookie `__Secure-tf_csrf` نیز ست
   می‌شود).
3. `POST /api/auth/login` با هدر `X-CSRF-TOKEN: {{csrfToken}}` → `200` با `accessToken` و
   `Set-Cookie: __Secure-tf_refresh=...`؛ در payload JWT، claim `sid` را ببینید.
4. `GET /api/me` با `Authorization: Bearer {{accessToken}}` → `200`.
5. `POST /api/auth/refresh` با cookie refresh + هدر `X-CSRF-TOKEN` → `200` با `accessToken` تازه و cookie
   جایگزین؛ `sid` و `access_version` ثابت می‌مانند.
6. **reuse:** همان cookie قدیمی را دوباره به `POST /api/auth/refresh` بفرستید → `401 auth.unauthorized` و
   ابطال کل خانواده؛ سپس cookie جدید هم `401` می‌گیرد.
7. `POST /api/auth/logout` → `204` و حذف cookie؛ `POST /api/auth/logout-all` با Bearer → `204` و ابطال
   همهٔ نشست‌ها + افزایش `AccessVersion`.

نمونهٔ کامل درخواست‌ها در
[docs/requests/phase09-refresh-token-rotation.http](docs/requests/phase09-refresh-token-rotation.http) است.

## دموی سخت‌سازی هویت و 2FA (فاز ۱۰)

1. پیش‌نیاز: API در Development با کلید امضای RS256 معتبر و دیتابیس مهاجرت‌شده اجرا شود؛ یک کاربر عادی
   تأییدشده و یک مدیر (`Admin`/`SuperAdmin`) موجود باشد. همهٔ درخواست‌های cookie‌محور هدر `X-CSRF-TOKEN`
   را از `GET /api/auth/csrf` می‌گیرند.
2. **ورود بدون 2FA:** `POST /api/auth/login` برای کاربر عادی بدون 2FA → `200 { status: "authenticated", ... }`
   + cookie refresh؛ رویداد `auth.login.succeeded`.
3. **ثبت اجباری مدیر:** `POST /api/auth/login` مدیر فاقد 2FA → `200 { status: "requiresEnrollment", challengeToken }`
   (بدون نشست)؛ سپس `POST /api/auth/2fa/enroll/begin` → `{ sharedKey, authenticatorUri }` و
   `POST /api/auth/2fa/enroll/confirm` با کد Authenticator → `200 { accessToken, recoveryCodes }` + cookie.
4. **ورود دومرحله‌ای:** `POST /api/auth/login` مدیر دارای 2FA → `requiresTwoFactor`؛ سپس
   `POST /api/auth/login/2fa` با `{ challengeToken, code }` → `200 authenticated` + cookie. کد نامعتبر →
   `401 auth.denied` و افزایش `Attempts`.
5. **کد بازیابی:** `POST /api/auth/login/2fa` با `{ challengeToken, code: "<recovery-code>" }` → نشست جدید،
   چرخش `SecurityStamp`، `AccessVersion + 1` و ابطال نشست‌های قبلی؛ همان کد دوباره → `401`.
6. **خاموش‌کردن 2FA اجباری:** `POST /api/auth/2fa/disable` برای مدیر → `403 twofactor.mandatory`.
7. **غیرفعال‌سازی:** `POST /api/admin/users/{userId}/deactivate` (Bearer) → `204`؛ سپس JWT قدیمی و refresh
   قدیمی هدف `401` می‌گیرند و ورود مجدد `401 auth.denied`. `POST /api/admin/users/{userId}/reactivate` →
   `204` و نشست قبلی هرگز احیا نمی‌شود.
8. **پاک‌سازی نشست:** اجرای `ISessionCleanupService.RunOnceAsync` یا انتظار `SessionCleanupHostedService`
   نشست‌های منقضی‌شده پس از مهلت نگهداری را حذف می‌کند؛ `AuditLogs` و کاربران دست‌نخورده می‌مانند.
9. **بازیابی اضطراری CLI:**
   `dotnet run --project src/TaskFlow.API -- --emergency-recovery-2fa <email> --reason "<text>"` و تایپ
   `YES`؛ مجوز ثبت مجدد یک‌بارمصرف روی کنسول چاپ می‌شود (فقط برای اپراتور تعاملی).
10. **Audit فقط‌افزودنی:** تلاش برای `UPDATE`/`DELETE` روی `AuditLogs` (از EF یا SQL خام) با
    `InvalidOperationException("AuditLogs is append-only.")` یا خطای trigger (`THROW 51000`) رد می‌شود.

نمونهٔ کامل درخواست‌ها در
[docs/requests/phase10-identity-hardening.http](docs/requests/phase10-identity-hardening.http) است.

## دموی ماتریس امنیت و شواهد فاز ۱۱

1. **پیش‌نیاز:** API در Development با کلید امضای RS256 و دیتابیس مهاجرت‌شده روی SQL موقت ایزوله اجرا شود؛
   دو پروژه با دادهٔ قابل‌مشاهده و مخفی، یک مدیر محلی و چند عضو با سمت‌های متفاوت بسازید.
2. **ماتریس نقش × عملیات × رابطه:** `dotnet test ... --filter "FullyQualifiedName~SecurityMatrixTests"`
   هر ۶۲۴ ردیف را با انتظار مستقل اجرا می‌کند؛ کنترل‌های یکتایی شناسه، پوشش کامل enum، اجتماع نقش‌ها و
   «Admin بدون قابلیت کسب‌وکار» نیز در همان کلاس‌اند.
3. **عدم نشت فهرست:** با EmployeeA فهرست کارها/پروژه‌ها را صفحه‌به‌صفحه بخوانید؛ فقط رکوردهای مجاز با ترتیب
   `CreatedAtUtc DESC, Id ASC` و `totalCount` درست برمی‌گردند، جست‌وجوی عنوان/نام مخفی نتیجهٔ خالی می‌دهد و
   جزئیات رکورد مخفی `404` است؛ شاهد مثبت: مدیر همان رکوردها را می‌بیند.
4. **عدم تغییر DB هنگام رد:** تلاش EmployeeA برای تغییر کار همکار → `403 resource.forbidden` و snapshot
   قبل/بعد (فیلدها، `RowVersion`، تعدادها) بدون تغییر؛ همان عملیات روی کار خودش با گذار مجاز `204` می‌شود.
5. **مرزهای دسترسی:** Viewer محلی حتی با قابلیت سراسری `ProjectManager` روی `GET .../members`، `PUT` و
   `DELETE` پروژه `403 resource.forbidden` می‌گیرد؛ `ProjectManager` سراسری که فقط عضو محلی Employee است یا
   غیرعضو است به‌ترتیب `403` و `404 project.not_found` می‌گیرد؛ ناشناس `401`.
6. **شکست کنترل‌شده (قرمز → سبز):** `GET /api/projects?search=<نام>` پیش از اصلاح ۵۰۰ می‌داد؛ اکنون با
   `CHARINDEX` پارامتری‌شده و محدود به عضویت فعال `200` با نتیجهٔ درست می‌دهد.

نمونهٔ کامل درخواست‌ها در
[docs/requests/phase11-security-matrix.http](docs/requests/phase11-security-matrix.http) است.

## دموی نهایی فاز ۱۲ — سلامت، 2FA، مجوز، تعارض نسخه و ابطال نشست

دموی نهایی روی HTTPS واقعی (Kestrel + گواهی موقت) و SQL ایزوله اجرا می‌شود و ۳۰ بررسی دارد؛ نمونهٔ درخواست‌ها در
[phase12-final-demo.http](docs/requests/phase12-final-demo.http) و شواهد کامل در
[تحویلی‌های فاز ۱۲](docs/phase12-deliverables.fa.md) است:

برای اجرای محلی دمو روی HTTPS (گواهی توسعهٔ `localhost`، پورت `7444`):

```powershell
dotnet dev-certs https --trust   # یک‌بار؛ گواهی محلی localhost را می‌سازد/اعتماد می‌کند
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --project src/TaskFlow.API -c Release --no-build --no-launch-profile --urls "https://localhost:7444"
```

سپس درخواست‌های `docs/requests/phase12-final-demo.http` را با `@baseUrl = https://localhost:7444` اجرا کنید.
کوکی‌های `__Secure-tf_refresh` و `__Secure-tf_csrf` فقط روی HTTPS کار می‌کنند؛ هر POST کوکی‌محور باید علاوه بر
`X-CSRF-TOKEN` کوکی `__Secure-tf_csrf` را هم بفرستد (در `.http` آمده است).

**آماده‌سازی چهار کاربر دمو (روی DB ایزوله):**

1. چهار حساب تأییدشده بسازید: `Admin`، `ProjectManager`، `Employee A` و `Employee B` — با `POST /api/auth/register`
   و سپس `POST /api/auth/confirm-email` (نیازمند `Smtp`؛ بخش فاز ۴) یا هر حساب تأییدشدهٔ موجود.
2. روی حساب `Admin` یک‌بار Bootstrap را اجرا کنید: `dotnet run --project src/TaskFlow.API -- --bootstrap-superadmin <admin-email>`
   (دموی فاز ۶؛ بدون رمز پیش‌فرض و بدون Endpoint عمومی). این حساب نقش `SuperAdmin` می‌گیرد.
3. هر چهار حساب وارد شوند و `userId` خود را از `GET /api/me` بردارید؛ `Admin` پیش از آن 2FA را طبق policy فعال
   می‌کند (گام‌های ۴ تا ۶ `.http`). `employeeAId`/`employeeBId` را در `.http` جای‌گذاری کنید.
4. با توکن `Admin` (نقش `SuperAdmin`) نقش‌ها را بدهید: `GET /api/admin/roles` برای `roleId`ها و
   `PUT /api/admin/users/{userId}/roles/{roleId}` برای نقش‌های `ProjectManager` (مدیر) و `Employee` (کارمند A و B).
   تغییر نقش خودِ کاربر مجاز نیست (`rbac.self_operation`)؛ بنابراین حساب `Admin` با نقش `SuperAdmin` می‌ماند و
   انتظار گام ۷ `.http` هم `roles: ["SuperAdmin", ...]` است. هارنس شاهد، همین چهار کاربر را مستقیم با `UserManager`
   در DB موقت و ایزولهٔ خودش seed کرد (خارج از مخزن؛ بدون رمز واقعی).

1. `GET /health/live` و `GET /health/ready` → `200 {"status":"Healthy"}` (بدون جزئیات داخلی)؛ در قطع DB فقط
   `ready` به `503` می‌رود و `live` سالم می‌ماند.
2. ورود `Admin` → `requiresEnrollment` → `2fa/enroll/begin` → کد TOTP → `2fa/enroll/confirm` (2FA طبق policy)؛
   سپس `GET /api/me` و بررسی claimهای توکن (`sub`، `jti`، `access_version`، `sid`، `iss`، `aud`، `role`).
3. `ProjectManager` پروژه/عضو/کار می‌سازد؛ `Employee A` فهرست محدود (`totalCount=1`) می‌بیند، کار خود را با
   `If-Match` تغییر می‌دهد (`204`)، با ETag کهنه `412 task.version_mismatch` می‌گیرد، و روی کار همکار
   `403 resource.forbidden` می‌گیرد در حالی که DB بدون تغییر است.
4. ناشناس `401`، پروژهٔ ناموجود/غیرعضو `404 project.not_found`؛ چرخش refresh و ابطال خانواده پس از reuse
   (`401 auth.unauthorized`)؛ logout و `401` شدن access token قبلی؛ رمز غلط `401 auth.denied` با `traceId`
   منطبق بر ردیف `AuditLogs`.

## دموی CRUD و قرارداد عمومی

1. `POST /api/projects` با `{"name":"Migration","description":"Pilot"}` پاسخ `201`، شناسهٔ پروژه و هدر `Location` می‌دهد. نام پس از trim باید ۱ تا ۱۵۰ نویسه باشد. توضیح اختیاری و حداکثر ۲۰۰۰ نویسه است.
2. آدرس `Location` را با `GET` بخوانید. پاسخ شامل `id`، `name`، `description` و `createdAtUtc` است. مقدار هدر `ETag` را با کوتیشن‌ها کپی کنید. `rowVersion` در JSON عمومی نیست.
3. `GET /api/projects?offset=0&pageSize=20` فیلدهای `items`، `offset`، `pageSize` و `totalCount` را برمی‌گرداند. `offset` تعداد رکوردهای ردشده است، نه شمارهٔ صفحه. پیش‌فرض آن صفر و `pageSize` پیش‌فرض ۲۰ با بازهٔ ۱ تا ۱۰۰ است. ترتیب: `CreatedAtUtc DESC, Id ASC`. برای ۲۰ مورد بعدی `offset=20` بفرستید. کلاینت قدیمی باید `page` را با `offset=(page-1)*pageSize` جایگزین کند.
4. `PUT /api/projects/{id}` با `{"name":"Migration v2","description":null}` و هدر `If-Match` برابر ETag مرحلهٔ دوم، `204` می‌دهد. با نسخهٔ قبلی دوباره ویرایش کنید تا `412` بگیرید. نبود هدر `428` و مقدار غیرقابل‌خواندن `400` می‌دهد.
5. پروژه را دوباره `GET` کنید و ETag تازه را در `If-Match` درخواست `DELETE /api/projects/{id}` بفرستید. نتیجه `204` و دریافت بعدی `404` است.

خطاهای دامنه/کاربردی و پاسخ‌های `401`/`403`/`429` با `application/problem+json`، کد پایدار `code` و شناسهٔ `traceId` گزارش می‌شوند. نمونه: `offset=-1` با `400` و `paging.offset.invalid` رد می‌شود. پاسخ‌های سطح چارچوب (مثلاً `404` مسیر ناموجود یا `405`) ممکن است بدنهٔ ProblemDetails نداشته باشند.

## آزمون‌ها

بعد از build، در ترمینال دیگری از ریشه اجرا کنید. دو مجموعهٔ اول به SQL Server نیاز ندارند:

```powershell
dotnet test tests/TaskFlow.Domain.Tests -c Release --no-build
dotnet test tests/TaskFlow.Application.Tests -c Release --no-build
dotnet test tests/TaskFlow.API.Tests -c Release --no-build --filter 'FullyQualifiedName~TestDatabaseGuardTests|FullyQualifiedName~OpenApiDocumentTests|FullyQualifiedName~JwtApiTests|FullyQualifiedName~JwtTokenServiceTests|FullyQualifiedName~JwtOptionsValidatorTests|FullyQualifiedName~CurrentUserTests'
```

**هشدار: تست‌های یکپارچه جدول Projects دیتابیس تست را پاک می‌کنند.** فقط روی نمونهٔ محلی و دورریختنی کار کنید. نخستین اجرا در صورت نبود دیتابیس، `TaskFlow_Tests` را با migration واقعی می‌سازد؛ اگر دیتابیس موجود باشد، محافظ نام دقیق `TaskFlow_Tests` و ناسازگاری تاریخچهٔ migration را بررسی می‌کند. هر دو کلید اتصال باید تنظیم شده باشند. حساب تست را به دیتابیس تست محدود کنید. اتصال فایل با `AttachDbFilename` مجاز نیست.

تست‌های رقابت (`ResourceConcurrencyApiTests`) به دسترسی `VIEW SERVER STATE` (یا `VIEW SERVER PERFORMANCE STATE` در SQL Server 2022+) برای خواندن DMV نیاز دارند؛ در نبود این دسترسی صریحاً شکست می‌خورند و fallback ندارند.

```powershell
dotnet user-secrets set 'ConnectionStrings:TaskFlowTests' 'Server=(localdb)\MSSQLLocalDB;Database=TaskFlow_Tests;Trusted_Connection=True;TrustServerCertificate=True' --project src/TaskFlow.API
dotnet test TaskFlow.sln -c Release --no-build
dotnet format TaskFlow.sln --verify-no-changes --no-restore
dotnet package list --project TaskFlow.sln --vulnerable --include-transitive
```

آزمون‌های RBAC شامل کاتالوگ/سقف نقش‌ها، قواعد واگذاری، سرویس تصمیم، Grant موقت (انقضا/ابطال/تمدید/
هم‌زمانی)، محافظت از آخرین `SuperAdmin`، Bootstrap و seed/migration هستند. برای جزئیات به
[تحویلی‌های فاز ۶](docs/phase06-deliverables.fa.md) مراجعه کنید.

آزمون‌های فاز ۷ شامل ماتریس `ResourceAccessRules`، policy پویا (صحیح/خراب/ناشناخته)، سناریوی دو پروژه
با نقش‌های محلی/سراسری، عدم نشت فهرست/`totalCount`، `If-Match` (`428`/`412`)، `409` وابستگی، لغو عضویت
با همان JWT و رقابت واقعی با context/connection مستقل است. برای جزئیات به
[تحویلی‌های فاز ۷](docs/phase07-deliverables.fa.md) مراجعه کنید.

آزمون‌های فاز ۸ شامل اعتبارسنجی شکل `access_version` (۲۰ تست Application)، JWT/freshness واقعی
(`AccessVersionJwtApiTests`)، سناریوهای سرتاسری ابطال (`AccessVersionE2eApiTests`)، هم‌زمانی
(`AccessVersionConcurrencyApiTests`) و خطای زیرساخت (`AccessVersionInfrastructureFailureApiTests`) هستند.
مجموع تست‌های پروژه پس از فاز ۸: **۶۴۵** (Domain 96، Application 312، API 237). برای جزئیات به
[تحویلی‌های فاز ۸](docs/phase08-deliverables.fa.md) مراجعه کنید.

آزمون‌های فاز ۹ شامل مدل نشست/توکن در Domain (`RefreshSessionTests`، `RefreshTokenTests`)، شکل `sid` در
Application (`SessionIdClaimValidatorTests`) و آزمون‌های API/سرتاسری (از جمله `RefreshOptionsValidatorTests`، چرخش،
reuse، رقابت دو refresh، logout/logout-all، CSRF، ویژگی‌های cookie و CORS)
هستند. نتیجهٔ دقیق و تعداد تست‌های فاز ۹ در گزارش نهایی ثبت می‌شود؛ برای جزئیات به
[تحویلی‌های فاز ۹](docs/phase09-deliverables.fa.md) مراجعه کنید.

آزمون‌های فاز ۱۰ شامل مدل‌های Domain (`TwoFactorChallengeTests`، `AuditLogTests`)، سیاست/اعتبارسنجی و
Handlerهای Application (`TwoFactorPolicyTests`، `TwoFactorValidatorTests`،
`DeactivateAccountCommandHandlerTests`، `ReactivateAccountCommandHandlerTests`) و مجموعهٔ API/سرتاسری
(`Phase10*ApiTests`، `SessionCleanupTests`، `Phase10AtomicityFaultInjectionTests`،
`Phase10EmergencyRecoveryCliTests`، `Phase10MigrationUpgradeTests`) هستند. مجموع تست‌های پروژه پس از فاز ۱۰:
**۸۸۷** (Domain 143، Application 350، API 383، Architecture 11)، بدون شکست یا Skip. برای جزئیات به
[تحویلی‌های فاز ۱۰](docs/phase10-deliverables.fa.md) مراجعه کنید.

آزمون‌های فاز ۱۱ شامل ماتریس خودکار Application (`SecurityMatrixCases`/`SecurityMatrixTests`، ۶۳۹ تست)
و مجموعهٔ HTTP/SQL عدم نشت فهرست، عدم تغییر DB هنگام رد و مرزهای دسترسی
(`tests/TaskFlow.API.Tests/Phase11/*`، ۱۷ تست) هستند. مجموع تست‌های پروژه پس از فاز ۱۱:
**۱۵۴۳** (Domain 143، Application 989، API 400، Architecture 11)، بدون شکست یا Skip. برای جزئیات به
[تحویلی‌های فاز ۱۱](docs/phase11-deliverables.fa.md) مراجعه کنید.

آزمون‌های فاز ۱۲ شامل اعتبارسنجی startup پیکربندی و JWT، قرارداد خطای ۵۰۰ و تطبیق traceId، redaction لاگ و
جدایی audit، سلامت liveness/readiness و migration از صفر/idempotent/حفظ داده
(`tests/TaskFlow.API.Tests/Phase12/*`، ۲۳ تست) هستند. مجموع تست‌های پروژه پس از فاز ۱۲:
**۱۵۶۶** (Domain 143، Application 989، API 423، Architecture 11)، بدون شکست یا Skip. برای جزئیات به
[تحویلی‌های فاز ۱۲](docs/phase12-deliverables.fa.md) مراجعه کنید.

## CI و Docker

- **Workflow:** `.github/workflows/ci.yml` روی Pull Requestها (به `main`، `develop` و `release/**`) و Pushهای `main`، `develop`، `release/**`، `feature/**` و `hotfix/**` اجرا می‌شود.
- **دروازه‌ها:** locked restore (`dotnet restore TaskFlow.sln --locked-mode`)، build Release، `dotnet format --verify-no-changes`، architecture tests، unit/integration tests روی SQL Server ایزوله، `dotnet ef migrations has-pending-model-changes`، vulnerability scan با `dotnet package list --vulnerable --include-transitive`، secret scan با gitleaks، ساخت Docker image و اعتبارسنجی `compose.yaml` (`docker compose config --quiet`).
- **Lock fileها:** `RestorePackagesWithLockFile=true` در `Directory.Build.props` فعال است و `packages.lock.json` هر پروژه ثبت شده است.
- **Docker:** `Dockerfile` چندمرحله‌ای با ایمیج‌های pinned (`sdk:10.0.405` برای publish و `aspnet:10.0.16` برای اجرا)، کاربر non-root (`APP_UID`)، `.dockerignore` محدودکننده و بدون کپی اسرار. ساخت محلی: `docker build -t taskflow-api:local .`؛ اگر BuildKit در شبکهٔ محدود هنگام resolve فرانت‌اند `dockerfile:1` خطای `403` داد، با legacy builder بسازید: `$env:DOCKER_BUILDKIT='0'; docker build -t taskflow-api:local .`
- **Compose و سلامت:** `compose.yaml` توسعه با پروژهٔ `taskflow-dev`، SQL Server روی `127.0.0.1:14331` با volume پایدار، API روی `127.0.0.1:18080`، DNS سرویس `sqlserver,1433`، health check و migration تک‌نمونه در Development؛ endpointهای عمومی `/health/live` و `/health/ready` (بدون افشای جزئیات داخلی). راهنمای عملیات: [docs/operations-runbook.fa.md](docs/operations-runbook.fa.md).
- **دامنه:** CD و Deployment خارج از دامنه است؛ CI برای فازهای آینده نیز قابل استفاده است.

## معماری و شواهد

- [تحویلی‌های فاز ۱۲ — آمادگی تولید و دموی نهایی](docs/phase12-deliverables.fa.md)، [راهنمای عملیات](docs/operations-runbook.fa.md)، [تصمیم ۰۰۱۵ — آمادگی تولید](docs/adr/0015-phase12-production-readiness.md) و [نمونهٔ درخواست‌های دموی نهایی](docs/requests/phase12-final-demo.http)
- [تحویلی‌های فاز ۱۱ — آزمون‌های خودکار امنیت و ماتریس مجوز](docs/phase11-deliverables.fa.md)
- [تحویلی‌های فاز ۱۰ — سخت‌سازی هویت (2FA، Recovery، Audit، غیرفعال‌سازی و چرخهٔ نشست)](docs/phase10-deliverables.fa.md)، [تصمیم ۰۰۱۴ — سخت‌سازی هویت](docs/adr/0014-phase10-identity-hardening.md) و [ماتریس ردیابی فاز ۱۰](docs/phase10-traceability.fa.md)
- [تحویلی‌های فاز ۰۹ — چرخش Refresh Token و مدیریت نشست](docs/phase09-deliverables.fa.md) و [تصمیم ۰۰۱۳ — چرخش Refresh Token، خانوادهٔ نشست و مدیریت نشست](docs/adr/0013-refresh-token-rotation-and-sessions.md)
- [تحویلی‌های فاز ۰۸ — جریان امنیتی سرتاسری (Access Versioning، تازگی JWT و سازگاری مجوز)](docs/phase08-deliverables.fa.md) و [تصمیم ۰۰۱۲ — نسخه‌بندی دسترسی و اعتبارسنجی فوری تازگی JWT](docs/adr/0012-access-versioning-and-jwt-freshness.md)
- [تصمیم ۰۰۱۱ — پذیرش Mapster برای نگاشت صریح اشیاء](docs/adr/0011-adopt-mapster-for-explicit-object-mapping.md)
- [تحویلی‌های فاز ۰۷ — Policy پویا و مجوز مبتنی بر منبع](docs/phase07-deliverables.fa.md) و [تصمیم ۰۰۱۰ — Policy پویا و مجوز مبتنی بر منبع](docs/adr/0010-resource-authorization-and-dynamic-policies.md)
- [تحویلی‌های فاز ۰۵ — Claimها، تجمیع امن و Current User](docs/phase05-deliverables.fa.md) و [تصمیم ۰۰۰۸ — Claimها، تجمیع امن و Current User](docs/adr/0008-claims-and-current-user.md)
- [تحویلی‌های فاز ۰۶ — RBAC، نقش‌ها، Permissionها و Grant موقت](docs/phase06-deliverables.fa.md) و [تصمیم ۰۰۰۹ — RBAC، نقش‌ها، Permissionها و Grant موقت](docs/adr/0009-rbac-roles-permissions-grants.md)
- [تحویلی‌های فاز ۰۴ — صدور و اعتبارسنجی Bearer (JWT با RS256)](docs/phase04-deliverables.fa.md)
- [تصمیم ۰۰۰۴ — راهبرد JWT و مسئولیت تولید توکن](docs/adr/0004-jwt-strategy-and-token-generation.md)، [تصمیم ۰۰۰۵ — کلیدهای امضا و مدیریت اسرار](docs/adr/0005-signing-keys-and-secret-management.md)، [تصمیم ۰۰۰۶ — عمر، Claimها، Issuer/Audience و Clock Skew](docs/adr/0006-lifetime-claims-issuer-audience.md)، [تصمیم ۰۰۰۷ — اعتبارسنجی Bearer و Pipeline احراز هویت](docs/adr/0007-bearer-validation-and-authentication-pipeline.md)
- [تحویلی‌های فاز ۰۲ — CQRS و MediatR، نمودارها و مسیر درخواست](docs/phase02-deliverables.fa.md)
- [تصمیم ۰۰۰۳ — انتقال Use Caseها به CQRS با MediatR](docs/adr/0003-cqrs-mediatr.md) و [تصمیم ۰۰۰۱](docs/adr/0001-phase01-project-crud.md) و [قرارداد خواندن پروژه](docs/adr/0002-project-read-contract.fa.md)
- [نمودار وابستگی، ERD، مسیر درخواست و نتایج آزمون این بسته](docs/phase01-deliverables.fa.md)
- [طرح معماری و نقشهٔ فازهای بعد](docs/Architecture.fa.md)
- [نتیجه فاز اول](docs/images/swagger-phase01.png)
