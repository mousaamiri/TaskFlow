# ADR 0001: معماری و تصمیم‌های فاز ۰۱ (CRUD پروژه)

- **وضعیت:** پذیرفته‌شده
- **تاریخ:** ۲۰۲۶-۱۲-۱۷

## مسئله

فاز ۰۱ باید یک API مونولیت ماژولار با Clean Architecture، SQL Server، migration و خطای مرکزی برای CRUD پروژه بسازد، بدون Identity یا JWT، و آمادهٔ انتقال به CQRS/MediatR در فاز ۰۲ باشد.

## گزینه‌ها

1. **لایه‌بندی ساده (Controller → DbContext):** سریع، ولی نقض وارونگی وابستگی و نقض قید سند معماری.
2. **Clean Architecture چهارلایه با use case service در Application:** مطابق سند معماری؛ دیپندنسی‌ها به سمت داخل، تست واحد بدون DB.
3. **CQRS با MediatR از همین فاز:** سند معماری صراحتاً فاز ۰۲ را برای آن تعیین کرده.

## تصمیم

- گزینهٔ ۲ انتخاب شد: Domain ← Application ← Infrastructure و API؛ هر لایه با فایل استاتیک `DependencyInjection.cs` ثبت خود را انجام می‌دهد و `Program.cs` فقط سه متد لایه را صدا می‌زند.
- **شناسه:** `Guid.CreateVersion7()` سمت سرور برای کاهش fragment شدن اندیس خوشه‌ای.
- **همزمانی خوش‌بینانه:** ستون `RowVersion` از نوع SQL `rowversion`؛ ETag از base64 آن ساخته می‌شود. `PUT`/`DELETE` بدون `If-Match` → ۴۲۸، نسخهٔ کهنه → ۴۱۲. عدم انطباق در `DbUpdateConcurrencyException` به `ConcurrencyConflictException` و سپس خطای قراردادی ۴۱۲ نگاشت می‌شود.
- **خطاها:** `Result`/`Error` با نوع ثابت و کد پایدار؛ API آن را به `application/problem+json` با `code` و `traceId` تبدیل می‌کند. خطای پیش‌بینی‌نشده با middleware مرکزی به ۵۰۰ عمومی تبدیل می‌شود.
- **خواندن:** `IProjectReader` جدا از `IProjectRepository`، با `AsNoTracking` و projection مستقیم؛ صفحه‌بندی پیش‌فرض ۲۰ و سقف ۱۰۰ با ترتیب پایدار `(CreatedAtUtc DESC, Id)`.
- **مهاجرت:** EF Core migrations در `src/TaskFlow.Infrastructure/Persistence/Migrations`; ابزار `dotnet-ef` 10.0.14 به‌صورت manifest محلی در `dotnet-tools.json` ریشه.
- **پکیج:** `System.Security.Cryptography.Pkcs` به نسخهٔ وصله‌شده pin شد تا advisory متعدی رفع شود.

## پیامدها

- فاز ۰۲ بدون تغییر قرارداد HTTP، سرویس‌های `ProjectService`/`ProjectQueries` را به Command/Query handler و pipeline با MediatR منتقل می‌کند.
- فاز ۳ ستون‌های Identity به همان `TaskFlowDbContext` اضافه می‌شوند بدون بازساخت جدول `Projects`.
- حذف پروژه در فاز ۱ همیشه موفق است؛ رفتار ۴۰۹ برای وابستگی در فاز ۷ با اضافه شدن `TaskItem` فعال می‌شود.
