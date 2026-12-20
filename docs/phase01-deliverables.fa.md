# تحویلی‌های فاز ۰۱ — CRUD پروژه

این سند فقط وضعیت پیاده‌سازی‌شدهٔ فاز ۰۱ را نشان می‌دهد. قابلیت‌های فازهای بعدی (Identity، JWT، عضویت، کارها، CQRS) پیاده‌سازی نشده‌اند و در نمودارها نیز نیامده‌اند. مرجع طراحی `docs/Architecture.fa.md` و تصمیم‌ها `docs/adr/0001-phase01-project-crud.md` است.

## ۱. نمودار معماری ساده

فلش خط‌چین یعنی reference پروژهٔ تست؛ فلش‌های پیوسته همان ProjectReferenceهای واقعی هستند.

```mermaid
flowchart LR
    Client[HTTP Client / Swagger UI] --> API[TaskFlow.API<br/>Controllers, Middleware, OpenAPI]
    API --> App[TaskFlow.Application<br/>ProjectService, ProjectQueries, Result]
    API --> Infra[TaskFlow.Infrastructure<br/>DependencyInjection, EF Core Persistence]
    Infra --> App
    Infra --> Domain[TaskFlow.Domain<br/>Project, ProjectName, DomainException]
    App --> Domain
    Infra --> DB[(SQL Server<br/>جدول Projects)]
    DomainTests[TaskFlow.Domain.Tests] -.-> Domain
    AppTests[TaskFlow.Application.Tests] -.-> App
    ApiTests[TaskFlow.API.Tests<br/>WebApplicationFactory + TestDatabaseGuard] -.-> API
```

## ۲. ERD فاز ۰۱

در فاز ۰۱ فقط یک جدول وجود دارد؛ این نمودار از migration واقعی `InitialProjects` گرفته شده است.

```mermaid
erDiagram
    PROJECTS {
        uniqueidentifier Id PK "Guid v7 سمت سرور"
        nvarchar Name "اجباری، trim شده، 1 تا 150 نویسه"
        nvarchar Description "اختیاری، حداکثر 2000 نویسه"
        datetimeoffset CreatedAtUtc "فقط در ایجاد، UTC"
        rowversion RowVersion "همزمانی خوشبینانه / ETag"
    }
```

ایندکس `IX_Projects_CreatedAtUtc_Id` روی `(CreatedAtUtc, Id)` برای ترتیب پایدار فهرست است.

## ۳. مسیر درخواست و وابستگی‌ها (خلاصهٔ یک‌صفحه‌ای)

مسیر نمونه: `POST /api/projects` با `{"name":"Migration","description":"Pilot"}`

1. `RequestLoggingMiddleware` زمان و `TraceId` را ثبت می‌کند (بدون Header، Body یا Query String).
2. `ExceptionHandlingMiddleware` خطای پیش‌بینی‌نشده را به ProblemDetails عمومی ۵۰۰ تبدیل می‌کند.
3. Routing درخواست را به `ProjectsController.Create` می‌رساند؛ بدنهٔ نامعتبر JSON → `400` با `code = request.invalid`.
4. کنترلر نام و توضیح را از `CreateProjectRequest` استخراج کرده و با توکن لغو به `ProjectService.CreateAsync` می‌دهد.
5. Application شناسه (`Guid.CreateVersion7`) و زمان (`TimeProvider`) را تأمین می‌کند؛ Domain قواعد نام و توضیح را اعمال می‌کند (نام خالی → `400` با `code = project.name.empty`).
6. `IProjectRepository` موجودیت را اضافه و `IUnitOfWork.SaveChangesAsync` آن را در SQL Server ذخیره می‌کند.
7. پاسخ: `201 Created`، بدنهٔ `{ "id": ... }` و هدر `Location`.

برای `PUT`/`DELETE`، هدر `If-Match` از ETag آخرین `GET` خوانده می‌شود: نبود هدر → `428`، مقدار نامعتبر → `400`، نسخهٔ کهنه → `412` (با `rowversion` به‌عنوان token همزمانی).

| لایه | مسئولیت فاز ۰۱ | وابستگی‌ها |
|---|---|---|
| `TaskFlow.Domain` | `Project`، `ProjectName`، `DomainException` | هیچ |
| `TaskFlow.Application` | use caseهای CRUD، `Result`/`Error`، `IProjectReader`، `IProjectRepository`، `IUnitOfWork`، DTO | Domain |
| `TaskFlow.Infrastructure` | `TaskFlowDbContext`، Configuration، Migration، پیاده‌سازی Reader/Repository/UnitOfWork، ثبت DI | Application، Domain، EF Core SQL Server |
| `TaskFlow.API` | Controller، قراردادهای HTTP، `ApiProblem`، Middlewareها، مستندسازی OpenAPI، ثبت DI | Application، Infrastructure |

برای خواندن، `ProjectQueries` اعتبارسنجی `offset` و `pageSize` را انجام می‌دهد. `ProjectReader` نتیجه را از SQL Server می‌خواند. کنترلر از `ProjectResponse` برای فهرست و دریافت تکی استفاده می‌کند؛ `rowVersion` در JSON نیست. جزئیات و اثر تغییر بر کلاینت‌ها در [تصمیم ۰۰۰۲](adr/0002-project-read-contract.fa.md) آمده است.

## ۴. شاهد API

- تصویر `docs/images/swagger-phase01.png` از سورس اولیه است و تأییدکنندهٔ تغییرات فعلی نیست.
- سند جاری را در محیط Development از `/openapi/v1.json` بگیرید. برای بررسی، پارامترهای `offset` و `pageSize` فهرست، هدر `ETag` دریافت تکی و `If-Match` برای PUT/DELETE را کنترل کنید.
- مجموعهٔ درخواست‌های آماده: `docs/requests/projects.http` (شامل چرخهٔ کامل CRUD، حالت‌های خطا و ETag/If-Match).

## ۵. اعتبارسنجی بسته

دستورهای لازم برای تأیید نهایی روی سیستم توسعه (از ریشه، پس از تنظیم دیتابیس تست مطابق README):

```sh
dotnet restore TaskFlow.sln
dotnet build TaskFlow.sln -c Release --no-restore
dotnet test TaskFlow.sln -c Release --no-build
dotnet format TaskFlow.sln --verify-no-changes --no-restore
dotnet package list --project TaskFlow.sln --vulnerable --include-transitive
```

| پروژهٔ تست | تعداد | نتیجه |
|---|---|---|
| `TaskFlow.Domain.Tests` | 19 | همه پاس |
| `TaskFlow.Application.Tests` | 29 | همه پاس |
| `TaskFlow.API.Tests` فقط `TestDatabaseGuardTests` و `OpenApiDocumentTests` | 11 | همه پاس، در کپی آزمایشی |

در مجموع ۵۹ تست موفق شدند، بدون شکست یا رد شدن تست‌های انتخاب‌شده. این نتیجه شامل تست‌های یکپارچهٔ CRUD روی SQL Server نیست.

دو مجموعهٔ اول در Release با SDK نصب‌شدهٔ `10.0.403` از بیرون پوشهٔ دارای `global.json` اجرا شدند. برای بررسی بیشتر، در کپی موقت بدون `global.json`، فقط referenceهای `Microsoft.EntityFrameworkCore.Design` از API و Infrastructure کنار گذاشته شدند. هر هفت پروژه در آن کپی با صفر خطا و هشدار build شدند و ۱۱ تست منتخب API بدون SQL Server اجرا شدند. در ZIP اصلی هر دو reference حفظ شده‌اند.

فایل اصلی SDK تغییر نکرده و `10.0.405` یا patch سازگار جدیدتر را می‌خواهد. بازیابی وابستگی‌های ابزار طراحی EF از NuGet به‌علت خطای شبکه کامل نشد. در نتیجه build با تنظیمات اصلی، اجرای یکپارچه روی SQL Server، کنترل format و ممیزی آسیب‌پذیری‌ها تأیید نشده‌اند.
