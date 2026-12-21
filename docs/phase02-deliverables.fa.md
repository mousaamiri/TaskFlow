# تحویلی‌های فاز ۰۲ — CQRS و MediatR

این سند فقط وضعیت **پیاده‌سازی‌شدهٔ** فاز ۰۲ را نشان می‌دهد. مرجع طراحی `docs/Architecture.fa.md`،
تصمیم معماری `docs/adr/0003-cqrs-mediatr.md` و مرجع تکلیف `TaskFlow Internship Project Brief.pdf` است.
قابلیت‌های فازهای بعد (Identity، JWT، Claims، RBAC، Policy، Refresh Token) پیاده‌سازی نشده‌اند.

> **به‌روزرسانی فاز ۳:** معماری اعتبارسنجی این سند (`IValidator<TRequest>` سفارشی) در فاز ۳ با FluentValidation (`AbstractValidator<T>`) جایگزین شد؛ وضعیت فعلی در [تحویلی‌های فاز ۳](phase03-deliverables.fa.md) آمده است.

## ۱. اهداف فاز و وضعیت آن‌ها

| هدف بریف | وضعیت | شاهد در سورس |
|---|---|---|
| تبدیل CRUD به Use Caseهای مستقل | انجام شد | `Projects/Commands/*`، `Projects/Queries/*` |
| CQRS واقعی و جداسازی Command از Query | انجام شد | Queryها فقط `IProjectReader` دارند و ذخیره نمی‌کنند |
| استفادهٔ واقعی از MediatR | انجام شد | `DependencyInjection.AddApplication` + تست `MediatRRegistrationTests` |
| رعایت SOLID و وارونگی وابستگی | انجام شد | Handlerهای وابسته به Abstractionهای Application |
| مدیریت DTO و Projection | انجام شد | `ProjectDto` + Projection در `ProjectReader` |
| مدیریت خطا و Result Pattern | انجام شد | `Result/Error` حفظ شد (به‌علاوهٔ کمکی داخلی `Result.Failed<TResponse>` برای ساخت نتیجهٔ ناموفق در Behavior)؛ نگاشت در `ApiProblem` |
| حفظ قرارداد عمومی API فاز ۰۱ | انجام شد | همهٔ تست‌های HTTP فاز ۰۱ سبز |
| حفظ Schema دیتابیس | انجام شد | هیچ Migration جدیدی ساخته نشد |

## ۲. معماری قبل و بعد

| موضوع | فاز ۰۱ | فاز ۰۲ |
|---|---|---|
| واحد عملیات | متد داخل `ProjectService`/`ProjectQueries` | یک Request و یک Handler مستقل برای هر Use Case |
| مسیر Controller | تزریق مستقیم سرویس‌ها | `ISender.Send(request, cancellationToken)` |
| ذخیره‌سازی | داخل سرویس | `UnitOfWorkBehavior` (یک‌بار برای هر Command) |
| نگاشت خطای هم‌زمانی | داخل سرویس | `UnitOfWorkBehavior` + خطای مشترک `project.version_mismatch` بدون اعلام در Command |
| خواندن | `ProjectQueries` + `IProjectReader` | `GetProjectById/GetProjects` Handler + `IProjectReader` |
| Validation | قواعد Paging و If-Match داخل سرویس‌ها | Validator مستقل + `ValidationBehavior` در Pipeline؛ Invariant در Domain |

## ۳. نمودار وابستگی لایه‌ها

```mermaid
flowchart LR
    API[TaskFlow.API<br/>Controllers, Middleware, OpenAPI] --> App[TaskFlow.Application<br/>Commands, Queries, Handlers, Behaviors]
    API --> Infra[TaskFlow.Infrastructure<br/>EF Core Persistence, DI]
    Infra --> App
    Infra --> Domain[TaskFlow.Domain<br/>Project, ProjectName, DomainException]
    App --> Domain
    Infra --> DB[(SQL Server<br/>جدول Projects)]
    App -.->|"IProjectReader / IProjectRepository / IUnitOfWork"| Infra
```

فلش نقطه‌چین، وارونگی وابستگی است: Application قرارداد را تعریف می‌کند و Infrastructure آن را
پیاده می‌کند. Domain هیچ مرجع پروژه‌ای ندارد.

## ۴. فهرست Use Caseها

| Use Case | Request | Handler | بازگشت |
|---|---|---|---|
| ایجاد پروژه | `CreateProjectCommand` | `CreateProjectCommandHandler` | `Result<Guid>` |
| ویرایش پروژه | `UpdateProjectCommand` | `UpdateProjectCommandHandler` | `Result` |
| حذف پروژه | `DeleteProjectCommand` | `DeleteProjectCommandHandler` | `Result` |
| دریافت یک پروژه | `GetProjectByIdQuery` | `GetProjectByIdQueryHandler` | `Result<ProjectDto>` |
| فهرست پروژه‌ها | `GetProjectsQuery` | `GetProjectsQueryHandler` | `Result<PagedResult<ProjectDto>>` |

هر Request فقط مارکر `ICommand`/`ICommand<TResponse>`/`IQuery<TResponse>` را پیاده می‌کند و Handler آن
`ICommandHandler`/`IQueryHandler` است؛ هیچ Commandی مجبور نیست خطای هم‌زمانی یا متد ساخت پاسخ را اعلام کند.
Behaviorها نتیجهٔ ناموفق نوع‌دار را با کمکی داخلی `Result.Failed<TResponse>(Error)` می‌سازند که متد
`Failure(Error)` خودِ پاسخ (`Result.Failure` یا `Result<T>.Failure`) را یک‌بار برای هر نوع پاسخ کش می‌کند؛
بنابراین اینترفیس تازه‌ای روی Request یا Result تحمیل نشد. تشخیص اینکه کدام Request باید ذخیره شود بر
ملاک، اینترفیس `ICommand`/`ICommand<TResponse>` است و Queryها هرگز ذخیره نمی‌شوند.

### پایپلاین‌های Pipeline

| Behavior | مسئولیت | شاهد |
|---|---|---|
| `ValidationBehavior` | اجرای `IValidator<TRequest>`ها پیش از Handler؛ اولین خطا مسیر را کوتاه می‌کند و Handler و دیتابیس دست‌نخورده می‌مانند | `ValidationBehaviorTests` |
| `UnitOfWorkBehavior` | یک‌بار `SaveChangesAsync` برای درخواست نوشتن موفق و نگاشت تعارض هم‌زمانی به `project.version_mismatch` | `UnitOfWorkBehaviorTests` |

ترتیب اجرای این دو Behavior برای نتیجه بی‌اثر است: چه اعتبارسنجی بیرونی باشد و چه ذخیره‌سازی، نتیجهٔ
ناموفق در هیچ حالتی ذخیره نمی‌شود. نمودارهای زیر مسیر منطقی را نشان می‌دهند.

```mermaid
sequenceDiagram
    participant C as ProjectsController
    participant S as ISender
    participant V as ValidationBehavior
    participant H as Handler
    C->>S: Send(request, ct)
    S->>V: Handle(request, next, ct)
    alt invalid request
        V-->>S: Result failure (e.g. paging.offset.invalid)
        S-->>C: 400 or 428 application/problem+json
    else valid request
        V->>H: next(ct)
        H-->>V: Result success
        V-->>S: Result success
        S-->>C: 200/201/204
    end
```

## ۵. مسیر CreateProject (Command)

```mermaid
sequenceDiagram
    participant C as ProjectsController
    participant S as ISender (MediatR)
    participant V as ValidationBehavior
    participant B as UnitOfWorkBehavior
    participant H as CreateProjectCommandHandler
    participant R as IProjectRepository
    participant U as IUnitOfWork
    participant DB as SQL Server
    C->>S: Send(CreateProjectCommand(name, description), ct)
    S->>V: Handle(request, next, ct)
    V->>B: next(ct)
    B->>H: next(ct)
    H->>H: Project.Create(Guid v7, domain rules, TimeProvider)
    H->>R: Add(project)
    H-->>B: Result<Guid> success
    B->>U: SaveChangesAsync(ct)
    U->>DB: INSERT Projects
    U-->>B: ok / ConcurrencyConflictException
    B-->>S: Result<Guid>
    S-->>C: Result<Guid>
    C-->>C: 201 Created + Location + { id }
```

شکست Domain (نام خالی یا بلند از حد) در Handler به `Error.Validation` تبدیل می‌شود؛ در این حالت
`UnitOfWorkBehavior` پاسخ ناموفق را دست‌نخورده برمی‌گرداند و `SaveChanges` فراخوانی نمی‌شود. این درخواست
Validator سطح Use Case ندارد، چون تنها قیدهایش Invariantهای Domain هستند و تکرار آن‌ها اعتبارسنجی
دوگانه می‌سازد.

## ۶. مسیر GetProjects (Query)

```mermaid
sequenceDiagram
    participant C as ProjectsController
    participant S as ISender
    participant V as ValidationBehavior
    participant B as UnitOfWorkBehavior
    participant H as GetProjectsQueryHandler
    participant R as IProjectReader
    participant DB as SQL Server
    C->>S: Send(GetProjectsQuery(offset, pageSize), ct)
    S->>V: Handle(request, next, ct)
    V->>V: validate offset >= 0 and 1 <= pageSize <= 100
    V->>B: next(ct)
    B->>H: next(ct)
    H->>H: apply the paging defaults
    H->>R: ListAsync(offset, pageSize, ct)
    R->>DB: COUNT(*) then ORDER BY CreatedAtUtc DESC, Id ASC, Skip/Take, projection
    R-->>H: PagedResult<ProjectDto>
    H-->>B: Result<PagedResult<ProjectDto>>
    Note over B: request is not a write use case, so no SaveChanges
    B-->>S: result
    S-->>C: result
    C-->>C: 200 OK + PagedResult<ProjectResponse>
```

## ۷. مسیر UpdateProject و کنترل هم‌زمانی

```mermaid
sequenceDiagram
    participant C as ProjectsController
    participant S as ISender
    participant V as ValidationBehavior
    participant B as UnitOfWorkBehavior
    participant H as UpdateProjectCommandHandler
    participant R as IProjectRepository
    participant U as IUnitOfWork
    participant DB as SQL Server

    C->>C: Read If-Match header
    Note right of C: Malformed = 400

    C->>S: Send UpdateProjectCommand
    S->>V: Handle request
    Note over V: Missing row version = 428<br/>project.if_match.required
    V->>B: next(ct)
    B->>H: next(ct)
    H->>R: GetByIdAsync
    R->>DB: SELECT tracked row
    R-->>H: project or null

    H->>H: Update project
    H->>R: SetExpectedRowVersion
    H-->>B: Result success

    B->>U: SaveChangesAsync
    U->>DB: UPDATE WHERE RowVersion = expected

    alt Row already changed
        DB-->>U: 0 rows affected
        U-->>B: ConcurrencyConflictException
        B-->>S: Result failure
        S-->>C: 412 Precondition Failed
    else Row matched
        U-->>B: Save successful
        B-->>S: Result success
        S-->>C: 204 No Content
    end
```

## ۸. فایل‌های افزوده، تغییر‌یافته و حذف‌شده

**افزوده (Application):**

| مسیر | مسئولیت |
|---|---|
| `src/TaskFlow.Application/Abstractions/ICommand.cs` | مارکر `ICommand` و `ICommand<TResponse>` روی `IRequest<Result…>` |
| `src/TaskFlow.Application/Abstractions/ICommandHandler.cs` | `ICommandHandler<…>` روی `IRequestHandler` |
| `src/TaskFlow.Application/Abstractions/IQuery.cs` | مارکر `IQuery<TResponse>` |
| `src/TaskFlow.Application/Abstractions/IQueryHandler.cs` | `IQueryHandler<…>` روی `IRequestHandler` |
| `src/TaskFlow.Application/Abstractions/IValidator.cs` | قرارداد اعتبارسنجی Request |
| `src/TaskFlow.Application/Behaviors/UnitOfWorkBehavior.cs` | ذخیره‌سازی یک‌بار برای Command و نگاشت خطای هم‌زمانی |
| `src/TaskFlow.Application/Behaviors/ValidationBehavior.cs` | اجرای Validatorها پیش از Handler و کوتاه‌کردن مسیر |
| `src/TaskFlow.Application/Projects/Commands/ProjectWritePreconditions.cs` | قاعدهٔ مشترک الزام If-Match |
| `src/TaskFlow.Application/Projects/Commands/UpdateProject/UpdateProjectCommandValidator.cs` | الزام If-Match پیش از ویرایش |
| `src/TaskFlow.Application/Projects/Commands/DeleteProject/DeleteProjectCommandValidator.cs` | الزام If-Match پیش از حذف |
| `src/TaskFlow.Application/Projects/Queries/GetProjects/GetProjectsQueryValidator.cs` | قواعد Paging |
| `src/TaskFlow.Application/Projects/Commands/CreateProject/*` | Use Case ایجاد پروژه |
| `src/TaskFlow.Application/Projects/Commands/UpdateProject/*` | Use Case ویرایش پروژه |
| `src/TaskFlow.Application/Projects/Commands/DeleteProject/*` | Use Case حذف پروژه |
| `src/TaskFlow.Application/Projects/Queries/GetProjectById/*` | Use Case دریافت یک پروژه |
| `src/TaskFlow.Application/Projects/Queries/GetProjects/*` | Use Case فهرست پروژه‌ها با Paging |

**تغییر‌یافته:**

| مسیر | تغییر |
|---|---|
| `Directory.Packages.props` | نسخهٔ MediatR از `13.1.0` به `12.5.0` (Apache-2.0، بدون مجوز تجاری) |
| `src/TaskFlow.Application/TaskFlow.Application.csproj` | افزودن `PackageReference` بدون Version برای MediatR |
| `src/TaskFlow.Application/Common/Result.cs` | افزودن کمکی داخلی `Result.Failed<TResponse>` برای ساخت نتیجهٔ ناموفق نوع‌دار در Behaviorها |
| `src/TaskFlow.Application/DependencyInjection.cs` | ثبت Handlerها با Assembly Scanning، دو Behavior عمومی و Validatorها |
| `src/TaskFlow.Application/Projects/Commands/*` و `Projects/Queries/*` | پیاده‌سازی مارکرهای تازه و انتقال قواعد به Validator |
| `src/TaskFlow.API/Controllers/ProjectsController.cs` | تزریق `ISender` و ارسال Command/Query |
| `tests/TaskFlow.Application.Tests/TaskFlow.Application.Tests.csproj` و `Directory.Packages.props` | افزودن `Moq 4.21.0` برای تست‌ها |
| `.gitignore` | افزودن قاعدهٔ دقیق برای فایل محلی Brief |

**حذف‌شده:**

| مسیر | جایگزین |
|---|---|
| `src/TaskFlow.Application/Projects/ProjectService.cs` | سه Command Handler |
| `src/TaskFlow.Application/Projects/ProjectQueries.cs` | دو Query Handler |
| `tests/…/Projects/CreateProjectTests.cs` | `CreateProjectCommandHandlerTests.cs` |
| `tests/…/Projects/ProjectQueriesTests.cs` | `GetProjectByIdQueryHandlerTests.cs`, `GetProjectsQueryHandlerTests.cs` |
| `tests/…/Projects/UpdateDeleteProjectTests.cs` | `UpdateProjectCommandHandlerTests.cs`, `DeleteProjectCommandHandlerTests.cs` |
| `tests/…/Projects/Fakes.cs` | `Mock<IProjectRepository>`، `Mock<IProjectReader>`، `Mock<IUnitOfWork>` و `Mock<TimeProvider>` در همان تست‌ها |

## ۹. تست‌ها

| پروژهٔ تست | تعداد | نتیجه |
|---|---|---|
| `TaskFlow.Domain.Tests` | 19 | همه پاس |
| `TaskFlow.Application.Tests` | 58 | همه پاس |
| `TaskFlow.API.Tests` | 28 | همه پاس (روی SQL Server مجزا با Migration واقعی) |
| جمع | 105 | ۰ Failed، ۰ Skipped |

تست‌های جدید شاخص:

- `UnitOfWorkBehaviorTests` — ذخیرهٔ یک‌بار در موفقیت، عدم ذخیره در شکست، نگاشت تعارض هم‌زمانی، عبور Query
  بدون ذخیره، تشخیص درخواست نوشتن با اینترفیس (نه با نام کلاس: هم Commandی با نام غیرمتداول ذخیره
  می‌شود و هم Queryی که اسمش به `…Command` می‌خورد ذخیره نمی‌شود)، و انتقال `CancellationToken`؛ همه با
  `Mock<IUnitOfWork>` سخت‌گیرانه.
- `ValidationBehaviorTests` — کوتاه‌شدن مسیر روی اولین خطا، عبور در نبود خطا، ساخت `Result` و
  `Result<T>` ناموفق، و انتقال `CancellationToken` به Handler.
- `UpdateProjectCommandHandlerTests` و `DeleteProjectCommandHandlerTests` — همان قاعدهٔ الزام If-Match
  در Handler هم اجرا می‌شود، پس حتی اگر Validator در مسیر نباشد نسخهٔ جاافتاده `428` می‌گیرد و هیچ
  نوشتنی روی Repository رخ نمی‌دهد.
- `GetProjectsQueryValidatorTests`، `UpdateProjectCommandValidatorTests` و `DeleteProjectCommandValidatorTests` —
  قواعد Paging و الزام If-Match در همان لایه‌ای که مالکشان است.
- `MediatRRegistrationTests` — حل‌شدن `ISender`، کشف همهٔ Handlerها، ثبت Validatorها و اتصال هر دو
  Behavior (`UnitOfWorkBehavior` و `ValidationBehavior`) در Composition Root واقعی API.

بررسی‌های کیفی: `dotnet build -c Release` با صفر Warning و صفر Error، `dotnet format --verify-no-changes`
موفق و `dotnet package list --vulnerable --include-transitive` بدون بستهٔ آسیب‌پذیر.

## ۱۰. سناریوی Demo

۱. `POST /api/projects` با `{"name":"Migration","description":"Pilot"}` → `201` + `Location` + `{ id }`.
۲. `GET` روی `Location` → `200`، `ProjectResponse`، هدر `ETag` (بدون `rowVersion` در JSON).
۳. `GET /api/projects?offset=0&pageSize=20` → `200` با `items/offset/pageSize/totalCount`.
۴. `PUT /api/projects/{id}` با `If-Match` تازه → `204`؛ تکرار همان `If-Match` → `412`.
۵. `PUT` بدون `If-Match` → `428`؛ `If-Match` نامعتبر → `400 request.if_match.invalid`.
۶. `DELETE /api/projects/{id}` با `If-Match` تازه → `204`؛ سپس `GET` → `404`.

سناریوی شکست پیشنهادی برای ارائه: دو درخواست `PUT` هم‌رقیب روی یک رکورد؛ دومی `412` می‌گیرد و داده
تغییر نمی‌کند. مسیر این شکست در نمودار بخش ۷ نشان داده شده است.

## ۱۱. خروج از Scope و محدودیت‌های شناخته‌شده

- Identity، JWT، Claims، RBAC، Policy، Refresh Token، Audit، Cache، Broker، Event Sourcing و Docker در
  این فاز پیاده‌سازی نشدند (طبق Scope).
- FluentValidation نصب نشد؛ به‌جای آن یک Pipeline اعتبارسنجی مینیمال درون پروژه (`IValidator<TRequest>` +
  `ValidationBehavior` + سه Validator) اضافه شد. `CreateProjectCommand` و `GetProjectByIdQuery` Validator
  سطح Use Case ندارند، چون تنها قیدهایشان Invariantهای Domain یا نبود رکورد است.
- MediatR در تست‌های یکپارچه Mock نشده؛ درخواست HTTP واقعاً از Controller → ISender → Handler →
  Infrastructure عبور می‌کند و هر دو Behavior هم در همان مسیر اجرا می‌شوند. Router/Handler توسط DI واقعی
  حل می‌شوند.
- Migration و Snapshot و ساختار `Projects` دست‌نخورده‌اند؛ `dotnet ef migrations add` اجرا نشد.
