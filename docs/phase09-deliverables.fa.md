# تحویلی‌های فاز ۰۹ — چرخش Refresh Token و مدیریت نشست

این سند آموزشی، پیاده‌سازی واقعی فاز ۰۹ را توضیح می‌دهد: **خانوادهٔ نشست**، **Refresh Token چرخشی
یک‌بارمصرف**، **تشخیص reuse**، اتصال JWT به `sid`، خروج تک‌نشست و خروج کامل، و ابطال نشست هنگام
بازنشانی رمز و غیرفعال‌سازی حساب. تصمیم معماری در
[ADR 0013](adr/0013-refresh-token-rotation-and-sessions.md) ثبت شده است.

## ۰. خلاصه

- دو جدول تازه `RefreshSessions` (خانوادهٔ نشست) و `RefreshTokens` (اعضای خانواده) با Migration
  `20261223053737_AddRefreshTokens` ساخته می‌شوند.
- JWT اکنون claim `sid` (شناسهٔ غیرمحرمانهٔ نشست، canonical `N`) را حمل می‌کند؛ `JwtTokenService` آن را
  از `TokenSubject.SessionId` صادر می‌کند و `SessionIdClaimValidator` فقط شکل آن را در
  `OnTokenValidated` بررسی می‌کند.
- `AccessStateValidationMiddleware` علاوه بر وضعیت حساب و `access_version`، وجود و اعتبار نشست
  (`RefreshSessions`) را با یک projection بدون tracking بررسی می‌کند؛ JWT فاقد `sid` یا با نشست باطل/منقضی
  با `401` رد می‌شود.
- `SessionService` چرخش اتمیک توکن (مصرف شرطی + جانشین + زنجیرهٔ `ReplacedById`) را در تراکنش خودش و با
  قفل اپلیکیشن خانواده انجام می‌دهد؛ استفادهٔ دوباره از توکن مصرف‌شده کل خانواده را باطل می‌کند.
- endpointهای `POST /api/auth/login`، `POST /api/auth/refresh`، `POST /api/auth/logout`،
  `POST /api/auth/logout-all` و `GET /api/auth/csrf` اضافه شدند.
- Refresh فقط در cookie امن (`HttpOnly`، `Secure` اجباری، `SameSite` قابل‌تنظیم، `Path=/api/auth`) تحویل
  می‌شود؛ عملیات cookie‌محور با ASP.NET Core antiforgery + هدر `X-CSRF-TOKEN` محافظت می‌شوند.
- نتایج دقیق آزمون‌ها و دروازه‌های کیفیت (تعداد تست، build، format، vulnerability) در گزارش نهایی همین
  فاز ثبت می‌شود؛ در این سند عدد آزمون ادعا نمی‌شود.

## ۱. هدف فاز و مشکل قبل از فاز

تا پایان فاز ۰۸، JWT کوتاه‌عمر (۶۰۰ ثانیه) با `access_version` و بررسی زندهٔ وضعیت حساب صادر می‌شد، اما:

- **نشست بلندمدت وجود نداشت:** کاربر پس از انقضای access باید دوباره با رمز وارد می‌شد؛ «refresh token»
  و «نشست» تعریف نشده بود.
- **خروج واقعی ممکن نبود:** «خروج» فقط دور انداختن access در کلاینت بود؛ سرور راهی برای ابطال فوری JWT یک
  دستگاه خاص نداشت (`access_version` کل کاربر را باطل می‌کند، نه یک نشست).
- **logout-all، ابطال نشست پس از reset/غیرفعال‌سازی و تشخیص استفادهٔ مجدد** وجود نداشت.

هدف فاز ۰۹: افزودن نشست بلندمدت با ابطال فوری تک‌دستگاه، چرخش یک‌بارمصرف refresh، تشخیص reuse و ابطال
زنجیره، خروج کامل، و ابطال نشست هنگام reset/غیرفعال‌سازی — **بدون تغییر** مدل مجوز و resource
authorization فاز ۰۶/۰۷.

## ۲. مدل نشست و خانواده

دو جدول در Domain (`TaskFlow.Domain.Sessions`) و پیکربندی EF در Infrastructure:

### `RefreshSessions` (خانوادهٔ نشست؛ `Id` همان `sid` غیرمحرمانهٔ JWT)

| ستون | نوع | توضیح |
|---|---|---|
| `Id` | uniqueidentifier PK | شناسهٔ پایدار نشست؛ در JWT به‌صورت claim `sid` (canonical `N`) |
| `UserId` | uniqueidentifier FK → `AspNetUsers` | مالک نشست |
| `AccessVersionAtLogin` | bigint | نسخهٔ دسترسی در لحظهٔ Login؛ مبنای رد refresh پس از تغییر دسترسی |
| `CreatedAtUtc` | datetimeoffset | UTC |
| `ExpiresAtUtc` | datetimeoffset | **انقضای مطلق خانواده**؛ چرخش هرگز آن را تمدید نمی‌کند |
| `LastRotatedAtUtc` | datetimeoffset? | آخرین چرخش موفق |
| `RevokedAtUtc` | datetimeoffset? | ابطال خانواده |
| `RevocationReason` | nvarchar(64)? | `logout` / `logout_all` / `reuse_detected` / `password_reset` / `deactivated` |
| `ConcurrencyStamp` | uniqueidentifier | concurrency token |

### `RefreshTokens` (اعضای خانواده)

| ستون | نوع | توضیح |
|---|---|---|
| `Id` | uniqueidentifier PK | داخلی |
| `SessionId` | uniqueidentifier FK → `RefreshSessions` | خانواده |
| `UserId` | uniqueidentifier FK → `AspNetUsers` | مالکیت مستقیم |
| `TokenHash` | binary(32) | فقط SHA-256 مقدار پرآنتروپی؛ index یکتا |
| `CreatedAtUtc` | datetimeoffset | UTC |
| `ExpiresAtUtc` | datetimeoffset | برابر انقضای مطلق خانواده |
| `ConsumedAtUtc` | datetimeoffset? | مصرف‌شده در چرخش موفق (متمایز از revoked/expired) |
| `RevokedAtUtc` | datetimeoffset? | ابطال صریح |
| `ReplacedById` | uniqueidentifier? | جانشین؛ self-FK با index یکتای filtered (`IS NOT NULL`) |
| `ConcurrencyStamp` | uniqueidentifier | concurrency token |

**یکپارچگی در سطح دیتابیس (DB-level):**

- **کلیدهای خارجی مرکب مالکیت:** `RefreshTokens (SessionId, UserId)` به `RefreshSessions (Id, UserId)`
  ارجاع می‌دهد (روی `RefreshSessions` قید یکتای `AK_RefreshSessions_Id_UserId`). این FK تضمین می‌کند توکن
  نتواند به نشستی با مالک متفاوت تعلق بگیرد.
- **زنجیرهٔ جانشین مرکب:** `RefreshTokens (ReplacedById, SessionId)` به `RefreshTokens (Id, SessionId)`
  ارجاع می‌دهد (قید یکتای `AK_RefreshTokens_Id_SessionId`)، پس جانشین فقط از همان خانواده قابل ارجاع است.
- **قیدهای CHECK:** `CK_RefreshTokens_ReplacedBy_Consumed` (`ReplacedById IS NULL OR ConsumedAtUtc IS NOT
  NULL`) و `CK_RefreshTokens_ReplacedBy_NotSelf` (`ReplacedById IS NULL OR ReplacedById <> Id`).
- **Indexها:** `RefreshTokens`: یکتای `TokenHash`؛ `(SessionId, RevokedAtUtc)`؛ `(ExpiresAtUtc)`؛ یکتای filtered روی `ReplacedById`؛ `(UserId)` (FK). `RefreshSessions`: `(UserId, RevokedAtUtc)`؛ `(ExpiresAtUtc)`.

**ترتیب وضعیت:** `revoked > expired > consumed > active`. فقط توکن مصرف‌شده در خانوادهٔ فعال و
منقضی‌نشده باعث reuse می‌شود؛ توکن منقضی/باطل قدیمی مبنای DoS نیست.

## ۳. قالب توکن و ذخیره‌سازی

- ۳۲ بایت تصادفی از `RandomNumberGenerator.GetBytes(32)` و کدگذاری base64url بدون padding
  (`RefreshTokenHasher.CreateRawToken`).
- مقدار خام فقط در cookie مرورگر؛ در دیتابیس فقط `SHA256.HashData(bytes)` (۳۲ بایت) ذخیره می‌شود.
- توکن خام، digest، cookie و اطلاعات حساس در log/trace/خطا/JSON/URL/نمونه درج نمی‌شوند.

## ۴. claim `sid` در JWT و اعتبارسنجی نشست

- `CustomClaimTypes.SessionId = "sid"` در `ReservedClaimTypes` است (از Claim ذخیره‌شده/ورودی کلاینت قابل
  override نیست) و بیرون از `ApprovedClaimTypes`/`ExposedClaimTypes` قرار دارد.
- `TokenSubject.SessionId`؛ `JwtTokenService` آن را canonical `N` صادر می‌کند.
- `SessionIdClaimValidator.TryRead` فقط شکل (یک GUID معتبر canonical) را در `OnTokenValidated` بررسی
  می‌کند و به دیتابیس دست نمی‌زند.
- `AccessStateValidationMiddleware` با `IAccessStateReader.GetWithSessionAsync` (projection بدون tracking)
  بررسی می‌کند: حساب فعال/تأییدشده، `AccessVersion == tokenVersion`، نشست موجود، `SessionUserId == sub`،
  `RevokedAtUtc == null`، `ExpiresAtUtc > now` و `AccessVersionAtLogin == tokenVersion`. خطای DB به
  `500 server.error` می‌رسد نه `401`.
- **چرخش عادی JWT معتبر همان نشست را باطل نمی‌کند:** فقط توکن refresh مصرف و جانشین ساخته می‌شود؛ `sid`
  و `AccessVersion` ثابت می‌مانند.
- JWT فاقد `sid` رد می‌شود؛ توکن‌های صادرشده پیش از فاز ۰۹ نیازمند Login مجدد هستند.

## ۵. الگوریتم چرخش اتمیک

`SessionService.RefreshAsync` تراکنش خود را با `db.Database.BeginTransactionAsync` مدیریت می‌کند (نه
`IUnitOfWork`)، چون `UnitOfWorkBehavior` نتیجهٔ ناموفق را rollback می‌کند و ابطال reuse باید پیش از
بازگشت `401` commit شود. ترتیب قفل‌ها: ابتدا قفل کاربر (`SessionLocks.User`)، سپس قفل خانواده
(`SessionLocks.Family`) تا refresh/logout/logout-all/reset/غیرفعال‌سازی سریال شوند و deadlock نگیرند.

1. decode/hash توکن؛ lookup با `TokenHash`. نبود → `401 auth.unauthorized`.
2. `begin transaction` + قفل کاربر و خانواده؛ خواندن تازهٔ توکن/نشست/کاربر.
3. رد (`401`) اگر: توکن revoked، منقضی، نشست revoked/منقضی، کاربر نامعتبر، یا
   `user.AccessVersion != session.AccessVersionAtLogin`.
4. اگر توکن `ConsumedAtUtc != null` → **reuse**: ابطال کل خانواده (`reuse_detected`) با
   `CancellationToken.None`، **commit**، سپس `401` عمومی.
5. مصرف شرطی: `UPDATE RefreshTokens SET ConsumedAtUtc=now WHERE Id=@id AND ConsumedAtUtc IS NULL AND
   RevokedAtUtc IS NULL AND ExpiresAtUtc > now`. `affected == 1` برنده؛ `0` بازنده → بازخوانی؛ اگر
   consumed شد → مسیر reuse.
6. برنده: جانشین با همان `SessionId`/`UserId` و `ExpiresAtUtc = session.ExpiresAtUtc`، `ReplacedById`،
   `LastRotatedAtUtc = now`؛ بازخوانی وضعیت کاربر برای سازگاری snapshot؛ صدور JWT با همان `sid`/نسخه؛
   commit.

**رقابت دو refresh هم‌زمان با یک توکن:** قفل خانواده و مصرف شرطی تضمین می‌کنند حداکثر یک برنده باشد؛
بازنده پس از commit برنده، توکن consumed را می‌بیند و از مسیر reuse کل خانواده (از جمله جانشین برنده و
JWT آن) را باطل می‌کند. پس از هر دو، خانواده باطل است.

**خطای زیرساخت reuse تلقی نمی‌شود:** فقط `affected == 0` به‌همراه بازخوانی موفق که `ConsumedAtUtc` را
نشان دهد reuse است؛ خطای SQL/commit به `500` می‌رسد.

## ۶. endpointها

| متد و مسیر | احراز هویت | CSRF | ورودی | پاسخ |
|---|---|---|---|---|
| `GET /api/auth/csrf` | `[AllowAnonymous]` | — | — | `200` با `{ csrfToken }` + cookie ضدجعل |
| `POST /api/auth/login` | `[AllowAnonymous]` | `X-CSRF-TOKEN` | `{ email, password }` | `200` `{ accessToken, tokenType, expiresAtUtc }` + cookie refresh |
| `POST /api/auth/refresh` | `[AllowAnonymous]` (از cookie) | `X-CSRF-TOKEN` | cookie refresh | `200` همان بدنه + cookie جایگزین؛ در خطا `401 auth.unauthorized` و حذف cookie |
| `POST /api/auth/logout` | `[AllowAnonymous]` | `X-CSRF-TOKEN` | cookie اختیاری | `204` (idempotent) + حذف cookie |
| `POST /api/auth/logout-all` | `[Authorize]` (Bearer) | — | — | `204` + حذف cookie |

نکات:

- قرارداد پاسخ `login` حفظ شد؛ refresh **فقط** از طریق cookie امن تحویل می‌شود و در JSON نیست.
- `logout` idempotent است و حتی بدون cookie موفق (`204`) برمی‌گردد.
- `logout-all` همهٔ خانواده‌های کاربر را باطل و `AccessVersion` را افزایش می‌دهد.
- همهٔ پاسخ‌های `/api/auth/*` با `[ResponseCache(NoStore = true, Location = None)]` و
  `Cache-Control: no-store` برمی‌گردند.
- `RefreshSessionOpenApiTransformer` طرح امنیتی `RefreshCookie` و هدر الزامی `X-CSRF-TOKEN` را در OpenAPI
  مستند می‌کند.

## ۷. ویژگی‌های cookie

`RefreshCookieService` cookie را با این ویژگی‌ها می‌نویسد:

- **`HttpOnly`** (همیشه `true`؛ جاوااسکریپت به مقدار خام دسترسی ندارد).
- **`Secure`** (اعتبارسنج startup مقدار `true` را اجباری می‌کند؛ `RefreshCookie:Secure=false` باعث خطای
  startup می‌شود).
- **`SameSite`** قابل‌تنظیم؛ پیش‌فرض `Lax` (برای SPA واقعاً cross-site مقدار `None` + HTTPS + CORS صریح).
- **`Path=/api/auth`** (اعتبارسنج مسیر را محدود به `/api/auth` یا زیرمسیر آن می‌کند).
- **`Expires`** برابر انقضای مطلق خانواده (`session.ExpiresAtUtc`)؛ چرخش آن را تمدید نمی‌کند.
- `IsEssential = true`.

## ۸. جریان CSRF

- عملیات cookie‌محور (`login`، `refresh`، `logout`) با `[ValidateAntiForgeryToken]` محافظت می‌شوند (شامل
  Login CSRF).
- جریان: `GET /api/auth/csrf` توکن درخواست را در بدنه (`{ csrfToken }`) و cookie ضدجعل را برمی‌گرداند؛
  کلاینت باید توکن را در هدر **`X-CSRF-TOKEN`** بفرستد.
- پیکربندی `AddAntiforgery`: `HeaderName = "X-CSRF-TOKEN"`، `Cookie.Name = "__Secure-tf_csrf"`،
  `HttpOnly = true`، `SameSite` هم‌راستا با cookie refresh، `Path = "/api/auth"`،
  `SecurePolicy = SameAsRequest` (توسعهٔ HTTP محلی کار کند؛ در تولید HTTPS است).
- خطای ضدجعل توسط `AntiforgeryProblemResultFilter` به قرارداد پایدار **`400 auth.csrf_invalid`** تبدیل
  می‌شود.

## ۹. CORS

- policy به نام `Spa` با originهای صریح از `Cors:AllowedOrigins` و `AllowCredentials()`.
- wildcard ممنوع است؛ `CorsOptionsValidator` در startup هر ورودی را بررسی می‌کند: باید origin معتبر
  `https` (scheme + host + پورت اختیاری) بدون path/query/fragment/wildcard/userinfo باشد.

## ۱۰. قرارداد خطا

| وضعیت | کد | معنا |
|---|---|---|
| `400` | `auth.csrf_invalid` | توکن ضدجعل غایب یا نامعتبر |
| `401` | `auth.denied` | اعتبارنامهٔ ورود نادرست |
| `401` | `auth.unauthorized` | refresh نامعتبر/منقضی/باطل/reuse، یا JWT فاقد/نامعتبر `sid`/`access_version` |
| `429` | `rate.limited` | محدودیت نرخ (policy `auth`: ۳۰ درخواست در دقیقه به‌ازای IP) |
| `500` | `server.error` | خطای زیرساخت/دیتابیس بدون افشای جزئیات |

پاسخ‌ها `application/problem+json` با `code` پایدار و `traceId` هستند. `401` برای refresh نامعتبر
**عمومی** است تا وجود/نوع خطا افشا نشود.

## ۱۱. ماتریس ابطال

| رویداد | دامنهٔ خانواده | `AccessVersion` | اثر JWT | نتیجهٔ refresh |
|---|---|---|---|---|
| logout نشست جاری | فقط خانوادهٔ جاری | افزایش نمی‌یابد | با بررسی `sid` رد | `401` |
| logout-all | همهٔ خانواده‌های کاربر | افزایش | فوری رد | `401` |
| Password reset | همهٔ خانواده‌ها در همان تراکنش | افزایش | فوری رد | `401` |
| غیرفعال‌سازی حساب | همهٔ خانواده‌ها در همان تراکنش | افزایش | فوری رد | `401` |
| تغییر نقش/Permission/Grant/عضویت | نوشتن خانواده لازم نیست | افزایش موجود | رد با بررسی نسخه | `401` (عدم تطابق `AccessVersionAtLogin`) |
| reuse | فقط خانوادهٔ جاری | افزایش نمی‌یابد | با `sid` رد | `401` |
| انقضای نشست | منقضی | — | رد | `401` |
| انقضای Grant | — | افزایش نمی‌یابد | معتبر | refresh موفق؛ مجوز `403` |

فعال‌سازی مجدد حساب نشست قدیمی را زنده نمی‌کند (نشست‌ها در غیرفعال‌سازی باطل شده‌اند).

## ۱۲. راهنمای کلاینت

- **Single-flight refresh:** کلاینت باید refreshهای هم‌زمان را **سری** کند (یک refresh در جریان، بقیه
  منتظر نتیجهٔ همان). دو refresh هم‌زمان با یک توکن، بازنده را به مسیر reuse می‌برد و کل خانواده (از جمله
  جانشین برنده) را باطل می‌کند.
- **بدون retry کورکورانه:** پس از `401` از refresh، توکن مصرف‌شده را دوباره نفرستید؛ retry کورکورانه روی
  توکن مصرف‌شده reuse تلقی می‌شود.
- **رفتار پاسخ گم‌شده (lost response):** اگر چرخش سمت سرور موفق شود ولی پاسخ به کلاینت نرسد، توکن قدیمی
  در دیتابیس مصرف‌شده است؛ retry بعدی همان توکن را می‌فرستد و **reuse** فعال می‌کند → ابطال خانواده و
  **ورود مجدد اجباری**. کلاینت باید این حالت را به‌عنوان «نیاز به ورود مجدد» مدیریت کند.
- **محدودیت درخواست‌های در حال اجرا:** تازگی/اعتبار نشست در «زمان پذیرش درخواست» بررسی می‌شود؛ درخواستی
  که پیش از ابطال از middleware عبور کرده باشد ممکن است کامل شود، اما **درخواست بعدی** با `401` رد
  می‌شود.

### نمودار ۱ — توالی چرخش و reuse

```mermaid
sequenceDiagram
    participant C as Client
    participant API as AuthController
    participant SS as SessionService
    participant DB as SQL Server

    C->>API: POST /api/auth/refresh (cookie + X-CSRF-TOKEN)
    API->>SS: RefreshAsync(rawToken)
    SS->>DB: BEGIN TRAN + قفل کاربر + قفل خانواده
    SS->>DB: lookup TokenHash + خواندن نشست/کاربر
    alt توکن فعال و خانواده معتبر
        SS->>DB: مصرف شرطی (ConsumedAtUtc=now)
        SS->>DB: درج جانشین + ReplacedById + LastRotatedAtUtc
        SS->>DB: COMMIT
        SS-->>API: accessToken + rawRefresh + ExpiresAtUtc
        API-->>C: 200 + Set-Cookie جایگزین
    else توکن قبلاً مصرف‌شده (reuse)
        SS->>DB: ابطال کل خانواده (reuse_detected)
        SS->>DB: COMMIT (پیش از 401)
        SS-->>API: 401 auth.unauthorized
        API-->>C: 401 + حذف cookie
    end
```

## ۱۳. تنظیمات

| کلید | پیش‌فرض | توضیح |
|---|---|---|
| `Refresh:FamilyAbsoluteLifetimeDays` | `14` | بازهٔ مجاز `1..30`؛ اعتبارسنجی در startup (`RefreshOptionsValidator`) |
| `RefreshCookie:Name` | `__Secure-tf_refresh` | نام cookie |
| `RefreshCookie:Path` | `/api/auth` | باید `/api/auth` یا زیرمسیر آن باشد |
| `RefreshCookie:SameSite` | `Lax` | یکی از `Lax`/`Strict`/`None` |
| `RefreshCookie:Secure` | `true` | اجباری `true` |
| `Cors:AllowedOrigins` | `[]` | فهرست originهای صریح `https` (بدون wildcard) |
| `Jwt:AccessTokenLifetimeSeconds` | `600` | همان ۱۰ دقیقهٔ فاز ۴ |

همهٔ مقادیر بالا **غیرحساس** هستند و در `appsettings.json`/`.env.example` آمده‌اند. ساعت از `TimeProvider`
و UTC در همه‌جا استفاده می‌شود.

## ۱۴. Migration، ارتقا و rollback

- **Migration:** `20261223053737_AddRefreshTokens` فقط جدول‌های `RefreshSessions` و `RefreshTokens` و
  index/FK/CHECK آن‌ها را می‌سازد.
- **نصب پاک:** روی دیتابیس خالی، همهٔ Migrationها اعمال و جدول‌ها با قیدها ساخته می‌شوند.
- **ارتقا از `v0.8.0`:** داده‌های موجود (کاربران، نقش‌ها، مجوزها، عضویت‌ها) حفظ می‌شوند؛ کاربران فعلی
  **باید دوباره وارد شوند**، چون توکن‌های صادرشده پیش از فاز ۰۹ فاقد `sid` هستند و با `401` رد می‌شوند.
- **Rollback:** `Down` جدول‌های `RefreshTokens` و `RefreshSessions` را حذف می‌کند؛ همهٔ نشست‌های ساخته‌شده
  در فاز ۰۹ از بین می‌روند و ورود مجدد لازم است. این ریسک در rollback لحاظ شود.

## ۱۵. خلاصهٔ آزمون‌ها

پوشش آزمون‌ها در سه سطح است (تعداد دقیق و نتیجهٔ دروازه‌ها در گزارش نهایی فاز ثبت می‌شود):

- **Domain:** `RefreshSessionTests` و `RefreshTokenTests` (ساخت، وضعیت، انقضا، ابطال، زنجیرهٔ جانشین).
- **Application:** `SessionIdClaimValidatorTests` (شکل canonical `sid` و جدایی `ReservedClaimTypes`).
- **API/سرتاسری:** `RefreshOptionsValidatorTests` (بازهٔ `1..30`)؛ چرخش، reuse، رقابت دو refresh، logout/logout-all، CSRF (`400 auth.csrf_invalid`)،
  cookie attributes، CORS، و ابطال پس از reset/غیرفعال‌سازی/تغییر دسترسی.

## ۱۶. محدودیت‌های شناخته‌شده

- **هیچ workflow CI وجود ندارد:** دروازه‌ها فقط به‌صورت محلی اجرا می‌شوند (restore/build/test/format/
  vulnerability).
- ابطال در زمان پذیرش درخواست است، نه لغو درخواست‌های از قبل در حال اجرا.
- تغییر دسترسی (نقش/Permission/Grant/عضویت/ایجاد یا حذف پروژه) نیازمند Login مجدد است.
- کلاینت باید refresh را single-flight کند؛ از دست رفتن پاسخ پس از چرخش موفق، retry بعدی را به reuse و
  Login مجدد می‌کشد.
- هیچ job پاک‌سازی پس‌زمینه‌ای برای نشست‌های منقضی اضافه نشد (سیاست نگهداری مستند شد).
- endpoint مدیریتی غیرفعال‌سازی حساب و TOTP/MFA همچنان در فازهای بعد هستند.

## ۱۷. دموی مربی

1. پیش‌نیاز: API در Development با کلید امضای RS256 معتبر و دیتابیس مهاجرت‌شده اجرا شود؛ یک کاربر
   تأییدشدهٔ عادی موجود باشد.
2. `GET /api/auth/csrf` → مقدار `csrfToken` را در متغیر `csrfToken` بگذارید (cookie `__Secure-tf_csrf` نیز ست
   می‌شود).
3. `POST /api/auth/login` با هدر `X-CSRF-TOKEN: {{csrfToken}}` → `200` با `accessToken` و
   `Set-Cookie: __Secure-tf_refresh=...` (در JWT، claim `sid` را ببینید).
4. `GET /api/me` با `Authorization: Bearer {{accessToken}}` → `200`.
5. `POST /api/auth/refresh` با cookie refresh + هدر `X-CSRF-TOKEN` → `200` با `accessToken` تازه و cookie
   جایگزین؛ `sid` و `access_version` ثابت می‌مانند.
6. **reuse:** همان cookie قدیمی را دوباره به `POST /api/auth/refresh` بفرستید → `401 auth.unauthorized` و
   ابطال کل خانواده؛ سپس با cookie جدید هم `401` می‌گیرید.
7. `POST /api/auth/logout` → `204` و حذف cookie؛ `POST /api/auth/logout-all` با Bearer → `204` و ابطال
   همهٔ نشست‌ها + افزایش `AccessVersion`.

نمونهٔ کامل درخواست‌ها: [phase09-refresh-token-rotation.http](requests/phase09-refresh-token-rotation.http).

## ۱۸. پرسش‌های مربی

۱. **چرا refresh token باید چرخشی و یک‌بارمصرف باشد؟** تا پنجرهٔ سوءاستفادهٔ توکن لو‌رفته کوتاه شود و
استفادهٔ دوباره قابل تشخیص و ابطال باشد.

۲. **چرا «خانوادهٔ نشست» جدا از توکن نگه داشته می‌شود؟** انقضای مطلق، نسخهٔ زمان ورود و وضعیت ابطال به کل
نشست تعلق دارند؛ نگه‌داشتن آن‌ها روی هر توکن باعث واگرایی می‌شود و `sid` ردیف مرجع پایدار ندارد.

۳. **چرا `sid` در JWT لازم است؟** تا سرور بتواند نشست یک دستگاه خاص را (مستقل از `access_version` که کل
کاربر را باطل می‌کند) بررسی و فوراً ابطال کند.

۴. **چرا ابطال reuse باید پیش از `401` commit شود؟** اگر rollback شود، خانواده باطل نمی‌شود و مهاجم
می‌تواند به تلاش ادامه دهد؛ `UnitOfWorkBehavior` نتیجهٔ ناموفق را rollback می‌کند، پس `SessionService`
تراکنش خودش را مدیریت می‌کند.

۵. **چرا دو refresh هم‌زمان با یک توکن هر دو را باطل می‌کند؟** قفل خانواده و مصرف شرطی فقط یک برنده
می‌دهند؛ بازنده توکن consumed را می‌بیند و کل خانواده را باطل می‌کند. به همین دلیل کلاینت باید refresh را
single-flight کند.

۶. **چرا پاسخ گم‌شدهٔ refresh به ورود مجدد می‌انجامد؟** چون توکن سمت سرور مصرف شده؛ retry همان توکن
reuse است و خانواده باطل می‌شود.

۷. **چرا CSRF روی login هم لازم است؟** برای جلوگیری از Login CSRF (واداشتن مرورگر قربانی به ورود با
حساب مهاجم)؛ همهٔ عملیات cookie‌محور با `X-CSRF-TOKEN` محافظت می‌شوند.

۸. **چرا `Secure` اجباری است و `SameSite` قابل‌تنظیم؟** cookie نشست فقط باید روی HTTPS برود؛ `SameSite`
باید با توپولوژی SPA هم‌راستا باشد (`Lax` پیش‌فرض، `None` فقط برای cross-site با HTTPS + CORS صریح).

۹. **چرا `Path=/api/auth`؟** تا cookie refresh فقط به endpointهای نشست فرستاده شود، نه به همهٔ API.

۱۰. **چرا انقضای خانواده با چرخش تمدید نمی‌شود؟** تا نشست مطلقاً محدود بماند و چرخش مکرر عمر نشست را
بی‌نهایت نکند.

۱۱. **چرا توکن خام در دیتابیس ذخیره نمی‌شود؟** فقط digest (SHA-256) نگه داشته می‌شود تا افشای دیتابیس
توکن قابل استفاده ندهد.

۱۲. **چرا خطای زیرساخت reuse تلقی نمی‌شود؟** فقط `affected == 0` همراه با بازخوانی موفق که
`ConsumedAtUtc` را نشان دهد reuse است؛ خطای SQL/commit به `500 server.error` می‌رسد.

۱۳. **چرا FKهای مرکب در سطح دیتابیس مهم‌اند؟** تضمین می‌کنند توکن به نشست هم‌مالک و جانشین به همان خانواده
متعلق باشد، مستقل از صحت کد اپلیکیشن.

۱۴. **چرا تغییر دسترسی نیازمند Login مجدد است؟** چون `AccessVersionAtLogin` نشست با نسخهٔ جاری کاربر
مقایسه می‌شود؛ عدم تطابق، refresh را `401` می‌کند.

۱۵. **چرا درخواست در حال اجرا لغو retroactive نمی‌شود؟** تازگی در زمان پذیرش درخواست بررسی می‌شود؛
درخواست عبورکرده کامل می‌شود اما درخواست بعدی `401` می‌گیرد.

## ۱۹. خارج از Scope

TOTP/MFA، endpoint مدیریتی غیرفعال‌سازی حساب، audit جامع، OAuth/OpenIddict، Redis/پیام‌رسان، frontend،
job پاک‌سازی پس‌زمینه، و CI.
