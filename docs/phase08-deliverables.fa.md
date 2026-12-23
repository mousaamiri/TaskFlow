# تحویلی‌های فاز ۰۸ — جریان امنیتی سرتاسری (Access Versioning، تازگی JWT و سازگاری مجوز)

این سند آموزشی، پیاده‌سازی واقعی فاز ۰۸ را توضیح می‌دهد: از ورود تا تصمیم رکورد، با تمرکز بر
**Access Version**، claim `access_version`، اعتبارسنجی زندهٔ وضعیت حساب و نسخه در هر درخواست
محافظت‌شده، و ابطال اتمیک توکن‌های کهنه پس از تغییر دسترسی. تصمیم معماری در
[ADR 0012](adr/0012-access-versioning-and-jwt-freshness.md) ثبت شده است.

## ۰. خلاصه

- `ApplicationUser.AccessVersion` (bigint، `NOT NULL`، مقدار اولیه `1`) اضافه شد و Migration
  `20261222191532_AddUserAccessVersion` آن را می‌سازد.
- JWT اکنون claim `access_version` را با نمایش canonical صادر می‌کند؛ این claim سرورمحور است و از
  Claimهای ذخیره‌شده/ورودی کلاینت قابل override نیست.
- `AccessStateValidationMiddleware` پس از احراز هویت و پیش از مجوز، وضعیت زندهٔ کاربر
  (`AccessVersion`، `IsActive`، `EmailConfirmed`) را از دیتابیس می‌خواند و توکن کهنه/حساب غیرفعال را با
  `401` رد می‌کند؛ خطای دیتابیس به `500` می‌رسد (نه `401` جعلی).
- هر تغییر دسترسی مؤثر (نقش، Permission نقش، Grant مستقیم، عضویت پروژه، ایجاد/حذف پروژه، بازنشانی رمز،
  وضعیت حساب) در **همان تراکنش** نسخه را افزایش می‌دهد.
- انقضای Grant نسخه را افزایش نمی‌دهد؛ در لحظهٔ تصمیم‌گیری سمت سرور اعمال می‌شود (`403` با JWT معتبر).
- نتیجهٔ آزمون‌ها: **۶۴۵ تست سبز** (Domain 96، Application 312، API 237)؛ Build با ۰ warning/error؛
  Migration نصب پاک و ارتقای فاز ۰۷ موفق؛ Pending model changes: هیچ.

## ۱. هدف فاز و مشکل امنیتی قبل از فاز

تا پایان فاز ۰۷، JWT فقط از نظر امضا/انقضا/issuer/audience بررسی می‌شد. یعنی:

- اگر نقش کاربر حذف می‌شد یا Permission یک نقش عوض می‌شد، توکن قدیمی همچنان **احراز هویت** را رد
  می‌کرد؛ فقط تصمیم مجوز (403/404) تغییر می‌کرد.
- غیرفعال‌شدن حساب یا عضویت پروژه، توکن قدیمی را باطل نمی‌کرد.
- تغییر `SecurityStamp` به‌تنهایی JWT را باطل نمی‌کرد.

هدف فاز ۰۸: اتصال کامل Identity → نقش/Permission → Claim → صدور JWT → اعتبارسنجی JWT → مجوز، به‌گونه‌ای
که **توکن قدیمی پس از تغییر دسترسی دیگر پذیرفته نشود**، بدون بازنویسی مدل مجوز یا resource authorization
فاز ۰۶/۰۷.

## ۲. جریان کامل ورود (Login)

`AccountService.LoginAsync` (Infrastructure):

1. کاربر با ایمیل پیدا می‌شود (`UserManager.FindByEmailAsync`).
2. در هر تلاش (حداکثر ۳ بار) کاربر با `db.Entry(user).ReloadAsync()` از دیتابیس reload می‌شود تا
   **hash رمز و `AccessVersion` از یک ردیف** خوانده شوند.
3. اگر کاربر فعال و تأییدشده نباشد، تلاش متوقف و `401` برمی‌گردد.
4. `SignInManager.CheckPasswordSignInAsync` رمز را با همان hash تازه بررسی می‌کند (lockout مطابق قرارداد
   موجود حفظ می‌شود).
5. `IUserClaimsProvider.GetApprovedClaimsAsync` نقش‌ها و Claimهای تأییدشده را می‌خواند.
6. `IAccessStateReader.GetAsync` نسخه/وضعیت را دوباره می‌خواند. اگر نسخه پس از بارگذاری Claimها تغییر
   نکرده باشد، `JwtTokenService.Generate(new TokenSubject(userId, version, roles, claims))` توکن را با
   همان نسخه صادر می‌کند؛ وگرنه از ابتدا تلاش می‌شود و در نهایت fail-closed است.

این «snapshot consistency» جلوی صدور توکنی با نقش‌های قدیمی و نسخهٔ جدید را می‌گیرد.

### نمودار ۱ — توالی ورود سرتاسری

```mermaid
sequenceDiagram
    participant C as Client
    participant API as AuthController
    participant AS as AccountService
    participant UM as UserManager/SignInManager
    participant DB as SQL Server
    participant CP as UserClaimsProvider
    participant TS as JwtTokenService

    C->>API: POST /api/auth/login {email, password}
    API->>AS: LoginAsync
    loop حداکثر ۳ تلاش
        AS->>DB: Reload user (PasswordHash + AccessVersion)
        AS->>UM: CheckPasswordSignInAsync
        UM->>DB: بررسی hash و lockout
        AS->>CP: GetApprovedClaimsAsync(userId)
        CP->>DB: نقش‌ها و Claimهای تأییدشده
        AS->>DB: GetAsync(userId) -> AccessVersion/IsActive/EmailConfirmed
        alt نسخه بدون تغییر
            AS->>TS: Generate(TokenSubject(userId, version, roles, claims))
            TS-->>AS: access_token (شامل access_version)
            AS-->>API: 200 {accessToken, tokenType, expiresAtUtc}
        else نسخه تغییر کرده
            AS->>AS: تلاش مجدد از ابتدا
        end
    end
    API-->>C: 200 یا 401 auth.denied
```

## ۳. ساخت Claimها و صدور JWT

- `TokenSubject` اکنون `(UserId, AccessVersion, Roles, Claims)` را حمل می‌کند.
- `JwtTokenService` claimهای استاندارد (`sub`، `jti`، `iss`، `aud`، `iat`، `nbf`، `exp`)، claimهای نقش
  (`role`) و Claimهای تأییدشده (`ApprovedClaimTypes`) را صادر می‌کند و `access_version` را از
  `TokenSubject.AccessVersion` با `CultureInfo.InvariantCulture` اضافه می‌کند.
- `ClaimPolicy.ReservedClaimTypes` شامل `access_version` است؛ `ApprovedClaimTypes` و `ExposedClaimTypes`
  آن را ندارند. بنابراین یک Claim ذخیره‌شدهٔ کاربر با نام `access_version` هرگز وارد توکن نمی‌شود و
  مقدار صادرکننده override نمی‌شود (آزمون: `Generate_does_not_allow_claims_to_override_issuer_controlled_values`).
- JWT شامل `PasswordHash`، `SecurityStamp` خام، `ConcurrencyStamp` خام، کلید خصوصی، connection string
  یا اطلاعات حساس نیست.

## ۴. اعتبارسنجی استاندارد JWT

پیش از هر بررسی تازگی، `JwtBearer` استاندارد اجرا می‌شود: امضای RS256، `kid` و کلید عمومی، issuer،
audience، `exp`/`nbf`، lifetime و clock skew (۳۰ ثانیه)، با `MapInboundClaims=false`،
`NameClaimType=name`، `RoleClaimType=role`. `OnTokenValidated` فقط **شکل** `sub` و `access_version` را
بررسی می‌کند (`SubjectClaimValidator`، `AccessVersionClaimValidator.TryRead`) و به دیتابیس دست نمی‌زند.

## ۵. اعتبارسنجی تازگی (Freshness)

`AccessStateValidationMiddleware` (API) پس از `UseAuthentication` و پیش از `UseAuthorization`:

1. اگر endpoint عمومی باشد (`[AllowAnonymous]` یا endpoint null) رد می‌شود.
2. اگر کاربر authenticated نباشد، رد می‌شود (احراز هویت خودش 401 می‌دهد).
3. `sub` و `access_version` را از `ClaimsPrincipal` **تأییدشده** می‌خواند (JWT را دوباره parse نمی‌کند).
4. `IAccessStateReader.GetAsync` را صدا می‌زند (projection بدون tracking از `Id`، `AccessVersion`،
   `IsActive`، `EmailConfirmed`).
5. نبود کاربر، غیرفعال بودن، تأییدنشده بودن یا عدم تطابق نسخه → `401` با
   `WWW-Authenticate: Bearer` و ProblemDetails `auth.unauthorized`.
6. خطای دیتابیس/زیرساخت **گرفته نمی‌شود** و به `ExceptionHandlingMiddleware` می‌رسد → `500 server.error`
   بدون افشای جزئیات.

### نمودار ۲ — توالی درخواست محافظت‌شده

```mermaid
sequenceDiagram
    participant C as Client
    participant JB as JwtBearer
    participant MW as AccessStateValidationMiddleware
    participant DB as SQL Server
    participant AZ as Authorization/Resource
    participant H as Handler

    C->>JB: GET /api/projects/{id} + Bearer
    JB->>JB: امضا، issuer، audience، exp، claim shape
    JB-->>MW: ClaimsPrincipal تأییدشده
    MW->>DB: GetAsync(sub) -> AccessVersion/IsActive/EmailConfirmed
    alt کاربر فعال و نسخه برابر
        MW->>AZ: ادامه
        AZ->>AZ: Permission سراسری + policy منبع (زنده)
        AZ->>H: اجرای use case
        H-->>C: 200/204
    else نسخه کهنه یا حساب غیرفعال/حذف‌شده
        MW-->>C: 401 auth.unauthorized + WWW-Authenticate
    else خطای دیتابیس
        MW-->>C: 500 server.error (بدون جزئیات)
    end
```

## ۶. Access Version چیست و چرا؟

یک شمارندهٔ سرورمحور و یکنوا روی حساب کاربر است که هر بار دسترسی مؤثر او تغییر کند افزایش می‌یابد. مقدار
آن در JWT (`access_version`) قرار می‌گیرد و در هر درخواست محافظت‌شده با مقدار جاری دیتابیس مقایسه می‌شود.
اگر برابر نباشد، توکن کهنه است و `401` می‌گیرد.

چرا لازم است؟ چون JWT به‌خودی‌خود stateless و تغییرناپذیر است؛ امضای معتبر فقط می‌گوید «این توکن را ما
صادر کردیم»، نه «این هویت هنوز همان دسترسی را دارد». Access Version یک نقطهٔ مقایسهٔ ارزان و سرورمحور
فراهم می‌کند.

## ۷. تفاوت‌ها

| مفهوم | هدف | با تغییر دسترسی عوض می‌شود؟ | در JWT؟ | جایگزین Access Version؟ |
|---|---|---|---|---|
| **Access Version** | تازگی دسترسی | بله (سرورمحور، در تراکنش) | بله (`access_version`) | — |
| **SecurityStamp** | ابطال توکن‌های Identity (reset/2FA) | فقط در برخی مسیرها | خیر | خیر |
| **ConcurrencyStamp** | optimistic concurrency روی ذخیرهٔ کاربر | با هر ذخیرهٔ `UserManager` | خیر | خیر |
| **RowVersion** | هم‌زمانی نوشتن ردیف | با هر به‌روزرسانی (حتی پروفایل) | خیر | خیر |
| **jti** | شناسهٔ یک توکن | خیر | بله | خیر |

## ۸. چرا تغییر Role به‌تنهایی JWT را باطل نمی‌کند؟

تغییر Role یک ردیف در `AspNetUserRoles` را عوض می‌کند، اما JWT امضاشده تغییرناپذیر است و claimهای نقش
داخل آن همان مقدار قبلی را دارند. به همین دلیل فاز ۰۸ دو کار انجام می‌دهد: (۱) در همان تراکنش
`AccessVersion` کاربر را افزایش می‌دهد تا توکن قدیمی در درخواست بعدی `401` شود؛ (۲) تصمیم مجوز همیشه از
وضعیت زندهٔ دیتابیس گرفته می‌شود، نه از claimهای نقش داخل JWT.

## ۹. تفاوت 401 / 403 / 404

- **401 Unauthorized:** هویت اثبات نشد یا دیگر معتبر نیست — نبود/نامعتبر/منقضی بودن JWT، `sub` نامعتبر،
  نبود/نامعتبر/تکراری/کهنه بودن `access_version`، کاربر حذف‌شده/غیرفعال/تأییدنشده.
- **403 Forbidden:** هویت جاری معتبر است، اما مجوز لازم نیست — نبود Permission سراسری یا Grant منقضی
  بدون منبع جایگزین.
- **404 Not Found:** هویت و Permission سراسری برقرار است، اما رکورد تحت policy منبع دیده نمی‌شود
  (عضویت غیرفعال/غایب).

### نمودار ۳ — تصمیم Authentication در برابر Authorization

```mermaid
flowchart TD
    A[درخواست HTTP] --> B{JWT معتبر از نظر امضا/issuer/audience/exp؟}
    B -- خیر --> X401a[401 auth.unauthorized]
    B -- بله --> C{sub و access_version معتبر؟}
    C -- خیر --> X401b[401 auth.unauthorized]
    C -- بله --> D{کاربر فعال و تأییدشده و نسخه برابر؟}
    D -- خطای DB --> X500[500 server.error]
    D -- خیر --> X401c[401 auth.unauthorized]
    D -- بله --> E{Permission سراسری لازم؟}
    E -- خیر --> X403[403 forbidden]
    E -- بله --> F{رکورد تحت policy منبع قابل مشاهده؟}
    F -- خیر --> X404[404 not found]
    F -- بله --> G[اجرای use case]
```

## ۱۰. ماتریس ابطال Access Version

| Operation | Affected users | Version change | Authorization impact | Transaction boundary | Cache impact | Regression test |
|---|---|---|---|---|---|---|
| تخصیص نقش کاربر | همان کاربر | +1 | توکن قدیمی 401؛ ورود مجدد نقش جدید را می‌آورد | تراکنش `RbacStore.AssignRoleAsync` | ندارد | `Role_assignment_and_removal_invalidate_only_the_target` |
| حذف نقش کاربر | همان کاربر | +1 | توکن قدیمی 401؛ مجوز مؤثر حذف می‌شود | تراکنش `RbacStore.RemoveRoleAsync` | ندارد | همان |
| حذف نقشی که کاربر ندارد | هیچ‌کس | 0 | بدون تغییر (404 `role.not_assigned`) | handler پیش از store برمی‌گردد | ندارد | `Removing_a_role_the_user_does_not_hold_does_not_bump_access_version` |
| افزودن Permission به نقش | همهٔ اعضای آن نقش | +1 هر عضو | توکن همهٔ اعضا 401؛ کاربر نامرتبط معتبر | تراکنش `RbacStore.AddRolePermissionAsync` | ندارد | `Role_permission_changes_invalidate_all_role_members_but_not_unrelated_users` |
| حذف Permission از نقش | همهٔ اعضای آن نقش | +1 هر عضو | توکن همهٔ اعضا 401 | تراکنش `RbacStore.RemoveRolePermissionAsync` | ندارد | همان |
| حذف هم‌زمان و تکراری Permission نقش | اعضای نقش (یک‌بار) | +1 یک‌بار | یک موفق، یکی `role_permission.not_found` | تراکنش + `ExecuteDeleteAsync` | ندارد | `Concurrent_duplicate_role_permission_removals_return_one_success_and_one_not_found` |
| ایجاد Grant مستقیم | همان کاربر | +1 | توکن قدیمی 401؛ ورود مجدد مجوز جدید را می‌آورد | تراکنش `RbacStore.CreateGrantAsync` + قفل Grant | ندارد | `Direct_grant_and_revoke_invalidate_only_the_target` |
| ابطال Grant مستقیم | همان کاربر | +1 | توکن قدیمی 401 | تراکنش `RbacStore.RevokeGrantAsync` + قفل Grant | ندارد | همان |
| انقضای زمانی Grant | همان کاربر | 0 | JWT معتبر می‌ماند؛ مجوز مؤثر 403 | تصمیم‌گیری در `PermissionService` | ندارد | `Temporary_grant_expiry_keeps_jwt_valid_but_revokes_permission_without_version_bump` |
| ایجاد عضویت پروژه | کاربر هدف | +1 | توکن قدیمی 401 | تراکنش handler + قفل پروژه | ندارد | `Membership_lifecycle_invalidates_the_target_and_preserves_other_tokens` |
| فعال‌سازی مجدد عضویت | کاربر هدف | +1 | توکن قدیمی 401 | تراکنش handler + قفل پروژه | ندارد | همان |
| تغییر مسئولیت محلی | کاربر هدف | +1 | توکن قدیمی 401 | تراکنش handler + قفل پروژه | ندارد | همان |
| غیرفعال‌سازی عضویت | کاربر هدف | +1 | توکن قدیمی 401؛ ورود مجدد 404 محلی | تراکنش handler + قفل پروژه | ندارد | همان |
| ایجاد پروژه | سازنده | +1 | توکن قدیمی سازنده 401؛ ورود مجدد مدیر محلی می‌شود | تراکنش `CreateProjectCommandHandler` | ندارد | `Project_creation_invalidates_only_the_creator` |
| حذف پروژه | اعضای فعال پروژه | +1 هر عضو | توکن اعضای فعال 401 | تراکنش `DeleteProjectCommandHandler` | ندارد | `Project_deletion_invalidates_all_active_members_only` |
| غیرفعال‌سازی حساب | همان کاربر | +1 | توکن قدیمی 401 | تراکنش + قفل `TaskFlow:SuperAdmin` در `AccountStatusService` (محافظ آخرین SuperAdmin) | ندارد | `Account_status_changes_invalidate_tokens_and_reactivation_does_not_resurrect_them` |
| فعال‌سازی مجدد حساب | همان کاربر | +1 | توکن قدیمی زنده نمی‌شود | یک دستور SQL اتمیک `AccountStatusService` (بدون قفل/تراکنش لازم) | ندارد | همان |
| بازنشانی رمز | همان کاربر | +1 | توکن قدیمی 401 | تراکنش `AccountService.ResetAsync` | ندارد | `AuthApiTests.Account_lifecycle_keeps_failures_and_rejects_token_replay` |
| Bootstrap نقش SuperAdmin | کاربر هدف | +1 | توکن قدیمی 401 | تراکنش `RbacBootstrap` + قفل SuperAdmin | ندارد | `Bootstrap_grants_superadmin_and_invalidates_previous_token` |
| عملیات ردشده/نامعتبر/بدون اثر/ویرایش معمولی | هیچ‌کس | 0 | بدون تغییر | rollback/return | ندارد | `No_op_and_rejected_operations_do_not_bump_access_version` |

## ۱۱. نحوهٔ invalidation کاربران یک Role

`IAccessVersionService.IncrementRoleMembersAsync(roleId)` با یک `ExecuteUpdateAsync` و زیرکوئری روی
`AspNetUserRoles`، نسخهٔ **همهٔ اعضای آن نقش** و `ConcurrencyStamp` آن‌ها را در همان تراکنش تغییر
`RolePermission` افزایش می‌دهد. کاربرانی که عضو آن نقش نیستند دست‌نخورده می‌مانند (آزمون: کاربر C
نامرتبط معتبر می‌ماند).

### نمودار ۴ — توالی تغییر Role و ابطال توکن

```mermaid
sequenceDiagram
    participant A as Admin
    participant API as AdminController
    participant RS as RbacStore
    participant DB as SQL Server
    participant U as User (هدف)

    A->>API: PUT /api/admin/users/{id}/roles/{roleId}
    API->>RS: AssignRoleAsync
    RS->>DB: BEGIN TRAN
    RS->>DB: AddToRoleAsync (UserRoles)
    RS->>DB: AccessVersion = AccessVersion + 1, ConcurrencyStamp = new
    RS->>DB: COMMIT
    U->>API: درخواست با JWT قدیمی
    API->>DB: GetAsync(sub) -> نسخه جدید
    API-->>U: 401 auth.unauthorized
    U->>API: POST /api/auth/login (ورود مجدد)
    API-->>U: JWT جدید با نسخهٔ جدید و نقش‌های فعلی
```

## ۱۲. نحوهٔ مدیریت Grant Expiration

انقضای Grant به cron/worker وابسته نیست. `PermissionService` در لحظهٔ تصمیم‌گیری فقط Grantهای
`RevokedAtUtc == null` و `ExpiresAtUtc > now` را مؤثر می‌داند. اگر Grant منقضی شده باشد ولی نسخهٔ کاربر
تغییر نکرده باشد، JWT معتبر می‌ماند (`/api/me` → 200) اما مجوز مؤثر 403 می‌شود. آزمون:
`Temporary_grant_expiry_keeps_jwt_valid_but_revokes_permission_without_version_bump`.

## ۱۳. Transaction Consistency

هر تغییر دسترسی و افزایش نسخه در یک تراکنش هستند؛ یا هر دو commit می‌شوند یا هیچ‌کدام. افزایش نسخه با
`ExecuteUpdateAsync` و عبارت SQL `AccessVersion + 1` انجام می‌شود (بدون read-modify-write) و
`ConcurrencyStamp` را هم عوض می‌کند تا ذخیرهٔ کامل و کهنهٔ `UserManager` نتواند نسخه/`IsActive` را
بازنویسی کند (در چنین حالتی `UserStore.UpdateAsync` خطای concurrency برمی‌گرداند).

### نمودار ۵ — جریان تراکنش Access Version

```mermaid
flowchart TD
    A[شروع use case تغییر دسترسی] --> B[BeginTransaction]
    B --> C[اعمال تغییر دسترسی]
    C --> D{تغییر معتبر و مجاز است؟}
    D -- خیر --> R[Rollback و بازگشت خطا]
    D -- بله --> E[AccessVersion = AccessVersion + 1 و ConcurrencyStamp جدید]
    E --> F{افزایش موفق؟}
    F -- خیر --> R
    F -- بله --> G[Commit]
    G --> H[توکن‌های قبلی در درخواست بعدی 401]
```

## ۱۴. Concurrency Guarantees و In-flight Limitations

- افزایش‌های هم‌زمان گم نمی‌شوند (۱۲ افزایش هم‌زمان → +12؛ آزمون `Concurrent_increments_do_not_lose_updates`).
- تغییر هم‌زمان Permission یک نقش برای چند عضو، همه را یک‌بار افزایش می‌دهد و کاربر نامرتبط را دست
  نمی‌زند (`Concurrent_role_permission_changes_bump_all_members_without_losing_increments`).
- تخصیص هم‌زمان دو نقش به یک کاربر: یا هر دو موفق (+2) یا یکی به‌خاطر concurrency رد می‌شود (+1)؛ در هر
  حالت `version == initial + successCount` و تعداد نقش‌های ثبت‌شده برابر `successCount` است
  (`Concurrent_role_assignments_on_the_same_user_never_lose_or_duplicate_increments`).
- افزودن هم‌زمان یک عضو به یک پروژه با قفل اپلیکیشن پروژه سریال می‌شود: یکی `201`، یکی `409`، نسخه +1
  (`Concurrent_membership_additions_serialize_and_bump_once`).
- Rollback نسخه را نگه نمی‌دارد (`Rolled_back_transaction_does_not_keep_a_version_increment`).
- ورود هم‌زمان با تغییر نسخه در حین بارگذاری Claimها retry می‌کند
  (`Login_retries_when_access_version_changes_during_claim_load`)؛ و اگر تغییر واقعی نقش (نه فقط
  Provider ساختگی) در حین بارگذاری Claimها رخ دهد، توکن با نسخه و نقش‌های به‌روز صادر می‌شود
  (`Login_retries_when_a_real_role_change_happens_during_claim_load`).
- آزمون‌های هم‌زمانی از یک start barrier واقعی استفاده می‌کنند تا عملیات‌ها هم‌زمان شروع شوند.
- **محدودیت درخواست‌های در حال اجرا:** تازگی در «زمان پذیرش درخواست» بررسی می‌شود؛ درخواستی که پیش از
  commit تغییر دسترسی از middleware عبور کرده باشد، لغو retroactive نمی‌شود. آزمون
  `In_flight_request_validated_before_access_change_completes_but_next_request_is_rejected` این رفتار را
  مستند می‌کند: درخواست در حال اجرا کامل می‌شود، اما درخواست بعدی با همان توکن 401 می‌گیرد.

### نمودار ۶ — توالی لغو عضویت

```mermaid
sequenceDiagram
    participant M as Manager
    participant API as ProjectsController
    participant H as DeactivateProjectMemberHandler
    participant DB as SQL Server
    participant E as Employee

    M->>API: DELETE /api/projects/{p}/members/{u} + If-Match
    API->>H: DeactivateProjectMemberCommand
    H->>DB: BEGIN TRAN + قفل پروژه
    H->>DB: عضو.IsActive = false (RowVersion)
    H->>DB: AccessVersion کاربر + 1
    H->>DB: COMMIT
    E->>API: GET /api/me با JWT قدیمی
    API-->>E: 401 auth.unauthorized
    E->>API: POST /api/auth/login
    API-->>E: JWT جدید
    E->>API: GET /api/projects/{p} با JWT جدید
    API-->>E: 404 (عضویت غیرفعال)
```

## ۱۵. هزینهٔ Database Lookup و عدم cache بلندمدت

در هر درخواست محافظت‌شده یک projection کوچک و بدون tracking از `AspNetUsers` خوانده می‌شود (فقط `Id`،
`AccessVersion`، `IsActive`، `EmailConfirmed`)، نه کل موجودیت/`PasswordHash`/گراف نقش‌ها/عضویت‌ها. Cache
مشترک بین درخواست‌ها عمداً استفاده نشده چون خطر پذیرش توکن کهنه را دارد. Cache تعریف policy با cache
تصمیم امنیتی متفاوت است. در این فاز correctness بر optimization مقدم است.

## ۱۶. Migration Strategy و Upgrade از فاز ۰۷

- Migration: `20261222191532_AddUserAccessVersion` — افزودن `AccessVersion bigint NOT NULL DEFAULT 1` به
  `AspNetUsers`؛ `Down` ستون را حذف می‌کند. Migrationهای قبلی تغییر نکردند.
- **نصب پاک:** روی دیتابیس موقت ایزوله، هر ۵ Migration اعمال شد؛ ستون `bigint`، `NOT NULL`،
  default `CONVERT(bigint, 1)`؛ ۶ نقش seed شد.
- **ارتقا از فاز ۰۷:** روی دیتابیس موقت ایزوله، Migrationها تا `20261222110117_AddProjectMembersAndTasks`
  اعمال و دادهٔ نمایندهٔ فاز ۰۷ (کاربر با hash واقعی، نقش، پروژه، عضو، کار) درج شد؛ سپس Migration فاز ۰۸
  اعمال شد. نتیجه: کاربر/نقش/پروژه/عضو/کار حفظ شدند و `AccessVersion = 1` شد. `dotnet ef migrations
  has-pending-model-changes` → «No changes».
- **توکن‌های قبل از فاز ۰۸:** فاقد `access_version` هستند و با `401` رد می‌شوند؛ نیازمند ورود مجدد.
- **Rollback:** `Down` ستون را حذف می‌کند؛ توکن‌های صادرشده در فاز ۰۸ دیگر قابل اعتبارسنجی نیستند و
  باید ورود مجدد انجام شود. این ریسک در rollback لحاظ شود.

## ۱۷. تغییر تست‌های قبلی

قرارداد فاز ۰۸ عمداً تغییر کرد: پس از تغییر دسترسی، JWT قبلی دیگر از نظر **احراز هویت** معتبر نیست
(`401`). تست‌های فاز ۰۷ که انتظار داشتند همان JWT همچنان `/api/me` را `200` بدهد، به‌روزرسانی شدند:

- پس از تغییر دسترسی، ابتدا `401` با JWT قدیمی بررسی می‌شود، سپس با **ورود مجدد/توکن تازه** رفتار مجوز
  رکورد (`403`/`404`) بررسی می‌شود. هیچ assertion امنیتی حذف نشد؛ پوشش هر دو لایه (Authentication
  freshness و Resource authorization) حفظ شد.
- `ResourceScenario` و `TestUsers` helperهای `CreateMintedClientAsync`/`ReloginAsync`/`GetAccessVersionAsync`
  را اضافه کردند تا setup سریع و بدون مصرف بی‌مورد بودجهٔ rate-limit ورود باشد.
- `JwtTestTokens` اکنون `access_version` canonical را به‌صورت پیش‌فرض صادر می‌کند و helperهای
  `CreateWithoutAccessVersion`/`CreateWithAccessVersionValue`/`CreateWithDuplicateAccessVersion` دارد.
- Mapping regression: `MappingOverPostingApiTests` به‌روزرسانی شد و `AccessVersion` در هیچ DTO/درخواست/پاسخ
  یا Mapping ظاهر نمی‌شود.

## ۱۸. سناریوهای تست و شواهد

- **Application:** `AccessVersionClaimValidatorTests` (۲۰ تست) — canonical/reject موارد نامعتبر و
  جدایی `ReservedClaimTypes` از `ApprovedClaimTypes`/`ExposedClaimTypes`.
- **API (JWT/freshness):** `AccessVersionJwtApiTests` (۱۵ تست) — نسخهٔ جاری 200؛ missing/empty/غیرعددی/
  منفی/صفر/سرریز/صفر پیشرو/تکراری/کهنه/آینده/کاربر حذف‌شده/غیرفعال/تأییدنشده → 401 problem+json +
  Bearer؛ ورود عمومی با هدر Bearer کهنه مسدود نمی‌شود.
- **API (E2E):** `AccessVersionE2eApiTests` — نقش (فقط هدف)، Permission نقش (همهٔ اعضا + نامرتبط معتبر)،
  Grant مستقیم (فقط هدف)، انقضای Grant (JWT معتبر، 403)، عضویت (افزودن/فعال‌سازی/تغییر مسئولیت/غیرفعال‌سازی)،
  ایجاد/حذف پروژه (`Project_deletion_invalidates_all_active_members_only`)، وضعیت حساب، محافظ آخرین
  SuperAdmin (`Deactivating_the_last_eligible_superadmin_is_rejected_without_bumping_version`)، no-op/ردشده،
  و جریان‌های ورود واقعی (`Real_login_flow_invalidates_stale_tokens_after_membership_change` و
  `Real_login_flow_invalidates_stale_tokens_after_role_permission_change`).
- **API (Bootstrap):** `RbacBootstrapTests` — `Bootstrap_grants_superadmin_and_invalidates_previous_token`.
- **API (Concurrency):** `AccessVersionConcurrencyApiTests` — افزایش‌های هم‌زمان، fan-out نقش، rollback،
  retry ورود، نقش هم‌زمان، Permission نقش هم‌زمان، حذف تکراری Permission، عضویت هم‌زمان، in-flight،
  ذخیرهٔ کهنهٔ `UserManager`، و reset هم‌زمان با ورود.
- **API (Infrastructure failure):** `AccessVersionInfrastructureFailureApiTests` — خطای `IAccessStateReader`
  → `500 server.error` بدون افشا؛ توکن نامعتبر همچنان 401.
- **Regression:** `RbacApiTests`، `RbacGrantApiTests`، `ResourceAuthorizationApiTests`،
  `ResourceAuthorizationNegativeApiTests`، `ResourceConcurrencyApiTests`، `AuthApiTests`، `JwtApiTests`،
  `PolicyProviderApiTests`، `MappingOverPostingApiTests`، `ProjectsApiTests`.

## ۱۹. محدودیت‌های شناخته‌شده

- ابطال در زمان پذیرش درخواست است، نه لغو درخواست‌های از قبل در حال اجرا.
- برای غیرفعال‌سازی حساب هنوز endpoint عمومی وجود ندارد؛ `IAccountStatusService` سرویس را فراهم می‌کند و
  آزمون‌ها آن را مستقیم صدا می‌زنند (endpoint مدیریتی در فاز ۱۰/۱۱).
- `IAccountStatusService.SetActiveAsync(false)` اکنون محافظ «آخرین SuperAdmin» را با قفل
  `TaskFlow:SuperAdmin` اعمال می‌کند (`rbac.last_superadmin`). چون endpoint عمومی ندارد، این سرویس در
  فاز ۰۸ فقط از طریق آزمون مستقیم پوشش داده می‌شود؛ endpoint مدیریتی در فاز بعد اضافه می‌شود.
- هر درخواست محافظت‌شده یک کوئری سبک دارد؛ cache بلندمدت عمداً استفاده نشده.

## ۲۰. خارج از Scope

Refresh token، rotation/reuse detection، session/session family، logout، device management، TOTP/MFA،
audit جامع، OAuth/OpenIddict، Redis/پیام‌رسان، frontend، و پیاده‌سازی فاز ۰۹.

## ۲۱. آمادگی مفهومی برای فاز ۰۹

`AccessVersion` و `jti` دو محور مستقل‌اند: نسخهٔ دسترسی برای تازگی مجوز و `jti` برای شناسایی توکن/نشست.
فاز ۰۹ (refresh/session/logout) می‌تواند بدون تغییر مدل Access Version، شناسهٔ نشست را به توکن و
ذخیره‌سازی refresh اضافه کند؛ ابطال دسترسی همچنان از مسیر Access Version کار می‌کند.

## ۲۲. دموی مربی

1. پیش‌نیاز: کاربر عادی نباید از قبل نقش `roleId` را داشته باشد (وگرنه `409`)، و برای مرحلهٔ عضویت
   باید عضو فعال `projectId` باشد. برای غیرفعال‌سازی عضویت از توکن `ProjectManager` استفاده کنید
   (`Admin` مجوز bypass عضویت ندارد). برای دیکود محلی JWT از اسکریپت PowerShell داخل فایل HTTP
   استفاده کنید و توکن را هرگز به سایت‌های بیرونی نسپارید.
2. `POST /api/auth/login` با کاربر عادی → JWT A. در JWT، claim `access_version` را ببینید.
3. `GET /api/me` با JWT A → `200`؛ `GET /api/projects` → `200` (اگر مجوز دارد).
4. با مدیر، نقش/Permission کاربر را عوض کنید (مثلاً `PUT /api/admin/users/{id}/roles/{roleId}`).
5. همان JWT A را دوباره بفرستید → `401 auth.unauthorized` (نه 403).
6. ورود مجدد → JWT B با `access_version` جدید.
7. `GET /api/me` با JWT B → `200`؛ عملیات مجاز `200/204` و عملیات غیرمجاز `403`.
8. عضویت پروژه را تغییر دهید (غیرفعال‌سازی) → JWT B کهنه می‌شود (`401`)؛ ورود مجدد → `404` محلی.
9. Grant موقت بسازید و زمان را از انقضا بگذرانید → JWT معتبر (`/api/me` 200) اما عملیات `403`.
   توجه: در محیط Dev، مسیر ساخت Grant به‌خاطر `DenyAllPrivilegedAssurance` `403` می‌دهد؛ سناریوی کامل
   در `RbacGrantApiTests` با آداپتور تستی پوشش داده شده است.

فایل کامل: [phase08-end-to-end-security.http](requests/phase08-end-to-end-security.http).

## ۲۳. پرسش‌های مربی

۱. **چرا JWT معتبر از نظر signature ممکن است دیگر پذیرفته نشود؟** چون امضا فقط اصالت صدور را ثابت
می‌کند؛ `AccessStateValidationMiddleware` نسخهٔ دسترسی و وضعیت حساب را با دیتابیس جاری مقایسه می‌کند و
توکن کهنه/حساب غیرفعال را `401` می‌دهد.

۲. **چرا صرف تغییر Role، JWT صادرشده را تغییر نمی‌دهد؟** JWT امضاشده تغییرناپذیر است؛ تغییر Role ردیف
`AspNetUserRoles` را عوض می‌کند. به همین دلیل نسخهٔ دسترسی در همان تراکنش افزایش می‌یابد و مجوز همیشه از
وضعیت زنده خوانده می‌شود.

۳. **Access Version چیست؟** شمارندهٔ سرورمحور و یکنوا روی حساب که با هر تغییر دسترسی مؤثر افزایش می‌یابد و
در JWT (`access_version`) حمل و در هر درخواست محافظت‌شده مقایسه می‌شود.

۴. **SecurityStamp چه تفاوتی با Access Version دارد؟** SecurityStamp مکانیزم Identity برای ابطال
توکن‌های Identity است و در همهٔ مسیرهای تغییر دسترسی به‌طور قابل‌اتکا عوض نمی‌شود و در JWT نیست؛ Access
Version صریح، سرورمحور و در تراکنش تغییر دسترسی است.

۵. **چرا RowVersion برای این هدف کافی نیست؟** RowVersion برای هم‌زمانی نوشتن ردیف است و با هر
به‌روزرسانی (حتی ویرایش پروفایل) عوض می‌شود و در JWT قابل حمل نیست.

۶. **چرا jti جایگزین Access Version نیست؟** `jti` شناسهٔ یک توکن است، نه نسخهٔ دسترسی کاربر؛ با تغییر
دسترسی عوض نمی‌شود.

۷. **تفاوت Authentication و Authorization چیست؟** Authentication اثبات هویت است (401 در شکست)؛
Authorization تصمیم دربارهٔ مجوز یک عملیات/رکورد است (403/404).

۸. **چرا JWT قدیمی 401 می‌گیرد؟** چون `access_version` آن با نسخهٔ جاری دیتابیس برابر نیست (یا حساب
غیرفعال/حذف‌شده است) و middleware تازگی آن را رد می‌کند.

۹. **چرا کاربر دارای JWT جدید ممکن است 403 بگیرد؟** چون JWT جدید فقط هویت/تازگی را تأمین می‌کند؛ مجوز
مؤثر از دیتابیس خوانده می‌شود و ممکن است Permission لازم را نداشته باشد یا Grant منقضی شده باشد.

۱۰. **چه زمانی 404 به جای 403 مناسب است؟** وقتی هویت و Permission سراسری برقرار است اما رکورد تحت
policy منبع دیده نمی‌شود (مثلاً عضویت غیرفعال/غایب) تا وجود رکورد افشا نشود.

۱۱. **چرا Permissionها را فقط از JWT نمی‌خوانیم؟** چون JWT کهنه می‌شود و claimهای آن قابل اتکا برای
تصمیم لحظه‌ای نیستند؛ تصمیم از وضعیت زندهٔ دیتابیس گرفته می‌شود.

۱۲. **تغییر Permission یک Role چه اثری بر کاربران آن دارد؟** `IncrementRoleMembersAsync` نسخهٔ همهٔ
اعضای آن نقش را در همان تراکنش افزایش می‌دهد؛ توکن همهٔ آن‌ها 401 می‌شود و کاربران نامرتبط معتبر می‌مانند.

۱۳. **انقضای Permission موقت چگونه اعمال می‌شود؟** در لحظهٔ تصمیم‌گیری، فقط Grantهای لغونشده و
منقضی‌نشده مؤثرند؛ نسخه افزایش نمی‌یابد و JWT معتبر می‌ماند اما مجوز مؤثر 403 می‌شود.

۱۴. **چرا version increment باید transactional باشد؟** تا تغییر دسترسی و افزایش نسخه یا هر دو commit
شوند یا هیچ‌کدام؛ در غیر این صورت ممکن است دسترسی حذف شود ولی توکن قدیمی پذیرفته بماند یا برعکس.

۱۵. **هزینهٔ database lookup در هر درخواست چیست؟** یک projection کوچک بدون tracking از `AspNetUsers`
(چهار ستون)؛ نه کل کاربر و نه گراف نقش/عضویت.

۱۶. **آیا این روش کاملاً stateless است؟** نه کاملاً؛ JWT همچنان stateless است اما هر درخواست محافظت‌شده
یک بررسی زندهٔ سبک برای تازگی/وضعیت حساب انجام می‌دهد.

۱۷. **چرا Refresh Token در این فاز پیاده‌سازی نشده؟** خارج از دامنهٔ فاز ۰۸ است و به فاز ۰۹ موکول شده؛
فاز ۰۸ فقط تازگی Access Token را تضمین می‌کند.

۱۸. **در صورت دو تغییر هم‌زمان دسترسی چه اتفاقی می‌افتد؟** افزایش‌ها با SQL اتمیک (`AccessVersion + 1`) و
`ConcurrencyStamp` جدید انجام می‌شوند؛ افزایش‌ها گم نمی‌شوند و ذخیرهٔ کامل کهنهٔ `UserManager` با خطای
concurrency رد می‌شود.

۱۹. **اگر database در دسترس نباشد چه رفتاری داریم؟** middleware خطا را نمی‌گیرد؛ `ExceptionHandlingMiddleware`
`500 server.error` بدون جزئیات برمی‌گرداند و دسترسی مجاز نمی‌شود (نه 401 جعلی).

۲۰. **JWTهای صادرشده قبل از migration چه وضعیتی دارند؟** فاقد `access_version` هستند و با `401` رد
می‌شوند؛ پس از استقرار فاز ۰۸ نیازمند ورود مجدد هستند.

۲۱. **چرا تغییر Role به‌تنهایی کافی نیست و باید مجوز را زنده خواند؟** حتی با توکن تازه، تصمیم مجوز از
دیتابیس خوانده می‌شود تا انقضای Grant و تغییر Permission نقش بلافاصله اعمال شود.

۲۲. **چرا `access_version` در `ApprovedClaimTypes` نیست؟** تا Claim ذخیره‌شدهٔ کاربر یا ورودی کلاینت
نتواند مقدار صادرکننده را override کند؛ فقط `JwtTokenService` آن را از `TokenSubject` می‌نویسد.
