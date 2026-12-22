# فاز ۰۴ — صدور و اعتبارسنجی Bearer (JWT با RS256)

این سند وضعیت **شاخهٔ کاری** فاز ۰۴ را نشان می‌دهد و انتشار رسمی نیست. مرجع معماری کلی
`docs/Architecture.fa.md` و مرجع تکلیف `TaskFlow Internship Project Brief.pdf` است. تصمیم‌های این فاز در
چهار ADR ثبت شده‌اند:
[۰۰۰۴](adr/0004-jwt-strategy-and-token-generation.md)،
[۰۰۰۵](adr/0005-signing-keys-and-secret-management.md)،
[۰۰۰۶](adr/0006-lifetime-claims-issuer-audience.md) و
[۰۰۰۷](adr/0007-bearer-validation-and-authentication-pipeline.md).

## ۱. دامنه و وضعیت

فاز ۰۴ سه محور دارد: (۱) صدور Access Token امضاشده با RS256 پس از ورود موفق، (۲) اعتبارسنجی Bearer در
هر درخواست با JwtBearer، و (۳) یک Endpoint محافظت‌شدهٔ حداقلی (`GET /api/me`) برای نمایش هویت.

### پیاده‌سازی‌شده
- قرارداد `ITokenService` در Application و پیاده‌سازی `JwtTokenService` در Infrastructure با
  `JsonWebTokenHandler` و `RS256`.
- `JwtOptions`، `JwtOptionsValidator` (با `ValidateOnStart`) و `JwtKeyMaterial` برای بارگذاری کلیدهای
  PEM و اعتبارسنجی پیکربندی؛ اعتبارسنجی جفت‌کلید فعال، PEM عمومی بدون کلید خصوصی، `MapInboundClaims=false`،
  `IncludeErrorDetails=false` و نرمال‌سازی `\n` تحت‌اللفظی در PEM.
- تغییر پاسخ `login` از `204` به `200` با بدنهٔ `{ accessToken, tokenType, expiresAtUtc }`.
- ثبت `AddAuthentication().AddJwtBearer()` و `AddAuthorization()` با `TokenValidationParameters` کامل
  (Issuer، Audience، Lifetime، امضا، `ValidAlgorithms = [RS256]`، `ClockSkew`) و روی `JwtBearerOptions`
  مقدارهای `MapInboundClaims = false`، `IncludeErrorDetails = false` و `SaveToken = false`.
- Endpoint محافظت‌شدهٔ `GET /api/me` با `[Authorize]` و پاسخ حداقلی `{ userId }`.
- `AuthenticationProblemMiddleware` برای یکسان‌سازی پاسخ‌های `401`/`403` با `application/problem+json`.
- `ErrorType.Unauthorized` و `Error.Unauthorized(...)` در Result Pattern؛ ورود نامعتبر به `401` با
  `application/problem+json` و کد `auth.denied` نگاشت می‌شود (بدون رشتهٔ جادویی در Controller).
- پاسخ `429` (Rate Limit) اکنون `application/problem+json` با کد `rate.limited` برمی‌گرداند.
- توکن بدون claim `sub` در `JwtBearerEvents.OnTokenValidated` رد می‌شود و `401` با `WWW-Authenticate: Bearer`.
- مستندسازی طرح امنیتی `Bearer` (فقط برای Endpointهای `[Authorize]`) و پاسخ‌های `401`/`429` با نوع
  `ProblemDetails` در OpenAPI؛ `/api/projects` و `/api/auth/*` بدون الزام امنیتی‌اند.
- بازآرایی `AuthCommand`: کلاس پایه دیگر `ICommand` نیست؛ Commandهای بدون پاسخ `ICommand` و `Login`
  `ICommand<AccessToken>` را پیاده می‌کنند.

### خارج از دامنهٔ فاز ۰۴ (فازهای بعد)
- Refresh Token، چرخش نشست، Logout و ابطال توکن (فاز ۹).
- **AccessVersion**: به‌صراحت به تعویق افتاد؛ هیچ بررسی نسخهٔ دسترسی، claim، ستون پایگاه‌داده، Migration
  یا placeholder اضافه نشد (فاز ۸/۹).
- RBAC، نقش/Permission، policy پویا، مجوز منبع (فازهای ۶ تا ۸).
- 2FA (فاز ۱۰) و چرخش خودکار کلید (موضوع عملیاتی؛ فاز ۱۲).

## ۲. تشریح اجزای JWT

JWT یک رشتهٔ سه‌بخشی است که با نقطه جدا می‌شود: `header.payload.signature`.

- **Header (Base64URL):** نوع توکن و الگوریتم و شناسهٔ کلید را حمل می‌کند؛ در این پروژه
  `{ "alg": "RS256", "kid": "<active-key-id>", "typ": "JWT" }`.
- **Payload (Base64URL):** claimها را حمل می‌کند؛ در این پروژه `sub`، `jti`، `iss`، `aud`، `iat`، `nbf` و `exp`.
- **Signature:** امضای `header.payload` با کلید خصوصی RS256. اصالت و یکپارچگی را تضمین می‌کند.

**Base64URL** یک کدگذاری (Encoding) است، نه رمزنگاری (Encryption)؛ هر کسی می‌تواند payload را بخواند و decode کند. بنابراین:
- **Encoding ≠ Encryption:** Base64URL محرمانگی نمی‌دهد؛ به همین دلیل هیچ دادهٔ حساس/شخصی در payload
  قرار نمی‌گیرد.
- **Signing ≠ Encryption:** امضا ثابت می‌کند توکن دست‌کاری نشده و از صادرکنندهٔ معتبر آمده است، ولی
  محتوا را پنهان نمی‌کند. محرمانگی از TLS می‌آید، نه از JWT.

### احراز هویت در برابر مجوزدهی
- **Authentication (احراز هویت):** «این کاربر کیست؟» — با اعتبارسنجی امضا، Issuer، Audience و انقضا.
- **Authorization (مجوزدهی):** «این کاربر چه کاری می‌تواند بکند؟» — در فاز ۰۴ فقط authenticated بودن
  کافی است؛ نقش و Permission در فازهای بعد اضافه می‌شوند.

## ۳. پیکربندی، کلید امضا، Issuer/Audience، انقضا و Clock Skew

بخش پیکربندی `Jwt` است. مقادیر غیرحساس در `appsettings.json` قرار دارند و **هیچ کلید خصوصی یا عمومی
واقعی در مخزن نیست**.

| کلید | مقدار پیش‌فرض | توضیح |
|---|---|---|
| `Jwt:Issuer` | `TaskFlow` | صادرکنندهٔ توکن؛ در اعتبارسنجی بررسی می‌شود |
| `Jwt:Audience` | `TaskFlow.API` | مخاطب توکن؛ در اعتبارسنجی بررسی می‌شود |
| `Jwt:AccessTokenLifetimeSeconds` | `600` | عمر توکن (۱۰ دقیقه)؛ سقف ۶۰۰ |
| `Jwt:ClockSkewSeconds` | `30` | تحمل اختلاف ساعت؛ بازهٔ ۰ تا ۶۰ |
| `Jwt:ActiveKeyId` | `taskflow-dev-1` | `kid` کلید فعال امضا |
| `Jwt:MapInboundClaims` | `false` | جلوگیری از بازنویسی نام claimها (`sub` دست‌نخورده) |
| `Jwt:NameClaimType` | `sub` | نام claim شناسهٔ کاربر در `ClaimsPrincipal` (صدور فعلی claim نام تولید نمی‌کند) |
| `Jwt:RoleClaimType` | `role` | نام claim نقش در `ClaimsPrincipal` (فاز ۴ نقش صادر نمی‌کند؛ نقش‌ها فاز ۶) |
| `Jwt:IncludeErrorDetails` | `false` | عدم افشای جزئیات خطا در پاسخ |
| `Jwt:SigningKeys` | — | فهرست کلیدها؛ **فقط از User Secrets/متغیر محیطی** |

هر کلید در `SigningKeys` شامل `Kid`، `Algorithm` (فقط `RS256`)، `PrivateKeyPem`، `PublicKeyPem` و
`IsActive` است. کلید خصوصی فقط برای امضا و کلید عمومی برای اعتبارسنجی استفاده می‌شود. `kid` در هدر
توکن می‌آید تا اعتبارسنجی کلید درست را از میان کلیدهای عمومی انتخاب کند.

این دو تنظیم فقط نقشه‌برداری `ClaimsPrincipal` را تعیین می‌کنند؛ صدور فعلی فقط `sub`/`jti`/`iss`/`aud`/`iat`/`nbf`/`exp` را تولید می‌کند و هیچ claim نام یا نقشی در توکن نیست.

**مدیریت اسرار:** کلیدها فقط از User Secrets (توسعه) یا متغیرهای محیطی با جداکنندهٔ `__`
(مثلاً `Jwt__SigningKeys__0__PrivateKeyPem`) یا secret store (تولید) تأمین می‌شوند. PEM با `\n` تحت‌اللفظی
(سبک `.env`) پیش از بارگذاری نرمال‌سازی می‌شود. `JwtOptionsValidator` با `ValidateOnStart` پیکربندی
نامعتبر را پیش از سرویس‌دهی رد می‌کند: نبود Issuer/Audience/کلید، کلید نامعتبر یا کوتاه‌تر از ۲۰۴۸ بیت،
نبود/تعدد کلید فعال، عدم تطابق `ActiveKeyId`، `Kid` تکراری، الگوریتم غیر `RS256`، عدم تطابق جفت‌کلید
عمومی/خصوصی کلید فعال، وجود کلید خصوصی در PEM عمومی، `MapInboundClaims=true`، `IncludeErrorDetails=true`
و بازهٔ نامعتبر عمر/skew.

## ۴. نمودار وابستگی اجزا

```mermaid
flowchart LR
  API[TaskFlow.API<br/>AuthController · MeController · Middleware] --> App[TaskFlow.Application<br/>ITokenService · AccessToken · TokenSubject]
  API --> Infra[TaskFlow.Infrastructure]
  Infra --> App
  Infra --> Sec[Security<br/>JwtOptions · JwtTokenService · JwtKeyMaterial]
  Sec --> IM[Microsoft.IdentityModel<br/>JsonWebTokens · Tokens]
  Infra --> JB[Microsoft.AspNetCore.Authentication.JwtBearer]
```

Application فقط قرارداد `ITokenService` و مدل‌های ساده را می‌شناسد؛ کتابخانهٔ JWT، پیاده‌سازی و ثبت
`AddJwtBearer` در Infrastructure می‌مانند و API فقط برای ترکیب DI و Middleware به Infrastructure ارجاع می‌دهد.

## ۵. توالی ورود و تولید توکن

```mermaid
sequenceDiagram
  participant C as Client
  participant AC as AuthController
  participant M as MediatR (Validation → Handler)
  participant AS as AccountService
  participant TS as JwtTokenService
  C->>AC: POST /api/auth/login { email, password }
  AC->>M: Send(Login)
  M->>AS: LoginAsync
  AS->>AS: FindByEmail + CheckPasswordSignIn (lockout)
  alt اعتبارنامه نامعتبر
    AS-->>M: Error.Unauthorized("auth.denied")
    M-->>AC: Result.Failed
    AC-->>C: 401 problem+json (auth.denied)
  else موفق
    AS->>TS: Generate(TokenSubject(userId))
    TS->>TS: امضا با کلید خصوصی RS256 + kid
    TS-->>AS: AccessToken(token, expiresAtUtc)
    AS-->>M: Result<AccessToken>
    M-->>AC: Result<AccessToken>
    AC-->>C: 200 { accessToken, tokenType: "Bearer", expiresAtUtc }
  end
```

`iat`، `nbf` و `exp` همگی از `TimeProvider` تزریق‌شده گرفته می‌شوند (هم‌سو و قابل‌کنترل در تست). payload
فقط `sub`، `jti`، `iss`، `aud`، `iat`، `nbf` و `exp` دارد و
هیچ Email، نام، نقش یا security stamp در آن نیست.

## ۶. توالی اعتبارسنجی درخواست محافظت‌شده

```mermaid
sequenceDiagram
  participant C as Client
  participant P as Pipeline
  participant JB as JwtBearer
  participant AP as AuthenticationProblemMiddleware
  participant MC as MeController
  C->>P: GET /api/me (Authorization: Bearer <token>)
  P->>JB: Authentication
  JB->>JB: بررسی امضا، kid، alg=RS256، iss، aud، exp، skew
  alt معتبر
    JB-->>P: ClaimsPrincipal (sub)
    P->>MC: [Authorize] عبور کرد
    MC-->>C: 200 { userId }
  else غایب/نامعتبر
    JB-->>P: بدون هویت
    P->>AP: پاسخ 401 بدون بدنه
    AP-->>C: 401 problem+json (auth.unauthorized) + WWW-Authenticate
  end
```

ترتیب Pipeline:
`RequestLogging → ExceptionHandling → (dev: migration/OpenAPI) → HttpsRedirection → Routing →
Authentication → AuthenticationProblemMiddleware → RateLimiter → Authorization → MapControllers`.

## ۷. قرارداد HTTP

### ورود (تغییر قرارداد مصوب)
`POST /api/auth/login` با `{ "email": "...", "password": "..." }`:
- موفق: `200 OK`
  ```json
  { "accessToken": "<jwt>", "tokenType": "Bearer", "expiresAtUtc": "2026-12-21T12:10:00+00:00" }
  ```
- اعتبارنامهٔ نامعتبر: `401` با `application/problem+json` و کد `auth.denied`.
- ورودی نامعتبر در سطح Validator: `400` با کد `auth.invalid_request`؛ خطای JSON بدشکل/Model Binding سطح چارچوب است و لزوماً کد `auth.invalid_request` ندارد؛ عبور از Rate Limit: `429` با `application/problem+json` و کد `rate.limited`.
- هیچ `Set-Cookie` صادر نمی‌شود.

### Endpoint محافظت‌شده
`GET /api/me` با هدر `Authorization: Bearer <token>`:
- توکن معتبر: `200 OK` با `{ "userId": "<sub>" }`.
- توکن غایب/نامعتبر/منقضی/با امضای اشتباه یا بدون claim `sub`: `401` با `application/problem+json`، کد
  `auth.unauthorized` و هدر `WWW-Authenticate: Bearer`.
- هیچ نقش، Permission یا claim اضافه برگردانده نمی‌شود.

### Endpointهای بدون تغییر
`/api/projects` و بقیهٔ مسیرهای `/api/auth` همچنان عمومی‌اند؛ هیچ `[Authorize]` جدیدی روی آن‌ها اضافه
نشد. OpenAPI طرح امنیتی `Bearer` را مستند می‌کند و الزام امنیتی فقط روی Endpointهای `[Authorize]` (یعنی
`/api/me`) اعمال شده است؛ `/api/projects` و `/api/auth/*` بدون الزام امنیتی‌اند. پاسخ‌های `401` و `429` با
نوع `ProblemDetails` مستند شده‌اند.

### پاسخ‌های خطا
خطاهای دامنه/کاربردی و پاسخ‌های `401`/`403`/`429` با `application/problem+json`، `status`، `title`، `code`
پایدار و `traceId` هستند؛ بدون stack trace، SQL، کلید یا توکن. `ApiProblem.ReasonPhrase` برای
`401`/`403`/`429` تکمیل شد. پاسخ‌های سطح چارچوب (مثلاً `404` مسیر ناموجود یا `405`) ممکن است بدنهٔ
ProblemDetails نداشته باشند.

## ۸. سناریوهای منفی

| سناریو | نتیجهٔ انتظار |
|---|---|
| نبود هدر `Authorization` | `401` (`auth.unauthorized`) |
| طرح غیر Bearer (مثلاً `Basic`) | `401` |
| توکن بدشکل (`Bearer not-a-jwt`) | `401` |
| امضای دست‌کاری‌شده | `401` |
| توکن منقضی | `401` |
| Issuer اشتباه | `401` |
| Audience اشتباه | `401` |
| کلید امضای ناشناخته/اشتباه | `401` |
| الگوریتم `HS256` یا غیرمجاز | `401` |
| نبود `exp` | `401` |
| نبود claim `sub` در توکن امضاشدهٔ معتبر | `401` (`auth.unauthorized`) |
| Endpoint عمومی بدون توکن (`/openapi/v1.json`) | `200` |

در همهٔ موارد `401`، بدنه `application/problem+json` است و جزئیات حساس افشا نمی‌شود.

## ۹. شواهد آزمون‌ها

نتایج اجرای واقعی در تاریخ ۲۰۲۶-۱۲-۲۲ (محیط Windows، .NET `10.0.405`):

- **Restore:** `dotnet restore TaskFlow.sln` → موفق (همهٔ پروژه‌ها up-to-date).
- **Build:** `dotnet build TaskFlow.sln -c Release --no-restore` → موفق، `0 Warning(s)`، `0 Error(s)`.
- **Tests:** `dotnet test TaskFlow.sln -c Release --no-build` → مجموعاً **۱۷۸ تست موفق، ۰ ناموفق، ۰ Skip**:
  - `TaskFlow.Domain.Tests`: ۲۴/۲۴
  - `TaskFlow.Application.Tests`: ۷۶/۷۶
  - `TaskFlow.API.Tests`: ۷۸/۷۸ (شامل تست‌های SQL، JWT API، OpenAPI، Validator، TokenService و Startup)
  - نسبت به Baseline فاز ۴ (۱۶۷ تست) ۱۱ تست رگرسیون جدید افزوده شد.
- **Format:** `dotnet format TaskFlow.sln --verify-no-changes --no-restore` → موفق (exit 0).
- **Diff Hygiene:** `git diff --check` → بدون خطا (exit 0).
- **Dependency Audit:** `dotnet package list --project TaskFlow.sln --vulnerable --include-transitive` →
  **مسدود (BLOCKED) در این محیط**: Sandbox دسترسی شبکه به `api.nuget.org` را می‌بندد و اجرای خارج از
  Sandbox به‌دلیل ارسال فرادادهٔ وابستگی‌ها به nuget.org توسط Policy Reviewer رد شد. در Baseline پیش از
  Stage D این دستور بدون آسیب‌پذیری گزارش داده بود؛ اجرای مجدد نیازمند تأیید صریح کاربر یا محیط دارای شبکه است.
- **محیط اجرا:** تست‌های API (Test Host) به‌دلیل نیاز به Windows Event Log و SQL LocalDB بیرون از Sandbox
  اجرا شدند؛ اجرای داخل Sandbox با خطای دسترسی EventLog مواجه شد، نه خطای کد.

آزمون‌های افزوده/به‌روزشده:
- تست واحد `JwtTokenService` (claimها، `exp-iat = 600`، `nbf` از `TimeProvider`، `jti` یکتا برای همان Subject، نبود claim حساس).
- تست واحد `JwtOptionsValidator` (نبود/کوتاهی کلید، عمر/skew نامعتبر، کلید فعال نبود/تعدد، `Kid` تکراری،
  الگوریتم غیر `RS256`، عدم تطابق جفت‌کلید فعال، کلید خصوصی در PEM عمومی، `MapInboundClaims=true`،
  `IncludeErrorDetails=true`، نرمال‌سازی PEM با `\n` تحت‌اللفظی) و تست Startup با `ValidateOnStart`.
- تست یکپارچهٔ JWT بدون SQL (توکن معتبر، نبود/بدشکل/دست‌کاری/منقضی/Issuer/Audience/کلید اشتباه/`HS256`/
  نبود `exp`/نبود `sub`، Endpoint عمومی، رفتار Clock Skew، پاسخ `401` با `WWW-Authenticate` و
  `application/problem+json`).
- به‌روزرسانی `AuthApiTests` (ورود `200` + بدنهٔ توکن + هم‌خوانی `expiresAtUtc` با `exp`، ورود نامعتبر
  `401` با `application/problem+json`، `/api/me`).
- به‌روزرسانی `OpenApiDocumentTests` (طرح `Bearer`، الزام `/api/me`، عمومی بودن `/api/projects`، پاسخ‌های
  `401`/`429` با نوع `ProblemDetails`).
- به‌روزرسانی `AuthHandlerTests` و `MediatRRegistrationTests` (`Result<AccessToken>`، ثبت `ITokenService`).

## ۱۰. محدودیت‌ها و موارد به‌تعویق‌افتاده

- **AccessVersion:** به‌صراحت به تعویق افتاد؛ هیچ enforcement، claim، ستون، Migration یا placeholder
  ندارد. نیاز فاز ۸/۹ برای ابطال فوری دسترسی است.
- **Refresh/Logout/ابطال/چرخش نشست:** فاز ۹. عمر کوتاه ۱۰ دقیقه‌ای فعلی تا آن زمان جبران‌کننده است.
- **Stateless و غیرقابل‌ابطال پیش از انقضا:** Access Token تا پیش از `exp` قابل ابطال نیست؛ Logout، Revocation و AccessVersion در فاز ۴ وجود ندارند. تنها کنترل، عمر کوتاه ۱۰ دقیقه‌ای و Clock Skew محدود است.
- **RBAC/Permission/مجوز منبع:** فازهای ۶ تا ۸؛ `/api/me` فقط authenticated بودن را بررسی می‌کند.
- **چرخش کلید:** زیرساخت چندکلیدی آماده است ولی ابزار چرخش خودکار در این فاز نیست (موضوع عملیاتی؛ فاز ۱۲).
- **تولید کلید در محیط عملیاتی:** باید از secret store تأمین شود؛ در این محیط فقط با کلید موقت تست
  بررسی می‌شود.

## ۱۱. نگاشت پذیرش

| معیار پذیرش فاز ۰۴ | وضعیت | شاهد |
|---|---|---|
| صدور Bearer پس از ورود موفق | پیاده‌سازی‌شده | `JwtTokenService`، `AccountService.LoginAsync` |
| امضای RS256 با `kid` و الگوریتم مجاز محدود | پیاده‌سازی‌شده | `JwtOptionsValidator`، `TokenValidationParameters` |
| اعتبارسنجی Issuer/Audience/انقضا/skew | پیاده‌سازی‌شده | `JwtBearerOptions` |
| Endpoint محافظت‌شدهٔ `/api/me` | پیاده‌سازی‌شده | `MeController` |
| پاسخ `401` هم‌فرمت با ProblemDetails | پیاده‌سازی‌شده | `ApiProblem.FromError` (ورود)، `AuthenticationProblemMiddleware` (challenge) |
| رد توکن بدون `sub` در لایهٔ اعتبارسنجی | پیاده‌سازی‌شده | `JwtBearerEvents.OnTokenValidated` |
| پاسخ `429` با `application/problem+json` (`rate.limited`) | پیاده‌سازی‌شده | `Program.cs` (`OnRejected`) |
| Issuer/انقضای اشتباه → `401` | تأییدشده با تست | `JwtApiTests` |
| نبود کلید واقعی در مخزن | پیاده‌سازی‌شده | `.env.example` placeholder، کلید موقت تست |
| مستندسازی OpenAPI | پیاده‌سازی‌شده | `BearerSecurityOpenApiTransformer` |

## ۱۲. دموی دستی

1. `docs/requests/auth.http` را باز کنید و `@email`/`@password` را با حساب تأییدشدهٔ خود پر کنید.
2. `register` و سپس `confirm-email` را اجرا کنید (یا حساب موجود را استفاده کنید). (تأیید ایمیل به فرستندهٔ SMTP نیاز دارد؛ بخش `Smtp` را در User Secrets یا متغیر محیطی تنظیم کنید).
3. `login` را اجرا کنید؛ پاسخ `200` با `accessToken` را در `@accessToken` بگذارید.
4. `GET /api/me` را با هدر `Authorization: Bearer {{accessToken}}` اجرا کنید؛ انتظار `200` و
   `{ "userId": "..." }`.
5. درخواست بدون توکن یا با توکن دست‌کاری‌شده را اجرا کنید؛ انتظار `401` با `auth.unauthorized`.
6. برای سناریوی توکن منقضی، `Jwt:AccessTokenLifetimeSeconds` را موقتاً روی `1` بگذارید (کمینهٔ مجاز)، سرویس را restart کنید، وارد شوید و پس از بیش از (۱ + ۳۰) ثانیه (عمر + Clock Skew) `GET /api/me` را صدا بزنید؛ انتظار `401` با `auth.unauthorized`.
7. `GET /openapi/v1.json` را بدون توکن اجرا کنید؛ انتظار `200` و حضور طرح امنیتی `Bearer`.
