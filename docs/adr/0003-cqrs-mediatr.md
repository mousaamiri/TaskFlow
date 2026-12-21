# ۰۰۰۳ — انتقال Use Caseها به CQRS با MediatR

- **وضعیت:** پذیرفته‌شده
- **تاریخ:** ۲۰۲۶-۱۲-۲۰
- **دامنه:** فاز ۰۲ (Clean Architecture و Use Caseها)

> **به‌روزرسانی فاز ۳:** بخش اعتبارسنجی این تصمیم (عدم استفاده از FluentValidation و `IValidator<TRequest>` سفارشی) در فاز ۳ بازنگری شد. اکنون Validatorها از `AbstractValidator<T>` ارث می‌برند و `ValidationBehavior` روی FluentValidation کار می‌کند؛ جزئیات در [تحویلی‌های فاز ۳](../phase03-deliverables.fa.md).

## مسئله

فاز ۰۱ همهٔ عملیات CRUD را در دو کلاس `ProjectService` و `ProjectQueries` جمع کرده بود و Controller
مستقیماً آن‌ها را صدا می‌زد. بریف فاز ۰۲ می‌خواهد CRUD به Use Caseهای مستقل تبدیل شود و اصول SOLID،
وارونگی وابستگی، DTO و Validation در جای درست قرار بگیرند. مسئلهٔ عملی این بود: «چگونه یک عملیات را
به یک ورودی/خروجی مستقل و قابل آزمون تبدیل کنیم، بدون شکستن قرارداد عمومی HTTP فاز ۰۱؟»

## گزینه‌ها

1. **نگه‌داشتن سرویس‌های فاز ۰۱ و افزودن DTO/Validator مستقل:** کم‌هزینه، ولی هر عملیات همچنان یک متد داخل
   یک کلاس مشترک است؛ مرز Command/Query و Pipeline شکل نمی‌گیرد و بریف فاز ۰۲ محقق نمی‌شود.
2. **CQRS/MediatR با تفکیک واقعی Command و Query:** هر عملیات یک Request و یک Handler مستقل، یک Behavior
   برای ذخیره‌سازی و یک داده‌ساختار مشترک Result. هزینه: تعداد کلاس بیشتر و یک وابستگی جانبی.
3. **CQRS کامل با دو پایگاه داده و Read Model جدا:** شفاف‌ترین تفکیک نظری، ولی برای دامنهٔ فعلی سربار
   عملیاتی دارد و صراحتاً خارج از Scope این فاز است.

## تصمیم

- **گزینهٔ ۲ انتخاب شد.** ساختار واقعی:
  `Projects/Commands/{CreateProject,UpdateProject,DeleteProject}/{…Command, …CommandHandler}.cs` و
  `Projects/Queries/{GetProjectById,GetProjects}/{…Query, …QueryHandler}.cs`.
- **نسخهٔ MediatR: `12.5.0` با مجوز Apache-2.0.** نسخه‌های ۱۳ به بعد تحت RPL-1.5 یا مجوز تجاری
  Lucky Penny Software هستند و نیازمند کلید مجوزند؛ طبق تصمیم مالک پروژه «هیچ نسخه/قابلیت تجاری» وارد
  نمی‌شود. `12.5.0` فقط `MediatR.Contracts` و `Microsoft.Extensions.DependencyInjection.Abstractions`
  را می‌کشد و هیچ وابستگی JWT یا یادآور مجوز در زمان اجرا ندارد.
- **یک پایگاه داده.** CQRS جداسازی مدل/مسیر خواندن از نوشتن است، نه الزام دو دیتابیس یا Event Sourcing.
  Reader از همان `TaskFlowDbContext` با `AsNoTracking` و Projection مستقیم می‌خواند.
- **مرز ذخیره‌سازی در یک Behavior.** `UnitOfWorkBehavior<TRequest,TResponse>` پس از موفقیت Handler یک‌بار
  `IUnitOfWork.SaveChangesAsync` را صدا می‌زند و `ConcurrencyConflictException` را به یک نتیجهٔ ناموفق با
  کد مشترک `project.version_mismatch` نگاشت می‌کند. هیچ Handler ای `SaveChanges` را مستقیم صدا نمی‌زند و
  هیچ Query ای ذخیره نمی‌شود. اگر Aggregate تازه‌ای با کد خطای متفاوت اضافه شود، محل نگاشت همین Behavior است.
- **قرارداد Command ساده ماند.** `ICommand`/`ICommand<TResponse>`/`IQuery<TResponse>` فقط مارکر روی
  `IRequest<Result…>` هستند و `ICommandHandler`/`IQueryHandler` روی `IRequestHandler` سوار می‌شوند؛ هیچ
  Commandی مجبور نیست خطای هم‌زمانی یا متد ساخت پاسخ را پیاده کند. برای ساختن نتیجهٔ ناموفق نوع‌دار،
  Behavior از کمکی داخلی `Result.Failed<TResponse>(Error)` استفاده می‌کند که متد `Failure(Error)` خودِ
  پاسخ (`Result.Failure` یا `Result<T>.Failure`) را یک‌بار برای هر نوع پاسخ کش می‌کند؛ پس «قرارداد»
  همان factory موجود روی `Result` است و اینترفیس تازه‌ای تحمیل نمی‌شود. تشخیص «درخواست نوشتن» در
  Pipeline با همان مارکرهای موجود انجام می‌شود: هر Request که `ICommand` یا `ICommand<TResponse>` را
  پیاده کند ذخیره می‌شود و Queryها هرگز ذخیره نمی‌شوند؛ پس نام کلاس هیچ نقشی در ذخیره‌سازی ندارد.
- **Base Handler، Transaction Behavior، Generic Repository و Unit of Work تکراری ساخته نشد.** Behavior
  عمومی تنها استثناست و دلیل معماری روشن دارد.
- **FluentValidation نصب نشد؛ یک Pipeline اعتبارسنجی مینیمال درون پروژه ساخته شد.** `IValidator<TRequest>`
  به‌همراه `ValidationBehavior` (اولین خطا مسیر را کوتاه می‌کند) و Validator برای همان سه درخواستی که قاعدهٔ
  سطح Use Case دارند: Paging در `GetProjectsQuery` و الزام If-Match در `Update/DeleteProjectCommand`.
  قوانین Domain (نام و توضیح) دست‌نخورده در Domain ماندند تا اعتبارسنجی تکراری ساخته نشود؛ به همین دلیل
  `CreateProjectCommand` و `GetProjectByIdQuery` Validator مستقل ندارند.
- **API فقط تبدیل می‌کند.** Controller فقط `ISender.Send` را با `CancellationToken` صدا می‌زند؛ تبدیل
  ETag/If-Match به `byte[]` و تبدیل `Result` به ProblemDetails در API می‌ماند و Handler به `HttpContext`
  وابسته نیست.

## پیامدها

- قرارداد عمومی فاز ۰۱ بدون تغییر ماند: مسیرها، متدها، بدنهٔ Request/Response، نام‌های JSON، کدهای وضعیت،
  `offset/pageSize`، نبود `rowVersion` در JSON، `ETag`، `If-Match`، `428`، `412`، `404`، `201` و `Location`.
- Schema دیتابیس و Migrationها دست‌نخورده‌اند؛ هیچ Migration جدیدی ساخته نشد.
- مزیت: هر Use Case مستقل و Unit Test‌پذیر است و یک جای واحد مسئول ذخیره‌سازی و نگاشت خطای هم‌زمانی است.
  هزینه: یک وابستگی جانبی (MediatR)، تعداد کلاس بیشتر و یک لایهٔ غیرمستقیم در مسیر درخواست.
- `ProjectService` و `ProjectQueries` حذف شدند تا دو مسیر موازی برای یک عملیات باقی نماند؛ تست‌های آن‌ها
  به تست‌های Handler منتقل شدند و Assertionهای اصلی حفظ شد.
- تست‌های لایهٔ Application با `Moq 4.21.0` (BSD-3-Clause) بازنویسی شدند؛ mockهای سخت‌گیرانه
  (`MockBehavior.Strict`) ثابت می‌کنند در مسیر شکست هیچ فراخوانی ناخواسته‌ای به Repository یا Unit of Work
  رخ نمی‌دهد.
- هزینهٔ تصمیم: چون قرارداد هم‌زمانی از Command برداشته شد، کد خطای تعارض در Behavior مشترک است؛ اگر
  Aggregate تازه‌ای با خطای اختصاصی لازم شود باید همان‌جا گسترش یابد. Handler نیز دیگر مالک کنترل If-Match
  نیست و به رفتار Pipeline تکیه می‌کند.
- فازهای بعد (Identity/JWT) می‌توانند Behaviorهای جدید (مجوز/تراکنش/لاگ) را روی همین Pipeline اضافه کنند
  بدون تغییر Handlerها.
