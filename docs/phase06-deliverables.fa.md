# فاز ۰۶ — RBAC، نقش‌ها، Permissionها و Grant موقت

این سند وضعیت **شاخهٔ کاری** فاز ۰۶ را نشان می‌دهد و انتشار رسمی نیست. مرجع معماری کلی
`docs/Architecture.fa.md` و مرجع تکلیف `TaskFlow Internship Project Brief.pdf` است. تصمیم‌های این فاز در
[تصمیم ۰۰۰۹](adr/0009-rbac-roles-permissions-grants.md) ثبت شده‌اند.

## ۱. دامنه و وضعیت

فاز ۰۶ کنترل دسترسی مبتنی بر نقش را در مرز Application پیاده می‌کند:

- شش نقش مدیریتی و ۱۵ Permission پایدار با شناسه‌های قطعی؛
- نگاشت `RolePermission` با سقف تغییرناپذیر هر نقش؛
- Grant موقت `UserPermission` با انقضا، ابطال، تمدید و حفظ تاریخچه؛
- تصمیم زنده از پایگاه‌داده با `[RequiresPermission]` + `AuthorizationBehavior`؛
- Endpointهای مدیریتی زیر `/api/admin` و `GET /api/me/permissions`؛
- محافظت از آخرین `SuperAdmin`، جلوگیری از ارتقای خود و Bootstrap یک‌بارهٔ CLI.

### پیاده‌سازی‌شده
- Domain: `Permission`، `RolePermission`، `UserPermission` (Invariantها، `IsActiveAt` با بازهٔ نیم‌باز،
  `Revoke`، `CloseExpired`).
- Application: `RbacCatalog`، `RbacRules`، `RbacOptions`، `RequiresPermissionAttribute`،
  `AuthorizationBehavior`، Command/Queryها و `IRbacStore`/`IPermissionService`/`IRbacBootstrap`.
- Infrastructure: `PermissionService`، `RbacStore`، `RbacBootstrap`، `RbacSqlLocks`،
  `DenyAllPrivilegedAssurance`، Configurationها و Migration `20261222062100_AddRbac`.
- API: `AdminController`، `MeController` (`GET /api/me/permissions`)، `[Authorize]` روی
  `ProjectsController`، نگاشت `ErrorType.Forbidden` به `403` و قلاب CLI در `Program.cs`.
- تست‌ها: Domain/Application/API برای کاتالوگ، سقف، قواعد، تصمیم، Grant، هم‌زمانی، Bootstrap و seed.

### خارج از دامنهٔ فاز ۰۶
- policy پویا و `IAuthorizationPolicyProvider`، مجوز رکورد (`IResourceAccess`)، عضویت/مالکیت (فاز ۰۷)؛
- `access_version` و ابطال فوری JWT (فاز ۰۸/۰۹)؛
- Refresh Token، چرخش نشست، Logout و تشخیص Reuse (فاز ۰۹)؛
- TOTP/Step-up واقعی و audit کامل (فاز ۱۰)؛
- CRUD عضو و کار (فاز ۰۷).

## ۲. مدل داده و ERD

```mermaid
erDiagram
    AspNetRoles ||--o{ RolePermissions : "RoleId"
    Permissions ||--o{ RolePermissions : "PermissionId"
    AspNetUsers ||--o{ UserPermissions : "UserId"
    Permissions ||--o{ UserPermissions : "PermissionId"
    AspNetUsers ||--o{ AspNetUserRoles : "UserId"
    AspNetRoles ||--o{ AspNetUserRoles : "RoleId"

    Permissions {
        Guid Id PK
        string Code UK
        string Description
    }
    RolePermissions {
        Guid RoleId PK
        Guid PermissionId PK
    }
    UserPermissions {
        Guid Id PK
        Guid UserId FK
        Guid PermissionId FK
        Guid GrantedBy
        string Reason
        datetimeoffset GrantedAtUtc
        datetimeoffset ExpiresAtUtc
        datetimeoffset RevokedAtUtc
        Guid RevokedBy
    }
```

- `IX_Permissions_Code` یکتاست.
- `IX_UserPermissions_UserId_PermissionId_Active` یکتای فیلترشده روی `(UserId, PermissionId)` با شرط
  `[RevokedAtUtc] IS NULL` است؛ پس در هر لحظه حداکثر یک Grant باز برای هر کاربر و Permission وجود دارد.
- حذف نقش/کاربر/Permission مرجع `Restrict` است تا تاریخچه از بین نرود.

## ۳. ماتریس سقف نقش‌ها (Ceiling)

سقف، حداکثر Permission قابل تخصیص به نقش است. نگاشت `RolePermission` فقط می‌تواند درون سقف باریک شود.

| نقش | ممتاز؟ | Permissionهای مجاز (سقف) |
|---|---|---|
| `SuperAdmin` | بله | `Rbac.Read`، `Users.Manage`، `Roles.Assign`، `Roles.AssignPrivileged`، `RolePermissions.Manage`، `Grants.Manage` |
| `Admin` | بله | `Rbac.Read`، `Users.Manage`، `Roles.Assign`، `RolePermissions.Manage` |
| `ProjectManager` | خیر | `Projects.Create/Read/Update/Delete`، `Members.Manage`، `Tasks.Create/Read/Assign/Update` |
| `TeamLeader` | خیر | `Projects.Read`، `Tasks.Read/Create/Assign/Update` |
| `Employee` | خیر | `Projects.Read`، `Tasks.Read`، `Tasks.Update` |
| `Viewer` | خیر | `Projects.Read`، `Tasks.Read` |

نکته‌های مهم:
- `Admin` و `SuperAdmin` هیچ Permission تجاری (پروژه/کار) ندارند و خودکار اپراتور کار نیستند.
- `SuperAdmin` wildcard نیست؛ هر قابلیت باید صریحاً در سقف/نگاشت باشد.
- `Viewer` فقط خواندن دارد؛ حتی با نگاشت اضافه هم نمی‌تواند بنویسد چون سقفش فقط خواندن است.
- نگاشت‌های پیش‌فرض پس از seed برابر سقف هر نقش‌اند (۲۹ ردیف).

## ۴. فرمول مجوز مؤثر

```
effective(user, now) = union(
    { code | RolePermission(role, permission) ∧ role ∈ managedRoles(user) ∧ IsWithinCeiling(role, code) },
    { code | UserPermission(user, permission) ∧ RevokedAtUtc IS NULL
             ∧ GrantedAtUtc <= now ∧ now < ExpiresAtUtc ∧ !IsAdministrative(code) }
)
```

- کد ناشناخته (خارج از کاتالوگ) و Grant مدیریتی نادیده گرفته می‌شوند (fail closed).
- حساب باید فعال و ایمیل‌تأییدشده باشد؛ وگرنه تصمیم رد است.
- تصمیم در هر درخواست از پایگاه‌داده خوانده می‌شود؛ Claimهای JWT نقشی در آن ندارند.

## ۵. مرزهای واگذاری (چه کسی به چه کسی چه چیزی می‌دهد)

| اقدام | Permission لازم | محدودیت هدف | Step-up |
|---|---|---|---|
| خواندن کاتالوگ/نقش/نگاشت/نقش‌های کاربر | `Rbac.Read` | هدف ممتاز برای غیر `SuperAdmin` پنهان (404) | خیر |
| افزودن/حذف نگاشت نقش | `RolePermissions.Manage` | فقط نقش عادی و نقشی که اقدام‌کننده خودش ندارد؛ درون سقف | خیر |
| تخصیص/حذف نقش عادی | `Roles.Assign` | هدف عادی؛ نه خود | خیر |
| تخصیص/حذف نقش ممتاز | `Roles.Assign` + `Roles.AssignPrivileged` | فقط `SuperAdmin`؛ نه خود | بله |
| ایجاد/ابطال/مشاهدهٔ Grant | `Grants.Manage` | هدف عادی؛ نه خود؛ فقط Permission تجاری | بله |

قواعد کلیدی:
- `SuperAdmin` می‌تواند هر هدفی را مدیریت کند؛ سایرین فقط هدف عادی (بدون نقش ممتاز).
- تغییر نقش خود (Self role change) و Grant به خود ممنوع است (`rbac.self_operation`).
- تغییر نگاشت نقشی که اقدام‌کننده خودش دارد ممنوع است (جلوگیری از ارتقای غیرمستقیم).
- تغییر نگاشت نقش ممتاز (`Admin`/`SuperAdmin`) ممنوع است.
- حذف آخرین `SuperAdmin` مؤثر (فعال و تأییدشده) با `rbac.last_superadmin` رد می‌شود.
- Bootstrap یک‌باره فقط از CLI و برای حساب فعال/تأییدشدهٔ موجود؛ پس از وجود اولین `SuperAdmin` بسته است.

## ۶. Endpointها

همهٔ مسیرهای زیر `[Authorize]` دارند؛ مجوز واقعی در Application اعمال می‌شود.

| متد و مسیر | Permission | توضیح |
|---|---|---|
| `GET /api/me/permissions` | فقط احراز هویت | قابلیت‌های سراسری فعلی کاربر (مرتب و یکتا) |
| `GET /api/admin/roles` | `Rbac.Read` | شش نقش مدیریتی |
| `GET /api/admin/permissions` | `Rbac.Read` | کاتالوگ ۱۵ Permission |
| `GET /api/admin/roles/{roleId}/permissions` | `Rbac.Read` | نگاشت مؤثر درون سقف |
| `PUT /api/admin/roles/{roleId}/permissions/{code}` | `RolePermissions.Manage` | افزودن نگاشت درون سقف |
| `DELETE /api/admin/roles/{roleId}/permissions/{code}` | `RolePermissions.Manage` | حذف نگاشت |
| `GET /api/admin/users/{userId}/roles` | `Rbac.Read` | نقش‌های هدف (در دامنه) |
| `GET /api/admin/users/{userId}/permissions` | `Rbac.Read` | مجوز مؤثر هدف (در دامنه) |
| `PUT /api/admin/users/{userId}/roles/{roleId}` | `Roles.Assign` (+`Roles.AssignPrivileged` برای ممتاز) | تخصیص نقش |
| `DELETE /api/admin/users/{userId}/roles/{roleId}` | `Roles.Assign` (+`Roles.AssignPrivileged` برای ممتاز) | حذف نقش |
| `POST /api/admin/users/{userId}/grants` | `Grants.Manage` + Step-up | ایجاد Grant موقت |
| `GET /api/admin/users/{userId}/grants` | `Grants.Manage` + Step-up | تاریخچهٔ Grantها |
| `DELETE /api/admin/users/{userId}/grants/{grantId}` | `Grants.Manage` + Step-up | ابطال Grant |

مسیرهای پروژه (`/api/projects` و `/api/projects/{id}`) اکنون `[Authorize]` دارند و Permissionهای
`Projects.Create/Read/Update/Delete` را در Application اعمال می‌کنند.

## ۷. چرخهٔ عمر Grant موقت

- ایجاد: `permissionCode` باید Permission تجاری شناخته‌شده باشد؛ `reason` الزامی؛ `expiresAtUtc` باید
  Offset صفر (UTC) و **دقیقاً در آینده** باشد و از `Rbac:MaxGrantLifetimeDays` (پیش‌فرض ۳۰) بیشتر نباشد.
- فعال‌بودن: `RevokedAtUtc == null ∧ GrantedAtUtc <= now < ExpiresAtUtc` (برابری در لحظهٔ انقضا رد است).
- تمدید: اگر Grant بازِ منقضی‌شده وجود داشته باشد، ابتدا `CloseExpired` می‌شود و سپس Grant جانشین درج
  می‌شود؛ تاریخچه حفظ می‌شود.
- ابطال: `RevokedAtUtc`/`RevokedBy` اتمیک ست می‌شود؛ ابطال تکراری `409 grant.already_revoked` است و
  جفت `(userId, grantId)` نادرست `404` می‌دهد.
- حذف فیزیکی هرگز انجام نمی‌شود.

### توالی تخصیص نقش عادی

```mermaid
sequenceDiagram
    participant Admin as Admin (JWT)
    participant API as AdminController
    participant App as AuthorizationBehavior + Handler
    participant Store as RbacStore
    participant DB as SQL Server

    Admin->>API: PUT /api/admin/users/{userId}/roles/{roleId}
    API->>App: AssignRoleCommand
    App->>DB: EvaluateCurrentActorAsync(Roles.Assign) از وضعیت زنده
    App->>DB: بارگذاری نقش‌های اقدام‌کننده و هدف
    App->>App: RbacRules.CanManageTarget + نه خود + سقف/ممتاز
    App->>Store: AssignRoleAsync
    Store->>DB: UserManager.AddToRoleAsync
    API-->>Admin: 204 No Content
```

### توالی اجرای Grant موقت

```mermaid
sequenceDiagram
    participant Admin as SuperAdmin (Step-up verified)
    participant API as AdminController
    participant App as CreateGrantCommandHandler
    participant Store as RbacStore
    participant DB as SQL Server
    participant User as Target (JWT قبلی)

    Admin->>API: POST /api/admin/users/{userId}/grants
    API->>App: CreateGrantCommand
    App->>App: Grants.Manage + Step-up + اعتبارسنجی UTC/آینده/عمر/کد تجاری
    App->>Store: CreateGrantAsync
    Store->>DB: BEGIN TRAN + sp_getapplock(TaskFlow:Grant:user:perm)
    Store->>DB: بررسی Grant باز؛ بستن منقضی یا رد تکراری
    Store->>DB: INSERT UserPermission
    Store->>DB: COMMIT
    API-->>Admin: 201 Created
    User->>API: POST /api/projects (همان JWT)
    API->>DB: PermissionService مجوز مؤثر زنده را می‌خواند
    API-->>User: 201 (تا انقضا) / 403 (پس از انقضا یا ابطال)
```

## ۸. کنترل‌های ضد ارتقای خود

- تخصیص/حذف نقش برای خود: `rbac.self_operation` (403).
- Grant به خود: `rbac.self_operation` (403).
- تغییر نگاشت نقشی که اقدام‌کننده دارد: `rbac.role_protected` (403).
- تغییر نگاشت نقش ممتاز: `rbac.role_protected` (403).
- هدف ممتاز برای غیر `SuperAdmin`: پنهان با `404` تا وجود حساب افشا نشود.
- Grant مدیریتی: `grant.permission.not_delegable` (400)؛ حتی ردیف دستی Grant مدیریتی در تصمیم نادیده
  گرفته می‌شود.

## ۹. هم‌زمانی و رقابت

- `RbacSqlLocks.AcquireAsync` با `sp_getapplock` و مالکیت Transaction استفاده می‌شود:
  - `TaskFlow:SuperAdmin` برای Bootstrap و حذف `SuperAdmin` (محافظت از آخرین `SuperAdmin` مؤثر)؛
  - `TaskFlow:Grant:{userId:N}:{permissionId:N}` برای ایجاد Grant.
- ایندکس یکتای فیلترشده لایهٔ دوم دفاع در برابر دو Grant باز هم‌زمان است.
- تست‌های هم‌زمانی: `RbacStoreConcurrencyTests` (دو حذف هم‌زمان `SuperAdmin` → دقیقاً یکی موفق)،
  `RbacBootstrapTests` (دو Bootstrap هم‌زمان → یک برنده) و `RbacGrantApiTests` (دو ایجاد هم‌زمان →
  یک `201` و یک `409`).

## ۱۰. Bootstrap `SuperAdmin`

```powershell
dotnet run --project src/TaskFlow.API -c Release --no-build -- --bootstrap-superadmin operator@example.com
```

- حساب باید از قبل وجود داشته باشد، فعال و ایمیل‌تأییدشده باشد.
- بدون رمز ثابت، بدون Endpoint عمومی و بدون ارتقای خودکار ثبت‌نام.
- اجرای دوباره پس از وجود اولین `SuperAdmin` با `bootstrap.already_initialized` رد می‌شود.

## ۱۱. Migration و دستورها

```powershell
dotnet tool restore
dotnet restore TaskFlow.sln
dotnet build TaskFlow.sln -c Release --no-restore
dotnet ef database update --project src/TaskFlow.Infrastructure --startup-project src/TaskFlow.API --configuration Release --no-build
dotnet ef migrations has-pending-model-changes --project src/TaskFlow.Infrastructure --startup-project src/TaskFlow.API --configuration Release --no-build
```

Migration `20261222062100_AddRbac` جدول‌ها، ایندکس‌ها، FKها و seed کاتالوگ/نگاشت‌ها را می‌سازد و
جدول‌های Identity/Projects را بازنمی‌سازد. اجرای دوبارهٔ migration نگاشت حذف‌شده را برنمی‌گرداند.

## ۱۲. مفهوم‌ها به زبان ساده

- **Role:** نام یک مجموعهٔ مسئولیت (مثلاً `Viewer`). نقش در `AspNetRoles` ذخیره و به کاربر در
  `AspNetUserRoles` نسبت داده می‌شود.
- **RoleClaim:** Claim متنی چسبیده به نقش (مثلاً `organizational_scope`). این Claim **مجوز نیست** و
  تصمیم دسترسی از آن استفاده نمی‌کند.
- **Permission:** کد پایدار یک توانایی (مثلاً `Projects.Create`) که در کاتالوگ `RbacCatalog` و جدول
  `Permissions` تعریف شده است.
- **RolePermission:** نگاشت «این نقش این Permission را دارد» (درون سقف نقش).
- **UserPermission:** Grant موقت و استثنایی یک Permission تجاری به یک کاربر مشخص، با دلیل و انقضا.

## ۱۳. چرا Claimهای JWT مبنای مجوز زنده نیستند

JWT یک Snapshot در لحظهٔ صدور است. اگر مجوز از `role`/`permission` داخل توکن خوانده شود، حذف نقش یا
ابطال Grant تا انقضای توکن بی‌اثر می‌ماند. در فاز ۰۶ توکن فقط **هویت** (`sub`) را اثبات می‌کند و
`PermissionService` در هر تصمیم نقش‌ها، نگاشت‌ها و Grantهای زنده را از پایگاه‌داده می‌خواند. بنابراین
تغییر نقش/نگاشت/Grant بلافاصله روی همان توکن قبلی اثر می‌گذارد. البته توکن تا انقضا «معتبر» می‌ماند و
رد Permission به‌معنای ابطال توکن نیست؛ ابطال فوری JWT به `access_version` در فاز ۰۸/۰۹ موکول است.

## ۱۴. تفاوت 401 و 403

- **401 Unauthorized:** هویت اثبات نشده است — نبود توکن، توکن نامعتبر/منقضی/دست‌کاری‌شده یا `sub` نامعتبر.
- **403 Forbidden:** هویت معتبر است ولی قابلیت لازم وجود ندارد (`permission.denied`)، یا قاعدهٔ
  واگذاری/خودعملیاتی/Step-up نقض شده است.

## ۱۵. قابلیت سراسری در برابر تصمیم رکورد

فاز ۰۶ فقط «آیا این کاربر این قابلیت سراسری را دارد؟» را تصمیم می‌گیرد. «آیا این کاربر می‌تواند این
رکورد خاص را تغییر دهد؟» (عضویت پروژه، مالکیت کار، فیلدهای مجاز) به فاز ۰۷ موکول است. داشتن
`Tasks.Update` به‌تنهایی مجوز تغییر همهٔ کارها نیست.

## ۱۶. راه‌اندازی امن دادهٔ تست و دموی Swagger

- فقط روی SQL Server محلی/دورریختنی کار کنید. دیتابیس تست باید دقیقاً `TaskFlow_Tests` باشد
  (`TestDatabaseGuard` این را بررسی می‌کند).
- حساب‌های تستی را با ایمیل‌های ساختگی (`*@example.com`) بسازید؛ هیچ رمز یا توکن واقعی در مخزن، لاگ یا
  سند قرار ندهید.
- در Development: [Swagger UI](http://localhost:5025/swagger) → دکمهٔ Authorize → `Bearer <accessToken>`
  → مسیرهای `/api/admin/**` و `/api/me/permissions` را امتحان کنید.
- نمونهٔ درخواست‌ها: [docs/requests/phase06-rbac.http](requests/phase06-rbac.http).

### SQL پاک‌سازی‌شده (فقط برای دادهٔ ساختگی)

```sql
-- فقط روی دیتابیس محلی/تستی و با کاربر ساختگی
SELECT r.Name AS RoleName, p.Code AS PermissionCode
FROM RolePermissions rp
JOIN AspNetRoles r ON r.Id = rp.RoleId
JOIN Permissions p ON p.Id = rp.PermissionId
ORDER BY r.Name, p.Code;

SELECT u.Email, p.Code, up.ExpiresAtUtc, up.RevokedAtUtc
FROM UserPermissions up
JOIN AspNetUsers u ON u.Id = up.UserId
JOIN Permissions p ON p.Id = up.PermissionId
ORDER BY up.GrantedAtUtc DESC;
```

### گام‌های دستی برای مرور منتور

1. `dotnet test TaskFlow.sln -c Release --no-build` را اجرا کنید (روی `TaskFlow_Tests`).
2. `--bootstrap-superadmin` را برای یک حساب تأییدشده اجرا کنید و دوباره اجرا کنید تا رد شدن را ببینید.
3. با `SuperAdmin` وارد شوید؛ `/api/admin/roles` و `/api/admin/permissions` را ببینید.
4. نقش `Viewer` را به کاربر عادی بدهید؛ `GET /api/projects` موفق و `POST /api/projects` `403` شود.
5. نقش را بردارید؛ همان توکن قبلی دیگر `403` بگیرد.
6. سناریوی Grant موقت را با تست `RbacGrantApiTests` (به‌دلیل نبود Step-up واقعی در فاز ۰۶) نشان دهید.

## ۱۷. شواهد آزمون

- Domain: ۴۷ تست (شامل ۲۳ تست جدید RBAC).
- Application: ۱۲۱ تست (شامل کاتالوگ، قواعد و `AuthorizationBehavior`).
- API: ۱۳۶ تست (شامل ۳۰ تست جدید RBAC: کاتالوگ، تصمیم، واگذاری، Grant، انقضا با ساعت کنترل‌شده،
  ابطال/تمدید، هم‌زمانی، Bootstrap، seed/migration و محافظت از آخرین `SuperAdmin`).
- `dotnet format --verify-no-changes`، `dotnet ef migrations has-pending-model-changes` و
  `dotnet package list --vulnerable --include-transitive` تمیز بودند.

### موارد اجرانشده/محدودیت‌ها
- Step-up واقعی (TOTP) در فاز ۰۶ وجود ندارد؛ مسیر Grant در محیط واقعی `403 privileged.step_up_required`
  می‌دهد و فقط با آداپتور تستی کامل اجرا شد.
- تصمیم‌های رکوردی/عضویت/مالکیت، `access_version`، Refresh و audit کامل خارج از دامنه‌اند.
