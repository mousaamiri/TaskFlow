# فاز ۰۷ — Policy پویا و مجوز مبتنی بر منبع (عضویت پروژه و مالکیت کار)

## ۱. دامنه و وضعیت

### پیاده‌سازی‌شده

- **Policy پویا:** `PermissionPolicyProvider` نام دقیق `Permission:<canonical-code>` را به policy واقعی
  ASP.NET (احراز هویت + `PermissionRequirement`) نگاشت می‌کند؛ نام ناشناخته/خالی/بدشکل/غیرcanonical داخل
  پیشوند fail-closed است؛ سایر نام‌ها و `Default`/`Fallback` به provider استاندارد تفویض می‌شوند.
- **مجوز رکورد:** `ResourceAccessAdapter` (پیاده‌سازی `IResourceAccess` در API) پس از بارگذاری رکورد
  واقعی سمت سرور، با `IAuthorizationService.AuthorizeAsync` و `ResourceAuthorizationResource` تصمیم
  می‌گیرد. `ResourceAuthorizationHandler` به `ResourceAccessRules.Decide` تکیه می‌کند و آداپتور را دوباره
  صدا نمی‌زند. بدون هویت مورد اعتماد، deny.
- **مدل داده:** `ProjectMember` (کلید مرکب `ProjectId, UserId`، مسئولیت محلی، `IsActive`، `JoinedAtUtc`،
  `RowVersion`) و `TaskItem` (وضعیت، `AssigneeId` اختیاری، `CreatedBy` از actor، `DueAtUtc`، دلیل
  بازگشایی، `RowVersion`).
- **API:** `POST/GET/PUT/DELETE /api/projects`، مسیرهای عضو و کار زیر `/api/projects/{projectId}` و
  `GET /api/me/tasks`.
- **هم‌زمانی:** قفل اپلیکیشن `sp_getapplock` در سطح پروژه + `RowVersion` هر aggregate + `If-Match` الزامی
  برای تغییر کار و عضو.
- **Migration:** `20261222110117_AddProjectMembersAndTasks` جدول‌های `ProjectMembers` و `TaskItems` را
  می‌سازد؛ هیچ migration قبلی تغییر نکرده است.
- **مستندات:** همین سند، [تصمیم ۰۰۱۰](adr/0010-resource-authorization-and-dynamic-policies.md)،
  [نمونهٔ درخواست‌ها](requests/phase07-resource-authorization.http)، `README.md` و
  [Architecture.fa.md](Architecture.fa.md).
- **نگاشت اشیاء:** نگاشت‌های دستی تکراری با Mapster جایگزین شدند؛ جزئیات در
  [تصمیم ۰۰۱۱](adr/0011-adopt-mapster-for-explicit-object-mapping.md).

### خارج از دامنهٔ فاز ۰۷

- `access_version`، ابطال فوری خود JWT، refresh/session، TOTP، Step-up واقعی و audit جامع.
- لغو عضویت **دسترسی رکورد** را با همان JWT معتبر از بین می‌برد؛ خود توکن را باطل نمی‌کند.
- فاز ۰۸ (مسیر کامل ورود تا تصمیم رکورد و تست تغییر نقش) آغاز نشده است.
- `Tasks.Delete` یا هر سطح مدیریتی تعریف‌نشده ساخته نشد.

## ۲. تفاوت Permission، Policy و Resource

| مفهوم | پرسش | محل | در فاز ۰۷ |
|---|---|---|---|
| **Permission** | «این کاربر در اصل چه کاری می‌تواند بکند؟» | `RbacCatalog` + `IPermissionService` زندهٔ فاز ۰۶ | قابلیت سراسری؛ شرط لازم، نه کافی |
| **Policy** | «این endpoint چه شرط‌هایی می‌خواهد؟» | `IAuthorizationPolicyProvider` + handlerهای API | `Permission:Tasks.Update` → احراز هویت + `PermissionRequirement` |
| **Resource** | «آیا این کاربر روی *این رکورد مشخص* مجاز است؟» | `ResourceAccessRules` (Application) + `IResourceAccess` (API) | عضویت فعال، مسئولیت محلی، رابطهٔ کاربر با رکورد |

نتیجهٔ ترکیب: **قابلیت سراسری زنده** ∧ **عضویت فعال** ∧ **سقف مسئولیت محلی** ∧ **رابطهٔ کاربر با رکورد**
∧ **گذار/فیلد مجاز**. هر حالت تعریف‌نشده deny است.

## ۳. نقش سراسری در برابر مسئولیت محلی

- **نقش Identity (سراسری):** مجموعهٔ قابلیت‌ها را می‌دهد (`RbacCatalog`). اجتماع نقش‌ها مجوزها را جمع
  می‌زند، اما نقش نامرتبط دامنهٔ یک قابلیت محدود را وسیع نمی‌کند.
- **مسئولیت محلی (`ProjectResponsibility`):** فقط در یک پروژه معنا دارد و **سقف سخت** دسترسی به آن پروژه
  است. نقش محلی، `IdentityRole` جدید نیست.
- **grant مستقیم (`UserPermission`):** فقط قابلیت اضافه می‌کند و محدودیت محلی را برنمی‌دارد.
- **`Viewer` محلی:** حتی با grant نوشتن یا نقش سراسری بالاتر، حق نوشتن ندارد.
- **`Admin`/`SuperAdmin`:** بدون عضویت فعال و قابلیت تجاری هیچ bypass ندارند.

## ۴. ماتریس دسترسی

ماتریس در یک محل قابل آزمون (`ResourceAccessRules.Decide`) نگه داشته می‌شود. ستون «قابلیت سراسری» روی
endpoint با policy اعمال می‌شود؛ ستون «مسئولیت محلی» سقف رکورد است.

### مسئولیت محلی × عملیات

| عملیات (`ResourceOperation`) | ProjectManager | TeamLeader | Employee | Viewer |
|---|---|---|---|---|
| `ProjectRead` | ✅ | ✅ | ✅ | ✅ |
| `ProjectUpdate` / `ProjectDelete` | ✅ | ❌ | ❌ | ❌ |
| `MemberList` / `MemberManage` | ✅ | ❌ | ❌ | ❌ |
| `TaskRead` | ✅ (همهٔ کارها) | ✅ (همهٔ کارها) | فقط `AssigneeId == actor` (وگرنه 404) | ✅ (همهٔ کارها) |
| `TaskCreate` | ✅ | ✅ | ❌ | ❌ |
| `TaskUpdate` (عنوان/توضیح/موعد) | ✅ | ✅ | ❌ | ❌ |
| `TaskStatusChange` | ✅ | ✅ | فقط کار خودش (وگرنه 403) | ❌ |
| `TaskAssign` | ✅ | ✅ | ❌ | ❌ |
| `TaskReopen` (+ دلیل) | ✅ | ✅ | ❌ | ❌ |

### نکات رابطه‌ای

- `Employee` ملاک را **`AssigneeId`** می‌گیرد، نه `CreatedBy`. کارمند سازندهٔ کارِ واگذارنشده یا واگذارشده
  به دیگری، به آن دسترسی ندارد.
- کار بی‌مسئول برای `Employee` در فهرست/جزئیات دیده نمی‌شود (`404`) و نوشتن روی آن `403` است.
- غیرعضو یا عضو غیرفعال برای خواندن و نوشتن یکسان `404` می‌گیرد (`project.not_found` /
  `task.not_found`) تا وجود رکورد افشا نشود.
- تشخیص `403` برای «کار همکار» فقط پس از خواندن حداقل دادهٔ لازم از والد مجاز انجام می‌شود؛ محتوای کار
  افشا نمی‌شود.

## ۵. ERD

```text
AspNetUsers (Identity, فاز ۰۳)
   │ 1
   │
   │ N
ProjectMembers                      TaskItems
┌──────────────────────────┐        ┌──────────────────────────────┐
│ PK (ProjectId, UserId)   │◄───────│ FK (ProjectId, AssigneeId)   │  (MATCH SIMPLE؛ AssigneeId NULL مجاز)
│ Responsibility (nvarchar)│        │ Id (PK)                      │
│ IsActive (bit)           │        │ ProjectId (FK → Projects)    │
│ JoinedAtUtc              │        │ Title / Description          │
│ RowVersion (rowversion)  │        │ Status (Todo/InProgress/Done)│
└──────────┬───────────────┘        │ AssigneeId (nullable)        │
           │ FK ProjectId (Cascade) │ CreatedBy (FK → AspNetUsers) │
           ▼                        │ DueAtUtc / CreatedAtUtc      │
        Projects                    │ UpdatedAtUtc / ReopenedAtUtc │
        (فاز ۰۱)                    │ LastReopenReason             │
                                    │ RowVersion (rowversion)      │
                                    └──────────┬───────────────────┘
                                               │ FK ProjectId (Restrict)
                                               ▼
                                            Projects
```

ایندکس‌ها: `IX_ProjectMembers_UserId_IsActive_ProjectId`،
`IX_TaskItems_ProjectId_AssigneeId_Status`، `IX_TaskItems_ProjectId_CreatedAtUtc_Id`،
`IX_TaskItems_CreatedBy`.

## ۶. مسیر تصمیم و ترتیب درخواست

```text
HTTP Request
  1. Authentication (JWT امضاشده، validation واقعی) → ClaimsPrincipal
  2. Validation ورودی (FluentValidation + If-Match در API)
  3. Policy سراسری زنده: Permission:<code> → PermissionRequirement → IPermissionService (فاز ۰۶)
  4. Application Handler:
       - بارگذاری والد واقعی (Project) و عضویت فعال actor
       - بارگذاری رکورد با شرط هم‌زمان (ProjectId, TaskId) → کار پروژهٔ دیگر 404
       - IResourceAccess.AuthorizeAsync (adapter → IAuthorizationService → ResourceAccessRules)
       - بررسی فیلد/گذار مجاز (وضعیت، تخصیص، بازگشایی، آخرین مدیر، کار باز)
       - (برای نوشتن) BeginTransaction + sp_getapplock(Project:{id}) + تغییر + SaveChanges (UnitOfWorkBehavior) + Commit
  5. نگاشت Result به HTTP (ProblemDetails با code و traceId)
```

ترتیب قفل: **قفل پروژه ← نوشتن ردیف**. هیچ use case دو قفل پروژه نمی‌گیرد. `UnitOfWorkBehavior` تنها مالک
`SaveChangesAsync` و commit/rollback است؛ شکست هیچ تغییر جزئی باقی نمی‌گذارد.

## ۷. Endpointها و قرارداد پاسخ

| متد و مسیر | قابلیت سراسری (Policy) | موفق | نکته |
|---|---|---|---|
| `POST /api/projects` | `Projects.Create` | `201` + `Location` | سازنده در همان واحد کار `ProjectManager` فعال محلی می‌شود |
| `GET /api/projects` | `Projects.Read` | `200` (`items, offset, pageSize, totalCount`) | فقط پروژه‌های عضویت فعال؛ `search` |
| `GET /api/projects/{projectId}` | `Projects.Read` | `200` + هدر `ETag` | غیرعضو 404 |
| `PUT /api/projects/{projectId}` | `Projects.Update` | `204` | `If-Match` الزامی؛ `428`/`412` |
| `DELETE /api/projects/{projectId}` | `Projects.Delete` | `204` | وجود کار → `409 project.has_tasks`؛ عضویت‌ها cascade |
| `GET /api/projects/{projectId}/members` | `Members.Manage` | `200` | هر عضو `etag` مبهم؛ `isActive` فیلتر |
| `POST /api/projects/{projectId}/members` | `Members.Manage` | `201` + `Location` | فعال‌سازی مجدد عضو غیرفعال به `If-Match` نیاز دارد؛ کاربر باید فعال و تأییدشده باشد |
| `PUT /api/projects/{projectId}/members/{userId}/role` | `Members.Manage` | `204` | `If-Match`؛ تغییر نقش خود `403 member.self_change`؛ آخرین مدیر `409` |
| `DELETE /api/projects/{projectId}/members/{userId}` | `Members.Manage` | `204` | غیرفعال‌سازی؛ کار باز → `409 member.has_open_tasks`؛ خود `403` |
| `GET /api/projects/{projectId}/tasks` | `Tasks.Read` | `200` | دامنهٔ فهرست = دامنهٔ جزئیات؛ `search`/`status` |
| `POST /api/projects/{projectId}/tasks` | `Tasks.Create` | `201` + `Location` | `CreatedBy` از actor؛ `assigneeId` باید عضو فعال باشد |
| `GET /api/projects/{projectId}/tasks/{taskId}` | `Tasks.Read` | `200` + هدر `ETag` | بارگذاری با `(ProjectId, TaskId)` |
| `PUT /api/projects/{projectId}/tasks/{taskId}` | `Tasks.Update` | `204` | `If-Match`؛ فقط مدیر/سرپرست محلی |
| `PUT /api/projects/{projectId}/tasks/{taskId}/status` | `Tasks.Update` | `204` | `If-Match`؛ `Todo→InProgress→Done`؛ کارمند فقط کار خودش |
| `PUT /api/projects/{projectId}/tasks/{taskId}/assignee` | `Tasks.Assign` | `204` | `If-Match`؛ فقط عضو فعال؛ کار Done قابل تخصیص نیست |
| `POST /api/projects/{projectId}/tasks/{taskId}/reopen` | `Tasks.Update` | `204` | `If-Match`؛ فقط مدیر/سرپرست + دلیل معتبر؛ مسئول غیرفعال پاک می‌شود |
| `GET /api/me/tasks` | `Tasks.Read` | `200` | فقط کارهای واگذارشده به actor در پروژه‌های عضویت فعال |

پاسخ‌ها: `201` + `Location` برای ساخت، `200` خواندن، `204` تغییر موفق، `400` ورودی نامعتبر، `401` هویت
مفقود/نامعتبر، `403` فقدان مجوز یا تغییر کار همکار، `404` رکورد ناموجود یا والد اشتباه، `409` تعارض
تجاری، `412` نسخهٔ کهنه، `428` نبود `If-Match`. `rowVersion` خام در DTO عمومی نیست؛ `etag` مبهم در
پاسخ‌های عضو/کار و هدر `ETag` در GET جزئیات برگردانده می‌شود.

برای عضو جدید `If-Match` لازم نیست؛ فعال‌سازی مجدد عضو غیرفعال به ETag فعلی همان ردیف نیاز دارد
(`428` در نبود و `412` برای نسخهٔ کهنه). `ETag` همان Base64 مربوط به `rowversion` است و `If-Match`
فقط یک مقدار Base64 با یا بدون کوتیشن را می‌پذیرد؛ wildcard و فهرست پشتیبانی نمی‌شوند. `Location` پاسخ
`201` عضو به مجموعهٔ اعضا اشاره می‌کند، زیرا GET تک‌عضو در این فاز وجود ندارد. خواندن‌ها عضویت فعال و
فیلتر مسئول کار برای `Employee` را داخل خود پرس‌وجوی SQL اعمال می‌کنند تا تغییر هم‌زمان عضویت باعث نشت
کارها، اعضا یا شمارش نشود.

## ۸. رفتار خطاها

همهٔ خطاها `application/problem+json` با `code` پایدار و `traceId` هستند؛ بدون SQL، stack trace یا دادهٔ
حساس.

| وضعیت | نمونه کدها |
|---|---|
| `400` | `paging.offset.invalid`، `paging.page_size.invalid`، `task.status.invalid`، `member.responsibility.invalid`، `request.if_match.invalid` |
| `401` | `auth.unauthorized` |
| `403` | `resource.forbidden`، `member.self_change` |
| `404` | `project.not_found`، `task.not_found`، `member.not_found`، `user.not_found` |
| `409` | `project.has_tasks`، `project.last_manager`، `member.has_open_tasks`، `member.already_active`، `member.already_inactive`، `member.role_unchanged`، `user.ineligible`، `task.status.transition_invalid`، `task.status.reopen_required`، `task.update.done`، `task.assign.done`، `task.reopen.not_done` |
| `412` | `project.version_mismatch`، `task.version_mismatch`، `member.version_mismatch` |
| `428` | `project.if_match.required`، `task.if_match.required`، `member.if_match.required` |

## ۹. هم‌زمانی و قفل‌ها

- **قفل پروژه:** هر نوشتن پروژه‌محور در تراکنش، `sp_getapplock` با منبع `TaskFlow:Project:{projectId:N}` و
  حالت `Exclusive` (مالکیت Transaction، timeout ۱۰ ثانیه) می‌گیرد. قفل در commit/rollback آزاد می‌شود.
- **RowVersion:** هر aggregate (`Project`، `TaskItem`، `ProjectMember`) `rowversion` دارد؛ تغییر هم‌زمان
  ردیف به `412` با کد اختصاصی همان aggregate نگاشت می‌شود.
- **قاعدهٔ آخرین مدیر:** تنزل/غیرفعال‌سازی آخرین `ProjectManager` فعال حتی با دو عملیات هم‌زمان ممکن نیست
  (`409 project.last_manager`)؛ تغییر نقش/غیرفعال‌سازی خود `403 member.self_change`.
- **خروج عضو با کار باز:** ابتدا باید کار باز منتقل یا بی‌مسئول شود، وگرنه `409 member.has_open_tasks`.
- **بازگشایی:** فقط مدیر/سرپرست محلی با دلیل معتبر؛ اگر مسئول فعلی غیرفعال باشد پاک می‌شود تا کار باز به
  عضو غیرفعال تعلق نگیرد.
- **آزمون رقابت واقعی:** با context و connection مستقل و هماهنگی قطعی (بدون sleep) —
  `ResourceConcurrencyApiTests` و `ProjectLockCoordinator`.

## ۱۰. Migration، انتقال پروژه‌های قبلی و rollback

### Migration

```powershell
dotnet ef database update --project src/TaskFlow.Infrastructure --startup-project src/TaskFlow.API --configuration Release --no-build
dotnet ef migrations has-pending-model-changes --project src/TaskFlow.Infrastructure --startup-project src/TaskFlow.API --configuration Release --no-build
```

`Up` جدول‌های `ProjectMembers` و `TaskItems`، FKها و ایندکس‌ها را می‌سازد. `Down` هر دو جدول را حذف
می‌کند. نصب پاک و ارتقا از فاز ۰۶ روی دو دیتابیس ایزوله تمرین شد:

- **نصب پاک:** `database update` از صفر هر چهار migration را اعمال کرد (شامل `AddProjectMembersAndTasks`).
- **ارتقا از ۰۶:** ابتدا تا `AddRbac` اعمال شد (۳ migration)، یک ردیف پروژهٔ قدیمی درج شد، سپس
  `database update` اجرا شد → ۴ migration، ردیف قدیمی حفظ شد، `ProjectMembers` صفر ردیف (هیچ عضویت جعلی
  ساخته نشد) و هر دو جدول تازه موجود بودند. هر دو دیتابیس موقت پس از تمرین حذف شدند.

### انتقال پروژه‌های قدیمی (فاز ۰۶)

پروژه‌های فاز ۰۶ عضویت ندارند و برای همه، حتی `SuperAdmin`، عمداً پنهان‌اند. Migration هیچ عضویت جعلی
نمی‌سازد و bypass مدیریتی وجود ندارد. برای ایجاد نخستین عضویت، API در این فاز راهی ندارد: حتی
`POST /api/projects/{projectId}/members` به یک `ProjectManager` محلی فعال موجود نیاز دارد. این یک
محدودیت شناخته‌شده است.

بازیابی تنها با تأیید مالک محصول و خارج از دامنهٔ فاز، به‌صورت عملیات کنترل‌شدهٔ مستقیم روی پایگاه داده
توسط مسئول عملیات و پس از backup و تأیید انجام می‌شود. برای نمونه، پس از احراز مالک واقعی و با پارامترهای
`uniqueidentifier` جایگزین‌شده توسط ابزار اجرا:

```sql
INSERT INTO ProjectMembers (ProjectId, UserId, Responsibility, IsActive, JoinedAtUtc)
VALUES (@ProjectId, @UserId, N'ProjectManager', 1, SYSUTCDATETIME());
```

ستون `RowVersion` را SQL Server تولید می‌کند. عضویت جعلی یا bypass برای Admin نسازید و endpoint خارج از
دامنه ارائه نکنید.

### Rollback

- **برنامه:** بازگشت به نسخهٔ سازگار با schema؛ `Down` migration فقط در محیط ایزوله و پس از backup.
- **داده:** حذف `TaskItems`/`ProjectMembers` برگشت‌ناپذیر است؛ پیش از rollback نسخهٔ پشتیبان بگیرید.

## ۱۱. دموی مربی (دو کاربر و دو پروژه)

پیش‌نیاز: API در Development، دیتابیس migrated، دو حساب تأییدشده (`manager@example.com`،
`employee@example.com`) و یک حساب سوم (`outsider@example.com`) که عضو هیچ پروژه‌ای نیست. `SuperAdmin` را
یک‌بار bootstrap کنید و نقش‌های سراسری لازم را بدهید (مثلاً `ProjectManager` به مدیر و `Employee` به
کارمند). نمونهٔ کامل در [phase07-resource-authorization.http](requests/phase07-resource-authorization.http).

1. **ساخت دو پروژه:** مدیر با `POST /api/projects` پروژه‌های `P` و `Q` را می‌سازد. سازنده در هر دو
   `ProjectManager` فعال محلی می‌شود.
2. **عضویت:** مدیر کارمند را با `POST /api/projects/{P}/members` و `responsibility=Employee` به `P` اضافه
   می‌کند (و عمداً به `Q` اضافه نمی‌کند).
3. **ساخت کار:** مدیر در `P` کارهای `TaskA` (واگذار به کارمند) و `TaskB` (واگذارنشده) و در `Q` کار `TaskQ` را می‌سازد.
4. **شاهد مثبت:** کارمند با `GET /api/projects/{P}/tasks/{TaskA}` و `ETag` را می‌گیرد و با
   `PUT .../tasks/{TaskA}/status` (`{"status":"InProgress"}`) وضعیت را عوض می‌کند → `204`.
5. **شاهد منفی ۱ (کار همکار):** کارمند `TaskB` را با `ETag` معتبر تغییر می‌دهد → `403` و داده/نسخه ثابت.
6. **شاهد منفی ۲ (پروژهٔ دیگر):** کارمند `GET /api/projects/{P}/tasks/{TaskQ}` (کار متعلق به `Q` زیر والد
   `P`) → `404`.
7. **شاهد منفی ۳ (نشت فهرست):** `GET /api/projects/{P}/tasks` فقط `TaskA` را برمی‌گرداند و `totalCount`
   کارهای دیگر را نمی‌شمارد؛ `GET /api/projects` فقط `P` را نشان می‌دهد.
8. **شاهد منفی ۴ (غیرعضو):** `outsider` با `GET /api/projects/{P}` → `404`.
9. **پیش‌شرط هم‌زمانی:** مدیر تغییر `TaskA` به `Done` را بدون `If-Match` → `428` و با ETag کهنه → `412` درخواست می‌کند.
10. **تکمیل و لغو عضویت:** مدیر `TaskA` را با ETag تازه به `Done` می‌برد → `204` و سپس کارمند را غیرفعال می‌کند → `204`؛ غیرفعال‌سازی مستلزم نبود کار باز است، پس ابتدا کار را تکمیل یا واگذار کنید. با همان JWT، `GET /api/me` → `200` و دسترسی به `P` → `404`.
11. **حذف پروژهٔ دارای کار:** مدیر برای حذف `P` پاسخ `409 project.has_tasks` می‌گیرد.

## ۱۲. شواهد آزمون

پس از اجرای واقعی روی SQL Server با migration واقعی (Release):

| پروژه | Passed | Failed | Skipped |
|---|---|---|---|
| `TaskFlow.Domain.Tests` | ۹۶ | ۰ | ۰ |
| `TaskFlow.Application.Tests` | ۲۹۲ | ۰ | ۰ |
| `TaskFlow.API.Tests` | ۱۹۱ | ۰ | ۰ |

جمع: ۵۷۹ آزمون موفق، ۰ ناموفق، ۰ ردشده.

پوشش فاز ۰۷:

- **Domain:** invariantهای `ProjectMember`/`TaskItem`، گذارهای وضعیت، بازگشایی و دلیل، UTC، مسئولیت
  نامعتبر.
- **Application:** ماتریس `ResourceAccessRules` با Theory، چندنقشی، grant، رابطه، actor غایب/متناقض،
  لغو عملیات، عدم ذخیره در شکست، `PermissionPolicyNames`.
- **API:** policy صحیح/خراب/ناشناخته و provider استاندارد، مسیرهای عمومی و محافظت‌شده، سناریوی دو پروژه
  `P/Q` با مدیر/سرپرست/دو کارمند/Viewer/عضو غیرفعال/غیرعضو/Admin، تغییر کار خود و رد کار همکار با
  `403` و DB ثابت، `404` والد اشتباه، عدم نشت فهرست/جست‌وجو/`totalCount`/صفحهٔ بعد، Viewer محلی با
  grant، Admin بدون عضویت، جعل actor، ویرایش عنوان توسط کارمند، تخصیص ضمنی، تخصیص به غیرفعال، تغییر نقش
  خود، بازگشایی بدون دلیل، لغو عضویت با همان JWT، ساخت اتمیک پروژه+عضویت، `Location`/`ETag`، `428`/`412`،
  `DELETE` پروژه و `409` وابستگی، و رقابت واقعی با context/connection مستقل. پوشش تکمیلی: فیلتر
  عضویت/مسئولیت در سطح SQL (`ReadScopeApiTests`)، فعال‌سازی مجدد عضو با `If-Match` (`428`/`412`/`201`)،
  رد `PUT` بدون تغییر با ETag کهنه (`412`)، پارس سخت‌گیرانهٔ enum، و محافظت over-posting در Mapster.

### موارد اجرانشده/محدودیت‌ها

- `access_version`، ابطال فوری JWT، refresh/session/TOTP و audit جامع خارج از دامنه‌اند.
- آزمون رقابت از DMV (`sys.dm_exec_requests`/`sys.dm_tran_locks`) برای هماهنگی استفاده می‌کند و به
  دسترسی `VIEW SERVER STATE` (یا `VIEW SERVER PERFORMANCE STATE` در SQL Server 2022+) نیاز دارد؛ در
  نبود این دسترسی آزمون صریحاً شکست می‌خورد و fallback وجود ندارد.
- `TaskFlow.API.csproj` برای تست نوع `PermissionPolicyProvider` دارای
  `InternalsVisibleTo TaskFlow.API.Tests` است.

## ۱۳. نگاشت اشیاء با Mapster (فاز ۰۷)

نگاشت‌های دستی تکراری (`From` روی Responseها، ساخت دستی `PagedResult<...>` و Commandها) با Mapster
جایگزین شدند. پیکربندی‌های صریح در `src/TaskFlow.Application/Common/Mapping/ApplicationMappingConfig.cs`
(Domain→DTO و `PagedResult`) و `src/TaskFlow.API/Mapping/ApiMappingConfig.cs` (DTO→Response و
Request→Command) قرار دارند. `TypeAdapterConfig` به‌صورت singleton از اسکن `IRegister`ها ساخته می‌شود و
`GlobalSettings` استفاده نمی‌شود. `RowVersion` هرگز در Response ظاهر نمی‌شود (`ETag` فقط با
`ETagHelper.Format` ساخته می‌شود) و شناسه‌های مسیر/`ExpectedRowVersion` با `Ignore` از body جدا و صریحاً با
`with` روی Command گذاشته می‌شوند. projectionهای EF Core در Infrastructure عمداً دستی ماندند و Mapster
وارد Domain/Infrastructure نشد. تست‌های نگاشت در `TaskFlow.Application.Tests` (۹ تست) و
`TaskFlow.API.Tests` (۲۴ تست، شامل over-posting HTTP) اضافه شدند. جزئیات در
[تصمیم ۰۰۱۱](adr/0011-adopt-mapster-for-explicit-object-mapping.md).
