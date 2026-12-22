# ۰۰۱۱ — پذیرش Mapster برای نگاشت صریح اشیاء

- **وضعیت:** پذیرفته‌شده
- **تاریخ:** ۲۰۲۶-۱۲-۲۲
- **دامنه:** فاز ۰۷ (نگاشت DTO↔Response، Request→Command، Domain→DTO و `PagedResult` در Application/API)

## مسئله

پس از افزوده‌شدن عضویت پروژه، کارها و RBAC، لایهٔ API پر از نگاشت‌های دستی تکراری شد: متدهای ایستای
`From` روی `ProjectResponse`، `TaskResponse`، `ProjectMemberResponse`، `MeResponse`، `LoginResponse` و
همهٔ قراردادهای `AdminContracts`؛ ساخت دستی `PagedResult<...>` در Controllerها؛ و ساخت دستی Commandها
از Requestها. این تکرار هم پرحجم است و هم هنگام افزودن یک فیلد به‌راحتی از قلم می‌افتد. هدف، جایگزینی
نگاشت‌های تکراری با یک کتابخانهٔ نگاشت صریح و قابل‌آزمون است، بدون آن‌که:

- قواعد امنیتی (عدم expose کردن `RowVersion`، عدم پذیرش فیلدهای سرورمحور از body) تضعیف شود؛
- invariantهای دامنه یا کارخانه‌های `Project.Create`/`TaskItem.Create` دور زده شوند؛
- ترجمهٔ SQL در EF Core یا فیلتر دسترسی سمت SQL تغییر کند؛
- قرارداد HTTP/JSON موجود بشکند.

## گزینه‌ها

1. **ادامهٔ نگاشت دستی:** بدون وابستگی تازه، ولی تکرار و ریسک جاافتادن فیلد باقی می‌ماند.
2. **AutoMapper:** بالغ، ولی پیکربندی سنگین‌تر، بازتاب گسترده‌تر و ریسک نگاشت ضمنی ناخواسته دارد.
3. **Mapster (صریح):** سبک، بدون `GlobalSettings` قابل‌تغییر، مبتنی بر `IRegister` و `TypeAdapterConfig`
   صریح؛ امکان `Compile()` برای اعتبارسنجی پیکربندی در تست؛ نگاشت به رکوردها و `with` برای فیلدهای
   سرورمحور؛ بدون وابستگی به Infrastructure.

## تصمیم

- **گزینهٔ ۳ انتخاب شد:** `Mapster 10.0.16` و `Mapster.DependencyInjection 10.0.16` (مجوز MIT، `net10.0`).
  نسخه‌ها فقط در `Directory.Packages.props` (Central Package Management) ثبت شدند و `PackageReference`
  تنها به `TaskFlow.Application.csproj` و `TaskFlow.API.csproj` اضافه شد. Domain و Infrastructure هیچ
  ارجاعی به Mapster ندارند.

### محل پیکربندی‌ها

- **Application:** `src/TaskFlow.Application/Common/Mapping/ApplicationMappingConfig.cs` (`IRegister`):
  - `Project -> ProjectDto` (نام از `ProjectName.Value`)
  - `ProjectMember -> ProjectMemberDto`
  - `TaskItem -> TaskDto`
  - نگاشت بازِ `PagedResult<TSource> -> PagedResult<TDestination>`
- **API:** `src/TaskFlow.API/Mapping/ApiMappingConfig.cs` (`IRegister`):
  - همهٔ DTOهای Application به Responseهای HTTP (شامل مجموعه‌های تودرتو)
  - نگاشت Request به Command با `Ignore` صریح برای فیلدهای سرورمحور

### ثبت در DI

- `TypeAdapterConfig` به‌صورت singleton ساخته می‌شود و `IRegister`های همان assembly را با `Scan` بارگذاری
  می‌کند؛ `GlobalSettings` سراسری و قابل‌تغییر استفاده نمی‌شود.
- `AddMapster()` از `Mapster.DependencyInjection` ثبت `IMapper` را انجام می‌دهد (در نسخهٔ 10.0.16 این
  `IMapper` transient و بی‌حالت است و روی همان `TypeAdapterConfig` singleton کار می‌کند).
- `AddApplication` یک `TryAddSingleton` برای پیکربندی Application دارد؛ `AddApi` یک `AddSingleton`
  بدون‌قید که هر دو assembly (API و Application) را اسکن می‌کند. چون `AddApi` در composition root
  پیکربندی کامل را ثبت می‌کند، نتیجه به ترتیب فراخوانی وابسته نیست.

### قواعد هر لایه

- **Domain:** هیچ Mapster. کارخانه‌ها و رفتارهای دامنه تنها راه ساخت/تغییر موجودیت‌اند.
- **Infrastructure:** هیچ Mapster. خواننده‌های EF (`ProjectReader`، `TaskReader`، `ProjectMemberReader`)
  projection دستی LINQ را نگه می‌دارند (بخش «راهبرد projection»).
- **Application:** فقط نگاشت Domain→DTO در حافظه و `PagedResult`.
- **API:** فقط DTO→Response و Request→Command.

### افزودن یک نگاشت تازه

1. اگر مبدأ/مقصد در Application است، در `ApplicationMappingConfig`؛ اگر در API است، در `ApiMappingConfig`.
2. از `config.NewConfig<TSource, TDestination>()` استفاده کنید و هر عضو محاسبه‌شده/حساس را صریح `Map` یا
   `Ignore` کنید.
3. یک تست نگاشت به مجموعهٔ تست‌های همان لایه اضافه کنید؛ `Compile()` باید سبز بماند.

### نگاشت‌های خودکار ممنوع

- **Request → Domain entity:** هرگز. ساخت/تغییر موجودیت فقط با کارخانه‌ها و متدهای دامنه.
- **RowVersion → Response:** هرگز به‌صورت مستقیم. `ETag` فقط با `ETagHelper.Format(RowVersion)` در
  `ApiMappingConfig` ساخته می‌شود؛ هیچ Response فیلد `RowVersion` ندارد.
- **فیلدهای سرورمحور از body:** `Id`/`ProjectId`/`TaskId`/`UserId` مسیر و `ExpectedRowVersion` از
  هدر `If-Match` هرگز از body نگاشت نمی‌شوند. در `ApiMappingConfig` این اعضا `Ignore` شده‌اند و Controller
  آن‌ها را صریحاً با `with { ... }` روی رکورد Command قرار می‌دهد.
- **ActorId/CreatedBy/UpdatedBy/RowVersion از ورودی:** هرگز.
- **منطق مجوز/تجاری در پیکربندی نگاشت:** ممنوع.

### نگاشت‌های دستی حفظ‌شده و دلیل

- **projectionهای EF Core در Infrastructure:** عمداً دستی ماندند (بخش بعدی).
- **ساخت `CurrentUserDto` در `GetCurrentUserQueryHandler`:** از principal زنده ساخته می‌شود، نه نگاشت
  موجودیت؛ دستی ماند.
- **نگاشت موجودیت‌های RBAC به DTO در `RbacStore` (Infrastructure):** چون Mapster وارد Infrastructure
  نمی‌شود، دستی ماند.
- **ساخت `CreatedProjectResponse`/`CreatedTaskResponse`/`CreatedProjectMemberResponse`:** تک‌فیلدی و
  بی‌ارتباط با نگاشت موجودیت؛ دستی ماند.

### راهبرد projection در EF Core

`ProjectReader`، `TaskReader` و `ProjectMemberReader` projection دستی LINQ دارند. دلیل: دسترسی به
value object (`p.Name.Value`) و نگاشت `byte[] RowVersion` در `Select` باید برای مترجم EF Core قطعی
بماند؛ `ProjectToType` ریسک ترجمهٔ SQL و تفاوت رفتار با `AsNoTracking`/صفحه‌بندی/فیلتر دسترسی سمت SQL
را دارد. فیلترها، `AsNoTracking`، `totalCount`، صفحه‌بندی و فیلتر مجوز سمت SQL بدون تغییر ماندند.

## پیامدها

- **مثبت:** حذف تکرار `From` و ساخت دستی `PagedResult`/Command؛ نگاشت‌ها در یک محل صریح و قابل‌آزمون؛
  `Compile()` در تست‌ها پیکربندی خراب را زود می‌گیرد؛ امنیت (ETag/عدم expose `RowVersion`/عدم over-post)
  ساختاری و تست‌شده است.
- **منفی:** یک وابستگی تازه در Application/API؛ یادگیری API Mapster؛ نیاز به نگه‌داشتن تست‌های نگاشت
  هنگام افزودن فیلد.
- **خنثی:** قرارداد HTTP/JSON و رفتار مجوز بدون تغییر؛ migration و EF بدون تغییر.
