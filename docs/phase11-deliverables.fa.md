# TaskFlow | فاز ۱۱ — آزمون‌های خودکار امنیت و ماتریس مجوز

این سند تحویل محلی فاز ۱۱ است. همهٔ تغییرات **unstaged** روی شاخهٔ محلی
`feature/phase11-automated-security-matrix` (مبنا: `bc28d6869e121a9b6c78e80ac0f2d4e421d8e583` = `origin/develop`)
هستند. هیچ commit/push/PR/merge/tag/release انجام نشده و فاز ۱۲ شروع نشده است.

## ۰. خلاصهٔ اجرایی

- **انطباق با Brief (فاز ۱۱):** هر شش حوزهٔ الزامی Brief — Authentication، Claims، Token Validation،
  Permissions، Ownership و Failure Cases — با تست اجراشده پوشش داده شده‌اند (جدول بخش ۳-الف)؛ قواعد امنیتی
  بخش ۷ Brief و معیارهای ارزیابی بخش ۸ نیز به شاهد نگاشت شده‌اند.
- **ماتریس خودکار نقش × عملیات × رابطه:** ۶۲۴ ردیف با شناسهٔ پایدار `P11-M-<Role>-<Operation>-<Relationship>`
  و انتظارات مستقل دست‌نویس (`SecurityMatrixCases` / `SecurityMatrixTests`).
- **دو معیار پذیرش با شاهد HTTP + SQL:** عدم نشت فهرست (کار/پروژه/عضو) و عدم تغییر DB هنگام رد
  (`tests/TaskFlow.API.Tests/Phase11/*`، ۱۷ تست).
- **مرزهای دسترسی روی HTTP:** اجتماع نقش‌ها، عضو بدون قابلیت، قابلیت بدون عضویت، عضو غیرفعال،
  `ProjectManager` سراسری محدود به سمت/عضویت محلی، و سقف سخت Viewer محلی در برابر قابلیت‌های مدیریتی سراسری.
- **اصلاح واقعی محصول:** جست‌وجوی نام پروژه در `GET /api/projects?search=` قبلاً ۵۰۰ می‌داد؛ اکنون اصلاح شده
  (`ProjectReader`) و از نظر صحت/امنیت/کارایی/سازگاری بازبینی شد (بخش ۷).
- **نتیجهٔ آزمون نهایی:** **۱۵۴۳** تست موفق، ۰ شکست، ۰ Skip (Domain 143، Application 989، API 400، Architecture 11).
- **Smoke واقعی HTTPS:** ۱۴/۱۴ بررسی PASS روی Kestrel HTTPS + SQL موقت ایزوله + ورود واقعی.
- **Docker build:** موفق (`taskflow-api:local`، کاربر non-root) — بخش ۹.
- **بازبینان مستقل C و D:** هر دو پس از اصلاحات **PASS** دادند و پس از دور دوم تغییرات (دو تست HTTP جدید،
  README/Architecture، بازبینی ProjectReader) دوباره بازبینی کردند (بخش ۱۱).

## ۱. پیش‌بررسی و مبنای Git

- مخزن واقعی: `E:\___Business\__Hidering\NadiSoft\TaskFlow\TaskFlow`؛ remote `mousaamiri/TaskFlow`.
- Release `v0.10.0` منتشرشده (نه draft/prerelease)؛ annotated tag object `3135b0892fa85002f8b8394f48039e6868e09e47`،
  peeled target `5d39a3317c203317db7ac5f36578b626f6436447` = `main`.
- مبنای زمان ساخت شاخه: `develop` = `bc28d6869e121a9b6c78e80ac0f2d4e421d8e583` = `origin/develop` (در آن زمان)؛
  `main` جد `develop` است. (اکنون `origin/develop` روی `b34ac27` است — بند بعد.)
- PRهای ۸ (develop←feature/phase10)، ۹ (main←release/v0.10.0) و ۱۰ (develop←release/v0.10.0) merged؛ سه check
  الزامی `build-test`، `docker-build`، `secret-scan` روی head هر PR موفق.
- شاخهٔ `feature/phase11*` قبلاً محلی یا remote وجود نداشت؛ شاخهٔ محلی از `develop` تمیز ساخته شد.
- `git fetch` در sandbox به‌دلیل schannel ناموفق بود؛ مراجع remote با `gh api` تأیید شدند.
- **origin/develop جلوتر از مبنای شاخه:** در این دور، `origin/develop` روی `b34ac27` (PR #16، انتشار
  `v0.10.2`) است و `bc28d68` جدّ آن است. تنها تفاوت `bc28d68..b34ac27` فایل `README.md` است (به‌روزرسانی
  مستندات فاز ۱۰؛ بدون تغییر کد). برای حفظ آخرین مستندات معتبر فاز ۱۰ بدون عملیات Git (merge/rebase ممنوع)،
  محتوای `b34ac27:README.md` مبنای README قرار گرفت و بخش کامل فاز ۱۱ روی آن افزوده شد؛ شاخهٔ محلی هنوز روی
  `bc28d68` است و در زمان commit باید fast-forward به `origin/develop` انجام شود (بخش ۱۳).

## ۲. دامنه و تغییرات

**فایل‌های تغییرکرده (tracked):**
- `src/TaskFlow.Infrastructure/Persistence/ProjectReader.cs` — اصلاح جست‌وجوی نام پروژه (CHARINDEX پارامتری‌شده و
  محدود به عضویت فعال) بدون تغییر schema/قرارداد API.
- `README.md` — بخش کامل فاز ۱۱ مطابق سبک فازهای ۷ تا ۱۰ (فهرست ابتدایی، معرفی/قابلیت‌ها، پیش‌نیازها،
  restore/اجرا/آزمون، دمو، نتایج تست، معماری و شواهد) روی مبنای README فاز ۱۰ (`b34ac27`).
- `docs/Architecture.fa.md` — افزودن «وضعیت پیاده‌سازی فاز ۱۱» و «وضعیت فاز ۱۱» در بخش برنامهٔ اجرا.

**فایل‌های جدید (untracked):**
- `tests/TaskFlow.Application.Tests/Authorization/SecurityMatrixCases.cs` — دادهٔ ماتریس (۶۲۴ ردیف) + انتظارات مستقل.
- `tests/TaskFlow.Application.Tests/Authorization/SecurityMatrixTests.cs` — Theory روی همهٔ ردیف‌ها + کنترل‌ها.
- `tests/TaskFlow.API.Tests/Phase11/Phase11Scenario.cs` — سناریوی مشترک (کاربران، پروژه‌ها، عضویت‌ها، ۷ کار با
  `CreatedAtUtc` صریح، helperهای snapshot/audit/ETag/Deactivate).
- `tests/TaskFlow.API.Tests/Phase11/Phase11ListLeakApiTests.cs` — معیار ۱ (۳ تست).
- `tests/TaskFlow.API.Tests/Phase11/Phase11NoDbChangeOnDenialApiTests.cs` — معیار ۲ (۷ تست).
- `tests/TaskFlow.API.Tests/Phase11/Phase11AccessBoundaryApiTests.cs` — مرزهای دسترسی (۷ تست؛ شامل دو تست
  جدید برای `ProjectManager` سراسری محدود به سمت/عضویت محلی و سقف سخت Viewer محلی).
- `docs/requests/phase11-security-matrix.http` — نمونهٔ درخواست‌های پاک‌سازی‌شده با placeholder و انتظار هر گام.

**تغییرنکرده (عمداً):** `.gitignore`، `Directory.Packages.props`، workflowها، lock fileها، migration و schema،
قرارداد عمومی API، dependencyها.

## ۳. ماتریس ردیابی (CaseId → تست)

**طرح شناسه:** `P11-M-<Role>-<Operation>-<Relationship>` (مثال: `P11-M-Employee-TaskUpdate-EmployeeOtherTask`).
۸ نقش (`SuperAdmin`, `Admin`, `ProjectManager`, `TeamLeader`, `Employee`, `Viewer`, `NoRole`, `Anonymous`) ×
۱۱ عملیات × روابط مرتبط. ردیف‌ها در `SecurityMatrixCases.All` تولید و توسط
`SecurityMatrixTests.All_cases_match_the_independent_global_and_local_expectations` اجرا می‌شوند. انتظارات
(`ExpectedCeilings`، `OperationPermission`، `ExpectedLocalDecision`) مستقل و دست‌نویس‌اند و از production
تولید نمی‌شوند.

| الزام/مرجع | CaseId نمونه | actor و قابلیت مؤثر | عملیات | رابطه/وضعیت | انتظار مستقل | شاهد | نام تست | وضعیت |
|---|---|---|---|---|---|---|---|---|
| Admin بدون قابلیت کسب‌وکار | `P11-M-Admin-ProjectRead-*` | Admin (فقط اداری) | ProjectRead | همه | قابلیت=false، 403 `auth.forbidden` | unit | `SecurityMatrixTests.All_cases_match...` + `Admin_alone_has_no_business_capability` | جدید |
| Viewer محلی حتی با grant نوشتن ندارد | `P11-M-Viewer-ProjectUpdate-ActiveViewer` | Viewer | ProjectUpdate | عضو فعال Viewer | local=false، 403 `permission.denied` | unit | `All_cases_match...` | جدید |
| Employee فقط کار خودش (گذار وضعیت) | `P11-M-Employee-TaskStatusChange-EmployeeOwnTask` | Employee | TaskStatusChange | کار محول به خود | local=true | unit + HTTP | `All_cases...` + `Phase11ListLeakApiTests` | جدید |
| Employee روی کار دیگری ۴۰۳ | `P11-M-Employee-TaskStatusChange-EmployeeOtherTask` | Employee | TaskStatusChange | کار محول به دیگری | local=false، 403 `resource.forbidden` | unit + HTTP + DB | `All_cases...` + `Phase11NoDbChangeOnDenialApiTests` | جدید |
| غیرعضو/غیرفعال → ۴۰۴ | `P11-M-Employee-ProjectRead-InactiveMember` | Employee | ProjectRead | عضو غیرفعال | local=false، 404 `project.not_found` | unit + HTTP | `All_cases...` + `Phase11AccessBoundaryApiTests.Inactive_membership...` | جدید |
| اجتماع نقش‌ها | `RoleUnionCases` | Viewer+Employee و ... | — | — | اجتماع سقف‌ها | unit + HTTP | `Union_of_role_ceilings...` + `Phase11AccessBoundaryApiTests.Union_of_global_roles...` | جدید |
| قابلیت بدون عضویت | `P11-M-ProjectManager-ProjectRead-NonMember` | ProjectManager | ProjectRead | غیرعضو | local=false، 404 `project.not_found` | unit + HTTP | `Global_capability_without_membership...` + `Capability_without_membership...` | جدید |
| ناشناس مقدم بر همه | `P11-M-Anonymous-*` | Anonymous | همه | — | 401 `auth.unauthorized` | unit + HTTP | `Anonymous_precedes_capability...` + `Anonymous_requests_are_401...` | جدید |
| عدم نشت فهرست | — | Employee/Manager | فهرست کار/پروژه/عضو | صفحه‌بندی/جست‌وجو/`totalCount` | مجموعهٔ دقیق ID + ترتیب | HTTP + SQL | `Phase11ListLeakApiTests.*` | جدید |
| عدم تغییر DB هنگام رد | — | Employee/NoRole | create/update/status/delete/member/grant/role | snapshot قبل/بعد | بدون تغییر + موفقیت متناظر | HTTP + SQL | `Phase11NoDbChangeOnDenialApiTests.*` | جدید |
| Audit رد حساس | — | Admin/Manager | role assign / self-deactivation | — | ردیف `authorization.denied` | HTTP + SQL | `Phase11NoDbChangeOnDenialApiTests.Denied_grant_and_role...` | جدید |

پوشش موجود پیشین (ارجاع، نه تکرار): `JwtApiTests`، `AccessVersionJwtApiTests`، `ClaimsApiTests`، `CurrentUserTests`،
`AccessVersionE2eApiTests`، `RbacApiTests`، `RbacGrantApiTests`، `PolicyProviderApiTests`،
`ResourceAuthorizationApiTests`، `ResourceAuthorizationNegativeApiTests`، `ResourceAccessRulesTests`،
`RbacCatalogTests`، `RbacRulesTests`، `PermissionPolicyNamesTests`، `ProjectsApiTests`، `ReadScopeApiTests`،
`Phase10/*`.

**کنترل‌های خودکار ماتریس:** یکتایی CaseId؛ پوشش کامل enum (`GlobalRole`/`ResourceOperation`/`MatrixRelationship`)؛
برابری مجموعهٔ الزامی با مجموعهٔ تولیدشده؛ اعتبار permission کاتالوگ؛ تقدم Anonymous؛ اجتماع نقش‌ها؛ Admin بدون
قابلیت کسب‌وکار.

## ۳-الف. انطباق با Project Brief و پوشش شش حوزهٔ امنیتی

**الزام فاز ۱۱ در Brief (بخش ۵):** «Write unit and integration tests for authentication, claims, token
validation, permissions, ownership and failure cases.» جدول زیر هر شش حوزه را به تست اجراشده نگاشت می‌کند
(شواهد موجود فازهای قبل به‌عنوان پوشش پایه ارجاع شده‌اند و در این فاز کپی نشده‌اند):

| حوزهٔ Brief | چه چیزی پوشش داده می‌شود | شاهد اجراشده (نمونه) |
|---|---|---|
| Authentication | ورود تا `/api/me`، هویت غایب/نامعتبر، حساب غیرفعال، lockout، تأیید ایمیل، 2FA/Recovery، logout | `JwtApiTests`، `AuthApiTests`، `RbacApiTests`، `RefreshSession*ApiTests`، `Phase10*ApiTests`، `Phase11AccessBoundaryApiTests.Anonymous_...` |
| Claims | claimهای مجاز/allowlist، عدم افشا، `sub`/`role`/`access_version`/`sid`، تطابق با `ClaimsPrincipal` | `ClaimsApiTests`، `CurrentUserTests`، `AccessVersionClaimValidatorTests`، `SecurityMatrixTests` |
| Token Validation | امضا/issuer/audience/lifetime، مرز انقضا، `access_version`/`sid` کهنه پس از تغییر دسترسی | `JwtApiTests`، `AccessVersionJwtApiTests`، `AccessVersionE2eApiTests`، `Phase10DeactivationApiTests` |
| Permissions | نقش سراسری × Permission مؤثر × Grant موقت/منقضی، اجتماع نقش‌ها، Admin بدون قابلیت کسب‌وکار | `RbacApiTests`، `RbacGrantApiTests`، `PolicyProviderApiTests`، `SecurityMatrixTests` (۶۲۴ ردیف) |
| Ownership | عضویت فعال/غیرفعال، سمت محلی، مالکیت کار (`AssigneeId`)، سقف محلی در برابر قابلیت سراسری | `ResourceAccessRulesTests`، `ResourceAuthorizationApiTests`، `ResourceAuthorizationNegativeApiTests`، `Phase11AccessBoundaryApiTests`، `Phase11ListLeakApiTests`، `Phase11NoDbChangeOnDenialApiTests` |
| Failure Cases | 401/403/404 دقیق، عدم تغییر DB هنگام رد، عدم نشت فهرست، Audit رد، شکست کنترل‌شدهٔ جست‌وجو | `Phase11NoDbChangeOnDenialApiTests`، `Phase11ListLeakApiTests`، `Phase11AccessBoundaryApiTests`، `Phase10AuditCoverageApiTests` |

**قواعد امنیتی بخش ۷ Brief (غیرقابل‌مذاکره) — نگاشت به شاهد:**

| قاعده | شاهد |
|---|---|
| هرگز رمز ساده/هش اختصاصی | Identity + `PasswordHasher`؛ `AccountService`؛ تست‌های فاز ۳/۱۰ |
| هرگز کلید/رمز/connection string در مخزن | `.gitignore`/Secret store؛ secret scan (بخش ۹)؛ `JwtTestTokens` فقط کلید تستی |
| JWT خوانا است؛ بدون راز/دادهٔ حساس در payload | `ClaimsApiTests`، `CurrentUserTests` (allowlist) |
| اعتبارسنجی امضا/issuer/audience/lifetime | `JwtApiTests`، `AccessVersionJwtApiTests` |
| عدم اتکا به frontend | تمام تصمیم‌ها سمت سرور در Policy/`ResourceAccessRules` |
| عدم اعتماد به userId ارسالی | `CurrentUserTests`، `ResourceAccessRulesTests` (هویت از `sub`) |
| فقط مدیر مجاز نقش/مجوز ممتاز بدهد | `RbacApiTests`، `RbacGrantApiTests`، `Phase10AdminPolicyApiTests` |
| بررسی مالکیت/عضویت | `Phase11AccessBoundaryApiTests`، `ResourceAuthorizationNegativeApiTests` |
| هرگز لاگ رمز/token | `Phase10*` و لاگ ساخت‌یافته؛ بازبینی کد |
| 401 برای هویت نامعتبر و 403 برای هویت مجازِ نامجاز | `Phase11AccessBoundaryApiTests`، `Phase11NoDbChangeOnDenialApiTests` |

**معیارهای ارزیابی بخش ۸ Brief:** Understanding و Architecture با مستندات/ADRهای فازهای قبل و ساختار Clean
Architecture (آزمون معماری: ۱۱ تست)؛ Implementation با کد قابل‌ساخت و بدون warning؛ Security با پوشش شش حوزه
و قواعد بخش ۷؛ Testing & Communication با ۱۵۴۳ تست، README کامل و دموی قابل‌اجرا.

## ۴. مسیر هویت تا مجوز رکورد (توضیح فارسی)

1. **هویت:** کاربر با `POST /api/auth/login` (CSRF + رمز؛ و در صورت 2FA، challenge) وارد می‌شود و JWT با
   `sub`، `role`، `access_version` و `sid` صادر می‌شود. `AccessStateValidationMiddleware` در هر درخواست
   `access_version` و `sid` را با DB مقایسه می‌کند؛ اگر دسترسی تغییر کرده باشد توکن قدیمی ۴۰۱ می‌شود.
2. **قابلیت سراسری (Global capability):** نقش‌های سراسری کاربر سقف Permission می‌دهند (`RbacCatalog`). Policy
   (`PermissionPolicyNames`) در سطح endpoint بررسی می‌کند که کاربر قابلیت لازم (مثل `Projects.Read`) را دارد؛
   نبود قابلیت → **۴۰۳ `auth.forbidden`**.
3. **رابطهٔ رکورد (Local relationship):** `ResourceAccessRules.Decide` بر اساس عضویت فعال پروژه و سمت محلی
   (ProjectManager/TeamLeader/Employee/Viewer) و مالکیت کار تصمیم می‌گیرد. نبود رابطه/عضویت غیرفعال → **۴۰۴**
   (`project.not_found`/`task.not_found`) تا وجود رکورد لو نرود؛ وجود رابطه ولی نبود اجازهٔ محلی → **۴۰۳**
   (`resource.forbidden`/`permission.denied`).
4. **ترتیب:** ابتدا احراز هویت (۴۰۱) → سپس قابلیت سراسری (۴۰۳) → سپس رابطهٔ رکورد (۴۰۴/۴۰۳).

## ۵. تفاوت ۴۰۱ و ۴۰۳

- **۴۰۱ `auth.unauthorized`:** هویت غایب/نامعتبر یا توکن کهنه پس از تغییر دسترسی یا نشست باطل‌شده. یعنی «تو کیستی
  را نمی‌دانم/پذیرفته نیست».
- **۴۰۳ `auth.forbidden` / `resource.forbidden` / `permission.denied`:** هویت معتبر است ولی اجازهٔ این عملیات
  را ندارد (قابلیت سراسری یا رابطهٔ محلی کافی نیست). یعنی «می‌شناسمت ولی اجازه نداری».
- **۴۰۴ `project.not_found` / `task.not_found`:** برای پنهان‌کردن وجود رکورد از کاربر بی‌ارتباط (غیرعضو/غیرفعال).

## ۶. نمونهٔ عدم نشت و عدم تغییر DB

**عدم نشت فهرست (`Phase11ListLeakApiTests`):**
- کارها: EmployeeA روی P1 سه کار قابل‌مشاهده دارد و ۴ کار مخفی (محول به همکار/بدون مسئول) با `CreatedAtUtc`
  درهم‌آمیخته. صفحه ۱ (`pageSize=2`) = دو کار جدید قابل‌مشاهده؛ صفحه ۲ = کار سوم؛ صفحه ۳ خالی؛ `totalCount=3`
  در همه؛ جست‌وجوی عنوان مخفی (`Delta`) → ۰؛ جست‌وجوی عنوان قابل‌مشاهده (`Bravo`) → ۱؛ جزئیات مخفی → ۴۰۴؛
  شاهد مثبت: مدیر هر ۷ کار را می‌بیند.
- پروژه‌ها: EmployeeA فقط P1/P2 را می‌بیند (P3 مخفی)؛ جست‌وجوی نام P3 → ۰؛ جست‌وجوی نام مثبت P2 → ۱؛
  case-insensitive → ۱؛ جست‌وجوی ترکیبی نام/توضیح → ۲ با ترتیب خواننده؛ جست‌وجوی توضیح → ۱؛ جست‌وجو+صفحه‌بندی؛
  جزئیات P3 → ۴۰۴ `project.not_found`.
- اعضا: فهرست P1 فقط اعضای P1 را با ترتیب `JoinedAtUtc desc, UserId asc` برمی‌گرداند؛ اعضای اختصاصی P2 در آن
  نیستند؛ غیرمدیر (Leader/EmployeeA) → ۴۰۳ `auth.forbidden`.

**عدم تغییر DB هنگام رد (`Phase11NoDbChangeOnDenialApiTests`):**
- برای هر رد (create/update/status/delete/member/grant/role-assign/self-deactivation) ابتدا snapshot حداقلی
  (فیلدها + `RowVersion` + تعدادها) گرفته می‌شود؛ پس از رد، با scope تازه و `AsNoTracking` دوباره خوانده می‌شود و
  برابری اثبات می‌شود. سپس یک موفقیت متناظر ثابت می‌کند عملیات واقعاً شدنی است.
- برای ردهای حساس هویتی (تغییر نقش ممتاز، غیرفعال‌سازی خود) ردیف audit `authorization.denied` جداگانه assert
  می‌شود و از تغییر ممنوع کسب‌وکار جدا است.

## ۷. شکست کنترل‌شده (قرمز → سبز): جست‌وجوی نام پروژه

- **قرمز:** `GET /api/projects?search=<نام>` روی `Project.Name` (value object با value converter) باعث می‌شد EF Core
  نتواند `Contains` را ترجمه کند و endpoint خطای ۵۰۰ بدهد. تلاش با `EF.Property<string>` به
  `InvalidCastException` رسید.
- **سبز:** در `ProjectReader.ListAsync` نام‌ها با `SqlQuery<Guid>` پارامتری (`CHARINDEX({term}, [p].[Name]) > 0`)
  و محدود به عضویت فعال کاربر (`EXISTS ... UserId = {actorId} AND IsActive = 1`) پیدا می‌شوند؛ سپس عضویت، ترتیب
  (`CreatedAtUtc desc, Id asc`)، صفحه‌بندی و `totalCount` در LINQ حفظ می‌شوند. تست‌های مثبت نام/توضیح/case-insensitive
  و جست‌وجو+صفحه‌بندی در `Phase11ListLeakApiTests` این مسیر را قفل می‌کنند.

**بازبینی `ProjectReader.cs` (صحت، امنیت، کارایی، سازگاری، عدم Regression):**

- **صحت:** `Project.Name` یک value object با value converter است؛ `SqlQuery<Guid>` با alias `AS [Value]`
  (الزام EF Core برای scalar raw SQL) نام‌های منطبق را برمی‌گرداند و `nameMatches.Contains(project.Id)` به
  `IN (...)` ترجمه می‌شود. `CHARINDEX` تحت collation پیش‌فرض SQL Server (CI) همان رفتار case-insensitive
  جست‌وجوی قبلی (`LIKE`) را دارد. `term` پس از `Trim` هرگز خالی نیست (گارد `IsNullOrWhiteSpace`).
- **امنیت:** interpolated `FormattableString` در `SqlQuery` توسط EF Core پارامتری می‌شود (بدون تزریق)؛
  `CHARINDEX` کاراکترهای `%`/`_` را literal می‌گیرد. SQL صریحاً به عضویت فعال کاربر محدود است
  (`EXISTS ... UserId = {actorId} AND IsActive = 1`) تا term گسترده هرگز شناسهٔ خارج از دامنه را materialize
  نکند؛ `Project` هیچ global query filter (soft delete) ندارد، پس دور زدن filter رخ نمی‌دهد.
- **کارایی:** فقط وقتی `search` غیرخالی است یک query اضافه و **محدود به تعداد عضویت‌های فعال کاربر** اجرا
  می‌شود؛ `Count`/`OrderBy`/`Skip`/`Take`/projection در LINQ باقی مانده‌اند (بدون تغییر پلن صفحه‌بندی).
- **سازگاری و عدم Regression:** schema، migration، قرارداد API و ترتیب (`CreatedAtUtc DESC, Id ASC`) و
  `totalCount` تغییر نکرده‌اند؛ جست‌وجوی توضیح با `Contains` (LIKE با escape) دست‌نخورده است. تست‌های مثبت
  نام/توضیح/case-insensitive/جست‌وجو+صفحه‌بندی و عدم نشت در `Phase11ListLeakApiTests` این مسیر را قفل می‌کنند.
- **نتیجه:** بدون نیاز به تغییر بیشتر تأیید شد؛ تنها تغییر سورس محصول همین فایل است.

## ۸. شمار تست‌ها قبل و بعد (به تفکیک پروژه)

| پروژه | Baseline (develop تمیز) | نهایی | افزوده |
|---|---|---|---|
| TaskFlow.Architecture.Tests | 11 | 11 | 0 |
| TaskFlow.Domain.Tests | 143 | 143 | 0 |
| TaskFlow.Application.Tests | 350 | 989 | +639 |
| TaskFlow.API.Tests | 383 | 400 | +17 |
| **جمع** | **887** | **1543** | **+656** |

نکته: ۶۲۴ ردیف ماتریس بخشی از ۶۳۹ تست کلاس `SecurityMatrixTests` است و با شمار تست اجراشده جمع نمی‌شود؛
شمار اجراشده همان ۱۵۴۳ است (۰ شکست، ۰ Skip).

## ۹. گیت‌ها: فرمان، خروج، زمان، نتیجه

| گیت | فرمان | Exit | زمان | نتیجه |
|---|---|---|---|---|
| SDK | `dotnet --version` | 0 | — | `10.0.405` |
| Tool restore | `dotnet tool restore` | 0 | ~18s (baseline) | dotnet-ef 10.0.16 |
| Locked restore | `dotnet restore TaskFlow.sln --locked-mode` | 0 | 3.1s | موفق |
| Build Release | `dotnet build TaskFlow.sln -c Release --no-restore` | 0 | 16.3s (incremental) | 0 warn / 0 err |
| Full test suite | `dotnet test TaskFlow.sln -c Release --no-build --no-restore` | 0 | 229.5s | 1543 pass / 0 fail / 0 skip (Domain 143، Application 989، API 400، Architecture 11) |
| Format | `dotnet format TaskFlow.sln --verify-no-changes --no-restore` | 0 | 50.2s | بدون تغییر |
| Migration validation | `dotnet ef migrations has-pending-model-changes --project src/TaskFlow.Infrastructure --startup-project src/TaskFlow.API --configuration Release --no-build` | 0 | 17.2s | No pending model changes |
| Vulnerability scan | `dotnet package list --project TaskFlow.sln --vulnerable --include-transitive` | 0 | 63.9s | هیچ بستهٔ آسیب‌پذیری یافت نشد (۸ پروژه) |
| Whitespace | `git diff --check` | 0 | — | پاک؛ فایل‌های جدید هم LF/بدون trailing/BOM |
| Git status | `git status --short --branch --untracked-files=all` | — | — | ۳ tracked تغییر + ۸ فایل جدید untracked |
| Docker build | `docker build -t taskflow-api:local .` (legacy builder) | 0 | ~3m | موفق: `taskflow-api:local` (`dcae98786ef8`، 459MB، User=1654 non-root) |
| CI شاخهٔ جدید | GitHub Actions | — | — | **NOT RUN — awaiting owner authorization** (push ممنوع) |

**یادداشت Docker:** BuildKit برای resolve فرانت‌اند `# syntax=docker/dockerfile:1` از Docker Hub خطای
`403 Forbidden` گرفت (دسترسی `registry-1.docker.io` در این محیط بسته است)، ولی ایمیج‌های پایهٔ
`mcr.microsoft.com` قابل دریافت بودند. با `DOCKER_BUILDKIT=0` (legacy builder که دستور `# syntax` را
نادیده می‌گیرد) همان `Dockerfile` بدون تغییر ساخته شد و ایمیج non-root تولید شد. خود `Dockerfile` و
`.dockerignore` تغییر نکردند.

## ۱۰. Smoke واقعی HTTPS

- **روش:** هارنس موقت **خارج از مخزن** (`%TEMP%\tf-p11-smoke\runner`) که `TaskFlow.API.dll` را با Kestrel روی
  `https://127.0.0.1:7443` (گواهی self-signed موقت + کلید RSA تستی JWT) اجرا کرد، روی دیتابیس ایزولهٔ موقت
  `TaskFlow_Smoke_p11d` در instance `TaskFlowPhase11` (migration واقعی). سه کاربر (مدیر/کارمند A/کارمند B) با
  هش رمز واقعی seed شدند و **ورود واقعی** از `/api/auth/login` (CSRF + رمز) انجام شد.
- **نتیجهٔ واقعی (۱۴/۱۴ PASS):** ساخت پروژه/عضویت/کار توسط مدیر (۲۰۱)؛ فهرست محدود EmployeeA با `totalCount=1`؛
  جزئیات مجاز ۲۰۰؛ خواندن کار خود + ETag؛ تغییر وضعیت کار خود ۲۰۴؛ تغییر کار همکار ۴۰۳ `resource.forbidden` و
  اثبات DB که `taskB` همچنان `Todo` است؛ ناشناس ۴۰۱؛ تغییر نقش EmployeeB توسط مدیر ۲۰۴؛ توکن قدیمی EmployeeB
  پس از تغییر دسترسی ۴۰۱ `auth.unauthorized`.
- **پاک‌سازی:** دیتابیس‌های موقت `TaskFlow_Smoke_p11*` پس از اجرا حذف شدند؛ هیچ DB موجودی لمس نشد.
- **تفکیک:** این smoke با transport واقعی HTTPS و ورود واقعی اجرا شد؛ شواهد regression کامل همان اجرای suite نهایی
  (TestServer با JWT/SQL/migration واقعی) است.

## ۱۱. عامل‌ها و نظر بازبینان

- **نویسنده A** (`01a2a8c6-4bad-74b0-bca0-f0d189374c45`، Beauvoir): `SecurityMatrixCases.cs` + `SecurityMatrixTests.cs`.
- **نویسنده B** (`01a2a8c8-046f-7ef3-bb9a-16a01652f0aa`، Goodall): `Phase11Scenario.cs` + سه فایل تست API.
- **بازبین C** (`01a2a918-76ae-7133-a940-1a90d1eac318`، Nietzsche — فقط‌خواندنی): دور اول **CHANGES REQUIRED**
  (نبود کنترل پوشش enum؛ نبود جست‌وجوی مثبت نام پروژه؛ نبود عضو غیرفعال/سرپرست پروژهٔ دیگر در HTTP؛ تست tautological؛
  materialization نام بدون عضویت). پس از اصلاحات: **PASS**.
- **بازبین D** (`01a2a918-b8f0-7622-9b1a-da35a6539fba`، Newton — فقط‌خواندنی): دور اول **CHANGES REQUIRED**
  (نبود تست مثبت جست‌وجوی نام؛ گام ۱۲ فایل `.http` خودبسنده نبود؛ materialization نام بدون عضویت). پس از اصلاحات: **PASS**.
- **اصلاحات پس از بازبینی:** افزودن `Required_lists_cover_every_enum_value`؛ حذف assert tautological؛ افزودن
  جست‌وجوی مثبت نام/توضیح/case-insensitive/صفحه‌بندی؛ افزودن تست عضو غیرفعال و سرپرست/عضو پروژهٔ دیگر؛ افزودن
  فیلتر عضویت فعال به SQL نام؛ افزودن گام ۱۱ب (تغییر نقش EmployeeB) به `.http` تا گام ۱۲ خودبسنده شود.
- **دور دوم (این درخواست) — دو بازبین مستقل تازه (فقط‌خواندنی):**
  - **بازبین C** (`01a2aa66-5a25-7943-8151-b80343a1390d`، Chandrasekhar): **PASS**. کدهای وضعیت/کد خطای دو تست
    جدید را با `ResourceAccessRules` و ترتیب authorize/ETag هندلرها تطبیق داد؛ غیرtautological و بدون masking
    توسط 400/412/428؛ همهٔ نام کلاس‌های شاهد در `tests/` موجود و پوشش شش حوزه واقعی؛ شمارش‌ها (۶۳۹ = ۶۲۴+۱۰+۵،
    API = ۳+۷+۷ = ۱۷، جمع ۱۵۴۳) سازگار. دو نکتهٔ Low مستنداتی (ارجاع Authentication و ثبت حکم دور دوم) که رفع شد.
  - **بازبین D** (`01a2aa66-8512-72c0-869a-3375ded14ba8`، McClintock): **PASS**. HTTP+SQL واقعی، payload/ETag
    تازه/نشست معتبر، ETag غیرعضو (`"AAAA"`) مشروع، ایزولاسیون تست‌ها، پارامتری‌بودن و عضویت‌محوری SQL در
    `ProjectReader`، نبود `HasQueryFilter`، و سازگاری اعداد/وضعیت Git و Docker. دو نکتهٔ Low مستنداتی
    (عدد کهنهٔ «Phase11 API 15» و بند کهنهٔ `develop`) که رفع شد.
  - **جمع‌بندی دور دوم:** هر دو **PASS**؛ هیچ یافتهٔ Blocker/High/Medium نبود و هر چهار یافتهٔ Low مستنداتی
    پیش از commit اصلاح شد.

## ۱۲. شکاف‌های باقی‌مانده

- **بسته‌شده در این دور:** مرز `ProjectManager` سراسری روی پروژهٔ دیگر (عضو محلی Employee → 403، غیرعضو → 404)
  و سقف سخت Viewer محلی در برابر قابلیت‌های مدیریتی سراسری (فهرست اعضا/ویرایش/حذف → 403 + DB بدون تغییر)
  اکنون در `Phase11AccessBoundaryApiTests` پوشش HTTP دارند.
- `Phase11Scenario` کارها را از `DbContext` seed می‌کند (مجوز ساخت کار از طریق تست رد ساخت جداگانه پوشش داده شده).
- CI شاخهٔ جدید اجرا نشد (push ممنوع؛ awaiting owner authorization). Docker build محلی موفق بود.
- شاخهٔ محلی روی `bc28d68` است و `origin/develop` روی `b34ac27` (فقط README)؛ در زمان commit نیاز به
  fast-forward است (عملیات Git این دور ممنوع بود).

## ۱۳. فایل‌های تغییرکرده و Git status

```text
## feature/phase11-automated-security-matrix
 M README.md
 M docs/Architecture.fa.md
 M src/TaskFlow.Infrastructure/Persistence/ProjectReader.cs
?? docs/phase11-deliverables.fa.md
?? docs/requests/phase11-security-matrix.http
?? tests/TaskFlow.API.Tests/Phase11/Phase11AccessBoundaryApiTests.cs
?? tests/TaskFlow.API.Tests/Phase11/Phase11ListLeakApiTests.cs
?? tests/TaskFlow.API.Tests/Phase11/Phase11NoDbChangeOnDenialApiTests.cs
?? tests/TaskFlow.API.Tests/Phase11/Phase11Scenario.cs
?? tests/TaskFlow.Application.Tests/Authorization/SecurityMatrixCases.cs
?? tests/TaskFlow.Application.Tests/Authorization/SecurityMatrixTests.cs
```

همه unstaged هستند؛ هیچ فایل خصوصی/AGENTS در index نیست.

## ۱۴. پیشنهاد گروه‌بندی Conventional Commits (فقط پیشنهاد)

1. `fix(projects): translate project name search in reader`
2. `test(security): add role-operation-relationship authorization matrix`
3. `test(security): add phase11 list-leak, no-db-change and access-boundary api tests`
4. `docs(phase11): add security matrix deliverables and request samples`

## ۱۵. بهینه‌سازی کارایی و مدیریت Context (اندازه‌گیری)

- **هزینه‌برترین مرحله:** suite یکپارچهٔ API — در اجرای نهایی ~۸۴ ثانیه از ۹۲.۳ ثانیهٔ کل suite (و در baseline
  ~۱۴۹ ثانیه از ۱۵۵.۹ ثانیه). علت غالب: ساخت مکرر سناریو/SQL در `TaskFlowApiFactory` و `Phase11Scenario`
  (هر تست ۱۰ کاربر/کلاینت/نشست + ۳ پروژه + ۸ عضویت + ۷ کار می‌سازد).
- **پیشنهاد مبتنی بر اندازه‌گیری:** کاهش بازیگران بلااستفاده در هر سناریو یا اشتراک‌گذاری fixture فقط‌خواندنی برای
  تست‌های فهرست (بدون کاهش ایزولاسیون/پوشش). این کار در این فاز انجام **نشد** تا ایزولاسیون و پوشش دست‌نخورده بماند.
- **انضباط اجرا:** بین baseline و نهایی فقط build/تست هدفمند اجرا شد (SecurityMatrixTests 639، Phase11 API 17،
  ProjectsApi+ReadScope 15)؛ suite کامل فقط دو بار (baseline و نهایی) اجرا شد. تفاوت زمان کل (۱۵۵.۹ → ۹۲.۳ ثانیه)
  ناشی از warm cache/SQL است و به‌عنوان «افزایش سرعت کد» ادعا نمی‌شود.

## ۱۶. روش اجرای سریع

**پیش‌نیاز SQL ایمن (فقط instance/DB موقت همین اجرا):**
- یک instance تازهٔ LocalDB (مثلاً `TaskFlowPhase11`) و DB جدا با نام مشخص (مثلاً `TaskFlow_Tests`) بسازید.
- متغیرهای محیطی (بدون چاپ مقدار/secret):
  `ConnectionStrings__TaskFlowTests` و `ConnectionStrings__TaskFlow` به همان instance/DB ایزوله اشاره کنند.
- هرگز به production یا DB مشترک وصل نشوید و DB موجود را reset نکنید.

**اجرای یک دسته:**
```sh
dotnet test tests/TaskFlow.Application.Tests/TaskFlow.Application.Tests.csproj -c Release --no-build --no-restore --filter "FullyQualifiedName~SecurityMatrixTests"
dotnet test tests/TaskFlow.API.Tests/TaskFlow.API.Tests.csproj -c Release --no-build --no-restore --filter "FullyQualifiedName~Phase11"
```

**اجرای کل suite:**
```sh
dotnet restore TaskFlow.sln --locked-mode
dotnet build TaskFlow.sln -c Release --no-restore
dotnet test TaskFlow.sln -c Release --no-build --no-restore
dotnet format TaskFlow.sln --verify-no-changes --no-restore
```

**نمونهٔ درخواست‌ها:** `docs/requests/phase11-security-matrix.http` (placeholder، انتظار هر گام و روش مشاهدهٔ DB).

## ۱۷. وضعیت نهایی

PHASE 11 — VERIFIED LOCALLY, AWAITING OWNER REVIEW
