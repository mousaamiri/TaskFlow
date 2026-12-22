# ۰۰۰۸ — Claimها، تجمیع امن و Current User

- **وضعیت:** پذیرفته‌شده
- **تاریخ:** ۲۰۲۶-۱۲-۲۲
- **دامنه:** فاز ۰۵ (User Claim، Role Claim، Custom Claim و Endpoint محافظت‌شدهٔ `/api/me`)

## مسئله

فاز ۰۴ توکنی امضاشده با `sub` و `jti` صادر می‌کرد و `GET /api/me` فقط `userId` را از `sub` می‌خواند.
فاز ۰۵ باید نشان دهد اطلاعات هویتی معتبر چگونه از جداول Identity به Claim تبدیل می‌شوند، در JWT قرار
می‌گیرند، توسط JwtBearer اعتبارسنجی می‌شوند و از طریق `ClaimsPrincipal` / `HttpContext.User` در یک
Endpoint محافظت‌شده قابل خواندن‌اند — بدون آن‌که Application به `HttpContext`، `UserManager` یا کتابخانهٔ
JWT وابسته شود.

## گزینه‌ها

1. **خواندن مستقیم Claimها در Controller:** ساده، ولی منطق امنیتی و allowlist را به لایهٔ HTTP می‌برد،
   `ClaimsPrincipal` خام را افشا می‌کند و تست واحد را سخت می‌کند.
2. **تجمیع Claim در Application (سیاست و منطق خالص) + بارگذاری از Identity در Infrastructure +
   آداپتور CurrentUser در API:** Application فقط قرارداد و سیاست را می‌شناسد؛ Infrastructure با
   `UserManager`/`RoleManager` داده را می‌خواند؛ API فقط `HttpContext.User` را به `ICurrentUser` تبدیل
   می‌کند. `JwtTokenService` همچنان مالک metadata توکن است.
3. **کپی همهٔ Claimهای دیتابیس در JWT:** ساده، ولی خطر نشت اطلاعات حساس، رشد بی‌حد توکن و امکان
   override کردن Claimهای امنیتی را دارد.

## تصمیم

- **گزینهٔ ۲ انتخاب شد.**
- **تعریف متمرکز Claimها:** `TaskFlow.Application.Common.Security.CustomClaimTypes` نام همهٔ Claimها را
  نگه می‌دارد: استاندارد JWT (`sub`، `jti`، `iss`، `aud`، `iat`، `exp`، `nbf`)، هویتی (`name`، `role`)،
  کاربر (`department`، `employee_code`)، نقش (`organizational_scope`، `team_category`)، سفارشی
  (`email_verified`) و `access_version` فقط به‌عنوان نام رزرو‌شده برای فازهای ۰۸/۰۹.
- **سیاست Claim در `ClaimPolicy`:** allowlist جدا برای `AspNetUserClaims`
  (`department`، `employee_code`) و `AspNetRoleClaims` (`organizational_scope`، `team_category`).
  `role`، `name`، `email_verified`، `access_version` و Claimهای استاندارد JWT هرگز از Claimهای ذخیره‌شده
  پذیرفته نمی‌شوند.
- **تجمیع خالص در `ClaimAggregator`:** حذف تکرار بر اساس ترکیب نرمال‌شدهٔ `(type, value)` با مقایسهٔ
  Ordinal؛ `role` و `team_category` چندمقداری‌اند و همهٔ مقادیر متمایز حفظ می‌شوند؛ Claimهای تک‌مقداری
  (`department`، `employee_code`، `organizational_scope`) در صورت تعارض (بیش از یک مقدار متمایز) به‌طور
  کامل حذف می‌شوند (fail closed برای همان Claim) تا مقدار دلخواه انتخاب نشود.
- **تولید Claimهای سفارشی از وضعیت معتبر سرور:** `email_verified` از `ApplicationUser.EmailConfirmed`
  (`"true"`/`"false"`) و `name` از `UserProfile.DisplayName` (نه ایمیل؛ تا PII در payload افشا نشود).
  اگر پروفایل نباشد `name` حذف می‌شود.
- **قرارداد Application:** `IUserClaimsProvider.GetApprovedClaimsAsync(Guid userId, CancellationToken)`
  که `UserClaims(Roles, Claims)` را برمی‌گرداند. پیاده‌سازی `UserClaimsProvider` در
  `Infrastructure/Identity` از `UserManager.GetClaimsAsync`، `UserManager.GetRolesAsync`،
  `RoleManager.FindByNameAsync` و `RoleManager.GetClaimsAsync` استفاده می‌کند و `UserProfile` را فقط
  برای `DisplayName` می‌خواند.
- **ادغام در JWT:** `TokenSubject` اکنون `(UserId, Roles, Claims)` است. `JwtTokenService` همچنان `sub`،
  `jti`، `iss`، `aud`، `iat`، `nbf` و `exp` را خودش می‌سازد و فقط Claimهای `ClaimPolicy.ApprovedClaimTypes`
  را کپی می‌کند؛ بنابراین Claimهای ذخیره‌شده نمی‌توانند `sub`، `role`، `exp`، `access_version` یا هر
  مقدار کنترل‌شدهٔ صادرکننده را override کنند.
- **نگاشت صریح Claim:** `MapInboundClaims=false`، `NameClaimType="name"` و `RoleClaimType="role"`.
  `JwtOptionsValidator` اکنون `NameClaimType`/`RoleClaimType` را با ثابت‌های متمرکز بررسی می‌کند تا
  `User.Identity.Name` و `User.IsInRole(...)` قابل پیش‌بینی بمانند.
- **اعتبارسنجی سخت‌گیرانهٔ `sub`:** `SubjectClaimValidator` در `JwtBearerEvents.OnTokenValidated` بررسی
  می‌کند که Principal احراز هویت‌شده دقیقاً یک Claim `sub` داشته باشد، مقدار آن خالی نباشد، فاصلهٔ ابتدا/انتها
  نداشته باشد، `Guid` معتبر و مخالف `Guid.Empty` باشد. نبود، تکرار، مقدار نامعتبر یا `Guid.Empty` باعث
  `401` می‌شود.
- **آداپتور Current User:** `ICurrentUser` در Application و `CurrentUser` در `API/Authentication` با
  `IHttpContextAccessor` و lifetime از نوع Scoped. فقط `IsAuthenticated`، `UserId`، `UserName`، `Roles`
  و Claimهای تأییدشده (`ClaimPolicy.ExposedClaimTypes`) را افشا می‌کند؛ `name` به‌صورت `UserName` ارائه
  می‌شود و Claim خام `ClaimsPrincipal` به Application نمی‌رود.
- **Use Case و Endpoint:** `GetCurrentUserQuery`/`GetCurrentUserQueryHandler` از `ICurrentUser` می‌خواند
  (نه دیتابیس) و `MeController` با `ISender` پاسخ `MeResponse` را برمی‌گرداند:
  `{ userId, userName, isAuthenticated, roles, claims: [{ type, value }] }`.
- **دیتابیس و Migration:** از جدول‌های موجود Identity (`AspNetUserClaims`، `AspNetRoleClaims`،
  `AspNetUserRoles`، `AspNetRoles`) استفاده شد. **فاز ۰۵ هیچ تغییری در Schema یا Migration ندارد.**
- **نمایش کنترل‌شده:** هیچ Endpoint عمومی برای تخصیص Claim اضافه نشد. نمایش از طریق تست‌های یکپارچه
  (`ClaimsApiTests`)، فایل `docs/requests/phase05-claims.http` و Queryهای فقط‌خواندنی SQL انجام می‌شود.

## پیامدها

- Application همچنان به `HttpContext`، `UserManager`، `RoleManager` و کتابخانهٔ JWT وابسته نیست.
- allowlist و سقف نقش‌ها رشد توکن را محدود می‌کند؛ در ازای آن چند Query کوچک (بارگذاری کاربر، نقش‌ها و
  پروفایل) در زمان ورود انجام می‌شود.
- JWT یک Snapshot در زمان صدور است؛ تغییر Claim ذخیره‌شده یا حذف نقش، توکن قبلی را تغییر نمی‌دهد و فقط
  توکن تازه (ورود مجدد) مقدار جدید را نشان می‌دهد. ابطال فوری و `access_version` به فاز ۰۸/۰۹ موکول شد.
- پس از تجمیع، منبع اصلی یک Claim (کاربر، نقش یا تولیدشده) از روی `ClaimsPrincipal` قابل بازسازی قطعی
  نیست؛ برای حفظ Provenance باید صریحاً مدل‌سازی شود.
- `NameClaimType` از `sub` به `name` تغییر کرد؛ این تغییر با تست‌های `JwtApiTests` و `OpenApiDocumentTests`
  پوشش داده شد و هیچ Endpoint قبلی به مقدار قبلی وابسته نبود.
