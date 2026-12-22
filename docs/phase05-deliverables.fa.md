# فاز ۰۵ — Claimها، تجمیع امن و Current User

این سند وضعیت **شاخهٔ کاری** فاز ۰۵ را نشان می‌دهد و انتشار رسمی نیست. مرجع معماری کلی
`docs/Architecture.fa.md` و مرجع تکلیف `TaskFlow Internship Project Brief.pdf` است. تصمیم‌های این فاز در
[تصمیم ۰۰۰۸](adr/0008-claims-and-current-user.md) ثبت شده‌اند.

## ۱. دامنه و وضعیت

فاز ۰۵ مسیر کامل «هویت معتبر → Claim → JWT → ClaimsPrincipal → HttpContext.User → `/api/me`» را
پیاده‌سازی می‌کند:

```text
Identity Database → User Claims → Role Memberships → Role Claims → Custom Claims
    → Claim Aggregation/Filtering → JWT Generation → JWT Bearer Validation
    → ClaimsPrincipal → HttpContext.User → Protected GET /api/me
```

### پیاده‌سازی‌شده
- تعریف متمرکز Claimها در `Application/Common/Security/CustomClaimTypes.cs`.
- allowlist و سیاست تعارض در `Application/Common/Security/ClaimPolicy.cs`.
- تجمیع خالص و قابل‌تست در `Application/Common/Security/ClaimAggregator.cs`.
- قرارداد `IUserClaimsProvider` در Application و پیاده‌سازی `UserClaimsProvider` در
  `Infrastructure/Identity` با `UserManager.GetClaimsAsync`، `UserManager.GetRolesAsync`،
  `RoleManager.FindByNameAsync` و `RoleManager.GetClaimsAsync`.
- تولید Claimهای سفارشی از وضعیت معتبر سرور: `email_verified` از `EmailConfirmed` و `name` از
  `UserProfile.DisplayName`.
- ادغام Claimهای تأییدشده در `JwtTokenService` با محافظت از Claimهای امنیتی/کنترل‌شده توسط صادرکننده.
- نگاشت صریح Claim: `MapInboundClaims=false`، `NameClaimType="name"`، `RoleClaimType="role"` و اعتبارسنجی
  این دو مقدار در `JwtOptionsValidator`.
- اعتبارسنجی سخت‌گیرانهٔ `sub` در `JwtBearerEvents.OnTokenValidated` با `SubjectClaimValidator`.
- `ICurrentUser` در Application و `CurrentUser` در `API/Authentication` (Scoped، مبتنی بر
  `IHttpContextAccessor`).
- Use Case `GetCurrentUserQuery`/`GetCurrentUserQueryHandler` و Endpoint محافظت‌شدهٔ `GET /api/me` با
  `MeController` و `MeResponse` توسعه‌یافته.
- تست‌های واحد و یکپارچهٔ Claim، JWT، CurrentUser و Endpoint.
- مستندسازی OpenAPI (طرح Bearer، `/api/me`، پاسخ‌های ۲۰۰/۴۰۱ و Schema پاسخ).

### خارج از دامنهٔ فاز ۰۵ (فازهای بعد)
- RBAC کامل، شش نقش مدیریتی، API مدیریت نقش/Claim، Permission، RolePermission، UserPermission، grant
  موقت، policy پویا، مجوز منبع و CRUD عضو/کار (فازهای ۰۶ تا ۰۸).
- Refresh Token، چرخش نشست، Logout، ابطال و تشخیص Reuse (فاز ۰۹).
- Two-Factor Authentication و TOTP (فاز ۱۰).
- `access_version` فقط به‌عنوان نام رزرو‌شده در `CustomClaimTypes` و `ClaimPolicy` محافظت می‌شود و در فاز
  ۰۵ صادر یا اجرا نمی‌شود (فاز ۰۸/۰۹).

## ۲. بررسی وضعیت اولیه پروژه

پیش‌نیازهای فازهای ۰۱ تا ۰۴ موجود و سالم بودند:

- Clean Architecture با چهار پروژهٔ `Domain`، `Application`، `Infrastructure` و `API`.
- CQRS/MediatR، `ValidationBehavior`، `UnitOfWorkBehavior` و Result Pattern.
- ASP.NET Core Identity با `ApplicationUser : IdentityUser<Guid>` و `IdentityRole<Guid>` (شش نقش seed
  شده: `SuperAdmin`، `Admin`، `ProjectManager`، `TeamLeader`، `Employee`، `Viewer`).
- `AddIdentityCore<ApplicationUser>().AddRoles<IdentityRole<Guid>>()` با جدول‌های استاندارد
  `AspNetUsers`، `AspNetRoles`، `AspNetUserRoles`، `AspNetUserClaims` و `AspNetRoleClaims`.
- صدور و اعتبارسنجی JWT با RS256، `sub`/`jti`/`iss`/`aud`/`iat`/`nbf`/`exp`، `MapInboundClaims=false` و
  `OnTokenValidated` که وجود `sub` را بررسی می‌کرد.
- Endpoint `GET /api/me` که فقط `{ userId }` را از `sub` برمی‌گرداند.

هیچ پیش‌نیاز گم‌شده‌ای وجود نداشت و فاز قبلی بازنویسی نشد؛ فقط نقاط توسعهٔ آن تکمیل شد.

## ۳. تصمیمات معماری

جزئیات کامل در [تصمیم ۰۰۰۸](adr/0008-claims-and-current-user.md) آمده است. خلاصه:

- **سیاست در Application، داده از Identity در Infrastructure، HTTP در API.** Application به
  `HttpContext`، `UserManager`، `RoleManager` یا کتابخانهٔ JWT وابسته نیست.
- **allowlist به‌جای کپی کورکورانه.** Claimهای `AspNetUserClaims` فقط `department`/`employee_code` و
  Claimهای `AspNetRoleClaims` فقط `organizational_scope`/`team_category` پذیرفته می‌شوند.
- **محافظت از Claimهای امنیتی.** `sub`، `jti`، `iss`، `aud`، `exp`، `nbf`، `iat`، `role`، `name`،
  `email_verified` و `access_version` هرگز از Claimهای ذخیره‌شده override نمی‌شوند.
- **حذف تکرار و تعارض امن.** تکرار بر اساس `(type, value)` با مقایسهٔ Ordinal حذف می‌شود؛ `role` و
  `team_category` چندمقداری‌اند؛ Claim تک‌مقداری با مقادیر متفاوت به‌طور کامل حذف می‌شود (fail closed).
- **`name` از `UserProfile.DisplayName`** تولید می‌شود تا ایمیل (که `UserName` است) در JWT افشا نشود.
- **`NameClaimType` از `sub` به `name` تغییر کرد** تا `User.Identity.Name` نام نمایشی را برگرداند؛
  `RoleClaimType="role"` تا `User.IsInRole("Employee")` کار کند.
- **بدون Migration.** جدول‌های Identity از قبل وجود دارند و فاز ۰۵ Schema را تغییر نمی‌دهد.

## ۴. دانشنامهٔ Claim (۲۷ پرسش)

### ۱. Claim چیست؟
Claim یک گزارهٔ «نوع/مقدار» دربارهٔ یک Subject است که صادرکنندهٔ معتبر آن را اعلام می‌کند؛ مثلاً
`department = Engineering` یا `role = Employee`. Claim ادعای صادرکننده است، نه لزوماً حقیقت مطلق؛ اعتبار
آن به اعتبار صادرکننده و امضای توکن وابسته است.

### ۲. Claims-Based Identity چیست؟
مدلی که در آن هویت کاربر با مجموعه‌ای از Claimها نمایش داده می‌شود، نه فقط یک نام یا شناسه. در این پروژه
`ApplicationUser.Id` (به‌صورت `sub`) به‌همراه Claimهای کاربر، نقش و Claimهای تولیدشده، هویت درخواست را
می‌سازند.

### ۳. تفاوت Authentication و Authorization چیست؟
Authentication پاسخ می‌دهد «این کاربر کیست؟» و با بررسی امضا، Issuer، Audience و Lifetime توکن انجام
می‌شود. Authorization پاسخ می‌دهد «این کاربر چه کاری می‌تواند بکند؟» و به نقش، Permission و Policy وابسته
است. فاز ۰۵ فقط Authentication و نمایش Claimها را تکمیل می‌کند؛ `/api/me` فقط `[Authorize]` (authenticated)
دارد و Permission در فاز ۰۶/۰۷ می‌آید.

### ۴. تفاوت User Claim و Role Claim چیست؟
User Claim در `AspNetUserClaims` به یک کاربر خاص چسبیده است (مثل `department = Engineering`). Role Claim
در `AspNetRoleClaims` به یک نقش چسبیده و به همهٔ اعضای آن نقش اعمال می‌شود (مثل
`organizational_scope = Internal` برای نقش `Employee`). در `UserClaimsProvider`، Claimهای کاربر با
`UserManager.GetClaimsAsync` و Claimهای نقش با `RoleManager.GetClaimsAsync` خوانده می‌شوند.

### ۵. تفاوت Role و Claim چیست؟
Role یک عضویت/نقش سازمانی است (مثل `Employee`) که از رابطهٔ `AspNetUserRoles` می‌آید. Claim یک گزارهٔ
نوع/مقدار است. عضویت نقش در JWT به‌صورت Claim با نوع `role` صادر می‌شود، ولی خودِ Role موجودیت
Identity است و باید از رابطهٔ معتبر خوانده شود، نه از یک Claim دلخواه.

### ۶. تفاوت Claim و Permission چیست؟
Claim یک گزارهٔ توصیفی است (مثلاً `department = Engineering` یا `role = Employee`) و به‌تنهایی مجوز
نمی‌دهد. Permission یک قابلیت مشخص مثل `Tasks.Update` است که در فاز ۰۶ با `Permission`، `RolePermission` و
`UserPermission` مدل می‌شود. داشتن Claim `role = Employee` به‌معنای داشتن همهٔ مجوزهای Employee نیست.

### ۷. Custom Claim چیست؟
Claimی که خودِ برنامه از وضعیت معتبر سمت سرور تولید می‌کند و در جدول Identity ذخیره نمی‌شود. در این فاز
`email_verified` از `ApplicationUser.EmailConfirmed` و `name` از `UserProfile.DisplayName` تولید می‌شوند.

### ۸. ClaimsIdentity چیست؟
`ClaimsIdentity` مجموعه‌ای از Claimها به‌همراه `AuthenticationType`، `NameClaimType` و `RoleClaimType`
است. در مسیر JwtBearer، `TokenValidationParameters` مقدار `NameClaimType="name"` و
`RoleClaimType="role"` را تنظیم می‌کند و `ClaimsIdentity` با همین تنظیمات ساخته می‌شود.

### ۹. ClaimsPrincipal چیست؟
`ClaimsPrincipal` یک یا چند `ClaimsIdentity` را در بر می‌گیرد و نمایندهٔ کاربر در درخواست است.
`User.FindFirst("sub")`، `User.FindAll("role")`، `User.IsInRole(...)` و `User.Identity.Name` روی همین
شیء کار می‌کنند.

### ۱۰. HttpContext.User چیست؟
`HttpContext.User` همان `ClaimsPrincipal` ساخته‌شده توسط Middleware احراز هویت برای درخواست جاری است.
در این پروژه `CurrentUser` فقط از طریق `IHttpContextAccessor` به آن دسترسی دارد و Application هرگز
`HttpContext` را نمی‌بیند.

### ۱۱. تفاوت JWT و ClaimsPrincipal چیست؟
JWT یک رشتهٔ امضاشده و قابل انتقال است که Claimها را در Payload حمل می‌کند. `ClaimsPrincipal` نمایش
درون‌حافظه‌ای و پردازش‌شدهٔ همان Claimها پس از اعتبارسنجی است. JWT ورودی است و `ClaimsPrincipal` خروجی
اعتبارسنجی JwtBearer.

### ۱۲. اطلاعات Claim در کدام جداول Identity ذخیره می‌شود؟
- Claimهای کاربر: `AspNetUserClaims` (`UserId`، `ClaimType`، `ClaimValue`).
- Claimهای نقش: `AspNetRoleClaims` (`RoleId`، `ClaimType`، `ClaimValue`).
- عضویت نقش: `AspNetUserRoles` (`UserId`، `RoleId`).
- نقش‌ها و کاربران: `AspNetRoles` و `AspNetUsers`.

هیچ جدول جدیدی ساخته نشد.

### ۱۳. `UserManager.GetClaimsAsync` چه کاری انجام می‌دهد؟
Claimهای ذخیره‌شدهٔ یک کاربر را از `AspNetUserClaims` می‌خواند. در `UserClaimsProvider` خروجی آن پیش از
ورود به `ClaimAggregator` با allowlist کاربر فیلتر می‌شود.

### ۱۴. `RoleManager.GetClaimsAsync` چه کاری انجام می‌دهد؟
Claimهای ذخیره‌شدهٔ یک نقش را از `AspNetRoleClaims` می‌خواند. `UserClaimsProvider` ابتدا نقش‌های کاربر را با
`UserManager.GetRolesAsync` می‌گیرد، سپس برای هر نقش با `RoleManager.FindByNameAsync` نقش را resolve و
با `RoleManager.GetClaimsAsync` Claimهایش را می‌خواند.

### ۱۵. چرا Role Claim الزاماً به‌صورت خودکار وارد JWT سفارشی پروژه نمی‌شود؟
چون JwtBearer فقط Claimهایی را در `ClaimsPrincipal` می‌بیند که در زمان صدور در JWT قرار گرفته‌اند.
`UserManager.GetRolesAsync` فقط نام نقش‌ها را می‌دهد و Claimهای نقش را برنمی‌گرداند؛ بنابراین باید صریحاً
از `RoleManager.GetClaimsAsync` خوانده و در `JwtTokenService` درج شوند. در این پروژه این کار در
`UserClaimsProvider` و `ClaimAggregator` انجام می‌شود.

### ۱۶. Claim Aggregation چگونه انجام می‌شود؟
در `UserClaimsProvider`:
1. کاربر با `UserManager.FindByIdAsync` بارگذاری می‌شود.
2. Claimهای کاربر با `GetClaimsAsync` خوانده می‌شوند.
3. نقش‌ها با `GetRolesAsync` خوانده می‌شوند.
4. Claimهای هر نقش با `RoleManager.GetClaimsAsync` خوانده می‌شوند.
5. `DisplayName` از `UserProfile` خوانده می‌شود.
6. `ClaimAggregator.Aggregate` allowlist را اعمال، تکرار را حذف، تعارض تک‌مقداری را حذف و Claimهای
   `name`/`email_verified` را اضافه می‌کند.
7. `JwtTokenService` نقش‌ها و Claimهای تأییدشده را همراه با metadata توکن در JWT می‌نویسد.

### ۱۷. `MapInboundClaims` چیست؟
وقتی `true` باشد، JwtBearer نام Claimهای JWT را به `ClaimTypes.*` دات‌نت (مثل
`http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier`) نگاشت می‌کند. در این پروژه
`MapInboundClaims=false` است تا نام‌های خام JWT (`sub`، `role`، `name`، ...) دست‌نخورده بمانند و
`User.FindFirst("sub")` و `User.FindAll("role")` قابل پیش‌بینی باشند.

### ۱۸. `NameClaimType` و `RoleClaimType` چه کاربردی دارند؟
`NameClaimType` تعیین می‌کند `User.Identity.Name` از کدام Claim خوانده شود و `RoleClaimType` تعیین می‌کند
`User.IsInRole(...)` کدام Claim را به‌عنوان نقش ببیند. در این پروژه `NameClaimType="name"` و
`RoleClaimType="role"` است و `JwtOptionsValidator` هر مقدار دیگری را رد می‌کند.

### ۱۹. تفاوت `sub` و `ClaimTypes.NameIdentifier` چیست؟
`sub` نام استاندارد JWT برای شناسهٔ Subject است. `ClaimTypes.NameIdentifier` یک URI طولانی در
`System.Security.Claims` است که وقتی `MapInboundClaims=true` باشد JwtBearer آن را از `sub` می‌سازد. در
این پروژه `MapInboundClaims=false` است و شناسهٔ کاربر فقط با `sub` (ثابت `CustomClaimTypes.Subject`)
خوانده می‌شود.

### ۲۰. `User.IsInRole` چگونه کار می‌کند؟
`ClaimsPrincipal.IsInRole` روی `ClaimsIdentity`ها بررسی می‌کند که Claimی با نوع `RoleClaimType` و مقدار
نقش موردنظر وجود دارد یا نه. چون `RoleClaimType="role"` و نقش‌ها با نوع `role` در JWT هستند،
`User.IsInRole("Employee")` برای کاربر دارای نقش Employee مقدار `true` می‌دهد (تست
`Configured_validation_parameters_build_the_expected_claims_principal`).

### ۲۱. چرا JWT Payload محرمانه نیست؟
Payload فقط Base64URL-encoded است، نه رمزنگاری‌شده؛ هر کسی که توکن را ببیند می‌تواند آن را decode کند.
امضا فقط اصالت و یکپارچگی را تضمین می‌کند. به همین دلیل هیچ رمز، hash، security stamp، refresh token،
کلید امضا یا دادهٔ حساس دیگری در JWT قرار نمی‌گیرد.

### ۲۲. چرا نباید تمام Claimهای دیتابیس وارد JWT شوند؟
چون ممکن است دادهٔ حساس یا Claimهای امنیتی (مثل `sub`، `role`، `exp`، `access_version`) در جداول باشند و
کپی کورکورانه باعث نشت اطلاعات، رشد بی‌حد توکن و override شدن مقادیر کنترل‌شده توسط صادرکننده شود.
بنابراین allowlist صریح (`ClaimPolicy`) اعمال می‌شود.

### ۲۳. چرا تغییر Claim در دیتابیس بلافاصله JWT قبلی را تغییر نمی‌دهد؟
JWT یک Snapshot در زمان صدور است و سمت سرور از دیتابیس برای بازخوانی Claimها در هر درخواست استفاده
نمی‌کند (Stateless). تغییر Claim یا حذف نقش فقط در توکن تازه (ورود مجدد) دیده می‌شود. تست
`Updated_claims_and_role_removal_are_reflected_in_new_tokens_only` همین رفتار را نشان می‌دهد. ابطال فوری
و `access_version` به فاز ۰۸/۰۹ موکول شده است.

### ۲۴. چرا نبودن `sub` معتبر باید باعث 401 شود؟
بدون Subject معتبر و یکتا نمی‌توان کاربر را به‌طور امن شناسایی کرد؛ ادامهٔ درخواست می‌تواند به استفاده از
`Guid.Empty`، هویت جعلی یا دادهٔ کاربر دیگر منجر شود. `SubjectClaimValidator` در `OnTokenValidated`
نبود، تکرار، مقدار خالی، فاصله‌دار، غیر-Guid یا `Guid.Empty` را رد می‌کند و پاسخ `401` می‌دهد.

### ۲۵. چرا نباید `HttpContext` وارد Application شود؟
چون Application باید مستقل از HTTP و قابل تست باشد. وابستگی به `HttpContext` منطق Use Case را به
ASP.NET Core گره می‌زند، تست واحد را سخت می‌کند و مرز Clean Architecture را می‌شکند.

### ۲۶. چرا `ICurrentUser` یک abstraction مناسب است؟
چون Application فقط اطلاعات تایپ‌دار و تأییدشده (`IsAuthenticated`، `UserId`، `UserName`، `Roles`،
`Claims`) را می‌بیند، نه `ClaimsPrincipal` خام یا `HttpContext`. پیاده‌سازی `CurrentUser` در API با
lifetime از نوع Scoped ثبت می‌شود، هیچ State سراسری نگه نمی‌دارد و در هر درخواست از `HttpContext.User`
می‌خواند.

### ۲۷. چه مواردی به فاز ششم موکول شده‌اند؟
RBAC کامل، مدیریت شش نقش، API مدیریت نقش/Claim، `Permission`، `RolePermission`، `UserPermission`،
grant موقت، policy پویا، مجوز منبع، CRUD عضو پروژه و کار، و هر Endpoint مدیریتی برای تخصیص Claim. در
فاز ۰۵ هیچ Endpoint عمومی برای تخصیص Claim وجود ندارد و ثبت‌نام هیچ نقشی نمی‌دهد.

## ۵. مسیر کامل تولید Claimها

### نمودار ۱ — منابع Claim و تجمیع

```mermaid
flowchart TD
  Users[AspNetUsers] --> Provider[UserClaimsProvider]
  UserClaims[AspNetUserClaims<br/>department, employee_code] --> Provider
  UserRoles[AspNetUserRoles] --> Provider
  Roles[AspNetRoles] --> Provider
  RoleClaims[AspNetRoleClaims<br/>organizational_scope, team_category] --> Provider
  Profile[UserProfiles<br/>DisplayName] --> Provider
  Provider --> Aggregator[ClaimAggregator<br/>allowlist + dedup + conflict rules]
  Aggregator --> Generated[Generated claims<br/>name, email_verified]
  Aggregator --> Subject[TokenSubject<br/>UserId + Roles + Claims]
  Subject --> Jwt[JwtTokenService<br/>sub, jti, iss, aud, iat, nbf, exp]
  Jwt --> Token[Signed JWT]
```

### نمودار ۲ — توالی ورود

```mermaid
sequenceDiagram
  participant C as Client
  participant AC as AuthController
  participant M as MediatR
  participant AS as AccountService
  participant UM as UserManager
  participant RM as RoleManager
  participant CP as UserClaimsProvider
  participant TS as JwtTokenService
  participant DB as Database
  C->>AC: POST /api/auth/login
  AC->>M: Send(Login)
  M->>AS: LoginAsync
  AS->>UM: FindByEmailAsync + CheckPasswordSignInAsync
  UM->>DB: AspNetUsers
  AS->>CP: GetApprovedClaimsAsync(userId)
  CP->>UM: GetClaimsAsync + GetRolesAsync
  CP->>RM: FindByNameAsync + GetClaimsAsync
  CP->>DB: UserProfiles.DisplayName
  CP-->>AS: UserClaims(Roles, Claims)
  AS->>TS: Generate(TokenSubject)
  TS-->>AS: AccessToken
  AS-->>AC: Result<AccessToken>
  AC-->>C: 200 { accessToken, tokenType, expiresAtUtc }
```

## ۶. مسیر تبدیل JWT به ClaimsPrincipal

### نمودار ۳ — توالی درخواست محافظت‌شده

```mermaid
sequenceDiagram
  participant C as Client
  participant JB as JwtBearer Middleware
  participant TV as Token Validation
  participant CI as ClaimsIdentity
  participant CP as ClaimsPrincipal
  participant HU as HttpContext.User
  participant CU as CurrentUser
  participant M as MediatR
  participant H as GetCurrentUserQueryHandler
  C->>JB: GET /api/me (Bearer token)
  JB->>TV: Validate signature, iss, aud, exp, alg, kid
  TV->>CI: Build identity (NameClaimType=name, RoleClaimType=role)
  CI->>CP: ClaimsPrincipal
  CP->>CP: SubjectClaimValidator (exactly one valid non-empty Guid sub)
  CP->>HU: Assign User
  HU->>CU: IHttpContextAccessor
  CU->>M: GetCurrentUserQuery
  M->>H: Handle
  H-->>C: 200 { userId, userName, isAuthenticated, roles, claims }
```

## ۷. نمودار وابستگی Clean Architecture

### نمودار ۴ — وابستگی اجزای جدید

```mermaid
flowchart LR
  API[TaskFlow.API<br/>MeController · CurrentUser · MeResponse] --> App[TaskFlow.Application<br/>ICurrentUser · IUserClaimsProvider<br/>CustomClaimTypes · ClaimPolicy · ClaimAggregator<br/>GetCurrentUserQuery/Handler]
  API --> Infra[TaskFlow.Infrastructure]
  Infra --> App
  Infra --> Id[Identity<br/>UserClaimsProvider · AccountService]
  Infra --> Sec[Security<br/>JwtTokenService · SubjectClaimValidator · JwtOptionsValidator]
  Id --> UM[UserManager · RoleManager]
  Sec --> IM[Microsoft.IdentityModel]
```

Application هیچ ارجاعی به `HttpContext`، Identity، EF Core یا کتابخانهٔ JWT ندارد.

## ۸. قرارداد HTTP

### `GET /api/me` (محافظت‌شده با `[Authorize]`)
- توکن معتبر: `200 OK`
  ```json
  {
    "userId": "00000000-0000-0000-0000-000000000001",
    "userName": "demo-user",
    "isAuthenticated": true,
    "roles": ["Employee"],
    "claims": [
      { "type": "department", "value": "Engineering" },
      { "type": "email_verified", "value": "true" },
      { "type": "organizational_scope", "value": "Internal" }
    ]
  }
  ```
- بدون توکن / توکن بدشکل / منقضی / امضای نامعتبر / Issuer یا Audience اشتباه / `sub` ناموجود، نامعتبر،
  خالی، `Guid.Empty`، تکراری یا دارای فاصله: `401` با `application/problem+json`، کد `auth.unauthorized` و
  هدر `WWW-Authenticate: Bearer`.
- کاربر بدون نقش یا بدون Claim اختیاری: همچنان `200`؛ `roles` و `claims` خالی یا حداقلی برمی‌گردند.
- `name` در `userName` ارائه می‌شود و در آرایهٔ `claims` تکرار نمی‌شود. `sub`، `jti`، `iss`، `aud`،
  `exp` و `role` در `claims` افشا نمی‌شوند.

## ۹. تغییرات دیتابیس و Migration

**فاز ۰۵ هیچ تغییری در Schema و هیچ Migration جدیدی نیاز ندارد.** جدول‌های `AspNetUserClaims`،
`AspNetRoleClaims`، `AspNetUserRoles` و `AspNetRoles` در Migration فاز ۰۳ (`AddIdentity`) وجود دارند و
بدون تغییر استفاده شدند.

## ۱۰. ملاحظات امنیتی

- Claimهای ورودی کلاینت (در ثبت‌نام یا ورود) هرگز به‌عنوان Claim معتبر پذیرفته نمی‌شوند؛ `Register` هیچ
  فیلد Claim/Role ندارد و فیلدهای اضافی JSON نادیده گرفته می‌شوند (تست
  `Registration_does_not_accept_injected_claims_or_roles`).
- Claimهای ذخیره‌شده نمی‌توانند `sub`، `role`، `exp`، `iss`، `aud`، `jti`، `access_version`، `name` یا
  `email_verified` را override کنند.
- allowlist صریح مانع نشت `security_stamp`، `password_hash`، `email`، `refresh_token` و هر Claim
  ناشناخته می‌شود.
- امضا، Issuer، Audience، Lifetime، `ValidAlgorithms=[RS256]` و `RequireSignedTokens` بدون تغییر فعال‌اند.
- `IncludeErrorDetails=false` و پاسخ‌های `401` جزئیات داخلی را افشا نمی‌کنند.
- `name` از `UserProfile.DisplayName` تولید می‌شود تا ایمیل کاربر در Payload افشا نشود.
- هیچ کلید، رمز، token یا مقدار حساس در لاگ، مستندات یا فایل `.http` قرار نگرفته است.
- JWT Snapshot است؛ تغییر Claim در دیتابیس توکن قبلی را تغییر نمی‌دهد و ابطال فوری در فاز ۰۸/۰۹ می‌آید.

## ۱۱. تست‌های نوشته‌شده

### واحد — `tests/TaskFlow.Application.Tests/Common/ClaimAggregatorTests.cs`
پوشش: ورود Claim کاربر، نقش‌ها، Claim نقش، تولید `email_verified` و `name`، کاربر بدون نقش، نقش بدون
Claim، چند نقش، حذف تکرار کاربر/نقش/چند نقش، حفظ چند مقدار مجاز (`team_category`)، محافظت از Claimهای
رزرو‌شده، حذف Claimهای غیرمجاز، عدم اعطای نقش از Claim ذخیره‌شده، تعارض Claim تک‌مقداری و حذف Claimهای
حساس.

### واحد — `tests/TaskFlow.API.Tests/JwtTokenServiceTests.cs`
پوشش: امضای RS256 و `kid`، `sub`، `jti` یکتا، `iat`/`nbf`/`exp`، نقش‌ها و Claimهای تأییدشده، چند مقدار
برای یک نوع، حذف تکرار، نبود نقش، عدم override مقادیر کنترل‌شده توسط صادرکننده و حذف Claimهای حساس.

### واحد — `tests/TaskFlow.API.Tests/CurrentUserTests.cs`
پوشش: خواندن اطلاعات احراز هویت‌شده، استخراج `UserId` از `sub`، `UserName` از `name`، چند نقش بدون
تکرار، نبود Claim اختیاری، افشای فقط Claimهای تأییدشده، درخواست ناشناس بدون `UserId` جعلی، عدم نشت
هویت بین دو درخواست، `sub` نامعتبر/`Guid.Empty` و `IsInRole` با `RoleClaimType="role"`.

### یکپارچه — `tests/TaskFlow.API.Tests/JwtApiTests.cs` (بدون SQL)
پوشش: توکن معتبر، نبود/بدشکل/دست‌کاری/منقضی/Issuer/Audience/کلید اشتباه/`HS256`/نبود `exp`، نبود `sub`،
`sub` غیر-Guid، `Guid.Empty`، `sub` تکراری، `sub` دارای فاصله، نمایش فقط Claimهای تأییدشده در `/api/me`،
کاربر بدون Claim اختیاری، و ساخت `ClaimsPrincipal` با `NameClaimType`/`RoleClaimType` واقعی
(`User.Identity.Name`، `FindFirst("sub")`، `FindAll("role")`، `IsInRole("Employee")`).

### یکپارچه — `tests/TaskFlow.API.Tests/ClaimsApiTests.cs` (SQL)
پوشش: سفر کامل کاربر/نقش/Claim نقش/Claim سفارشی از Identity تا JWT و `/api/me`، کاربر بدون نقش و
عدم افشای Claim حساس، عدم تزریق Claim/Role در ثبت‌نام، به‌روزرسانی Claim و حذف نقش فقط در توکن تازه
(و حفظ Snapshot توکن قبلی)، و نمایش `IdentityResult` ناموفق.

## ۱۲. نتایج واقعی Build و Test

تاریخ اجرا: ۲۰۲۶-۱۲-۲۲ (Windows، .NET SDK `10.0.405`).

- **Build:** `dotnet build TaskFlow.sln -c Release --no-restore` → موفق، `0 Warning(s)`، `0 Error(s)`.
- **Tests:** `dotnet test TaskFlow.sln -c Release --no-build` → **۲۲۶ تست موفق، ۰ ناموفق، ۰ Skip**:
  - `TaskFlow.Domain.Tests`: ۲۴/۲۴
  - `TaskFlow.Application.Tests`: ۹۶/۹۶
  - `TaskFlow.API.Tests`: ۱۰۶/۱۰۶ (شامل تست‌های SQL، JWT، Claim، CurrentUser، OpenAPI و Startup)
- **Format:** `dotnet format TaskFlow.sln --verify-no-changes --no-restore` → موفق (exit 0).
- **Diff Hygiene:** `git diff --check` → بدون خطا.
- **محیط اجرا:** تست‌های API (Test Host) به‌دلیل نیاز به Windows Event Log و SQL Server بیرون از Sandbox
  اجرا شدند. تست‌های SQL روی دیتابیس اختصاصی `TaskFlow_Tests` (با محافظ نام دقیق) اجرا شدند.
- **Dependency Audit:** در این محیط اجرا نشد (نیازمند دسترسی شبکه به nuget.org)؛ در فاز ۰۴ بدون
  آسیب‌پذیری گزارش شده بود و فاز ۰۵ هیچ بستهٔ جدیدی اضافه نکرده است.

## ۱۳. نحوه اجرای پروژه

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

کلید امضا و SMTP مانند فاز ۰۴/۰۳ از User Secrets یا متغیر محیطی تأمین می‌شوند (به `README.md` مراجعه
کنید). هیچ کلید یا رمزی در مخزن نیست.

## ۱۴. نحوه تست دستی با Swagger

1. API را در Development اجرا کنید و `http://localhost:5025/swagger` را باز کنید.
2. `POST /api/auth/register` و سپس `POST /api/auth/confirm-email` را اجرا کنید (یا از حساب تأییدشدهٔ
   موجود استفاده کنید).
3. `POST /api/auth/login` را اجرا کنید و `accessToken` را کپی کنید.
4. در Swagger روی **Authorize** بزنید و `Bearer <accessToken>` را وارد کنید.
5. `GET /api/me` را اجرا کنید؛ پاسخ `200` با `userId`، `userName`، `isAuthenticated`، `roles` و `claims`
   را ببینید.
6. برای سناریوی `401`، بدون Authorize یا با توکن دست‌کاری‌شده `GET /api/me` را صدا بزنید.
7. فایل `docs/requests/phase05-claims.http` را برای همان سناریوها (شامل توکن نامعتبر و `sub` نامعتبر)
   استفاده کنید.

## ۱۵. نحوه بررسی Claimها در دیتابیس

Queryهای فقط‌خواندنی (هرگز ستون‌های حساس مثل `PasswordHash`، `SecurityStamp` یا `ConcurrencyStamp` را
انتخاب نکنید):

```sql
SELECT u.Email, uc.ClaimType, uc.ClaimValue
FROM AspNetUserClaims uc
JOIN AspNetUsers u ON u.Id = uc.UserId;

SELECT u.Email, r.Name AS RoleName
FROM AspNetUserRoles ur
JOIN AspNetUsers u ON u.Id = ur.UserId
JOIN AspNetRoles r ON r.Id = ur.RoleId;

SELECT r.Name AS RoleName, rc.ClaimType, rc.ClaimValue
FROM AspNetRoleClaims rc
JOIN AspNetRoles r ON r.Id = rc.RoleId;
```

برای دموی دستی، در محیط توسعه می‌توانید با `UserManager`/`RoleManager` (مثلاً در یک تست یکپارچه یا
ابزار داخلی) این مقادیر را اضافه کنید:

- `UserManager.AddClaimAsync(user, new Claim("department", "Engineering"))`
- `UserManager.AddToRoleAsync(user, "Employee")`
- `RoleManager.AddClaimAsync(employeeRole, new Claim("organizational_scope", "Internal"))`
- `UserManager.ReplaceClaimAsync(...)` و `UserManager.RemoveClaimAsync(...)` برای ویرایش/حذف

هیچ Endpoint عمومی برای این کار وجود ندارد.

## ۱۶. نمونه JWT Payload پاک‌سازی‌شده

```json
{
  "sub": "00000000-0000-0000-0000-000000000001",
  "jti": "8f1c2d3e4a5b4c6d8e9f0a1b2c3d4e5f",
  "name": "demo-user",
  "role": ["Employee"],
  "department": "Engineering",
  "organizational_scope": "Internal",
  "email_verified": "true",
  "iss": "TaskFlow",
  "aud": "TaskFlow.API",
  "iat": 1700000000,
  "nbf": 1700000000,
  "exp": 1700000600
}
```

این نمونهٔ نمایشی است؛ مقادیر واقعی در زمان اجرا از Identity و وضعیت سرور خوانده می‌شوند. Payload
Base64URL است و محرمانه نیست.

## ۱۷. نمونه پاسخ Endpoint

```json
{
  "userId": "00000000-0000-0000-0000-000000000001",
  "userName": "demo-user",
  "isAuthenticated": true,
  "roles": ["Employee"],
  "claims": [
    { "type": "department", "value": "Engineering" },
    { "type": "email_verified", "value": "true" },
    { "type": "organizational_scope", "value": "Internal" }
  ]
}
```

## ۱۸. محدودیت‌های فعلی و موارد موکول‌شده به فاز ششم

- **Snapshot بودن JWT:** تغییر Claim یا حذف نقش تا انقضای توکن (حداکثر ۱۰ دقیقه) در توکن قبلی دیده
  نمی‌شود؛ ابطال فوری و `access_version` در فاز ۰۸/۰۹ می‌آید.
- **Provenance از دست می‌رود:** پس از تجمیع، از روی `ClaimsPrincipal` نمی‌توان قطعی فهمید یک Claim از
  کاربر آمده، از نقش یا تولیدشده است؛ برای این کار باید مدل‌سازی صریح اضافه شود.
- **بدون مدیریت Claim در API:** تخصیص/ویرایش Claim فقط با `UserManager`/`RoleManager` (تست/ابزار داخلی)
  انجام می‌شود؛ Endpoint مدیریتی فاز ۰۶ است.
- **بدون RBAC/Permission:** `/api/me` فقط authenticated بودن را بررسی می‌کند؛ نقش‌ها نمایش داده می‌شوند
  ولی هنوز به Permission یا Policy متصل نیستند.
- **فاز ششم:** شش نقش مدیریتی، نگاشت Permission، grant موقت، کنترل مدیریتی، API مدیریت نقش/Claim و
  جلوگیری از ارتقای خود.

## ۱۹. نگاشت پذیرش فاز پنجم

| معیار پذیرش | وضعیت | شاهد |
|---|---|---|
| خواندن Claimهای کاربر از Identity | پیاده‌سازی‌شده و تأییدشده | `UserClaimsProvider`، `ClaimsApiTests` |
| خواندن عضویت نقش‌ها از Identity | پیاده‌سازی‌شده و تأییدشده | `UserClaimsProvider`، `ClaimsApiTests` |
| خواندن Claimهای نقش از Identity | پیاده‌سازی‌شده و تأییدشده | `UserClaimsProvider`، `ClaimsApiTests` |
| تولید Claimهای سفارشی معنادار | پیاده‌سازی‌شده و تأییدشده | `ClaimAggregator`، `ClaimAggregatorTests` |
| allowlist منابع Claim | پیاده‌سازی‌شده و تأییدشده | `ClaimPolicy`، تست‌های واحد |
| حذف تکرار Claimها | پیاده‌سازی‌شده و تأییدشده | `ClaimAggregator`، `JwtTokenService` |
| عدم override Claimهای رزرو‌شده | پیاده‌سازی‌شده و تأییدشده | `JwtTokenServiceTests`، `ClaimAggregatorTests` |
| حذف Claimهای حساس | پیاده‌سازی‌شده و تأییدشده | `JwtTokenServiceTests`، `ClaimsApiTests` |
| درج Claimهای تأییدشده در JWT | پیاده‌سازی‌شده و تأییدشده | `JwtTokenService`، `JwtTokenServiceTests` |
| نگاشت صریح Claim (`MapInboundClaims=false`) | پیاده‌سازی‌شده و تأییدشده | `JwtOptionsValidator`، `JwtApiTests` |
| `NameClaimType`/`RoleClaimType` و `IsInRole` | پیاده‌سازی‌شده و تأییدشده | `JwtApiTests`، `CurrentUserTests` |
| اعتبارسنجی سخت‌گیرانهٔ `sub` (نبود/نامعتبر/خالی/تکراری) | پیاده‌سازی‌شده و تأییدشده | `SubjectClaimValidator`، `JwtApiTests` |
| `ICurrentUser` و استقلال Application از `HttpContext` | پیاده‌سازی‌شده و تأییدشده | `ICurrentUser`، `CurrentUser`، `CurrentUserTests` |
| `GET /api/me` محافظت‌شده و پاسخ تأییدشده | پیاده‌سازی‌شده و تأییدشده | `MeController`، `MeResponse`، `ClaimsApiTests` |
| کاربر بدون نقش/Claim اختیاری → `200` | پیاده‌سازی‌شده و تأییدشده | `JwtApiTests`، `ClaimsApiTests` |
| چند نقش و چند مقدار | پیاده‌سازی‌شده و تأییدشده | `JwtTokenServiceTests`، `ClaimAggregatorTests` |
| عدم تزریق Claim/Role در ثبت‌نام | پیاده‌سازی‌شده و تأییدشده | `ClaimsApiTests` |
| به‌روزرسانی Claim و حذف نقش در توکن تازه | پیاده‌سازی‌شده و تأییدشده | `ClaimsApiTests` |
| حفظ Endpointهای قبلی | پیاده‌سازی‌شده و تأییدشده | تست‌های `ProjectsApiTests` و `AuthApiTests` |
| OpenAPI و مستندسازی | پیاده‌سازی‌شده و تأییدشده | `OpenApiDocumentTests`، `docs/` |
| بدون Migration و بدون بستهٔ جدید | پیاده‌سازی‌شده و تأییدشده | `git status`، `Directory.Packages.props` |

## ۲۰. پیشنهاد Commit Message

```text
feat(auth): implement trusted user, role and custom claims with current-user endpoint
```
