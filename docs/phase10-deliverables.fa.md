# تحویلی‌های فاز ۱۰ — سخت‌سازی هویت: 2FA، Recovery، Security Stamp، Audit، غیرفعال‌سازی و چرخهٔ نشست

این سند آموزشی، پیاده‌سازی واقعی فاز ۱۰ را توضیح می‌دهد: **ورود دومرحله‌ای با TOTP**، **کدهای بازیابی
یک‌بارمصرف**، **الزام 2FA برای مدیران**، **بازیابی اضطراری CLI**، **Audit امنیتی فقط‌افزودنی**،
**غیرفعال‌سازی/فعال‌سازی حساب** و **پاک‌سازی پس‌زمینهٔ نشست‌های منقضی**. تصمیم معماری در
[ADR 0014](adr/0014-phase10-identity-hardening.md) و ماتریس ردیابی الزامات در
[phase10-traceability.fa.md](phase10-traceability.fa.md) ثبت شده است.

> **محدودهٔ واقعی:** این پروژه یک **Secure Task Management API** است. Frontend واقعی طبق تصمیم مالک پروژه
> (DECISION 01) در پروژه‌ای مستقل ساخته می‌شود و در دامنهٔ این فاز نیست؛ بنابراین قراردادهای کلاینت آینده در
> همین سند تعریف می‌شوند اما هیچ Frontend واقعی یا HTTP Interceptor واقعی در مخزن وجود ندارد.

## ۰. خلاصه

- Migration `20261223115911_AddPhase10IdentityHardening` جدول‌های `AuditLogs` و `TwoFactorChallenges`،
  ستون‌های جدید `AspNetUsers` و `RefreshSessions.TwoFactorVerifiedAtLogin` و trigger
  `TR_AuditLogs_AppendOnly` را می‌سازد.
- `POST /api/auth/login` برای حساب بدون 2FA قرارداد فاز ۰۹ را حفظ می‌کند؛ برای حساب دارای 2FA یا مدیر
  فاقد عامل، **هیچ** access/refresh/cookie/نشست صادر نمی‌کند و فقط یک **challenge** کوتاه‌عمر می‌دهد.
- `TwoFactorService` روی provider استاندارد Identity (`AuthenticatorTokenProvider`) و API استاندارد
  Recovery Code بنا شده است؛ هیچ الگوریتم TOTP/هش/رمزنگاری اختصاصی نوشته نشد.
- `AccountStatusService` غیرفعال‌سازی/فعال‌سازی را در یک تراکنش با افزایش `AccessVersion`، چرخش
  `SecurityStamp`، ابطال همهٔ نشست‌ها و مصرف challengeهای باز انجام می‌دهد.
- Audit امنیتی فقط‌افزودنی است: interceptor برنامه + trigger پایگاه‌داده هر UPDATE/DELETE را رد می‌کنند.
- `SessionCleanupHostedService` (`BackgroundService`) نشست‌های منقضی‌شده پس از مهلت نگهداری (پیش‌فرض ۳۰ روز)
  را دسته‌ای پاک می‌کند؛ Audit و کاربران هرگز حذف نمی‌شوند.
- بازیابی اضطراری مدیر فقط از طریق CLI (`--emergency-recovery-2fa`) و بدون endpoint HTTP ممکن است.
- نتایج دقیق آزمون‌ها و دروازه‌های کیفیت در گزارش نهایی فاز ثبت می‌شود؛ در این سند عدد آزمون ادعا نمی‌شود.

## ۱. اهداف فاز و ارتباط با بریف رسمی

بریف رسمی (صفحهٔ ۵، Phase 10 — Identity Hardening) این محدوده را تعریف می‌کند:

> «Cover account deactivation, 2FA concepts/implementation, security stamps, audit logging and account
> lifecycle scenarios.»

اهداف فاز ۱۰ و نگاشت آن‌ها به بریف:

| هدف | منبع | خروجی قابل نمایش |
|---|---|---|
| غیرفعال‌سازی حساب | Brief ص ۵ | `POST /api/admin/users/{userId}/deactivate` |
| 2FA واقعی با TOTP | Brief + Architecture §۸ | enrollment، challenge، ورود دومرحله‌ای |
| کدهای بازیابی یک‌بارمصرف | Architecture §۸ | مصرف یک‌باره و تولید مجدد |
| Security Stamp | Brief ص ۵ | چرخش stamp در رویدادهای امنیتی |
| Audit امنیتی | Brief ص ۵ | جدول فقط‌افزودنی `AuditLogs` |
| چرخهٔ عمر حساب | Brief ص ۵ | غیرفعال‌سازی/فعال‌سازی + ابطال نشست |
| محافظت از حساب ممتاز | Architecture §۸ | الزام 2FA مدیران، آخرین SuperAdmin |
| Cleanup پس‌زمینهٔ نشست | تصمیم مالک (DECISION 05) | `SessionCleanupHostedService` |
| بازیابی اضطراری مدیر | تصمیم مالک (DECISION 04) | CLI محدود و ممیزی‌شده |

معیار پذیرش اصلی سند معماری: **«حساب غیرفعال حتی با نشست قبلی رد می‌شود.»** این معیار با تست‌های
`Phase10DeactivationApiTests` و `Phase10ConcurrencyApiTests` پوشش داده شده است.

## ۲. Requirements Traceability Matrix

ماتریس کامل ۴۰ ردیفی (`P10-01` تا `P10-40`) با ستون‌های شناسه، شرح، منبع، بخش/صفحه، طبقه‌بندی، محل
پیاده‌سازی، معیار پذیرش، شاهد تست و وضعیت در [phase10-traceability.fa.md](phase10-traceability.fa.md) است.
طبقه‌بندی‌ها: `BRIEF REQUIRED`، `ARCHITECTURE REQUIRED`، `EXISTING CONTRACT`، `PROJECT OWNER DECISION`،
`NECESSARY IMPLEMENTATION DETAIL`، `DEFERRED`، `OUT OF SCOPE`.

نکتهٔ مهم: هیچ تصمیم مالک پروژه (مثل مقدار پیش‌فرض ۳۰ روز Retention یا CLI بازیابی اضطراری) به‌عنوان الزام
مستقیم بریف معرفی نشده است.

## ۳. معماری نهایی فاز

```mermaid
flowchart TD
    C[Client / REST client] -->|HTTPS + CSRF| API[AuthController / AdminController]
    API -->|MediatR| APP[Application: Login, TwoFactorCommands, AccountCommands]
    APP --> TFS[TwoFactorService]
    APP --> ASS[AccountStatusService]
    APP --> SES[SessionService - Phase 09]
    APP --> AUD[IAuditLogWriter]
    TFS --> ID[UserManager / SignInManager / AuthenticatorTokenProvider]
    TFS --> DB[(SQL Server)]
    ASS --> DB
    SES --> DB
    AUD --> DB
    HOST[SessionCleanupHostedService] --> CLN[SessionCleanupService]
    CLN --> DB
    CLI[Program.cs --emergency-recovery-2fa] --> EMR[EmergencyRecoveryService]
    EMR --> DB
```

لایه‌بندی Clean Architecture حفظ شد: Domain (`AuditLog`, `TwoFactorChallenge`) مستقل از Identity/EF/HTTP
است؛ Application فقط به abstractionها (`ITwoFactorService`, `IAccountStatusService`, `IAuditLogWriter`,
`IEmergencyRecoveryService`) وابسته است؛ Infrastructure پیاده‌سازی‌ها را دارد؛ API فقط قرارداد HTTP و
Controller نازک دارد.

## ۴. جریان Login بدون 2FA

برای حساب عادی که `TwoFactorEnabled=false` است و نقش ممتاز ندارد، `AccountService.LoginAsync` دقیقاً
قرارداد فاز ۰۹ را حفظ می‌کند:

1. بارگذاری کاربر، بررسی `IsActive` و `EmailConfirmed`.
2. `CheckPasswordSignInAsync(lockoutOnFailure: true)`.
3. بارگذاری claimهای تأییدشده و بازخوانی وضعیت زنده (`AccessVersion`).
4. چون نه 2FA فعال است و نه نقش ممتاز دارد، `SessionService.CreateSessionAsync(..., twoFactorVerified: false)`
   یک نشست می‌سازد و audit `auth.login.succeeded` در همان تراکنش ثبت می‌شود.
5. پاسخ `200` با `{ accessToken, tokenType, expiresAtUtc, status: "authenticated" }` و کوکی refresh.

میدان `status` افزوده‌ای سازگار با عقب است؛ مشتریان قدیمی که آن را نادیده می‌گیرند همچنان کار می‌کنند.

## ۵. جریان Login با 2FA

```mermaid
sequenceDiagram
    participant C as Client
    participant API as AuthController
    participant ACC as AccountService
    participant TFS as TwoFactorService
    participant DB as SQL Server

    C->>API: POST /api/auth/login (email, password, X-CSRF-TOKEN)
    API->>ACC: LoginAsync
    ACC->>DB: CheckPasswordSignInAsync + بارگذاری نقش‌ها
    alt حساب دارای 2FA
        ACC->>DB: درج TwoFactorChallenge (login_2fa, 5 min)
        ACC-->>API: TwoFactorChallengeIssued
        API-->>C: 200 { status: requiresTwoFactor, challengeToken, expiresAtUtc }
    else مدیر فاقد 2FA
        ACC->>DB: درج TwoFactorChallenge (enroll_2fa, 5 min)
        API-->>C: 200 { status: requiresEnrollment, challengeToken, expiresAtUtc }
    end
    Note over C,DB: هیچ access/refresh/cookie/نشستی صادر نشده است
    C->>API: POST /api/auth/login/2fa (challengeToken, code, X-CSRF-TOKEN)
    API->>TFS: CompleteLoginAsync
    TFS->>DB: BEGIN TRAN + قفل کاربر + اعتبارسنجی challenge
    alt کد TOTP معتبر و تازه
        TFS->>DB: مصرف challenge + ثبت هش کد + ساخت نشست (twoFactorVerified=true)
        TFS->>DB: COMMIT
        API-->>C: 200 { accessToken, status: authenticated } + Set-Cookie refresh
    else کد نامعتبر / replay / منقضی
        TFS->>DB: Attempts++ (حداکثر ۵) + audit مستقل
        API-->>C: 401 auth.denied
    end
```

نکات کلیدی:

- Challenge در جدول `TwoFactorChallenges` با `TokenHash` (SHA-256 توکن تصادفی ۳۲ بایتی)، انقضای مطلق
  **۵ دقیقه**، حداکثر **۵ تلاش** (`DefaultMaxAttempts`)، `AccessVersionSnapshot` و
  `SecurityStampSnapshot` نگهداری می‌شود. مقدار خام فقط یک بار به کلاینت داده می‌شود.
- challenge **هرگز** به‌عنوان Bearer پذیرفته نمی‌شود (تست `A_challenge_token_is_not_accepted_as_a_bearer_access_token`).
- صدور challenge جدید، challengeهای باز قبلی همان کاربر و همان purpose را مصرف (باطل) می‌کند.
- حلقهٔ replay: هر کدی که هش آن عضو حلقهٔ ۵ digest آخرین کدهای پذیرفته‌شده باشد بی‌قید زمان رد می‌شود؛
  پنجرهٔ **۹۰ ثانیه** (بیش از پنجرهٔ ±۶۰ ثانیهٔ provider) فقط برای ستون قدیمی تک‌هش (`LastAcceptedTwoFactorCodeHash`) اعمال می‌شود. کد خام هرگز ذخیره/لاگ/audit نمی‌شود.
- تکمیل هم‌زمان یک challenge (زیر قفل کاربر + `challenge.Consume` با concurrency token) حداکثر یک نشست می‌سازد.

## ۶. جریان TOTP Enrollment

دو مسیر وجود دارد:

### الف) ثبت اجباری مدیر (anonymous + CSRF)

1. مدیر فاقد 2FA با رمز صحیح وارد می‌شود → پاسخ `requiresEnrollment` + `challengeToken`.
2. `POST /api/auth/2fa/enroll/begin` با `{ challengeToken }` (و در صورت بازیابی اضطراری، `recoveryAuthorization`)
   → `200 { sharedKey, authenticatorUri }`. کلید در `PendingAuthenticatorKey` (محافظت‌شده با `IDataProtector`)
   با عمر **۱۵ دقیقه** نگهداری می‌شود.
3. `POST /api/auth/2fa/enroll/confirm` با `{ challengeToken, code }` → `200` با `accessToken`،
   `status: "authenticated"`، `recoveryCodes` (۱۰ کد) و کوکی refresh؛ در همان تراکنش `TwoFactorEnabled=true`،
   `AccessVersion + 1`، ابطال همهٔ نشست‌ها و challengeهای باز و audit `auth.2fa.enabled`.

### ب) ثبت اختیاری کاربر واردشده (Bearer + رمز در بدنه)

1. `POST /api/auth/2fa/setup` با `{ password }` → `200 { sharedKey, authenticatorUri }`؛ اگر 2FA از قبل فعال
   باشد `409 twofactor.already_enabled` (setup ناقص عامل فعال قبلی را از بین نمی‌برد).
2. `POST /api/auth/2fa/confirm` با `{ password, code }` → `200 { recoveryCodes }`؛ `AccessVersion + 1` و
   ابطال نشست‌های قبلی.

هیچ سرویس QR خارجی استفاده نمی‌شود؛ URI به شکل `otpauth://totp/TaskFlow:...` در پاسخ با `no-store` و روی
HTTPS برگردانده می‌شود.

## ۷. جریان Recovery Code

- تولید: `GenerateNewTwoFactorRecoveryCodesAsync(user, 10)` (API استاندارد Identity). کدها فقط **یک بار** در
  پاسخ نمایش داده می‌شوند.
- مصرف: در `CompleteLoginAsync` اگر ورودی ۶ رقم عددی نباشد، به‌عنوان recovery code تلقی و با
  `RedeemTwoFactorRecoveryCodeAsync` (زیر قفل کاربر و در تراکنش) مصرف می‌شود.
- مصرف موفق کد بازیابی یک **رویداد امنیتی کامل** است: `SecurityStamp` چرخش می‌یابد، `AccessVersion + 1`،
  همهٔ نشست‌های قبلی ابطال، همهٔ challengeهای دیگر باطل و audit `auth.recovery_code.used` ثبت می‌شود.
- کد بازیابی جایگزین رمز عبور نیست؛ فقط پس از احراز مرحلهٔ اول (رمز) در قالب challenge پذیرفته می‌شود.
- تولید مجدد (`POST /api/auth/2fa/recovery-codes/regenerate` با `{ password }`): کل مجموعهٔ قبلی را جایگزین
  می‌کند، `SecurityStamp` را می‌چرخاند، `AccessVersion` را تغییر نمی‌دهد و audit
  `auth.recovery_codes.regenerated` ثبت می‌کند.
- `reset-password` عامل دوم را غیرفعال نمی‌کند (فقط `AccessVersion` و نشست‌ها را باطل می‌کند).

## ۸. جریان بازیابی اضطراری مدیر و محدودیت‌های عملیاتی

طبق DECISION 04 (گزینهٔ ب)، یک مسیر **CLI محدود و ممیزی‌شده** برای جلوگیری از قفل دائمی آخرین SuperAdmin
وجود دارد و **هیچ endpoint HTTP** برای آن ساخته نشد:

```text
dotnet run --project src/TaskFlow.API -- --emergency-recovery-2fa <email> --reason "<text>"
```

- هویت اپراتور از محیط خوانده می‌شود (`Environment.UserName@Environment.MachineName`)، نه از آرگومان آزاد.
- تأیید صریح تعاملی (`YES`) پیش از تغییر الزامی است؛ پاسخ دیگر → `emergency.cancelled` و audit شکست.
- هدف باید فعال، تأییدشده، دارای نقش ممتاز و `TwoFactorEnabled=true` باشد؛ وگرنه
  `emergency.ineligible_target` و audit شکست.
- در یک تراکنش: پاک‌کردن کلید Authenticator و کدهای بازیابی، `SecurityStamp` جدید، `AccessVersion + 1`،
  ابطال همهٔ نشست‌ها و challengeها، صدور **مجوز ثبت مجدد یک‌بارمصرف ۳۰ دقیقه‌ای** (هش در
  `TwoFactorRecoveryAuthorizationHash`، مقدار خام فقط یک بار روی کنسول اپراتور) و audit
  `auth.authenticator.emergency_reset`.
- نقش‌ها، permissionها، membershipها، رمز و وضعیت فعال تغییر نمی‌کنند؛ هیچ توکنی صادر نمی‌شود؛ حساب
  همچنان مشمول 2FA اجباری است.
- ثبت عامل دوم جدید پس از بازیابی اضطراری نیازمند همان مجوز است (`POST /api/auth/2fa/enroll/begin` با
  `recoveryAuthorization`)؛ دانستن رمز قبلی به‌تنهایی کافی نیست.

**محدودیت عملیاتی:** این CLI فقط در محیط عملیاتی مورد اعتماد اجرا می‌شود؛ هویت اپراتور از OS می‌آید نه از
HTTP context؛ هیچ framework چندمدیری/تأیید چندنفره/Helpdesk ساخته نشد (OUT OF SCOPE)؛ رکورد audit این مسیر خارج از HTTP نوشته می‌شود و `TraceId` آن `cli:<operator>@<machine>` است (پاک‌سازی‌شده و حداکثر ۶۴ نویسه).

## ۹. دلیل اجباری بودن 2FA برای Admin و SuperAdmin

سند معماری (§۸ بند ۲) صریح می‌گوید «TOTP با Identity، تأیید راه‌اندازی، کدهای بازیابی یک‌بارمصرف و فرایند
بازیابی ممیزی‌شده؛ **برای مدیران اجباری**». DECISION 03 این سیاست را قطعی کرد:

| نقش | 2FA |
|---|---|
| `SuperAdmin` | اجباری |
| `Admin` | اجباری |
| `ProjectManager` | اختیاری |
| `TeamLeader` | اختیاری |
| `Employee` | اختیاری |
| `Viewer` | اختیاری |

«مدیر ممتاز» = دارندهٔ نقش `SuperAdmin` یا `Admin` (همان `RbacCatalog.IsPrivilegedRole`). این تصمیم از
**نقش‌های زندهٔ پایگاه‌داده** خوانده می‌شود، نه از claim توکن (`TwoFactorPolicy.IsMandatory` و
`TwoFactorService.IsMandatoryAsync`).

## ۱۰. تفاوت Admin، SuperAdmin و ProjectManager

| نقش | دامنه | 2FA | مدیریت هویت/نقش |
|---|---|---|---|
| `SuperAdmin` | مدیریت سراسری | اجباری | بله؛ می‌تواند هدف ممتاز را مدیریت کند |
| `Admin` | مدیریت کاربران/نقش‌ها/مجوزها | اجباری | بله؛ اما **نمی‌تواند** هدف ممتاز را مدیریت کند (`RbacRules.CanManageTarget`) |
| `ProjectManager` | ایجاد پروژه و واگذاری کار | اختیاری | خیر؛ هیچ مجوز مدیریت هویت/نقش ندارد |

هیچ نقش یا permission جدیدی در فاز ۱۰ اضافه نشد. `ProjectManager` به‌دلیل نامش مدیر سیستم هویت فرض نشد.

## ۱۱. تفاوت Authentication و Authorization

- **Authentication (احراز هویت):** «این کاربر کیست؟» — با رمز + (در صورت لزوم) عامل دوم، صدور JWT و نشست.
  در فاز ۱۰، ورود مدیر تا تکمیل challenge هیچ نشستی نمی‌سازد.
- **Authorization (مجوزدهی):** «این کاربر چه کاری مجاز است؟» — با RBAC، policy پویا و مجوز مبتنی بر منبع
  (فازهای ۰۶ تا ۰۸). فاز ۱۰ ماتریس دسترسی را تغییر نداد؛ فقط اثبات 2FA را برای نشست ممتاز اضافه کرد.

صرف داشتن JWT معتبر یا نقش در توکن برای عملیات ممتاز کافی نیست: وضعیت زندهٔ حساب، `AccessVersion`،
اعتبار نشست، policy صریح و (برای هدف ممتاز) step-up بررسی می‌شوند.

## ۱۲. تفاوت SecurityStamp، AccessVersion و SessionId

| مفهوم | مسئولیت | محل |
|---|---|---|
| `SecurityStamp` | اعتبار اعتبارنامه/عامل؛ چرخش در تغییر رمز، 2FA، recovery، غیرفعال‌سازی | `AspNetUsers.SecurityStamp` |
| `AccessVersion` | تازگی دسترسی؛ افزایش در رویدادهای امنیتی و تغییر نقش/permission | `AspNetUsers.AccessVersion` + claim `access_version` |
| `SessionId` (`sid`) | اعتبار یک نشست/دستگاه خاص | `RefreshSessions.Id` + claim `sid` |

هر سه مستقل‌اند: `sid` یک دستگاه را باطل می‌کند؛ `AccessVersion` همهٔ JWTهای کاربر را کهنه می‌کند؛
`SecurityStamp` برای اعتبار توکن‌های Identity و snapshot چالش‌ها استفاده می‌شود. stamp خام هرگز در JWT،
DTO، log یا audit قرار نمی‌گیرد.

## ۱۳. چرا تغییر SecurityStamp به‌تنهایی JWT را باطل نمی‌کند

اعتبارسنجی JWT فقط `access_version`، `sid` و وضعیت زندهٔ حساب/نشست را می‌سنجد
(`AccessStateValidationMiddleware` + `AccessStateReader`). JWT هیچ‌گاه `SecurityStamp` را حمل نمی‌کند، پس
تغییر stamp به‌تنهایی اثری روی اعتبار JWT ندارد. به همین دلیل در هر رویداد امنیتی مؤثر، علاوه بر چرخش
stamp، `AccessVersion` نیز افزایش می‌یابد و نشست‌ها/challengeها باطل می‌شوند تا ابطال فوری تضمین شود.

## ۱۴. Security State Transition Matrix

نسخهٔ کامل در [ADR 0014](adr/0014-phase10-identity-hardening.md) بخش ۷ است. خلاصهٔ ستون‌های کلیدی:

| رویداد | Stamp | AccessVersion | نشست‌ها | Challengeها | Audit |
|---|---|---|---|---|---|
| Login موفق بدون 2FA | — | — | نشست جدید | — | ✓ |
| صدور challenge | — | — | — | جدید؛ قبلی‌ها باطل | ✓ |
| تکمیل challenge (TOTP) | — | — | نشست با اثبات 2FA | مصرف یک‌باره | ✓ |
| تکمیل challenge (Recovery) | ✓ | +۱ | همه باطل؛ نشست جدید | مصرف + بقیه باطل | ✓ |
| تأیید Enrollment | ✓ | +۱ | همه باطل؛ نشست جدید | مصرف + بقیه باطل | ✓ |
| غیرفعال‌سازی عامل | ✓ | +۱ | همه باطل | باطل | ✓ |
| تولید مجدد Recovery Codes | ✓ | — | — | باطل (snapshot) | ✓ |
| Reset رمز | ✓ | +۱ | همه باطل | باطل | ✓ |
| غیرفعال‌سازی حساب | ✓ | +۱ | همه باطل | باطل | ✓ |
| فعال‌سازی مجدد | ✓ | +۱ | هیچ نشستی زنده نمی‌شود | باطل | ✓ |
| بازیابی اضطراری CLI | ✓ | +۱ | همه باطل | باطل | ✓ |
| Refresh Reuse | — | — | خانواده باطل | — | ✓ (مستقل) |

## ۱۵. جریان Account Deactivation

```mermaid
flowchart TD
    A[POST /api/admin/users/{id}/deactivate] --> B[DeactivateAccountCommandHandler]
    B --> C{actor == target?}
    C -->|بله| C1[403 account.self_deactivation]
    C -->|خیر| D{RbacRules.CanManageTarget?}
    D -->|خیر| D1[404 user.not_found]
    D -->|بله| E{هدف ممتاز؟}
    E -->|بله و بدون step-up| E1[403 privileged.step_up_required]
    E -->|خیر یا step-up معتبر| F[AccountStatusService.SetActiveAsync false]
    F --> G[قفل SuperAdmin + قفل کاربر]
    G --> H{آخرین SuperAdmin فعال؟}
    H -->|بله| H1[409 rbac.last_superadmin]
    H -->|خیر| I[تراکنش: IsActive=false, AccessVersion+1, SecurityStamp جدید]
    I --> J[RevokeAllForUserAsync deactivated + باطل‌کردن challengeها]
    J --> K[audit account.deactivated در همان تراکنش]
    K --> L[COMMIT -> 204]
```

- Endpointها: `POST /api/admin/users/{userId}/deactivate` و `POST /api/admin/users/{userId}/reactivate` با
  `[RequiresPermission(Users.Manage)]`؛ actor از Principal؛ هدف ممتاز نیازمند step-up.
- غیرفعال‌سازی **idempotent** است: تکرار بدون تغییر وضعیت، بدون audit دوم `204` می‌دهد.
- کاربر فیزیکی حذف نمی‌شود.

## ۱۶. رفتار نشست‌های قبلی پس از غیرفعال‌سازی

پس از commit غیرفعال‌سازی، حساب **حتی با JWT و refresh معتبر قبلی** به منبع محافظت‌شده دسترسی ندارد:

- **Access:** `AccessStateValidationMiddleware` با `IsActive=false` (و `AccessVersion` کهنه) → `401`.
- **Refresh:** `SessionService.RefreshAsync` نشست/کاربر را بازبینی می‌کند → `401` و خانواده باطل.
- **Challenge باز:** در همان تراکنش `ConsumedAtUtc` می‌گیرد؛ تکمیل آن `401` می‌دهد.
- **Login:** حساب غیرفعال با `auth.denied` رد می‌شود.
- **فعال‌سازی مجدد:** هیچ نشست، challenge یا دسترسی قدیمی را زنده نمی‌کند؛ کاربر باید دوباره وارد شود.
- مرز درخواست در حال اجرا: تازگی در «زمان پذیرش درخواست» بررسی می‌شود؛ درخواستی که پیش از commit از
  middleware عبور کرده ممکن است کامل شود، اما **درخواست بعدی** `401` می‌گیرد.

## ۱۷. تفاوت Application Log و Security Audit

| جنبه | Application Log | Security Audit |
|---|---|---|
| هدف | تشخیص/عیب‌یابی | پاسخ‌گویی امنیتی و تاریخچهٔ رویداد |
| محل | `ILogger` / خروجی کنسول | جدول `AuditLogs` |
| ساختار | متن آزاد | مدل ثابت: `Id, ActorId?, Action, ResourceType, ResourceId, Outcome, OccurredAtUtc, TraceId` |
| تغییرپذیری | موقت | فقط‌افزودنی (برنامه + trigger) |
| محتوا | فقط شمارش/مدت/نوع خطا | واژگان ثابت `AuditActions`؛ بدون داده آزاد ورودی |

هیچ رمز، کد TOTP، recovery code، secret، token، cookie، stamp خام یا header حساس در هیچ‌کدام ثبت نمی‌شود.

## ۱۸. مرزهای Transaction و Audit

- **موفق:** `IAuditLogWriter.Add` رکورد را به همان `DbContext` و تراکنش تغییر اضافه می‌کند؛ شکست ثبت
  audit تراکنش را برمی‌گرداند (**fail-closed**).
- **ردشده:** `TryWriteIndependentAsync` با scope و `DbContext` مستقل نوشته می‌شود تا rollback مسیر اصلی آن
  را از بین نبرد؛ شکست آن فقط لاگ می‌شود و پاسخ امنیتی (401/403) را تغییر نمی‌دهد.
- **Reuse:** ابطال خانواده ابتدا commit می‌شود و سپس audit مستقل نوشته می‌شود تا شکست audit ابطال را از
  بین نبرد.
- **کد دومرحله‌ای/ثبت:** رویداد `auth.2fa.challenge_issued` و `auth.login.succeeded` مسیر دومرحله‌ای در همان تراکنش ثبت می‌شوند (شاهد: `Phase10AuditCoverageApiTests`).
- **رد ممتاز:** `authorization.denied` (result `denied`) برای عملیات ممتاز رد‌شده (self-operation، step-up، نقش محافظت‌شده، آخرین SuperAdmin) مستقل نوشته می‌شود.
- **شکست `IdentityResult`:** اگر Identity نتواند تغییر امنیتی را persist کند، تراکنش rollback و `500 auth.identity_write_failed` (یا `emergency.identity_write_failed`) برگردانده می‌شود.
- **Append-only در برنامه:** `AuditLogSaveChangesInterceptor` هر `Modified`/`Deleted` روی `AuditLog` را رد
  می‌کند.
- **Append-only در DB:** trigger `TR_AuditLogs_AppendOnly` (`INSTEAD OF UPDATE, DELETE`) با `THROW` جلوی
  تغییر خام را می‌گیرد (DENY به‌تنهایی برای `sa` بی‌اثر است).

## ۱۹. تفاوت Expiration و Retention

- **Expiration (انقضا):** زمانی که نشست/توکن از نظر امنیتی دیگر معتبر نیست (`ExpiresAtUtc` خانواده،
  `RevokedAtUtc`، `ConsumedAtUtc`). پس از انقضا، refresh/access رد می‌شود.
- **Retention (نگهداری):** مدتی که **پس از انقضای مطلق** رکورد در پایگاه‌داده می‌ماند تا سابقهٔ تشخیص reuse و
  audit حفظ شود. حذف فیزیکی فقط پس از پایان مهلت نگهداری مجاز است.

صرف انقضای JWT یا مصرف یک refresh مجوز حذف خانواده نیست؛ دادهٔ لازم برای تشخیص reuse تا مرز
`ExpiresAtUtc + RetentionDays` حفظ می‌شود.

## ۲۰. سیاست Cleanup و دلیل انتخاب ۳۰ روز

`SessionCleanupOptions` (بخش `SessionCleanup` در `appsettings.json`):

| کلید | پیش‌فرض | بازهٔ معتبر | توضیح |
|---|---|---|---|
| `Enabled` | `true` | — | خاموشی کامل job |
| `RetentionDays` | `30` | `0..3650` | مهلت نگهداری پس از انقضای مطلق |
| `IntervalHours` | `24` | `1..168` | فاصلهٔ اجرای دوره‌ای |
| `BatchSize` | `500` | `1..5000` | اندازهٔ هر دسته |

`SessionCleanupService.RunOnceAsync` دسته‌ای (به ترتیب `ExpiresAtUtc`) نشست‌هایی را حذف می‌کند که
`ExpiresAtUtc + RetentionDays < now`. برای هر خانواده: تراکنش کوتاه + قفل کاربر سپس خانواده، بازبینی اتمیک صلاحیت،
حذف ابتدا `RefreshTokens` سپس `RefreshSessions` (FK Restrict). نشست فعال هرگز حذف نمی‌شود؛ Audit و
کاربران و جدول‌های کسب‌وکار دست‌نخورده می‌مانند. challengeهای منقضی نیز با همان مهلت پاک می‌شوند.

**دلیل ۳۰ روز:** این مقدار یک **تصمیم مالک پروژه (DECISION 05)** است، نه الزام بریف یا معماری. ۳۰ روز
پنجرهٔ کافی برای تشخیص reuse و بررسی امنیتی فراهم می‌کند بدون آن‌که جدول‌ها بی‌نهایت رشد کنند؛ مقدار قابل
تنظیم است تا مالک بتواند سیاست را تغییر دهد. `SessionCleanupOptionsValidator` مقادیر خارج از بازه را در
startup رد می‌کند.

## ۲۱. Refresh Token Reuse Detection پس از Cleanup

- تشخیص reuse به وجود رکورد توکن مصرف‌شده در خانوادهٔ فعال وابسته است. تا وقتی `ExpiresAtUtc + RetentionDays`
  نگذشته، رکورد حفظ می‌شود و reuse همچنان قابل تشخیص است.
- پس از پایان مهلت نگهداری، خانوادهٔ **منقضی** (نه فعال) حذف می‌شود؛ توکن منقضی/باطل قدیمی مبنای DoS
  نیست (ترتیب وضعیت: `revoked > expired > consumed > active`).
- Cleanup هرگز نشست فعال یا خانوادهٔ قابل تمدید را حذف نمی‌کند، پس سابقهٔ تشخیص reuse برای نشست‌های فعال
  از بین نمی‌رود.
- اجرای job مستقل از اعتبارسنجی لحظه‌ای درخواست است: اعتبار access/refresh در زمان درخواست کنترل می‌شود،
  نه با اتکا به اجرای job.

## ۲۲. قراردادهای Frontend آینده

این بخش قرارداد مورد انتظار کلاینت آینده را تعریف می‌کند (هیچ Frontend واقعی در مخزن نیست):

| Endpoint | احراز | CSRF | ورودی | موفق | خطاهای پایدار |
|---|---|---|---|---|---|
| `GET /api/auth/csrf` | anonymous | — | — | `200 { csrfToken }` + cookie `__Secure-tf_csrf` | — |
| `POST /api/auth/login` | anonymous | `X-CSRF-TOKEN` | `{ email, password }` | `200 authenticated` یا `200 requiresTwoFactor` / `requiresEnrollment` | `400 auth.csrf_invalid`, `401 auth.denied`, `429 rate.limited` |
| `POST /api/auth/login/2fa` | anonymous | `X-CSRF-TOKEN` | `{ challengeToken, code }` | `200 authenticated` + cookie refresh | `401 auth.denied` |
| `POST /api/auth/2fa/enroll/begin` | anonymous | `X-CSRF-TOKEN` | `{ challengeToken, recoveryAuthorization? }` | `200 { sharedKey, authenticatorUri }` | `401 auth.denied` |
| `POST /api/auth/2fa/enroll/confirm` | anonymous | `X-CSRF-TOKEN` | `{ challengeToken, code }` | `200 authenticated` + `recoveryCodes` + cookie | `401 auth.denied` |
| `POST /api/auth/2fa/setup` | Bearer | — | `{ password }` | `200 { sharedKey, authenticatorUri }` | `401 auth.unauthorized`, `409 twofactor.already_enabled`, `500 auth.identity_write_failed` |
| `POST /api/auth/2fa/confirm` | Bearer | — | `{ password, code }` | `200 { recoveryCodes }` | `401`, `409 twofactor.already_enabled`, `500 auth.identity_write_failed` |
| `POST /api/auth/2fa/recovery-codes/regenerate` | Bearer | — | `{ password }` | `200 { recoveryCodes }` | `401`, `409 twofactor.not_enabled`, `500 auth.identity_write_failed` |
| `POST /api/auth/2fa/disable` | Bearer | — | `{ password, code }` | `204` | `401`, `403 twofactor.mandatory`, `409 twofactor.not_enabled`, `500 auth.identity_write_failed` |
| `POST /api/admin/users/{userId}/deactivate` | Bearer | — | — | `204` | `403 account.self_deactivation`, `403 privileged.step_up_required`, `404 user.not_found`, `409 rbac.last_superadmin` |
| `POST /api/admin/users/{userId}/reactivate` | Bearer | — | — | `204` | `403 account.self_operation`, `403 privileged.step_up_required`, `404`, `409` |

نکته: endpointهای Bearer (setup/confirm/regenerate/disable و admin) **هدر ضدجعل ندارند** چون cookie‌محور
نیستند؛ آن‌ها با Bearer احراز و با رمز در بدنه احراز مجدد می‌شوند. عملیات cookie‌محور (login، login/2fa،
enroll، refresh، logout) هدر `X-CSRF-TOKEN` را الزامی دارند.

## ۲۳. رفتار مورد انتظار HTTP Interceptor آینده

کلاینت آینده باید این رفتارها را پیاده کند (فقط قرارداد، نه پیاده‌سازی موجود):

- **Single-flight refresh:** همهٔ مسیرهای refresh برای یک نسل نشست از یک عملیات مشترک استفاده کنند؛
  درخواست‌های هم‌زمان همان نتیجه را منتظر بمانند. دو refresh هم‌زمان با یک توکن، بازنده را به reuse و ابطال
  کل خانواده می‌کشد.
- **CSRF:** پیش از هر POST cookie‌محور، `GET /api/auth/csrf` و ارسال `X-CSRF-TOKEN` + cookie jar.
- **پاسخ `requiresTwoFactor` / `requiresEnrollment`:** مسیر را به صفحهٔ challenge یا enrollment ببرند؛
  هیچ access token یا نشستی تا تکمیل challenge وجود ندارد.
- **401 از refresh/login/challenge:** وارد حلقهٔ refresh نشوند؛ به ورود مجدد هدایت کنند.
- **401 روی منبع محافظت‌شده:** فقط یک بار refresh امن و حداکثر یک بازپخش درخواست ایمن؛ در شکست، نتیجهٔ
  یکسان به منتظران.
- **403 `privileged.step_up_required`:** نیازمند ورود مجدد با 2FA (step-up) برای عملیات ممتاز.
- **401 پس از غیرفعال‌سازی/ابطال:** پاک‌کردن حالت محلی و ورود مجدد؛ نشست قدیمی هرگز برنمی‌گردد.
- **403 `twofactor.mandatory`:** مدیر نمی‌تواند 2FA را خاموش کند؛ UI باید این را غیرفعال نشان دهد.
- **no-store:** پاسخ‌های `/api/auth/*` با `Cache-Control: no-store` هستند؛ کلاینت نباید کش کند.

## ۲۴. تغییرات Database و Migration

Migration‌های فاز ۱۰ (به ترتیب اعمال): `20261223115911_AddPhase10IdentityHardening` و `20261223150827_AddPhase10ReplayRing`

- جدول `AuditLogs`: `Id (bigint identity)`، `ActorId?`، `Action`، `ResourceType`، `ResourceId`، `Outcome`،
  `OccurredAtUtc`، `TraceId`؛ FK به `AspNetUsers` با `NoAction`؛ indexهای
  `(ResourceType, ResourceId, OccurredAtUtc)`، `(ActorId, OccurredAtUtc)`، `(Action, OccurredAtUtc)`.
- جدول `TwoFactorChallenges`: `Id`، `UserId`، `Purpose`، `TokenHash` (unique)، `CreatedAtUtc`،
  `ExpiresAtUtc`، `ConsumedAtUtc?`، `Attempts`، `MaxAttempts`، `AccessVersionSnapshot`،
  `SecurityStampSnapshot`، `ConcurrencyStamp`؛ FK به کاربر (Restrict).
- ستون‌های `AspNetUsers`: `LastAcceptedTwoFactorCodeHash`، `LastAcceptedTwoFactorCodeAtUtc`،
  `PendingAuthenticatorKey`، `PendingAuthenticatorKeyCreatedAtUtc`، `TwoFactorRecoveryAuthorizationHash`،
  `TwoFactorRecoveryAuthorizationExpiresAtUtc`.
- ستون افزوده‌شده در `AddPhase10ReplayRing` (migration دوم فاز): `AspNetUsers.LastAcceptedTwoFactorCodeHashes` (`nvarchar(324)`) — حلقه‌ی digest کدهای TOTP پذیرفته‌شده (حداکثر ۵ مورد) برای تشخیص replay.
- ستون `RefreshSessions.TwoFactorVerifiedAtLogin` (bit، پیش‌فرض `false`).
- Trigger `TR_AuditLogs_AppendOnly` (INSTEAD OF UPDATE, DELETE).
- مسیر بازگشت (`Down`) تریگر را با `DROP TRIGGER [TR_AuditLogs_AppendOnly]` (بدون بند نامعتبر `ON [...]`) حذف می‌کند؛ صحت مسیر بازگشت با تست `Migrations_roll_back_to_v090_removing_only_the_phase10_schema` واقعاً اجرا و تأیید شد.

ارتقا از `v0.9.0` دادهٔ موجود را حفظ می‌کند؛ نشست‌های قدیمی `TwoFactorVerifiedAtLogin = 0` می‌گیرند و
نشست‌های ممتاز v0.9.0 بدون اثبات 2FA رد می‌شوند (شاهد: `Phase10MigrationUpgradeTests`). مسیر بازگشت هر دو migration نیز اجرا و بررسی می‌شود؛ همین تست یک عیب واقعی T-SQL در `DROP TRIGGER` را کشف کرد که اصلاح شد.

## ۲۵. راهنمای اجرای پروژه

```powershell
dotnet restore TaskFlow.sln
dotnet build TaskFlow.sln -c Release --no-restore
dotnet run --project src/TaskFlow.API
```

- در Development، migration خودکار اعمال می‌شود (`Database:MigrateOnStartup`) و Swagger UI در دسترس است.
- برای ساخت SuperAdmin اولیه: `dotnet run --project src/TaskFlow.API -- --bootstrap-superadmin <email>`.
- تنظیمات غیرحساس در `appsettings.json`: `SessionCleanup`، `DataProtection:KeysPath`، `Refresh`،
  `RefreshCookie`، `Cors:AllowedOrigins`. هیچ مقدار حساسی در مخزن نیست.

## ۲۶. راهنمای اجرای تست‌ها

```powershell
dotnet test TaskFlow.sln -c Release --no-build
dotnet format TaskFlow.sln --verify-no-changes --no-restore
dotnet package list --project TaskFlow.sln --vulnerable --include-transitive
```

تست‌های فاز ۱۰:

- **Domain:** `TwoFactorChallengeTests`, `AuditLogTests`.
- **Application:** `TwoFactorPolicyTests`, `TwoFactorValidatorTests`,
  `DeactivateAccountCommandHandlerTests`, `ReactivateAccountCommandHandlerTests`.
- **API/سرتاسری (`tests/TaskFlow.API.Tests/Phase10/`):** `Phase10ChallengeApiTests`,
  `Phase10TwoFactorEnrollmentApiTests`, `Phase10RecoveryCodeApiTests`, `Phase10AdminPolicyApiTests`,
  `Phase10DeactivationApiTests`, `Phase10ConcurrencyApiTests`, `Phase10AuditApiTests`,
  `Phase10AuditAppendOnlyTests`, `Phase10EmergencyRecoveryTests`, `Phase10MigrationUpgradeTests`,
  `Phase10ContractApiTests`, `Phase10SecurityStateTransitionTests`, `Phase10AuditCoverageApiTests`, `Phase10SecurityContractApiTests`.
- **Cleanup:** `SessionCleanupTests` (مرز انقضا/نگهداری، مرز دقیق نگهداری challenge، دسته‌بندی، idempotency، اجرای هم‌زمان refresh/logout با cleanup، لغو،
  حالت خاموش، حفظ Audit، validator (شامل سقف بالا) و ثبت hosted service).

تست‌های یکپارچه به SQL Server ایزوله نیاز دارند (مانند فازهای قبل). هیچ تستی skip/حذف نشد.

## ۲۷. راهنمای Smoke Test

Smoke واقعی روی HTTPS با SQL Server موقت، cookie jar مستقل و CSRF واقعی انجام می‌شود. جریان‌های فاز ۰۹
(login، refresh، reuse، logout) حفظ می‌شوند و این جریان‌ها اضافه می‌شوند:

1. `GET /api/auth/csrf` → توکن و cookie ضدجعل.
2. `POST /api/auth/login` مدیر → `requiresEnrollment`؛ سپس `enroll/begin` + `enroll/confirm` → نشست + کدهای
   بازیابی.
3. `POST /api/auth/login` مدیر دارای 2FA → `requiresTwoFactor`؛ `login/2fa` با کد معتبر → `authenticated`.
4. شکست کنترل‌شده: کد نامعتبر → `401 auth.denied` و افزایش `Attempts`.
5. recovery یک‌بارمصرف: `login/2fa` با کد بازیابی → نشست جدید و ابطال نشست قبلی.
6. مدیر فاقد عامل: ورود رمز فقط `requiresEnrollment` می‌دهد، نه نشست.
7. غیرفعال‌سازی: `POST /api/admin/users/{id}/deactivate` → سپس access و refresh سابق `401`.
8. ثبت وضعیت HTTP، اثر DB و Audit بدون چاپ اسرار.

مجموعهٔ آمادهٔ درخواست‌ها: [phase10-identity-hardening.http](requests/phase10-identity-hardening.http).

نتیجهٔ اجرای خودکار (۱۴۰۵/۱۰/۰۳): هارنس موقت خارج از مخزن روی دیتابیس ایزولهٔ `TaskFlow_Smoke_<guid>` با
Kestrel روی HTTPS و گواهی موقت، ۲۰ بررسی را PASS کرد (login، refresh/rotation/replay، 2FA challenge،
TOTP درست/غلط، recovery code، ابطال نشست قبلی، requiresEnrollment، deactivate، رد access/refresh
غیرفعال، ردیف‌های Audit و `IsActive=false`) و دیتابیس موقت سپس حذف شد. هیچ مقدار حساسی در خروجی چاپ نشد.

## ۲۸. نمونهٔ Request و Response پاک‌سازی‌شده

**ورود با 2FA (challenge):**

```http
POST /api/auth/login
Content-Type: application/json
X-CSRF-TOKEN: <csrf-token>

{ "email": "test@example.com", "password": "<password>" }
```

```json
{
  "status": "requiresTwoFactor",
  "challengeToken": "<challenge-token>",
  "expiresAtUtc": "2026-12-23T12:00:00+00:00"
}
```

**تکمیل challenge:**

```http
POST /api/auth/login/2fa
Content-Type: application/json
X-CSRF-TOKEN: <csrf-token>

{ "challengeToken": "<challenge-token>", "code": "<totp-code>" }
```

```json
{
  "accessToken": "<access-token>",
  "tokenType": "Bearer",
  "expiresAtUtc": "2026-12-23T12:10:00+00:00",
  "status": "authenticated"
}
```

**خطای پایدار:**

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.2",
  "title": "Unauthorized",
  "status": 401,
  "detail": "The verification code is invalid or the challenge has expired.",
  "code": "auth.denied",
  "traceId": "0HN..."
}
```

همهٔ مقادیر بالا placeholder هستند؛ هیچ token، کد یا رمز واقعی در مستندات نیست.

## ۲۹. سناریوهای شکست و نحوهٔ مدیریت آن‌ها

| سناریو | رفتار سرور | نتیجه |
|---|---|---|
| کد TOTP نامعتبر | `Attempts++` بدون مصرف challenge | `401 auth.denied`؛ پس از ۵ تلاش challenge باطل |
| replay همان کد معتبر (حلقه‌ی ۵ digest آخر + پنجره‌ی ۹۰ ثانیه‌ی تک‌هش قدیمی) | `IsReplay` | `401 auth.denied` |
| challenge منقضی/مصرف‌شده/نامرتبط | `IsChallengeValid` رد می‌کند | `401 auth.denied` |
| challenge به‌عنوان Bearer | middleware آن را JWT نمی‌داند | `401` |
| دو تأیید هم‌زمان یک challenge | قفل کاربر + `challenge.Consume` با concurrency token | فقط یک نشست |
| دو challenge مستقل با یک کد TOTP | حلقهٔ replay (۵ digest آخر) | دومی `401` |
| مصرف هم‌زمان یک recovery code | قفل کاربر + تراکنش | فقط یک نشست |
| تلاش مدیر برای خاموش‌کردن 2FA | `IsMandatoryAsync` | `403 twofactor.mandatory` |
| غیرفعال‌سازی آخرین SuperAdmin (هم‌زمان) | قفل `TaskFlow:SuperAdmin` | حداکثر یکی موفق؛ دیگری `409 rbac.last_superadmin` |
| Admin تلاش برای هدف ممتاز | `RbacRules.CanManageTarget` | `404 user.not_found` (پنهان‌سازی) |
| self-operation | actor == target | `403 account.self_deactivation` / `account.self_operation` |
| تکمیل challenge هم‌زمان با غیرفعال‌سازی | قفل کاربر + snapshot نسخه | هیچ نشستی صادر نمی‌شود |
| refresh هم‌زمان با غیرفعال‌سازی | قفل خانواده + بازبینی | `401` و توکن چرخش نمی‌یابد |
| نتیجهٔ ناموفق `IdentityResult` هنگام تغییر امنیتی | rollback تراکنش | `500 auth.identity_write_failed` / `emergency.identity_write_failed`؛ وضعیت امنیتی تغییر نمی‌کند |
| تلاش برای غیرفعال‌سازی حساب خود یا هدف ممتاز بدون step-up | `account.self_*` / `privileged.step_up_required` | `403` + `authorization.denied` ثبت می‌شود |
| تکرار رمز غلط روی `/api/auth/2fa/disable` | تراکنش کوتاه زیر قفل کاربر (`SessionLocks.User`) + `ReloadAsync`؛ شمارندهٔ Lockout حفظ می‌شود | پس از ۵ تلاش `auth.account.locked` و قفل حساب؛ شمارش تلاش‌های موازی گم نمی‌شود (شاهد: `Phase10AuditCoverageApiTests`, `Phase10ConcurrencyApiTests`) |
| شکست ثبت audit موفق | fail-closed | تراکنش برمی‌گردد |
| شکست ثبت audit ردشده | مستقل | پاسخ امنیتی حفظ می‌شود |
| شکست audit پس از reuse | ابطال ابتدا commit | ابطال حفظ می‌شود |
| بازیابی اضطراری روی هدف نامعتبر/لغو اپراتور | `emergency.ineligible_target` / `emergency.cancelled` | بدون تغییر + audit شکست |

## ۳۰. محدودیت‌های واقعی و موارد Deferred

- **Frontend واقعی و single-flight کلاینت:** `DEFERRED BY PROJECT OWNER — FRONTEND PROJECT` (DECISION 01).
  هیچ کلاینت واقعی یا HTTP Interceptor ساخته نشد؛ فقط قرارداد مستند شد.
- **CI:** workflow `.github/workflows/ci.yml` شامل locked restore، build Release، format، architecture tests، unit/integration روی SQL Server ایزوله، migration validation، vulnerability scan، secret scan و Docker image build است؛ روی PR #8 سبز شد.
- **انتشار:** `v0.10.0` از طریق GitFlow (feature → develop → release/v0.10.0 → main) منتشر می‌شود.
- **`MutableTimeProvider`:** متد `CreateTimer` ندارد؛ بنابراین تست hosted-cleanup فقط اثبات می‌کند که
  حداقل یک اجرا کامل شده است، نه زمان‌بندی دقیق چند دور.
- **سطح عمومی:** `SessionCleanupOptions`، `ISessionCleanupService` و `SessionCleanupSummary` عمومی
  (`public`) هستند تا از host و تست قابل استفاده باشند.
- **هویت اپراتور اضطراری:** `EmergencyRecoveryService` هویت اپراتور را از OS
  (`Environment.UserName@Environment.MachineName`) می‌گیرد، نه از HTTP context؛ این یک مرز اعتماد
  عملیاتی است.
- **Data Protection چند replica:** بدون تنظیم `DataProtection:KeysPath` مشترک، کلیدها فقط روی یک replica
  پایدار می‌مانند.
- **Audit API/SIEM/Dashboard:** `OUT OF SCOPE`؛ هیچ endpoint عمومی خواندن/ویرایش/حذف Audit ساخته نشد.
- **Helpdesk / Multi-Admin Approval / Break-Glass Framework:** `OUT OF SCOPE`.
- **فاز ۱۱ و ۱۲:** `OUT OF SCOPE`.
- **بازگشت به v0.9.0:** یعنی از دست رفتن سیاست 2FA اجباری؛ این ریسک در rollback باید لحاظ شود.
- **رفع Lost Update شمارش تلاش ناموفق (`VerifyPasswordAsync`):** اکنون در تراکنش کوتاه زیر قفل کاربر (`SessionLocks.User`) و پس از `ReloadAsync` اجرا می‌شود و تراکنش حتی در صورت رمز غلط commit می‌شود تا شمارندهٔ Lockout مستقل از تراکنش اصلی باقی بماند. شاهد: `Phase10ConcurrencyApiTests` (اثبات قطعی با `PauseGate`: ۴ تلاش موازی → `AccessFailedCount == 4`؛ و رسیدن به قفل بدون گم‌شدن تلاش). مسیر `AccountService.LoginAsync` همچنان خارج از قفل است و در دامنهٔ این مورد نیست.
- **سناریوی شکست پایگاه‌داده در Cleanup:** با trigger موقت SQL روی `RefreshSessions` (AFTER DELETE، خطای 51001) که دستور حذف *دوم* (پس از حذف توکن‌ها) را می‌شکند تست شد: اجرای اول `SqlException 51001` می‌دهد و کل حذف چنددستوری برمی‌گردد (نشست و هر دو توکن دست‌نخورده)؛ پس از حذف trigger اجرای بعدی نشست را حذف می‌کند. شاهد: `Cleanup_rolls_back_on_a_real_database_failure_and_recovers_on_the_next_run`. بدون تغییر معماری (فقط seam موجود `ISessionCleanupService`).
- **ریشه‌یابی ناپایداری `Concurrent_logout_during_cleanup`:** علت، اجرای پس‌زمینهٔ `SessionCleanupHostedService` در host مشترک تست بود که با logout هم‌زمان مسابقه می‌ساخت. در fixture تست، `SessionCleanup:Enabled=false` شد و تست اختصاصی hosted-service آن را با `WithWebHostBuilder` فعال می‌کند. ۲۰/۲۰ تکرار موازی (۴۰ اجرا) بدون شکست.
- **ترتیب قفل Cleanup:** ابتدا `SessionLocks.User` سپس `SessionLocks.Family` (هم‌ترتیب با `SessionService`) تا با logout-all/deactivation ددلاک نشود.
- **تست تریگر append-only:** `Database_trigger_blocks_a_raw_update_and_delete` اکنون وجود trigger `TR_AuditLogs_AppendOnly` را assert و زنجیرهٔ `InnerException` را برای `SqlException.Number == 51000` و پیام «AuditLogs is append-only.» بررسی می‌کند؛ ناپایداری wrapper لاگ برطرف شد.
- **خروجی CLI اضطراری (Kuhn-F5):** مجوز یک‌بارمصرف بازثبت عمداً یک بار روی stdout چاپ می‌شود (فقط برای اپراتور تعاملی)؛ در خودکارسازی نباید stdout ذخیره شود. تست Full-Process (`Phase10EmergencyRecoveryCliTests`) ثابت می‌کند هیچ راز دیگری (کلید Authenticator، recovery code، رمز، stamp، کلید JWT، رمز DB) در stdout/stderr نشت نمی‌کند.
- **R10-06 (نشست ممتاز بدون اثبات 2FA):** اکنون middleware و refresh هر دو 401 می‌دهند؛ مصرف موفق recovery code `SecurityStamp` را می‌چرخاند؛ مجوز بازیابی اضطراری یک‌بارمصرف است (انقضا `MinValue`). شاهد: `Phase10RecoveryCodeApiTests`, `Phase10EmergencyRecoveryTests`.
- **Kuhn-F2 (چرخش stamp روی recovery و یک‌بارمصرف‌بودن مجوز بازیابی):** مصرف موفق recovery code در `login/2fa` `SecurityStamp` را می‌چرخاند، `AccessVersion` را افزایش می‌دهد و نشست‌ها/challengeهای قبلی را باطل می‌کند؛ مجوز بازیابی اضطراری پس از نخستین `enroll/begin` با انقضا `MinValue` یک‌بارمصرف می‌شود. شاهد: `Phase10RecoveryCodeApiTests`, `Phase10EmergencyRecoveryTests`.
- **بازاحرازی پس از تأیید رمز (رفع TOCTOU):** در چهار مسیر step-up، پس از گرفتن قفل کاربر و بارگذاری مجدد، `SecurityStamp` با مقدار تأییدشده مقایسه می‌شود؛ اگر در فاصلهٔ تأیید رمز و تغییر، بازیابی اضطراری/غیرفعال‌سازی رخ داده باشد درخواست با `401 auth.denied` رد می‌شود.
- **بازیابی مجدد پس از ثبت‌نام نیمه‌کاره:** اگر ثبت‌نام پس از `enroll/begin` قطع شود، `IsEligibleTargetAsync` حساب ممتاز دارای هش مجوز را می‌پذیرد تا اپراتور بتواند CLI را دوباره اجرا و مجوز تازه صادر کند (رفع گرفتارشدن دائمی). شاهد: `Emergency_recovery_can_be_reissued_when_enrollment_was_interrupted`.
- **تقویت شواهد آزمون:** `Phase10AtomicityFaultInjectionTests` نوع استثنای تزریقی اختصاصی و شمارندهٔ interceptor را assert می‌کند و مسیر reuse را نیز پوشش می‌دهد؛ `Phase10ConcurrencyApiTests` همهٔ شرکت‌کنندگان را پیش از قفل متوقف و آستانهٔ قفل را دقیق (۵) می‌سنجد؛ `Phase10EmergencyRecoveryCliTests` فهرست راز را برای هر هدف جداگانه می‌سازد؛ تست کوکی CSRF ویژگی‌های `secure`/`httponly`/`samesite=lax`/`path=/api/auth` را دقیق بررسی می‌کند؛ تست audit ناشناس افزایش شمارش را می‌سنجد؛ تست replay تعداد نشست و مصرف یک‌باره را می‌سنجد؛ تست لغو بازیابی، کلید Authenticator را بدون تغییر می‌سنجد.

## ۳۱. دموهای قابل تکرار

هر دمو شامل فیلدهای الزامی است: Preconditions، Request، Expected Response، Expected Database State،
Expected Audit Event، Failure Case، Relevant Code Location، Explanation.

### دمو ۱ — ورود فقط با رمز (حساب بدون 2FA)

- **Preconditions:** کاربر عادی تأییدشده و فعال با `TwoFactorEnabled=false` و نقش غیرممتاز.
- **Request:** `POST /api/auth/login` با `{ email, password }` و `X-CSRF-TOKEN`.
- **Expected Response:** `200` با `{ accessToken, tokenType, expiresAtUtc, status: "authenticated" }` +
  `Set-Cookie: __Secure-tf_refresh`.
- **Expected Database State:** ردیف جدید در `RefreshSessions` با `TwoFactorVerifiedAtLogin=false`؛
  `TwoFactorChallenges` تغییری نمی‌کند.
- **Expected Audit Event:** `auth.login.succeeded` (success) در `AuditLogs`.
- **Failure Case:** رمز غلط → `401 auth.denied` + `auth.login.failed`؛ قفل → `auth.account.locked`.
- **Relevant Code Location:** `AccountService.LoginAsync`، `AuthController.Login`.
- **Explanation:** مسیر بدون 2FA قرارداد فاز ۰۹ را حفظ می‌کند.

### دمو ۲ — چالش ورود 2FA

- **Preconditions:** کاربر با `TwoFactorEnabled=true` و authenticator ثبت‌شده.
- **Request:** `POST /api/auth/login` سپس `POST /api/auth/login/2fa` با `{ challengeToken, code }`.
- **Expected Response:** اولی `200 { status: "requiresTwoFactor", challengeToken, expiresAtUtc }` بدون
  cookie؛ دومی `200 { accessToken, status: "authenticated" }` + cookie.
- **Expected Database State:** `TwoFactorChallenges` ردیف با `Purpose=login_2fa`، `ConsumedAtUtc` پس از
  موفقیت؛ نشست جدید با `TwoFactorVerifiedAtLogin=true`.
- **Expected Audit Event:** `auth.2fa.challenge_issued` سپس `auth.2fa.challenge_completed`.
- **Failure Case:** کد پذیرفته‌شدهٔ تکراری (عضو حلقهٔ ۵ digest آخر) → `401 auth.denied` + `auth.2fa.challenge_failed`.
- **Relevant Code Location:** `TwoFactorService.CompleteLoginAsync`، `AuthController.CompleteTwoFactorLogin`.
- **Explanation:** تا تکمیل challenge هیچ نشستی صادر نمی‌شود.

### دمو ۳ — ثبت TOTP اجباری مدیر

- **Preconditions:** مدیر (`Admin`/`SuperAdmin`) فعال و تأییدشده با `TwoFactorEnabled=false`.
- **Request:** `POST /api/auth/login` → `POST /api/auth/2fa/enroll/begin` → `POST /api/auth/2fa/enroll/confirm`
  با کد Authenticator.
- **Expected Response:** login `requiresEnrollment`؛ begin `200 { sharedKey, authenticatorUri }`؛ confirm
  `200 { accessToken, status, recoveryCodes }` + cookie.
- **Expected Database State:** `TwoFactorEnabled=true`، `AccessVersion` افزایش‌یافته، `PendingAuthenticatorKey`
  پاک، کدهای بازیابی تولیدشده، نشست‌های قبلی باطل.
- **Expected Audit Event:** `auth.2fa.enrollment_started` سپس `auth.2fa.enabled`.
- **Failure Case:** کد غلط در confirm → `401 auth.denied` و `TwoFactorEnabled` همچنان `false`.
- **Relevant Code Location:** `TwoFactorService.BeginEnrollmentAsync`, `ConfirmEnrollmentAsync`.
- **Explanation:** مسیر محدود ثبت، هیچ دسترسی مدیریتی پیش از تأیید نمی‌دهد.

### دمو ۴ — ورود با Recovery Code

- **Preconditions:** کاربر با 2FA فعال و مجموعهٔ کد بازیابی معتبر.
- **Request:** `POST /api/auth/login` → `POST /api/auth/login/2fa` با `{ challengeToken, code: "<recovery-code>" }`.
- **Expected Response:** `200 { accessToken, status: "authenticated" }` + cookie.
- **Expected Database State:** کد مصرف‌شده، `SecurityStamp` چرخیده، `AccessVersion + 1`، همهٔ نشست‌های قبلی
  باطل، challengeهای باز باطل.
- **Expected Audit Event:** `auth.recovery_code.used` و `auth.2fa.challenge_completed`.
- **Failure Case:** همان کد دوباره → `401 auth.denied` + `auth.recovery_code.rejected`.
- **Relevant Code Location:** `TwoFactorService.CompleteLoginAsync` (شاخهٔ recovery).
- **Explanation:** recovery code یک‌بارمصرف و اتمیک است و رویداد امنیتی کامل محسوب می‌شود.

### دمو ۵ — محدودیت مدیر فاقد عامل

- **Preconditions:** مدیر فعال و تأییدشده با `TwoFactorEnabled=false`.
- **Request:** `POST /api/auth/login` با رمز صحیح.
- **Expected Response:** `200 { status: "requiresEnrollment", challengeToken, expiresAtUtc }`؛ **بدون**
  access/refresh/cookie.
- **Expected Database State:** فقط ردیف `TwoFactorChallenges` با `Purpose=enroll_2fa`؛ هیچ `RefreshSessions`
  جدیدی ساخته نمی‌شود.
- **Expected Audit Event:** `auth.2fa.challenge_issued`.
- **Failure Case:** تلاش برای استفاده از `challengeToken` به‌عنوان Bearer → `401`.
- **Relevant Code Location:** `AccountService.LoginAsync` (شاخهٔ `TwoFactorPolicy.IsMandatory`).
- **Explanation:** رمز به‌تنهایی برای مدیر نشست نمی‌سازد.

### دمو ۶ — رد خاموش‌کردن 2FA اجباری

- **Preconditions:** مدیر با 2FA فعال و نشست معتبر.
- **Request:** `POST /api/auth/2fa/disable` با `{ password, code }` و Bearer.
- **Expected Response:** `403 { code: "twofactor.mandatory" }`.
- **Expected Database State:** بدون تغییر؛ `TwoFactorEnabled` همچنان `true`.
- **Expected Audit Event:** `authorization.denied` (denied) به‌صورت مستقل.
- **Failure Case:** کاربر غیرممتاز → `204` و `auth.2fa.disabled` (مجاز).
- **Relevant Code Location:** `TwoFactorService.DisableAsync`، `AuthController.DisableTwoFactor`.
- **Explanation:** سیاست اجباری از نقش زندهٔ پایگاه‌داده خوانده می‌شود.

### دمو ۷ — غیرفعال‌سازی حساب و رد نشست قدیمی

- **Preconditions:** مدیر مجاز با نشست Bearer؛ کاربر هدف غیرممتاز با نشست فعال و refresh معتبر.
- **Request:** `POST /api/admin/users/{userId}/deactivate` (Bearer).
- **Expected Response:** `204`.
- **Expected Database State:** `IsActive=false`، `AccessVersion + 1`، `SecurityStamp` جدید، همهٔ
  `RefreshSessions` کاربر باطل (`RevocationReason=deactivated`)، challengeهای باز مصرف‌شده.
- **Expected Audit Event:** `account.deactivated` (success) با `ActorId` مدیر.
- **Failure Case:** سپس استفادهٔ کاربر هدف از JWT قدیمی → `401`؛ refresh قدیمی → `401`؛ login → `401 auth.denied`.
- **Relevant Code Location:** `DeactivateAccountCommandHandler`، `AccountStatusService.DeactivateAsync`،
  `AccessStateValidationMiddleware`.
- **Explanation:** معیار پذیرش اصلی فاز: حساب غیرفعال حتی با نشست قبلی رد می‌شود.

### دمو ۸ — فعال‌سازی مجدد

- **Preconditions:** حساب غیرفعال موجود؛ مدیر مجاز با نشست Bearer.
- **Request:** `POST /api/admin/users/{userId}/reactivate` (Bearer).
- **Expected Response:** `204`.
- **Expected Database State:** `IsActive=true`، `AccessVersion + 1`، `SecurityStamp` جدید؛ هیچ نشست یا
  challenge قدیمی زنده نمی‌شود.
- **Expected Audit Event:** `account.reactivated` (success).
- **Failure Case:** تلاش برای استفاده از refresh قدیمی پس از فعال‌سازی → `401`؛ کاربر باید دوباره وارد شود.
- **Relevant Code Location:** `ReactivateAccountCommandHandler`، `AccountStatusService.ReactivateAsync`.
- **Explanation:** فعال‌سازی مجدد هرگز نشست قبلی را احیا نمی‌کند.

### دمو ۹ — پاک‌سازی نشست‌های منقضی

- **Preconditions:** نشست منقضی با `ExpiresAtUtc + RetentionDays < now`؛ نشست فعال؛ ردیف Audit.
- **Request:** اجرای `ISessionCleanupService.RunOnceAsync` یا انتظار اجرای `SessionCleanupHostedService`.
- **Expected Response:** `SessionCleanupSummary` با شمارش حذف‌شده‌ها؛ نشست فعال حذف نمی‌شود.
- **Expected Database State:** `RefreshTokens` سپس `RefreshSessions` خانوادهٔ منقضی حذف؛ `AuditLogs` و
  کاربران دست‌نخورده.
- **Expected Audit Event:** ندارد (Cleanup رویداد Audit نمی‌سازد و Audit را حذف نمی‌کند).
- **Failure Case:** نشست درست روی مرز `ExpiresAtUtc + RetentionDays` → حفظ می‌شود (مرز سخت‌گیرانه `<`).
- **Relevant Code Location:** `SessionCleanupService.RunOnceAsync`, `SessionCleanupHostedService`.
- **Explanation:** Retention پس از انقضای مطلق اعمال می‌شود و دادهٔ تشخیص reuse حفظ می‌شود.

### دمو ۱۰ — بازیابی اضطراری CLI

- **Preconditions:** مدیر ممتاز فعال و تأییدشده با `TwoFactorEnabled=true` که همهٔ عوامل را از دست داده.
- **Request:** `dotnet run --project src/TaskFlow.API -- --emergency-recovery-2fa <email> --reason "<text>"`
  و تایپ `YES`.
- **Expected Response:** پیام موفقیت و چاپ **مجوز ثبت مجدد یک‌بارمصرف** روی کنسول (فقط یک بار).
- **Expected Database State:** `TwoFactorEnabled=false`، کلید Authenticator و کدهای بازیابی پاک،
  `SecurityStamp` جدید، `AccessVersion + 1`، همهٔ نشست‌ها/challengeها باطل،
  `TwoFactorRecoveryAuthorizationHash` + انقضای ۳۰ دقیقه.
- **Expected Audit Event:** `auth.authenticator.emergency_reset` (success).
- **Failure Case:** هدف نامعتبر → `emergency.ineligible_target`؛ لغو اپراتور → `emergency.cancelled`؛
  هر دو با audit شکست و بدون تغییر.
- **Relevant Code Location:** `EmergencyRecoveryService.ExecuteAsync`، `Program.cs` (شاخهٔ CLI).
- **Explanation:** بدون endpoint HTTP؛ ثبت مجدد عامل جدید نیازمند همان مجوز است.

### دمو ۱۱ — Audit فقط‌افزودنی

- **Preconditions:** جدول `AuditLogs` دارای حداقل یک ردیف.
- **Request:** تلاش برای `UPDATE`/`DELETE` روی `AuditLogs` از مسیر EF یا SQL خام.
- **Expected Response:** در برنامه `InvalidOperationException("AuditLogs is append-only.")`؛ در DB خطای
  trigger (`THROW 51000`).
- **Expected Database State:** ردیف بدون تغییر باقی می‌ماند.
- **Expected Audit Event:** رخداد جدیدی ثبت نمی‌شود.
- **Failure Case:** تلاش برای حذف Audit توسط Cleanup → هرگز رخ نمی‌دهد (تست `Audit_log_rows_are_never_deleted`).
- **Relevant Code Location:** `AuditLogSaveChangesInterceptor`، migration trigger `TR_AuditLogs_AppendOnly`.
- **Explanation:** تضمین append-only در دو لایه (برنامه و پایگاه‌داده) اثبات شده است.

## ۳۲. پرسش‌های مربی

۱. **چرا تا تکمیل challenge هیچ access/refresh صادر نمی‌شود؟** چون رمز به‌تنهایی برای حساب دارای 2FA یا مدیر
کافی نیست؛ صدور زودهنگام نشست، الزام عامل دوم را بی‌اثر می‌کند.

۲. **چرا challenge نباید به‌عنوان Bearer پذیرفته شود؟** چون فقط یک توکن کوتاه‌عمر برای اثبات مرحلهٔ اول است،
نه اعتبارنامهٔ دسترسی؛ پذیرش آن به‌عنوان Bearer یعنی دور زدن 2FA.

۳. **چرا حلقهٔ replay ۵ digest آخر است؟** provider نسخهٔ ۱۰.۰.۱۶ پنجرهٔ ±۶۰ ثانیه دارد و replay را ردیابی
نمی‌کند؛ حلقهٔ ۵ digest هر تکرار عضو حلقه را بی‌قید زمان رد می‌کند. پنجرهٔ ۹۰ ثانیه فقط برای ستون قدیمی تک‌هش (`LastAcceptedTwoFactorCodeHash`) به‌کار می‌رود.

۴. **چرا `SecurityStamp` به‌تنهایی JWT را باطل نمی‌کند؟** JWT stamp را حمل نمی‌کند؛ ابطال فوری از طریق
`AccessVersion` و `sid` انجام می‌شود.

۵. **چرا غیرفعال‌سازی باید همهٔ نشست‌ها و challengeها را در همان تراکنش باطل کند؟** تا فعال‌سازی مجدد یا
درخواست هم‌زمان نتواند نشست قدیمی را زنده کند.

۶. **چرا Audit موفق در همان تراکنش است ولی Audit ردشده مستقل؟** موفق باید با تغییر اتمیک باشد (fail-closed)؛
ردشده نباید با rollback مسیر اصلی از بین برود.

۷. **چرا Cleanup نشست فعال را حذف نمی‌کند؟** حذف نشست فعال، سابقهٔ تشخیص reuse و اعتبار نشست را از بین
می‌برد؛ فقط انقضای قطعی + پایان retention مجوز حذف است.

۸. **چرا بازیابی اضطراری endpoint HTTP ندارد؟** طبق DECISION 04 فقط CLI محدود و ممیزی‌شده مجاز است؛
endpoint عمومی سطح حملهٔ اضافه می‌سازد.

۹. **چرا `ProjectManager` 2FA اجباری ندارد؟** مدیر پروژه مدیر هویت/امنیت سیستم نیست؛ سیاست اجباری فقط
برای `Admin` و `SuperAdmin` است.

۱۰. **چرا `TwoFactorRecoveryAuthorization` یک‌بارمصرف و ۳۰ دقیقه‌ای است؟** تا حتی با دانستن رمز قبلی،
ثبت مجدد عامل بدون مجوز اپراتور ممکن نباشد.

## ۳۳. خارج از Scope

Frontend واقعی و single-flight کلاینت (DEFERRED)، Audit Dashboard/Public API/SIEM، Helpdesk/Multi-Admin
Approval/Break-Glass Framework، نقش یا permission جدید، فاز ۱۱ و ۱۲.
