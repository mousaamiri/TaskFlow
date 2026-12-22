# ۰۰۱۰ — Policy پویا و مجوز مبتنی بر منبع (عضویت پروژه و مالکیت کار)

- **وضعیت:** پذیرفته‌شده
- **تاریخ:** ۲۰۲۶-۱۲-۲۲
- **دامنه:** فاز ۰۷ (Policy پویا، عضویت پروژه، مسئولیت محلی، مجوز رکورد، API عضو و کار، هم‌زمانی)

## مسئله

فاز ۰۶ فقط «قابلیت سراسری» را کنترل می‌کرد: `[RequiresPermission]` و `AuthorizationBehavior` تصمیم
می‌گرفتند که کاربر اصلاً اجازهٔ انجام یک نوع عملیات را دارد یا نه. اما داشتن `Tasks.Update` نباید مجوز
تغییر همهٔ کارها باشد. فاز ۰۷ باید:

- عضویت کاربر در پروژه و «مسئولیت محلی» او (`ProjectManager`، `TeamLeader`، `Employee`، `Viewer`) را
  مدل کند و آن را سقف دسترسی به همان پروژه قرار دهد؛
- `IAuthorizationPolicyProvider` بسازد که نام دقیق `Permission:<canonical-code>` را به یک policy واقعی
  ASP.NET (احراز هویت + requirement مجوز) تبدیل کند و نام‌های ناشناخته/بدشکل را fail-closed رد کند؛
- پس از بارگذاری رکورد واقعی سمت سرور، با `IAuthorizationService.AuthorizeAsync` و resource واقعی تصمیم
  بگیرد و همان قواعد را برای فراخوان غیر HTTP (MediatR مستقیم) هم الزامی کند؛
- کارها (`TaskItem`) و اعضا را با API، migration، هم‌زمانی و تست واقعی اضافه کند؛
- بدون شکستن فازهای ۰۱ تا ۰۶؛ بسته‌های نگاشت اشیاء در [تصمیم ۰۰۱۱](0011-adopt-mapster-for-explicit-object-mapping.md) ثبت شده‌اند.

## گزینه‌ها

1. **بررسی مجوز رکورد فقط در Controller/فیلتر HTTP:** ساده، ولی فراخوان مستقیم MediatR کنترل رکورد را
   دور می‌زند و دو مسیر تصمیم موازی ایجاد می‌شود.
2. **دو منطق جدا برای HTTP و Application:** احتمال واگرایی قواعد بالا است و تست ماتریس را تکه‌تکه می‌کند.
3. **یک ماتریس مشترک در Application + Policy پویا و آداپتور `IResourceAccess` در API:** تصمیم رکورد در
   یک محل قابل آزمون (`ResourceAccessRules`) است؛ API آن را از طریق `IAuthorizationService` و resource
   واقعی به کار می‌گیرد و فراخوان غیر HTTP هم بدون هویت مورد اعتماد رد می‌شود.

## تصمیم

- **گزینهٔ ۳ انتخاب شد.**
- **Policy پویا:** `PermissionPolicyProvider` (singleton) فقط برای پیشوند رزروشدهٔ `Permission:` policy
  می‌سازد. نام دقیق و canonical (`Permission:Tasks.Update`) به policy دارای
  `RequireAuthenticatedUser()` و `PermissionRequirement(code)` نگاشت می‌شود. کد ناشناخته، خالی، بدشکل یا
  غیرcanonical داخل پیشوند به `DenyPolicy` (assertion همیشه false، بدون ۵۰۰ و بدون fallback مجاز) نگاشت
  می‌شود. سایر نام‌ها و `Default`/`Fallback` به `DefaultAuthorizationPolicyProvider` تفویض می‌شوند. فقط
  «تعریف ثابت policy» کش می‌شود، نه تصمیم کاربر؛ handlerها scoped و از `IPermissionService` زندهٔ فاز ۰۶
  استفاده می‌کنند.
- **آداپتور منبع:** `ResourceAccessAdapter` پیاده‌سازی `IResourceAccess` در API است. پس از بارگذاری
  رکورد سمت سرور، `IAuthorizationService.AuthorizeAsync(principal, resource, requirement)` را صدا می‌زند؛
  `ResourceAuthorizationHandler` به `ResourceAccessRules.Decide` تکیه می‌کند و هرگز آداپتور را دوباره صدا
  نمی‌زند (بدون مسیر دوری). بدون principal معتبر، تصمیم deny است.
- **ماتریس واحد:** `ResourceAccessRules.Decide` در Application تنها محل قواعد
  «مسئولیت محلی × عملیات × رابطهٔ کاربر با رکورد» است. مسئولیت محلی سقف سخت است: `Viewer` محلی حتی با
  grant یا نقش سراسری بالاتر نمی‌نویسد؛ `Admin`/`SuperAdmin` بدون عضویت و قابلیت تجاری هیچ bypass ندارند.
  `Employee` فقط کارهای `AssigneeId == actor` را می‌بیند/وضعیت‌شان را عوض می‌کند (هرگز بر پایهٔ
  `CreatedBy`). غیرعضو یا عضو غیرفعال برای خواندن/نوشتن یکسان `404` می‌گیرد تا وجود رکورد افشا نشود.
- **مدل داده:** `ProjectMember` با کلید مرکب `(ProjectId, UserId)`، `Responsibility`، `IsActive`،
  `JoinedAtUtc` و `RowVersion`؛ غیرفعال‌سازی/فعال‌سازی مجدد همان ردیف را حفظ می‌کند. `TaskItem` با
  `ProjectId`، `Title`، `Description`، `Status`، `AssigneeId` اختیاری، `CreatedBy` (از actor)، `DueAtUtc`،
  زمان‌ها، دلیل بازگشایی و `RowVersion`؛ FK مرکب `(ProjectId, AssigneeId)` به `ProjectMembers` همان پروژه.
- **ساخت پروژه:** سازنده در همان واحد کار به‌صورت `ProjectManager` فعال محلی می‌شود؛ شکست ثبت عضو کل ساخت
  را rollback می‌کند. این عضویت هیچ مجوز سراسری جدیدی نمی‌دهد.
- **حذف پروژه:** عضویت‌ها همراه پروژه cascade می‌شوند؛ وجود هر کار `409 project.has_tasks`. عضویت خودکار
  سازنده مانع حذف پروژهٔ بدون کار نیست.
- **هم‌زمانی:** هر نوشتن پروژه‌محور ابتدا تراکنش را آغاز و قفل اپلیکیشن `sp_getapplock` با منبع
  `TaskFlow:Project:{projectId:N}` را می‌گیرد (`IDatabaseLock`). `UnitOfWorkBehavior` تنها مالک
  `SaveChangesAsync` و commit/rollback است. تعارض نسخهٔ ردیف با کد اختصاصی هر aggregate
  (`project.version_mismatch`، `task.version_mismatch`، `member.version_mismatch`) به `412` نگاشت می‌شود.
  ترتیب قفل همیشه «قفل پروژه ← نوشتن ردیف» است و هیچ use case دو قفل پروژه نمی‌گیرد.
- **If-Match:** همهٔ تغییرهای کار و عضو، از جمله فعال‌سازی مجدد عضو غیرفعال با POST، به ETag فعلی در
  `If-Match` نیاز دارند (نبود `428`، نسخهٔ کهنه `412`)؛ ایجاد عضو جدید به آن نیاز ندارد. `ETag` از فاز ۰۲
  Base64 مقدار `rowversion` است؛ فقط یک مقدار Base64 با یا بدون کوتیشن پذیرفته می‌شود، نه wildcard یا
  فهرست. `rowVersion` خام در DTO عمومی نیست.
- **خواندن و Location:** عضویت فعال و فیلتر مسئول کار برای `Employee` داخل SQL خواندن اعمال می‌شوند تا
  تغییر هم‌زمان عضویت به افشای کارها، اعضا یا شمارش نینجامد. `Location` پاسخ `201` افزودن عضو به مجموعهٔ
  اعضا اشاره دارد؛ GET تک‌عضو در فاز ۰۷ وجود ندارد.
- **Migration:** `AddProjectMembersAndTasks` جدول‌های `ProjectMembers` و `TaskItems`، FKها و ایندکس‌های
  `(UserId, IsActive, ProjectId)`، `(ProjectId, AssigneeId, Status)` و `(ProjectId, CreatedAtUtc, Id)` را
  می‌سازد. هیچ migration قبلی تغییر نکرده و `Down` هر دو جدول را حذف می‌کند.
- **دادهٔ قدیمی:** پروژه‌های فاز ۰۶ عضویت ندارند و حتی برای `SuperAdmin` پنهان‌اند؛ migration عضویت جعلی
  نمی‌سازد. API راه ایجاد نخستین عضویت را ندارد؛ بازیابی مستقیم پایگاه داده با تأیید مالک محصول و backup
  خارج از دامنه است (بخش انتقال در تحویلی‌های فاز ۰۷)، بدون bypass یا endpoint تازه.

## پیامدها

- **مثبت:** یک ماتریس برای HTTP و غیر HTTP؛ policy پویا بدون ثبت دستی هر Permission؛ fail-closed برای
  نام‌های نامعتبر؛ محافظت از آخرین مدیر فعال و از تغییر نقش خود؛ عدم نشت فهرست/شمارش؛ هم‌زمانی واقعی با
  قفل پروژه و RowVersion.
- **منفی/ریسک:** هر نوشتن پروژه‌محور یک تراکنش و قفل اپلیکیشن دارد که در بار بالا می‌تواند صف ایجاد کند
  (قفل در سطح پروژه است، نه سراسری). `TaskFlow.API.csproj` برای تست نوع provider،
  `InternalsVisibleTo TaskFlow.API.Tests` دارد. `access_version`، ابطال فوری JWT، refresh/session/TOTP و
  audit جامع همچنان خارج از دامنه‌اند؛ لغو عضویت دسترسی رکورد را با همان JWT از بین می‌برد، نه خود توکن.
- **خارج از دامنه:** فاز ۰۸ (مسیر کامل ورود تا تصمیم رکورد و تست تغییر نقش) و فازهای بعد آغاز نشده‌اند.
