# ۰۰۱۴ — سخت‌سازی هویت: 2FA اجباری مدیران، Challenge، Recovery Code، Audit، غیرفعال‌سازی و پاک‌سازی نشست

- **وضعیت:** پذیرفته‌شده
- **تاریخ:** ۲۰۲۶-۱۲-۲۳
- **دامنه:** فاز ۱۰ — TOTP، Challenge ورود دومرحله‌ای، Recovery Code، SecurityStamp، Audit امنیتی، غیرفعال‌سازی حساب، بازیابی اضطراری CLI و Cleanup Job نشست‌ها
- **مبنا:** `TaskFlow Internship Project Brief.pdf` (صفحات ۴ تا ۷)، `docs/Architecture.fa.md` بخش‌های ۸ و ۹، ADRهای ۰۰۱۲ و ۰۰۱۳، و الحاقیهٔ رسمی تصمیم‌های مالک پروژه (DECISION 01 تا 05)

## مسئله

پایان فاز ۰۹ سامانه نشست چرخشی و `access_version` داشت، اما:

- هیچ عامل دوم (2FA) واقعی وجود نداشت؛ رمز عبور به‌تنهایی برای مدیران کافی بود.
- `SecurityStamp` ستون داشت ولی هیچ جریانی آن را تغییر نمی‌داد و هیچ رویداد امنیتی ثبت نمی‌شد.
- حساب غیرفعال‌سازی‌پذیر بود (`IAccountStatusService.SetActiveAsync`) اما endpoint مدیریتی و ثبت audit نداشت.
- نشست‌های منقضی/باطل برای همیشه در پایگاه‌داده می‌ماندند.
- مسیر بازیابی مدیر پس از از دست رفتن همهٔ عوامل تعریف نشده بود.

## تصمیم‌ها

### ۱. سیاست 2FA (DECISION 02 و 03)

| نقش | 2FA |
|---|---|
| `SuperAdmin` | اجباری |
| `Admin` | اجباری |
| `ProjectManager` | اختیاری |
| `TeamLeader` | اختیاری |
| `Employee` | اختیاری |
| `Viewer` | اختیاری |

«مدیر ممتاز» = دارندهٔ نقش `SuperAdmin` یا `Admin` (همان `IsPrivileged` در `RbacCatalog`). این تعیین از **نقش‌های زندهٔ پایگاه‌داده** خوانده می‌شود، نه از claim توکن. هیچ نقش یا permission جدیدی اضافه نشد.

### ۲. قرارداد Login و Challenge

`POST /api/auth/login` برای حساب بدون 2FA دقیقاً قرارداد فاز ۰۹ را حفظ می‌کند (`200` + `accessToken/tokenType/expiresAtUtc` + کوکی refresh). برای حساب دارای 2FA یا مدیر فاقد عامل، **هیچ** access token، refresh token، کوکی نشست یا رکورد نشست صادر نمی‌شود و پاسخ `200` با یکی از دو شکل زیر است:

- `{ "status": "requiresTwoFactor", "challengeToken": "...", "expiresAtUtc": "..." }`
- `{ "status": "requiresEnrollment", "challengeToken": "...", "expiresAtUtc": "..." }`

`status` در پاسخ موفق عادی `"authenticated"` است. این افزودن میدان سازگار با عقب است.

Challenge در جدول `TwoFactorChallenges` نگهداری می‌شود:

| ستون | توضیح |
|---|---|
| `Id` | PK سرورساز |
| `UserId` | FK به کاربر (Restrict، بدون cascade) |
| `Purpose` | `login_2fa` یا `enroll_2fa` |
| `TokenHash` | SHA-256 توکن تصادفی ۳۲ بایتی؛ مقدار خام فقط یک بار به کلاینت داده می‌شود |
| `CreatedAtUtc` / `ExpiresAtUtc` | انقضای مطلق ۵ دقیقه‌ای |
| `ConsumedAtUtc` | مصرف یک‌باره |
| `Attempts` / `MaxAttempts` | حداکثر ۵ تلاش |
| `AccessVersionSnapshot` / `SecurityStampSnapshot` | اتصال به وضعیت امنیتی لحظهٔ صدور |
| `ConcurrencyStamp` | concurrency token |

**پنجرهٔ زمانی و محدودیت‌ها:** انقضای مطلق ۵ دقیقه (کوتاه‌تر از عمر access token)، حداکثر ۵ تلاش برای هر challenge، و challenge جدید محدودیت تلاش حساب را دور نمی‌زند چون `CheckPasswordSignInAsync(lockoutOnFailure: true)` پیش از صدور challenge اجرا می‌شود. صدور challenge جدید challengeهای قبلی همان کاربر و همان purpose را باطل (consumed) می‌کند تا انبار challenge باز نماند.

**اتمی بودن مصرف:** تکمیل challenge در تراکنش و زیر قفل کاربر (`TaskFlow:RefreshUser:{id}`) انجام می‌شود؛ مصرف با `challenge.Consume` و concurrency token روی `TwoFactorChallenges` است؛ دو درخواست هم‌زمان حداکثر یک نشست می‌سازند.

### ۳. تأیید TOTP و جلوگیری از Replay

تأیید با provider استاندارد Identity (`VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, code)`) انجام می‌شود؛ هیچ الگوریتم TOTP اختصاصی نوشته نشد. provider نسخهٔ ۱۰.۰.۱۶ پنجرهٔ ±۲ گام (±۶۰ ثانیه) دارد و replay را ردیابی نمی‌کند.

برای جلوگیری از پذیرش مجدد یک کد معتبر روی دو challenge مستقل، حلقه‌ای از هش SHA-256 آخرین کدهای پذیرفته‌شده (حداکثر ۵ digest در `LastAcceptedTwoFactorCodeHashes`، `nvarchar(324)`) نگهداری می‌شود؛ هر کدی که هش آن عضو این حلقه باشد بی‌قید زمان رد می‌شود (تا با پذیرش پنج کد تازه‌تر از حلقه خارج شود). ستون قدیمی `LastAcceptedTwoFactorCodeHash`/`LastAcceptedTwoFactorCodeAtUtc` نیز برای سازگاری حفظ می‌شود و پنجرهٔ ۹۰ ثانیه‌ای (بیش از پنجرهٔ provider) فقط برای همین تک‌هش قدیمی اعمال می‌شود. کد خام هرگز ذخیره، لاگ یا audit نمی‌شود. بررسی و به‌روزرسانی در همان تراکنش و قفل کاربر انجام می‌شود.

### ۴. کلید Authenticator در انتظار تأیید

`GetAuthenticatorKeyAsync` کلید را در `AspNetUserTokens` می‌سازد/می‌خواند. کلید تا تأیید مالکیت در ستون‌های `PendingAuthenticatorKey` (محافظت‌شده با `IDataProtector` با purpose ثابت) و `PendingAuthenticatorKeyCreatedAtUtc` نگهداری می‌شود. `POST /api/auth/2fa/setup` روی کاربری که `TwoFactorEnabled` دارد با `409 twofactor.already_enabled` رد می‌شود؛ بنابراین setup ناقص یا تکراری عامل فعال قبلی را از بین نمی‌برد. دادهٔ provisioning (کلید و URI) فقط در همان پاسخ، با `no-store` و روی HTTPS برگردانده می‌شود.

Data Protection با `SetApplicationName("TaskFlow")` پیکربندی می‌شود و در صورت تنظیم `DataProtection:KeysPath`، key ring روی مسیر مشترک پایدار می‌ماند (پیش‌نیاز چند replica). نبود مسیر مشترک یک محدودیت عملیاتی مستند است.

### ۵. Recovery Code

تولید و مصرف با API استاندارد Identity انجام می‌شود (`GenerateNewTwoFactorRecoveryCodesAsync(user, 10)` و `RedeemTwoFactorRecoveryCodeAsync`). چون `RedeemTwoFactorRecoveryCodeAsync` اتمی نیست، مصرف زیر قفل کاربر و در تراکنش انجام می‌شود؛ بنابراین مصرف هم‌زمان یک کد توسط دو درخواست موفق نمی‌شود. تولید مجموعهٔ جدید کل مجموعهٔ قبلی را جایگزین می‌کند.

- کد بازیابی فقط پس از احراز مرحلهٔ اول (رمز) و در قالب challenge ورود پذیرفته می‌شود؛ جایگزین رمز نیست.
- کدها فقط یک بار در پاسخ تولید نمایش داده می‌شوند.
- `reset-password` عامل دوم را غیرفعال نمی‌کند (فقط `AccessVersion` و نشست‌ها را باطل می‌کند).
- مصرف موفق کد بازیابی: `SecurityStamp` ✓، `AccessVersion` +۱، ابطال همهٔ نشست‌های قبلی، ابطال challengeها، audit ✓.
- تولید مجدد کدها: نیازمند رمز مجدد، `SecurityStamp` ✓، `AccessVersion` بدون تغییر، audit ✓.
- غیرفعال‌سازی عامل (`/api/auth/2fa/disable`) فقط برای حساب غیرمشمول سیاست اجباری؛ برای مدیر `403 twofactor.mandatory`.

### ۶. اثبات 2FA در نشست و Step-Up

`RefreshSessions.TwoFactorVerifiedAtLogin` فقط وقتی `true` می‌شود که نشست از تکمیل موفق challenge ساخته شود. `AccessStateValidationMiddleware` و `SessionService.RefreshAsync` بررسی می‌کنند: اگر کاربر **اکنون** نقش ممتاز دارد و نشست اثبات 2FA ندارد → `401`. بنابراین:

- نشست‌های ممتاز v0.9.0 بدون اثبات 2FA در هر دو مسیر access و refresh رد می‌شوند.
- ارتقای کاربر عادی به مدیر در میانهٔ نشست، نشست قدیمی را بی‌اثر می‌کند (AccessVersion هم بالا می‌رود) و refresh نیز اثبات 2FA نمی‌سازد.
- ارتقا در میانهٔ challenge: `AccessVersionSnapshot` تغییر می‌کند و challenge نامعتبر می‌شود.

`IPrivilegedAssurance` تولیدی از `DenyAllPrivilegedAssurance` به `SessionTwoFactorAssurance` تغییر می‌کند: نشست جاری (از claim `sid`) باید `TwoFactorVerifiedAtLogin` داشته باشد، کاربر فعال و `TwoFactorEnabled` باشد. تست‌ها همان `TestPrivilegedAssurance` را جایگزین می‌کنند.

### ۷. ماتریس گذار وضعیت امنیتی

| رویداد | Stamp | AccessVersion | نشست‌ها | خانوادهٔ refresh | Challengeها | re-auth | Audit | مرز تراکنش |
|---|---|---|---|---|---|---|---|---|
| Login موفق (بدون 2FA) | — | — | نشست جدید | جدید | — | — | ✓ | همان تراکنش ساخت نشست |
| Login ناموفق | — | — | — | — | — | — | ✓ (مستقل) | خارج از تراکنش |
| Lockout | — | — | — | — | — | — | ✓ (مستقل) | خارج از تراکنش |
| صدور challenge | — | — | — | — | challenge جدید؛ قبلی‌ها باطل | — | ✓ (مستقل) | تراکنش کوتاه |
| تکمیل challenge (TOTP) | — | — | نشست جدید با اثبات 2FA | جدید | مصرف یک‌باره | — | ✓ | یک تراکنش |
| تکمیل challenge (Recovery) | ✓ | +۱ | همه باطل؛ نشست جدید | همه باطل | مصرف یک‌باره | — | ✓ | یک تراکنش |
| تأیید Enrollment | ✓ (Identity) | +۱ | همه باطل؛ نشست جدید | همه باطل | مصرف | — | ✓ | یک تراکنش |
| Setup ناقص | — | — | — | — | — | رمز مجدد | ✓ | تراکنش کوتاه |
| غیرفعال‌سازی عامل | ✓ | +۱ | همه باطل | همه باطل | باطل | رمز + کد | ✓ | یک تراکنش |
| تولید مجدد Recovery Codes | ✓ | — | — | — | باطل (snapshot) | رمز مجدد | ✓ | یک تراکنش |
| Reset رمز | ✓ (Identity) | +۱ | همه باطل | همه باطل | باطل (snapshot) | — | ✓ | یک تراکنش |
| تغییر/حذف نقش | — | +۱ (موجود) | JWT کهنه می‌شود | — | باطل (snapshot) | — | ✓ | تراکنش RBAC |
| Logout | — | — | همان خانواده | همان خانواده | — | — | — | تراکنش موجود |
| Logout All | — | +۱ | همه باطل | همه باطل | باطل (snapshot) | — | ✓ | یک تراکنش |
| Refresh Reuse | — | — | خانواده باطل | خانواده باطل | — | — | ✓ (پس از commit ابطال) | ابطال commit می‌شود حتی اگر audit شکست بخورد |
| غیرفعال‌سازی حساب | ✓ | +۱ | همه باطل | همه باطل | باطل | — | ✓ | یک تراکنش |
| فعال‌سازی مجدد | ✓ | +۱ | هیچ نشستی زنده نمی‌شود | — | باطل | ورود جدید | ✓ | یک تراکنش |
| بازیابی اضطراری CLI | ✓ | +۱ | همه باطل | همه باطل | باطل | مجوز بازیابی | ✓ | یک تراکنش |
| تغییر Permission/Grant | — | +۱ (موجود) | JWT کهنه می‌شود | — | باطل (snapshot) | — | ✓ | تراکنش RBAC |

«تغییر stamp به‌تنهایی JWT را باطل نمی‌کند»: اعتبارسنجی JWT فقط `access_version`، `sid` و وضعیت زندهٔ حساب/نشست را می‌سنجد. stamp برای اعتبارسنجی توکن‌های Identity (reset/confirm) و snapshot challengeها استفاده می‌شود.

**بازاحرازی رمز (`VerifyPasswordAsync`) و شمارندهٔ Lockout:** مسیرهای step-up با بازاحرازی رمز (`2fa/setup`، `2fa/confirm`، `2fa/disable`، `2fa/recovery-codes/regenerate`) پیش از عملیات اصلی، `CheckPasswordSignInAsync(lockoutOnFailure: true)` را در یک تراکنش کوتاه زیر قفل کاربر (`SessionLocks.User`) و پس از `ReloadAsync` اجرا می‌کنند و تراکنش را حتی در صورت رمز غلط commit می‌کنند. بنابراین شمارندهٔ `AccessFailedCount`/Lockout در تلاش‌های موازی گم نمی‌شود و مستقل از تراکنش اصلی باقی می‌ماند. پس از آن، هر مسیر پیش از تغییر، قفل کاربر را می‌گیرد، کاربر را دوباره بارگذاری می‌کند و `SecurityStamp` را با مقدار تأییدشده مقایسه می‌کند؛ اگر در این فاصله بازیابی اضطراری/غیرفعال‌سازی رخ داده باشد، درخواست با `401 auth.denied` رد می‌شود. (مسیر `AccountService.LoginAsync` خارج از این قفل است و در دامنهٔ این مورد نیست.)

### ۸. غیرفعال‌سازی و فعال‌سازی حساب

`IAccountStatusService.SetActiveAsync` بازاستفاده می‌شود و تکمیل می‌شود: به‌روزرسانی `IsActive`، `AccessVersion + 1`، `SecurityStamp` جدید و `ConcurrencyStamp` در یک `ExecuteUpdateAsync`؛ ابطال همهٔ نشست‌ها و همهٔ challengeهای باز؛ ثبت audit در همان تراکنش. قفل `TaskFlow:SuperAdmin` و محافظت از آخرین SuperAdmin فعال حفظ می‌شود.

Endpointها: `POST /api/admin/users/{userId}/deactivate` و `POST /api/admin/users/{userId}/reactivate` با `[RequiresPermission(Users.Manage)]`، actor از Principal، قاعدهٔ `RbacRules.CanManageTarget` (Admin نمی‌تواند هدف ممتاز را مدیریت کند)، ممنوعیت غیرفعال‌سازی خود (`403 account.self_deactivation`)، و الزام step-up برای هدف ممتاز. تکرار عملیات idempotent است (`204`). فعال‌سازی مجدد هیچ نشست/challenge قدیمی را زنده نمی‌کند.

### ۹. Audit امنیتی

مدل `AuditLogs` مطابق سند: `Id (bigint identity), ActorId?, Action, ResourceType, ResourceId, Outcome, OccurredAtUtc, TraceId`؛ index `(ResourceType, ResourceId, OccurredAtUtc)`، `(ActorId, OccurredAtUtc)` و `(Action, OccurredAtUtc)`؛ FK به کاربر با `NoAction`.

- **Append-only در برنامه:** `AuditLogSaveChangesInterceptor` هر `Modified`/`Deleted` روی `AuditLog` را با استثنا رد می‌کند.
- **Append-only در پایگاه‌داده:** migration یک trigger `INSTEAD OF UPDATE, DELETE` روی `AuditLogs` می‌سازد که `THROW` می‌کند (DENY به‌تنهایی برای `sa` بی‌اثر است).
- **ثبت موفق:** `IAuditLogWriter.Add` رکورد را به همان `DbContext` و تراکنش تغییر اضافه می‌کند؛ شکست ثبت audit تراکنش را برمی‌گرداند (fail-closed).
- **ثبت ردشده:** `TryWriteIndependentAsync` با scope و `DbContext` مستقل و تراکنش جدا نوشته می‌شود تا rollback مسیر اصلی آن را از بین نبرد؛ شکست آن فقط لاگ می‌شود و پاسخ امنیتی (401/403) را تغییر نمی‌دهد.
- **Reuse:** ابطال خانواده ابتدا commit می‌شود و سپس audit به‌صورت مستقل نوشته می‌شود تا شکست audit ابطال را از بین نبرد.
- **محرمانگی:** هیچ رمز، کد TOTP، recovery code، secret، token، cookie، stamp خام یا header حساس ثبت نمی‌شود. `TraceId` از `HttpContext.TraceIdentifier` (یا `cli:<operator>@<machine>` برای CLI) می‌آید.
- **بدون endpoint عمومی خواندن/ویرایش/حذف/پاک‌سازی audit.** سیاست نگهداری audit مستقل است و Cleanup Job هرگز آن را حذف نمی‌کند.

### ۱۰. Cleanup Job نشست‌ها (DECISION 05)

`SessionCleanupOptions` (بخش `SessionCleanup`): `Enabled=true`, `RetentionDays=30`, `IntervalHours=24`, `BatchSize=500` با validator. این مقادیر تصمیم مالک پروژه‌اند، نه الزام بریف.

`SessionCleanupService.RunOnceAsync` دسته‌ای (به ترتیب `ExpiresAtUtc`) نشست‌هایی را حذف می‌کند که `ExpiresAtUtc + RetentionDays < now`. برای هر نشست: تراکنش کوتاه، قفل کاربر سپس خانواده (`SessionLocks.User` سپس `SessionLocks.Family`، هم‌ترتیب با `SessionService` تا با logout-all/deactivation ددلاک نشود)، بازبینی اتمیک صلاحیت، حذف ابتدا `RefreshTokens` سپس `RefreshSessions` (FK Restrict، بدون cascade). نشست فعال هرگز حذف نمی‌شود؛ ابطال زودهنگام مهلت را کوتاه نمی‌کند؛ دادهٔ لازم برای تشخیص reuse تا مرز انقضای مطلق + retention حفظ می‌شود. challengeهای منقضی نیز با همان مهلت پاک می‌شوند. `SessionCleanupHostedService` (`BackgroundService`) با `TimeProvider` و `Task.Delay(interval, timeProvider, ct)` اجرا می‌کند، خطا را می‌گیرد و ادامه می‌دهد، در حالت `Enabled=false` کاری انجام نمی‌دهد و فقط شمارش/مدت/خطای پالایش‌شده را لاگ می‌کند.

### ۱۱. بازیابی اضطراری مدیر (DECISION 04، گزینهٔ ب)

CLI: `--emergency-recovery-2fa <email> --reason <text>` در `Program.cs` (فقط محیط عملیاتی مورد اعتماد؛ هیچ endpoint HTTP ندارد).

- هویت اپراتور از محیط (`Environment.UserName` و `Environment.MachineName`) خوانده می‌شود، نه از آرگومان آزاد.
- تأیید صریح از stdin (`YES`) پیش از تغییر؛ EOF یا هر پاسخ دیگر لغو و audit شکست می‌شود. خروجی یک‌بارمصرف مجوز روی stdout چاپ می‌شود و باید فقط برای اپراتور تعاملی استفاده شود.
- هدف باید فعال، تأییدشده و دارای نقش ممتاز و `TwoFactorEnabled=true` باشد.
- در یک تراکنش: پاک‌کردن کلید Authenticator و کدهای بازیابی، `SecurityStamp` جدید، `AccessVersion + 1`، ابطال همهٔ نشست‌ها و challengeها، صدور «مجوز ثبت مجدد» یک‌بارمصرف ۳۰ دقیقه‌ای (هش در `TwoFactorRecoveryAuthorizationHash`، مقدار خام فقط یک بار روی کنسول اپراتور)، ثبت audit. نقش‌ها، permissionها، membershipها، رمز و وضعیت فعال تغییر نمی‌کنند؛ هیچ توکنی صادر نمی‌شود؛ bootstrap دوباره فعال نمی‌شود؛ حساب همچنان مشمول 2FA اجباری است.
- **یک‌بارمصرف‌بودن مجوز:** پس از مصرف موفق مجوز در `enroll/begin`، `TwoFactorRecoveryAuthorizationExpiresAtUtc = DateTimeOffset.MinValue` تنظیم می‌شود (هش تا پایان ثبت حفظ می‌ماند)؛ تلاش دوم برای `enroll/begin` با همان مجوز با `401 auth.denied` رد می‌شود. هش و انقضا در `ConfirmEnrollmentAsync`/`DisableAsync` پاک می‌شوند. اگر ثبت‌نام پس از `begin` نیمه‌کاره بماند (پاسخ گم شود یا کلید در انتظار منقضی شود)، حساب در وضعیت 2FA غیرفعال با هش مجوز باقی می‌ماند و اپراتور می‌تواند CLI بازیابی اضطراری را دوباره اجرا کند تا مجوز تازه صادر شود (`IsEligibleTargetAsync` حساب ممتاز دارای هش مجوز را حتی با 2FA غیرفعال می‌پذیرد)؛ بنابراین حساب برای همیشه گرفتار نمی‌شود.
- ثبت عامل دوم جدید پس از بازیابی اضطراری نیازمند همان مجوز است (`POST /api/auth/2fa/enroll/begin` با `recoveryAuthorization`)؛ بنابراین دانستن رمز قبلی به‌تنهایی کافی نیست.

### ۱۲. Migration و سازگاری

دو migration در این فاز وجود دارد: `20261223115911_AddPhase10IdentityHardening` شامل جدول‌های `AuditLogs` و `TwoFactorChallenges`، ستون‌های جدید `AspNetUsers` و `RefreshSessions.TwoFactorVerifiedAtLogin` (پیش‌فرض `0`) و trigger عدم تغییر audit؛ و `20261223150827_AddPhase10ReplayRing` که ستون `AspNetUsers.LastAcceptedTwoFactorCodeHashes` (`nvarchar(324)`) را برای نگه‌داشتن حلقهٔ digest کدهای TOTP پذیرفته‌شده و تشخیص replay می‌افزاید. دادهٔ موجود حفظ می‌شود؛ نشست‌های قدیمی `TwoFactorVerifiedAtLogin = 0` می‌گیرند و نشست‌های ممتاز v0.9.0 طبق بخش ۶ رد می‌شوند. بازگشت به نسخهٔ v0.9.0 یعنی از دست رفتن سیاست 2FA اجباری؛ این ریسک در گزارش نهایی ثبت می‌شود.

## پیامدها

- همهٔ تست‌های موجودی که کاربر `Admin`/`SuperAdmin` می‌سازند باید از مسیر واقعی ثبت 2FA عبور کنند؛ helperهای تست (`TestUsers`, `AuthTestDriver`) به‌روزرسانی می‌شوند و هیچ تستی حذف یا تضعیف نمی‌شود.
- هزینهٔ هر درخواست محافظت‌شده یک ستون و یک join کوچک اضافه می‌گیرد (بررسی نقش ممتاز زنده و اثبات 2FA نشست).
- Frontend واقعی طبق DECISION 01 خارج از دامنه است؛ قراردادهای کلاینت آینده در `docs/phase10-deliverables.fa.md` مستند می‌شوند.
