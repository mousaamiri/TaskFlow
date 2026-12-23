# ۰۰۱۳ — چرخش Refresh Token، خانوادهٔ نشست و مدیریت نشست

- **وضعیت:** پذیرفته‌شده
- **تاریخ:** ۲۰۲۶-۱۲-۲۳
- **دامنه:** فاز ۰۹ — خانوادهٔ نشست، Refresh Token چرخشی یک‌بارمصرف، تشخیص reuse، اتصال JWT به `sid`، logout/logout-all و ابطال نشست هنگام reset/غیرفعال‌سازی

## مسئله

تا پایان فاز ۰۸، JWT کوتاه‌عمر (۶۰۰ ثانیه) با `access_version` و بررسی زندهٔ وضعیت حساب صادر می‌شد، اما هیچ مکانیزم نشست بلندمدت وجود نداشت:

- کاربر پس از انقضای access باید دوباره با رمز وارد می‌شد؛ «refresh token» و «نشست» تعریف نشده بود.
- «خروج» فقط با دور انداختن access در کلاینت ممکن بود؛ سرور راهی برای ابطال فوری JWT یک نشست خاص نداشت (`access_version` کل کاربر را باطل می‌کند، نه یک دستگاه).
- logout-all، ابطال نشست پس از reset و غیرفعال‌سازی، و تشخیص استفادهٔ مجدد از refresh توکن وجود نداشت.

## گزینه‌ها

1. **JWT طولانی‌عمر بدون refresh:** ساده، اما ابطال فوری و خروج از یک دستگاه را ممکن نمی‌کند و پنجرهٔ سوءاستفاده را بزرگ می‌کند. رد شد.
2. **Refresh token بدون چرخش (ثابت):** اگر لو برود تا انقضا قابل استفاده است و تشخیص reuse ممکن نیست. رد شد.
3. **Refresh token چرخشی بدون خانواده:** هر توکن جانشین مستقل است؛ استفادهٔ مجدد از توکن قدیمی قابل تشخیص و ابطال کل زنجیره نیست. رد شد.
4. **خانوادهٔ نشست + چرخش یک‌بارمصرف + تشخیص reuse + `sid` در JWT:** انتخاب شد.

## تصمیم

### ۱. مدل داده

دو جدول (Domain: `TaskFlow.Domain.Sessions`، پیکربندی EF در Infrastructure):

`RefreshSessions` (خانوادهٔ نشست؛ `Id` همان `sid` غیرمحرمانهٔ JWT است):

| ستون | نوع | توضیح |
|---|---|---|
| `Id` | uniqueidentifier PK | شناسهٔ پایدار نشست؛ در JWT به‌صورت claim `sid` (canonical `N`) |
| `UserId` | uniqueidentifier FK → AspNetUsers | مالک نشست |
| `AccessVersionAtLogin` | bigint | نسخهٔ دسترسی در لحظهٔ Login؛ مبنای رد refresh پس از تغییر دسترسی |
| `CreatedAtUtc` | datetimeoffset | UTC |
| `ExpiresAtUtc` | datetimeoffset | **انقضای مطلق خانواده**؛ چرخش هرگز آن را تمدید نمی‌کند |
| `LastRotatedAtUtc` | datetimeoffset? | آخرین چرخش موفق |
| `RevokedAtUtc` | datetimeoffset? | ابطال خانواده |
| `RevocationReason` | nvarchar(64)? | `logout` / `logout_all` / `reuse_detected` / `password_reset` / `deactivated` |
| `ConcurrencyStamp` | uniqueidentifier | concurrency token |

`RefreshTokens` (اعضای خانواده):

| ستون | نوع | توضیح |
|---|---|---|
| `Id` | uniqueidentifier PK | داخلی |
| `SessionId` | uniqueidentifier FK → RefreshSessions | خانواده (برابر `FamilyId` در سند مرجع) |
| `UserId` | uniqueidentifier FK → AspNetUsers | مالکیت مستقیم |
| `TokenHash` | binary(32) | فقط SHA-256 مقدار پرآنتروپی؛ index یکتا |
| `CreatedAtUtc` | datetimeoffset | UTC |
| `ExpiresAtUtc` | datetimeoffset | برابر انقضای مطلق خانواده |
| `ConsumedAtUtc` | datetimeoffset? | مصرف‌شده در چرخش موفق (متمایز از revoked/expired) |
| `RevokedAtUtc` | datetimeoffset? | ابطال صریح |
| `ReplacedById` | uniqueidentifier? | جانشین؛ self-FK با index یکتای filtered (`IS NOT NULL`) |
| `ConcurrencyStamp` | uniqueidentifier | concurrency token |

**چرا رکورد مستقل خانواده؟** انقضای مطلق، نسخهٔ زمان ورود و وضعیت ابطال به کل نشست تعلق دارند نه به یک توکن چرخان؛ نگه‌داشتن آن‌ها روی هر توکن باعث واگرایی می‌شود، ابطال خانواده را پرهزینه می‌کند و `sid` ردیف مرجع پایدار ندارد.

**ترتیب وضعیت:** `revoked > expired > consumed > active`. فقط توکن مصرف‌شده در خانوادهٔ فعال و منقضی‌نشده باعث reuse می‌شود؛ توکن منقضی/باطل قدیمی مبنای DoS نیست.

**Indexها:** `RefreshTokens`: یکتای `TokenHash`؛ `(SessionId, RevokedAtUtc)`؛ `(ExpiresAtUtc)`؛ یکتای filtered روی `ReplacedById`؛ `(UserId)` (FK). `RefreshSessions`: `(UserId, RevokedAtUtc)`؛ `(ExpiresAtUtc)`.

### ۲. قالب توکن

- ۳۲ بایت تصادفی از `RandomNumberGenerator.GetBytes(32)`، کدگذاری base64url بدون padding.
- مقدار خام فقط در cookie مرورگر؛ در DB فقط `SHA256.HashData(bytes)` (۳۲ بایت).
- توکن خام، digest، cookie و اطلاعات حساس در log/trace/خطا/JSON/URL/نمونه درج نمی‌شوند.

### ۳. claim `sid` در JWT

- `CustomClaimTypes.SessionId = "sid"` در `ReservedClaimTypes` (قابل override با claim ذخیره‌شده نیست) و بیرون از allowlist.
- `TokenSubject.SessionId`؛ `JwtTokenService` آن را canonical `N` صادر می‌کند.
- `SessionIdClaimValidator` فقط شکل (یک GUID معتبر canonical) را در `OnTokenValidated` بررسی می‌کند.
- `AccessStateValidationMiddleware` با یک projection بدون tracking (join سبک `AspNetUsers` و `RefreshSessions`) بررسی می‌کند: حساب فعال/تأییدشده، `user.AccessVersion == tokenVersion`، نشست موجود، `session.UserId == sub`، `RevokedAtUtc == null`، `ExpiresAtUtc > now`، `AccessVersionAtLogin == tokenVersion`. خطای DB به `500` می‌رسد نه `401`.
- **چرخش عادی JWT معتبر همان نشست را باطل نمی‌کند** (فقط توکن refresh مصرف و جانشین ساخته می‌شود؛ `sid` و `AccessVersion` ثابت می‌مانند).
- JWT فاقد `sid` رد می‌شود؛ توکن‌های پیش از فاز ۰۹ نیازمند Login مجدد هستند (حداکثر ۱۰ دقیقه پس از استقرار).

### ۴. الگوریتم چرخش اتمیک

در یک تراکنش با قفل اپلیکیشن خانواده (`TaskFlow:RefreshSession:{sid:N}`) تا عملیات هم‌زمان یک خانواده سری شوند:

1. decode/hash توکن؛ lookup با `TokenHash`. نبود → `401` عمومی.
2. `begin transaction` + قفل خانواده؛ خواندن تازهٔ توکن/نشست/کاربر.
3. رد (`401`) اگر: توکن revoked، منقضی، نشست revoked/منقضی، کاربر نامعتبر، یا `user.AccessVersion != session.AccessVersionAtLogin`.
4. اگر توکن `ConsumedAtUtc != null` → **reuse**: ابطال کل خانواده (`reuse_detected`) با `CancellationToken.None`، **commit**، سپس `401` عمومی.
5. مصرف شرطی: `UPDATE RefreshTokens SET ConsumedAtUtc=now WHERE Id=@id AND ConsumedAtUtc IS NULL AND RevokedAtUtc IS NULL AND ExpiresAtUtc > now`. `affected == 1` برنده؛ `0` بازنده → بازخوانی؛ اگر consumed شد → مسیر reuse.
6. برنده: جانشین با همان `SessionId`/`UserId` و `ExpiresAtUtc = session.ExpiresAtUtc`، `ReplacedById`، `LastRotatedAtUtc = now`؛ بازخوانی وضعیت کاربر برای سازگاری snapshot؛ صدور JWT با همان `sid`/نسخه؛ commit.

**رقابت دو refresh هم‌زمان با یک توکن:** قفل خانواده و مصرف شرطی تضمین می‌کنند حداکثر یک برنده باشد؛ بازنده پس از commit برنده، توکن consumed را می‌بیند و از مسیر reuse کل خانواده (از جمله جانشین برنده و JWT آن) را باطل می‌کند. پس از هر دو، خانواده باطل است.

**مرز تراکنش:** سرویس نشست تراکنش خود را با `db.Database.BeginTransactionAsync` مدیریت می‌کند (الگوی موجود `AccountService.ResetAsync`/`RbacStore`)، نه `IUnitOfWork`؛ چون `UnitOfWorkBehavior` نتیجهٔ ناموفق را rollback می‌کند و ابطال reuse باید پیش از `401` commit شود.

**خطای زیرساخت reuse تلقی نمی‌شود:** فقط `affected == 0` به‌همراه بازخوانی موفق که `ConsumedAtUtc` را نشان دهد reuse است؛ خطای SQL/commit به `500` می‌رسد.

### ۵. ماتریس ابطال

| رویداد | دامنهٔ خانواده | `AccessVersion` | اثر JWT | نتیجهٔ refresh |
|---|---|---|---|---|
| logout نشست جاری | فقط خانوادهٔ جاری | افزایش نمی‌یابد | با بررسی `sid` رد | `401` |
| logout-all | همهٔ خانواده‌های کاربر | افزایش (سازوکار فاز ۰۸) | فوری رد | `401` |
| Password reset | همهٔ خانواده‌ها در همان تراکنش | افزایش | فوری رد | `401` |
| غیرفعال‌سازی حساب | همهٔ خانواده‌ها در همان تراکنش | افزایش | فوری رد | `401` |
| تغییر نقش/Permission/Grant/عضویت | نوشتن خانواده لازم نیست | افزایش موجود | رد با بررسی نسخه | `401` (عدم تطابق `AccessVersionAtLogin`) |
| reuse | فقط خانوادهٔ جاری | افزایش نمی‌یابد | با `sid` رد | `401` |
| انقضای نشست | منقضی | — | رد | `401` |
| انقضای Grant | — | افزایش نمی‌یابد | معتبر | refresh موفق؛ مجوز `403` |

فعال‌سازی مجدد حساب نشست قدیمی را زنده نمی‌کند (نشست‌ها در غیرفعال‌سازی باطل شده‌اند).

### ۶. API، cookie، CSRF، CORS

- `POST /api/auth/login`: قرارداد پاسخ `{accessToken, tokenType, expiresAtUtc}` حفظ می‌شود؛ refresh فقط از طریق cookie امن تحویل می‌شود.
- `POST /api/auth/refresh`: بدون نیاز به access معتبر؛ JWT و cookie جایگزین.
- `POST /api/auth/logout`: ابطال نشست جاری از روی cookie؛ idempotent و `204`.
- `POST /api/auth/logout-all`: با Bearer معتبر؛ همهٔ خانواده‌ها + افزایش نسخه؛ `204`.
- `GET /api/auth/csrf`: صدور token ضدجعل و cookie آن.
- cookie: نام `__Secure-tf_refresh`، `HttpOnly`، `Secure`، `SameSite` قابل‌تنظیم (پیش‌فرض `Lax`؛ برای SPA واقعاً cross-site مقدار `None` + HTTPS + CORS صریح)، `Path=/api/auth`، انقضا تا مهلت مطلق خانواده.
- CSRF: ASP.NET Core antiforgery روی login/refresh/logout (شامل Login CSRF)؛ هدر `X-CSRF-TOKEN`؛ خطا `400 auth.csrf_invalid`.
- CORS: origin صریح از `Cors:AllowedOrigins` با credentials؛ wildcard ممنوع؛ اعتبارسنجی در startup.
- `Cache-Control: no-store` روی همهٔ پاسخ‌های `/api/auth/*`.
- خطاها ProblemDetails با `code` پایدار و `traceId`؛ `401 auth.unauthorized` عمومی برای refresh نامعتبر/منقضی/reuse.

### ۷. تنظیمات

- `Refresh:FamilyAbsoluteLifetimeDays` پیش‌فرض `14`، بازهٔ مجاز `1..30`، اعتبارسنجی در startup.
- `Jwt:AccessTokenLifetimeSeconds` همان `600` (۱۰ دقیقه).
- ساعت تزریپی `TimeProvider` و UTC در همه‌جا.

## پیامدها

- **مثبت:** نشست بلندمدت با ابطال فوری تک‌دستگاه، تشخیص reuse و ابطال زنجیره، خروج کامل، و ابطال نشست هنگام reset/غیرفعال‌سازی؛ مدل مجوز و resource authorization فاز ۰۶/۰۷ دست‌نخورده.
- **منفی/محدودیت:** هر درخواست محافظت‌شده یک projection سبک (join کاربر و نشست) دارد؛ تغییر دسترسی (نقش/Permission/Grant/عضویت/ایجاد یا حذف پروژه) نیازمند Login مجدد است؛ کلاینت باید refresh را single-flight کند وگرنه reuse خانواده را باطل می‌کند؛ از دست رفتن پاسخ پس از چرخش موفق، retry بعدی را به reuse و Login مجدد می‌کشد؛ توکن‌های پیش از فاز ۰۹ نیازمند ورود مجدد؛ هیچ job پاک‌سازی پس‌زمینه‌ای اضافه نشد (سیاست نگهداری مستند شد).
- **Migration:** `AddRefreshTokens` فقط جدول‌های جدید و index/FK را می‌سازد؛ ارتقا از `v0.8.0` داده‌های موجود (کاربران، نقش‌ها، مجوزها، عضویت‌ها) را حفظ می‌کند و کاربران فعلی فقط باید دوباره وارد شوند. `Down` جدول‌ها را حذف می‌کند.

- **محدودیت‌های پذیرفته‌شده (غیرمسدودکننده):** یک پنجرهٔ باریک بین بازبینی نهایی `access_version` در refresh و افزایش نسخهٔ دسترسی توسط RBAC وجود دارد؛ چون توکن صادرشده در نخستین درخواست محافظت‌شده رد می‌شود (fail-closed) و ارتقای دسترسی رخ نمی‌دهد، قفل کاربر به مسیرهای RBAC اضافه نشد (اصلاح پیشنهادی: افزودن `SessionLocks.User` به `AccessVersionService`/`RbacStore`). در استقرار پشت proxy با TLS termination، `CookieSecurePolicy.SameAsRequest` برای cookie ضدجعل باید با `ForwardedHeaders` یا `Always` هماهنگ شود. `TokenSubject.SessionId` مقدار پیش‌فرض `Guid.Empty` دارد و `JwtTokenService` آن را می‌نویسد، اما `SessionIdClaimValidator` مقدار خالی را رد می‌کند (fail-closed). زمان‌بندی login برای ایمیل ناموجود یک یافتهٔ پیش از فاز ۰۹ است.

## قرارداد HTTP

| وضعیت | معنا |
|---|---|
| `200` | login/refresh موفق (JSON شامل access token؛ refresh فقط در cookie) |
| `204` | logout/logout-all موفق (idempotent) |
| `400 auth.csrf_invalid` | خطای ضدجعل |
| `401 auth.denied` | اعتبارنامهٔ ورود نادرست |
| `401 auth.unauthorized` | refresh نامعتبر/منقضی/باطل/reuse، یا JWT فاقد/نامعتبر `sid`/`access_version` |
| `429 rate.limited` | محدودیت نرخ |
| `500 server.error` | خطای زیرساخت/دیتابیس (بدون افشای جزئیات) |

## جایگزین‌های ردشده (خلاصه)

JWT طولانی‌عمر، refresh ثابت بدون چرخش، چرخش بدون خانواده، اتکا به `jti` برای نشست، کش بلندمدت وضعیت نشست — دلایل در بخش «گزینه‌ها».

## پیوست

- جزئیات آموزشی و ماتریس‌ها: [تحویلی‌های فاز ۰۹](../phase09-deliverables.fa.md)
- دموی HTTP: [phase09-refresh-token-rotation.http](../requests/phase09-refresh-token-rotation.http)
- پیش‌زمینهٔ نسخه‌بندی دسترسی: [ADR 0012](0012-access-versioning-and-jwt-freshness.md)
