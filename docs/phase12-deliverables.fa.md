# TaskFlow | فاز ۱۲ — Production Readiness و دموی نهایی

این سند تحویل محلی فاز ۱۲ است. همهٔ تغییرات **unstaged** روی شاخهٔ محلی
`feature/phase12-production-readiness` (مبنا: `7da8243` = `origin/develop`) هستند. هیچ commit/push/PR/merge/tag/release
انجام نشده است.

## ۰. خلاصهٔ اجرایی

- **پیش‌نیاز فاز ۱۱ تأیید مستقل شد:** Release `v0.11.0` منتشرشده (نه draft/prerelease)، تگ annotated `v0.11.0`
  روی `4719b4b` = `main`، PRهای ۱۷/۱۸/۱۹ merged و هر سه check الزامی (`build-test`، `docker-build`،
  `secret-scan`) روی head آن‌ها موفق؛ کد/تست/اسناد فاز ۱۱ واقعاً در `origin/develop` حاضرند.
- **اعتبارسنجی پیکربندی در startup:** نبود/نامعتبر بودن `ConnectionStrings:TaskFlow` و گزینه‌های JWT پیش از پذیرش
  درخواست برنامه را متوقف می‌کند، بدون بازتاب مقدار؛ رشتهٔ معتبر اما سرور موقتاً غیرقابل‌دسترس باعث شکست startup
  نمی‌شود. حالت سالم نیز آزمون شده است.
- **قرارداد خطا و لاگ:** پاسخ ۵۰۰ در Production عمومی است (بدون stack/SQL/جزئیات داخلی) و `traceId` پاسخ با
  `TraceId` لاگ منطبق است؛ لاگ درخواست شامل متد، route template، status، duration و traceId است. آزمون‌های
  redaction نشان می‌دهند رمز، توکن، کوکی، کد 2FA/recovery، ایمیل و connection string در لاگ تشخیصی و AuditLogs
  نشت نمی‌کنند و audit از لاگ تشخیصی جداست.
- **Health:** `/health/live` (فقط زنده بودن فرایند، بدون DB) و `/health/ready` (وابسته به DB؛ ۲۰۰ سالم، ۵۰۳ ناسالم)
  عمومی و حداقلی؛ بدون افشای connection string/SQL/نام سرور/استثنا.
- **SQL و migration:** migrationهای واقعی EF روی DB تازه از صفر، اجرای دوبارهٔ بی‌اثر (idempotent) و حفظ داده
  هنگام ارتقا آزمون شد؛ `has-pending-model-changes` پاک است و schema تغییر نکرده (migration صوری ساخته نشد).
- **Docker و Compose:** `Dockerfile` موجود با کاربر non-root (`uid=1654`) و بدون اسرار در image/history؛
  `compose.yaml` توسعه با API، SQL Server، volume پایدار، service DNS، health check و migration کنترل‌شده
  (single API instance در Development). با قطع/بازیابی SQL، liveness سالم ماند و readiness از ۵۰۳ به ۲۰۰ برگشت؛
  ماندگاری داده پس از restart اثبات شد.
- **CI:** فقط یک گیت حداقلی افزوده شد (`docker compose -f compose.yaml config --quiet`) بدون حذف/تضعیف checks و
  بدون CD یا secret جدید.
- **نتیجهٔ آزمون نهایی:** **۱۵۶۶** تست موفق، ۰ شکست، ۰ Skip (Domain 143، Application 989، API 423، Architecture 11).
- **دموی نهایی HTTPS واقعی:** ۳۰/۳۰ بررسی PASS روی Kestrel HTTPS + SQL ایزوله + ورود و 2FA واقعی.
- **بازبینان مستقل C و D:** نتیجه در بخش ۱۲ ثبت شده است.

## ۱. پیش‌بررسی و مبنای Git

- مخزن واقعی: `E:\___Business\__Hidering\NadiSoft\TaskFlow\TaskFlow`؛ remote `mousaamiri/TaskFlow`.
- Release `v0.11.0` (id `496757922`) در `2026-12-25T00:25:07Z` منتشر شد؛ annotated tag object
  `1ed66a77504f32e805e8d7188a44a6fe9853d908` → peeled commit `4719b4bbe6a1cfff28fbd4e00d8bd1a8e9fb0df2` = `main`.
- PR #17 (develop←feature/phase11)، #18 (main←release/v0.11.0) و #19 (develop←release/v0.11.0) merged؛
  checks `build-test`، `docker-build` و `secret-scan` روی head هر سه موفق.
- `origin/develop` = `7da8243` (Merge PR #19)؛ `main` جدّ `develop` است. شاخهٔ `feature/phase12-production-readiness`
  قبلاً محلی یا remote وجود نداشت و از `origin/develop` تمیز ساخته شد.
- ابزارها: SDK `10.0.405`، `dotnet-ef 10.0.16`، Docker `29.10.1`، Docker Compose `v5.8.1`، SQL Server 2022
  (container ایزولهٔ همین اجرا روی `127.0.0.1:14330`).
- `gh` CLI توکن نامعتبر داشت؛ تأیید GitHub با GitHub REST API عمومی (بدون احراز هویت) انجام شد.
- **محدودیت شبکه:** `dotnet restore`/vulnerability scan و `git fetch` در sandbox به شبکه دسترسی نداشتند و با
  escalation اجرا شدند. BuildKit برای resolve فرانت‌اند `dockerfile:1` خطای `403` گرفت؛ build با
  `DOCKER_BUILDKIT=0` (legacy builder) موفق شد (همان محدودیت فاز ۱۱).

## ۲. دامنه و تغییرات

**فایل‌های تغییرکرده (tracked):**
- `src/TaskFlow.Infrastructure/DependencyInjection.cs` — اعتبارسنجی connection string در startup (`ValidateOnStart`)
  و ساخت DbContext با guard دفاعی؛ بدون تغییر schema/قرارداد.
- `src/TaskFlow.API/Program.cs` — ثبت `AddTaskFlowHealthChecks()` و map دو endpoint سلامت عمومی؛ traceId تصادفی
  `cli:<guid>` برای auditهای CLI (بدون نام کاربر/ماشین).
- `src/TaskFlow.API/Middleware/ExceptionHandlingMiddleware.cs` — در Production فقط نوع استثنا و traceId لاگ می‌شود
  (بدون پیام/stack خام)؛ در محیط‌های دیگر استثنای کامل برای عیب‌یابی.
- `src/TaskFlow.Infrastructure/Identity/EmergencyRecoveryService.cs` — حذف `Operator={username@machine}` از لاگ‌ها.
- `src/TaskFlow.Infrastructure/Identity/SessionCleanupService.cs`، `SessionCleanupHostedService.cs` و
  `src/TaskFlow.Infrastructure/Audit/AuditLogWriter.cs` — در Production فقط نوع استثنا لاگ می‌شود.
- `tests/TaskFlow.API.Tests/Phase10/Phase10EmergencyRecoveryCliTests.cs` — assert نبود نام کاربر/ماشین در traceId.
- `.env.example` — placeholder متغیرهای Compose (بدون مقدار واقعی).
- `.github/workflows/ci.yml` — افزودن گام «Validate compose configuration» (بدون حذف/تضعیف checks).
- `README.md` — بخش کامل فاز ۱۲ مطابق سبک فازهای ۷ تا ۱۱ و به‌روزرسانی بخش‌های مرتبط.
- `docs/Architecture.fa.md` — «وضعیت پیاده‌سازی فاز ۱۲» و ردیف/وضعیت فاز ۱۲ در برنامهٔ اجرا.

**فایل‌های جدید (untracked):**
- `src/TaskFlow.Infrastructure/Security/ConnectionStringGuard.cs` — اعتبارسنجی نحوی connection string بدون بازتاب مقدار.
- `src/TaskFlow.Infrastructure/Security/ConnectionStringOptionsValidator.cs` — validator برای `ValidateOnStart`.
- `src/TaskFlow.API/Health/` — `HealthCheckNames.cs`، `HealthEndpointPaths.cs`، `DatabaseReadinessHealthCheck.cs`،
  `HealthResponseWriter.cs`، `HealthServiceCollectionExtensions.cs`.
- `compose.yaml` — Compose توسعه با نام/volume/پورت ایزوله.
- `tests/TaskFlow.API.Tests/Phase12/` — پنج فایل تست (۲۳ کیس):
  `Phase12ConfigurationStartupTests.cs`، `Phase12ErrorContractApiTests.cs`، `Phase12LoggingRedactionTests.cs`،
  `Phase12HealthApiTests.cs`، `Phase12MigrationTests.cs`.
- `docs/phase12-deliverables.fa.md`، `docs/operations-runbook.fa.md`،
  `docs/requests/phase12-final-demo.http`، `docs/adr/0015-phase12-production-readiness.md`.

**تغییرنکرده (عمداً):** `Directory.Packages.props` و lock fileها (بدون بستهٔ NuGet جدید)، migrationها و schema،
`Dockerfile` و `.dockerignore`، `.gitignore`، قرارداد عمومی API، مدل مجوز.

## ۳. جدول شکاف و پوشش الزامات فاز ۱۲

| الزام | وضعیت | شاهد | مسئول |
|---|---|---|---|
| اعتبارسنجی startup برای SQL/JWT بدون افشای مقدار | موجود/تکمیل | `ConnectionStringGuard` + `ValidateOnStart`؛ ۹ کیس `Phase12ConfigurationStartupTests` | A |
| حالت سالم و عدم اشتباه قطعی موقت با پیکربندی نامعتبر | جدید | `Valid_but_unreachable_connection_string_starts_in_production`، `Healthy_configuration_starts` | A |
| ۵۰۰ عمومی در Production + تطبیق traceId با لاگ | تکمیل | `Phase12ErrorContractApiTests` (۵ کیس، شامل مسیر واقعی pipeline و لاگ Production) | A |
| لاگ ساخت‌یافته (route template/status/duration/traceId) | موجود/آزمون | `RequestLoggingMiddleware` + تست واحد | A |
| عدم نشت رمز/توکن/کوکی/CSRF/challenge/کد 2FA/ایمیل/رمز SQL | جدید | `Phase12LoggingRedactionTests` روی میزبان SQL واقعی | A |
| عدم PII اپراتور (نام کاربر/ماشین) در لاگ و AuditLogs | جدید | traceId تصادفی CLI + حذف `Operator=` + assert در `Phase10EmergencyRecoveryCliTests` | هماهنگ‌کننده |
| جدایی audit از لاگ تشخیصی و پایداری رخداد موفق/ردشده | موجود/آزمون | `AuditLogWriter` + تست redaction | A |
| مشاهدهٔ latency/5xx/ورود ناموفق/lockout/403/reuse | موجود/مستند | لاگ درخواست + AuditLogs؛ بخش ۵ و runbook | هماهنگ‌کننده |
| Health liveness/readiness حداقلی و عمومی | جدید | `src/TaskFlow.API/Health/*` + `Phase12HealthApiTests` (۴ کیس) | B |
| migration از صفر، idempotent و حفظ داده | جدید | `Phase12MigrationTests` (۳ کیس) + `has-pending-model-changes` | B |
| Dockerfile non-root و context بدون اسرار | موجود/تأیید | `docker run ... id -u` = 1654؛ `docker history` بدون راز | هماهنگ‌کننده |
| Compose توسعه (SQL، volume، DNS، health، migration) | جدید | `compose.yaml` + smoke واقعی (بخش ۷) | B/هماهنگ‌کننده |
| قطع/بازیابی SQL: liveness سالم، readiness ناموفق/بازیابی | جدید | probe container + compose smoke | هماهنگ‌کننده |
| CI سازگار با گیت‌های مصوب | تکمیل حداقلی | گام `compose config` در `docker-build` | هماهنگ‌کننده |
| Runbook عملیات/rollout/backup/rollback | جدید | `docs/operations-runbook.fa.md` | هماهنگ‌کننده |
| README/Architecture/ADR/دموی نهایی | جدید | بخش‌های ۴ و ۱۱ و فایل‌های مستند | هماهنگ‌کننده |

## ۴. پیکربندی و اسرار

- **منابع و تقدم:** `appsettings.json` (غیرحساس) ← `appsettings.{Environment}.json` ← User Secrets (فقط
  Development) ← متغیرهای محیطی (`__` به‌جای `:`) ← secret store محیط عملیاتی. `.env` را برنامه خودکار نمی‌خواند؛
  فقط `compose.yaml` آن را برای interpolation می‌خواند.
- **کلیدهای حیاتی:** `ConnectionStrings:TaskFlow`، `Jwt:*` (Issuer/Audience/ActiveKeyId/SigningKeys)،
  `RefreshCookie:*`، `Cors:AllowedOrigins`، `Rbac:MaxGrantLifetimeDays`، `SessionCleanup:*`، `DataProtection:KeysPath`.
- **اعتبارسنجی startup:** `ConnectionStringGuard` (نبود/خالی/نامعتبر/AttachDbFilename) + `JwtOptionsValidator` +
  `RefreshOptionsValidator` + `SessionCleanupOptionsValidator` + `RefreshCookieOptionsValidator` +
  `CorsOptionsValidator` همگی با `ValidateOnStart` یا در ثبت DI پیش از پذیرش درخواست اجرا می‌شوند. پیام خطا فقط
  نام کلید را می‌گوید، نه مقدار را.
- **تعویض امن اسرار:** کلیدهای امضا در secret store/متغیر محیطی؛ برای چرخش در یک تغییر پیکربندی، کلید جدید را با
  `IsActive=true` اضافه، `IsActive` کلید قبلی را `false` و `ActiveKeyId` را به `Kid` کلید جدید تغییر دهید و کلید
  عمومی قبلی را برای اعتبارسنجی توکن‌های صادرشده نگه دارید (بدون commit کلید). رمز SQL فقط در secret store/`.env`
  محلی. نمونه‌ها در `.env.example` فقط placeholder هستند. `docker compose config` بدون `--quiet` مقادیر
  interpolateشده را چاپ می‌کند؛ فقط `--quiet` را اجرا کنید.

## ۵. لاگ، خطا، پایش و audit

- **مسیر خطا:** `RequestLoggingMiddleware` → `ExceptionHandlingMiddleware` → ... → `MapControllers`؛ خطای
  کنترل‌شدهٔ ۵۰۰ در Production فقط `application/problem+json` با `code=server.error` و `traceId` برمی‌گرداند.
- **لاگ ساخت‌یافته:** یک خط Information برای هر درخواست: متد، route template، status، elapsed ms و traceId؛
  بدون header/query/body/connection string.
- **مشاهدهٔ عملیاتی (بدون برچسب حساس):**
  - latency و 5xx و رد دسترسی (۴۰۳): از خط `HTTP ... responded {status} in {ms}` لاگ درخواست.
  - ورود ناموفق، lockout، رد چالش 2FA، مصرف recovery code، refresh reuse: ردیف‌های `AuditLogs` با
    `Action`/`Outcome`/`TraceId` (مثلاً `auth.login.failed`، `auth.account.locked`،
    `session.refresh.reuse_detected`، `authorization.denied`).
  - تطبیق رخداد با درخواست: `traceId` پاسخ problem با `TraceId` لاگ/audit.
- **جدایی audit:** `AuditLogs` فقط‌افزودنی (trigger) و جدا از لاگ تشخیصی؛ موفق هم‌تراکنش، ردشده مستقل.

## ۶. SQL و migration

- **ایزولاسیون:** فقط یک SQL Server موقتِ همین اجرا (`taskflow-phase12-sql` روی `127.0.0.1:14330` با volume
  اختصاصی) و DBهای `TaskFlow_Tests*`/`TaskFlow_Smoke_p12`؛ هیچ DB/container موجود دیگری لمس نشد.
- **migrationها:** آخرین migration `20261223150827_AddPhase10ReplayRing` است؛ فاز ۱۲ schema را تغییر نداد و
  migration صوری ساخته نشد. `dotnet ef migrations has-pending-model-changes` → «No changes have been made to the
  model since the last migration».
- **آزمون‌ها:** `Phase12MigrationTests` روی DB تازه: migrate از صفر (همهٔ migrationها اعمال شد، آخرین migration
  `20261223150827_AddPhase10ReplayRing`، بدون pending، جدول‌های کلیدی موجود)، اجرای دوباره بی‌اثر، و حفظ دادهٔ
  seedشده (کاربر/پروژه/عضو/کار) و تاریخچهٔ migration. شمارش ۸ ردیف `__EFMigrationsHistory` در smoke واقعی Compose
  مشاهده شد (بخش ۷)؛ تست تعداد را hardcode نمی‌کند تا با migrationهای آینده نشکند.
- **backup/restore/rollback:** در `docs/operations-runbook.fa.md` (تمرین محلی، بدون اجرای rollback مخرب).

## ۷. Docker، Compose و سلامت

- **Dockerfile (بدون تغییر):** چندمرحله‌ای، `sdk:10.0.405` برای publish و `aspnet:10.0.16` برای اجرا، `USER $APP_UID`.
  ساخت محلی با legacy builder موفق: `taskflow-api:phase12`؛ `docker run --rm --entrypoint id ... -u` = `1654`؛
  `docker history` هیچ راز/کلیدی نشان نداد.
- **probe ایزوله (image نهایی، Production، DB غیرقابل‌دسترس):** `GET /health/live` → `200 {"status":"Healthy"}`،
  `GET /health/ready` → `503`.
- **Compose (`compose.yaml`):** پروژهٔ `taskflow-dev`، `sqlserver` (image pinned `2022-CU28-GDR1-ubuntu-22.04`،
  `127.0.0.1:14331:1433`، volume با کلید Compose `taskflow-dev-sql-data` → نام واقعی
  `taskflow-dev_taskflow-dev-sql-data`، healthcheck با sqlcmd)، `api` (build از
  `Dockerfile`، `127.0.0.1:18080:8080`، `depends_on: service_healthy`، `ConnectionStrings__TaskFlow` با DNS
  `sqlserver,1433`، `Database__MigrateOnStartup=true` تک‌نمونه در Development، healthcheck روی `/health/ready`).
- **نتیجهٔ smoke واقعی:** هر دو سرویس healthy؛ `/health/live` و `/health/ready` = ۲۰۰؛ `id -u` = 1654؛
  `__EFMigrationsHistory` = ۸ ردیف؛ پس از `docker compose restart sqlserver` همان ۸ ردیف باقی ماند؛ پس از
  `docker stop` SQL، `live` = ۲۰۰ و `ready` = ۵۰۳؛ پس از `start` و healthy شدن، `ready` = ۲۰۰. سپس فقط
  containerها/network حذف شدند (`docker compose down` بدون `-v`) و volume برای بازبینی باقی ماند.
- **محدودیت:** Compose روی HTTP لوپ‌بک است؛ کوکی `Secure` فقط روی HTTPS کار می‌کند (smoke امنیتی روی HTTPS جدا انجام شد).

## ۸. CI و عملیات

- **CI:** سه job موجود (`build-test`، `docker-build`، `secret-scan`) دست‌نخورده؛ فقط گام «Validate compose
  configuration» به `docker-build` افزوده شد (با placeholder env، بدون secret جدید، بدون CD).
- **Runbook:** `docs/operations-runbook.fa.md` شامل پیش‌بررسی، پشتیبان‌گیری/بازیابی، ترتیب migration و rollout،
  smoke، پایش، معیار توقف (پیشنهادی، نه مصوب) و تصمیم بازگشت.
- **CI شاخهٔ جدید:** `NOT RUN — awaiting owner authorization` (push ممنوع).

## ۹. شمار تست‌ها قبل و بعد (به تفکیک پروژه)

| پروژه | Baseline (develop تمیز) | نهایی | افزوده |
|---|---|---|---|
| TaskFlow.Architecture.Tests | 11 | 11 | 0 |
| TaskFlow.Domain.Tests | 143 | 143 | 0 |
| TaskFlow.Application.Tests | 989 | 989 | 0 |
| TaskFlow.API.Tests | 400 | 423 | +23 |
| **جمع** | **1543** | **1566** | **+23** |

تفکیک ۲۳ کیس جدید API: config startup ۹ (۶ Fact + ۱ Theory×۳)، error contract ۵ (شامل لاگ Production و تطبیق
traceId پاسخ با لاگ)، logging redaction ۲، health ۴، migration ۳.

## ۱۰. گیت‌ها: فرمان، خروج، زمان، نتیجه

| گیت | فرمان | Exit | زمان | نتیجه |
|---|---|---|---|---|
| SDK | `dotnet --version` | 0 | — | `10.0.405` |
| Tool restore | `dotnet tool restore` | 0 | ~18s | dotnet-ef 10.0.16 |
| Locked restore | `dotnet restore TaskFlow.sln --locked-mode` | 0 | 4.6s | موفق |
| Build Release | `dotnet build TaskFlow.sln -c Release --no-restore` | 0 | 14s | 0 warn / 0 err |
| Full test suite (baseline) | `dotnet test TaskFlow.sln -c Release --no-build --no-restore` | 0 | 152s | 1543 pass / 0 fail / 0 skip |
| Full test suite (پیش از اصلاحات بازبینی) | همان | 0 | 146s | 1565 pass / 0 fail / 0 skip |
| Format | `dotnet format TaskFlow.sln --verify-no-changes --no-restore` | 0 | 19s | بدون تغییر |
| Migration validation | `dotnet ef migrations has-pending-model-changes ... --no-build` | 0 | ~5s | No pending model changes |
| Vulnerability scan | `dotnet package list --project TaskFlow.sln --vulnerable --include-transitive` | 0 | 49s | هیچ بستهٔ آسیب‌پذیری یافت نشد (۸ پروژه) |
| Secret scan | `gitleaks detect --no-git --source . --config .gitleaks.toml --redact --verbose` | 0 | 29s | no leaks found (~7.45 MB شامل untracked) |
| Docker build | `DOCKER_BUILDKIT=0 docker build -t taskflow-api:phase12 .` | 0 | 22s | موفق؛ uid 1654 |
| Compose config | `docker compose -f compose.yaml config --quiet` | 0 | <1s | معتبر |
| Compose smoke | `docker compose up -d` / restart / SQL down-up / `down` | 0 | ~60s | healthy؛ live 200 / ready 503→200؛ ۸ migration پایدار |
| HTTPS demo | هارنس موقت خارج از مخزن | 0 | 9s | 30/30 PASS |
| CI شاخهٔ جدید | GitHub Actions | — | — | **NOT RUN — awaiting owner authorization** |

**پس از اصلاحات بازبینی C و D (کد و تست تغییر کرد):**

| گیت | فرمان | Exit | زمان | نتیجه |
|---|---|---|---|---|
| Build افزایشی | `dotnet build TaskFlow.sln -c Release --no-restore` | 0 | 3.4s | 0 warn / 0 err |
| تست‌های متأثر | `dotnet test tests/TaskFlow.API.Tests ... --filter "Phase12\|Phase10EmergencyRecovery\|SessionCleanup"` | 0 | 33s | 49 pass / 0 fail |
| Full test suite (نهایی) | `dotnet test TaskFlow.sln -c Release --no-build --no-restore` | 0 | 145s | **1566 pass** / 0 fail / 0 skip (API 423) |
| Format | `dotnet format TaskFlow.sln --verify-no-changes --no-restore` | 0 | 15s | بدون تغییر |
| `git diff --check` | — | 0 | <1s | بدون خطای فاصله |

## ۱۱. دموی نهایی HTTPS (۳۰/۳۰ PASS)

- **روش:** هارنس موقت خارج از مخزن (`%TEMP%\tf-p12-demo\runner`) که `TaskFlow.API.dll` را با Kestrel روی
  `https://127.0.0.1:7444` (گواهی self-signed موقت + کلید RSA تستی JWT) روی DB ایزولهٔ `TaskFlow_Smoke_p12`
  (migration واقعی) اجرا کرد. چهار کاربر (Admin، ProjectManager، Employee A/B) با هش رمز واقعی seed شدند.
  نمونهٔ درخواست‌های بازتولیدپذیر برای بازبین `docs/requests/phase12-final-demo.http` با `@baseUrl =
  https://localhost:7444` است؛ دستور اجرای Kestrel با گواهی توسعهٔ `localhost` در README («دموی نهایی فاز ۱۲»)
  آمده است (همان API، همان HTTPS؛ فقط نام میزبان/گواهی موقت تفاوت دارد).
- **سناریوهای PASS:** health live/ready؛ ورود Admin → `requiresEnrollment` → enroll/begin → TOTP →
  enroll/confirm (2FA طبق policy)؛ claims توکن (`sub/jti/access_version/sid/iss/aud/role`) و `/api/me`؛ ساخت
  پروژه/عضو/کار؛ فهرست محدود Employee A (`totalCount=1`)؛ خواندن کار خود + ETag؛ تغییر وضعیت کار خود ۲۰۴؛
  تعارض نسخه با ETag کهنه ۴۱۲ `task.version_mismatch`؛ تغییر کار همکار ۴۰۳ `resource.forbidden` + اثبات DB که
  `taskB` همچنان `Todo`؛ ناشناس ۴۰۱؛ پروژهٔ ناموجود/غیرعضو ۴۰۴ `project.not_found`؛ چرخش refresh و تغییر کوکی؛
  reuse کوکی قدیمی ۴۰۱ و ابطال خانواده (کوکی جانشین هم ۴۰۱)؛ logout ۲۰۴ و ۴۰۱ شدن access token قبلی؛ رمز غلط
  ۴۰۱ `auth.denied` با `traceId` منطبق بر ردیف audit `auth.login.failed`؛ وجود ردیف audit
  `session.refresh.reuse_detected`.
- **پاک‌سازی:** DB موقت `TaskFlow_Smoke_p12` پس از اجرا حذف شد؛ هیچ DB موجودی لمس نشد.

## ۱۲. عامل‌ها و نظر بازبینان

- **نویسنده A** (`01a2aaaf-44ec-75b0-8166-5c0d961204d6`، Dalton): `ConnectionStringGuard`، `ConnectionStringOptionsValidator`،
  `DependencyInjection` و سه فایل تست config/error/logging (۱۵ کیس اولیه + ۱ کیس Production-log در بازبینی = ۱۶).
- **نویسنده B** (`01a2aaaf-b85f-78e1-87b2-9ba5a6296abd`، Meitner): `src/TaskFlow.API/Health/*`، `compose.yaml` و
  دو فایل تست health/migration (۷ کیس).
- **هماهنگ‌کننده:** `Program.cs`، `.github/workflows/ci.yml`، `.env.example`، README، Architecture، runbook، ADR،
  درخواست‌ها، همهٔ اجراهای سنگین و دموی HTTPS.
- **بازبین C (امنیت/معماری، فقط‌خواندنی، `01a2aaf0-9ab5-7991-9b09-7597ef4e50df`):** دور اول **CHANGES REQUIRED**.
  تأیید کرد: اعتبارسنجی startup نحوی و بدون افشای مقدار، قرارداد ۵۰۰، سلامت حداقلی، Compose ایزوله، CI حداقلی،
  نبود تغییر schema/package/قرارداد و آمارهٔ تست. یافته‌ها: (۱) High — PII اپراتور (`user@machine`) در لاگ
  `EmergencyRecoveryService` و traceId `cli:user@machine` در `Program.cs`؛ (۲) High — لاگ شیء خام exception در
  `ExceptionHandlingMiddleware` (و مسیرهای cleanup/audit) و پوشش‌ندادن آن در تست؛ (۳) Medium — تست redaction رمز
  واقعی کاربر، CSRF، challenge token و رمز SQL را پوشش نمی‌داد؛ (۴) Low/Medium — تست مسیر واقعی ۵۰۰ تطابق
  traceId پاسخ با لاگ را assert نمی‌کرد؛ (۵) Low — ادعای بیش‌ازحد runbook دربارهٔ خروجی Compose.
- **بازبین D (README/Docker/شواهد، فقط‌خواندنی، `01a2aaf0-d5db-7762-8a76-a6501a3f2d82`):** دور اول
  **CHANGES REQUIRED**. تأیید کرد: شمارش تست از source، لینک‌های نسبی، متغیرهای `.env.example`، ایزوله بودن
  Compose و نبود ارجاع به کانتینر/volume بی‌ربط. یافته‌ها: (۱) High — `.http` خودکفا نبود (عضو/کار B و ETag آن
  نبود)؛ (۲) High — گام ۲۰ با `projectP` عضوشده ۴۰۴ نمی‌دهد؛ (۳) High — ترتیب README اجرای محلی، راه‌اندازی JWT
  را جا انداخته بود؛ (۴) High — دموی HTTPS از README بازتولیدپذیر نبود و baseUrl ناهم‌خوان بود؛ (۵) High —
  رویهٔ چرخش کلید در runbook با validator ناسازگار بود؛ (۶) Medium — ادعای خروجی بدون راز Compose؛ (۷) Medium —
  نتایج بازبینان ثبت نشده بود؛ (۸) Medium — درخواست‌های refresh/logout کوکی CSRF نداشتند؛ (۹) Low — نام volume
  ناهم‌خوان؛ (۱۰) Low — fallback ساخت Docker در README نبود؛ (۱۱) Low — ادعای شمارش migration در تست assert نمی‌شد.

**رفع یافته‌ها (کد و تست تغییر کرد؛ اجرای کامل مجدد انجام شد):**

- **PII:** `BuildCliAuditTraceId` → `cli:<guid>` تصادفی (بدون `using TaskFlow.Domain.Audit`)؛ حذف `Operator=` و
  `OperatorIdentity` از `EmergencyRecoveryService`؛ assert الگوی `^cli:[0-9a-f]{32}$` و نبود نام کاربر/ماشین در
  `Phase10EmergencyRecoveryCliTests`.
- **لاگ exception:** در Production فقط `ExceptionType` و traceId در `ExceptionHandlingMiddleware`،
  `SessionCleanupHostedService` و `AuditLogWriter`؛ حذف `ex.Message` از `SessionCleanupService`. تست واحد حالت
  Production + تست مسیر واقعی با ضبط `ILoggerProvider` (تطابق traceId پاسخ/لاگ و نبود SQL/رمز/ایمیل/stack در لاگ).
- **پوشش redaction:** افزودن `TestUsers.Password`، رمز SQL جدا (از `SqlConnectionStringBuilder`)، CSRF token و
  کوکی `__Secure-tf_csrf`، challenge tokenها و CSRF نشست به `longSecrets`.
- **مستندات:** `.http` بازنویسی شد (۱۰a/۱۰b، ۱۱a/۱۱b، ۱۷a/۱۷b، `unknownProjectId`، `csrfCookie` در ۴–۶، ۸، ۱۲،
  ۲۱–۲۴ و ۲۶، `@baseUrl = https://localhost:7444`)؛ README (پیش‌نیاز JWT، دستور HTTPS با dev-cert، نام volume، fallback
  BuildKit، شمارش ۱۵۶۶)؛ runbook (چرخش کلید، هشدار `compose config`، نام volume)؛ ADR 0015 (نام volume)؛
  Architecture (۱۵۶۶)؛ ادعای شمارش migration اصلاح شد.
- **دور دوم (بازبینی همان دو بازبین روی نواحی متأثر):**
  - **بازبین C: PASS.** هر ۵ یافته حل شد (با file:line)؛ تنها یک مشاهدهٔ Low غیرمسدودکننده: اگر در Production
    `context.RequestServices` به‌طور غیرمنتظره `null` باشد، شاخهٔ `else` استثنای خام را لاگ می‌کند؛ در خط لولهٔ
    واقعی ASP.NET Core این حالت رخ نمی‌دهد (RequestServices پیش از میدل‌ورها تنظیم می‌شود). اقدامی لازم نشد.
  - **بازبین D: CHANGES REQUIRED** با ۴ مورد: (۱) Medium — کوکی CSRF در گام‌های login/2FA/wrong-password
    `.http` هم لازم است؛ (۲) Medium — دستور seed چهار کاربر دمو در README نبود؛ (۳) Low/Medium — شمارش تست‌های
    نویسنده A (۱۵ → ۱۶)؛ (۴) Low — دو ردیف «Full test suite (نهایی)» با ۱۵۶۵ و ۱۵۶۶ (ردیف اول باید «پیش از
    اصلاحات» برچسب بخورد).
  - **رفع ۴ مورد (فقط مستندات؛ بدون تغییر کد):** افزودن `Cookie: __Secure-tf_csrf={{csrfCookie}}` به گام‌های
    ۴، ۵، ۶، ۸، ۱۲ و ۲۶ `.http`؛ افزودن بخش «آماده‌سازی چهار کاربر دمو» به README (ثبت‌نام/تأیید ایمیل،
    `--bootstrap-superadmin`، تخصیص نقش با `PUT /api/admin/users/{userId}/roles/{roleId}`، خواندن `userId` از
    `GET /api/me`)؛ اصلاح شمارش نویسنده A به ۱۶؛ برچسب «پیش از اصلاحات بازبینی» برای ردیف ۱۵۶۵.
- **دور سوم (تأیید موردهای مستنداتی توسط بازبین D):** سه مورد تأیید شد (CSRF cookie در همهٔ POSTهای کوکی‌محور،
  شمارش نویسنده A، برچسب ردیف ۱۵۶۵) و دستور seed دو اصلاح لازم داشت: (۱) Medium — برداشتن
  `userId` از `GET /api/me` باید پیش از تخصیص نقش بیاید (چون `register` فقط `202` بدون بدنه است و لیست کاربر
  وجود ندارد)؛ (۲) Low/Medium — Bootstrap فقط نقش `SuperAdmin` می‌دهد و تغییر نقش خودِ کاربر ممنوع است
  (`rbac.self_operation`)، پس انتظار گام ۷ `.http` باید `roles: ["SuperAdmin", ...]` باشد.
  **رفع (فقط مستندات):** ترتیب مراحل README اصلاح شد (۲ Bootstrap → ۳ ورود و برداشتن `userId` از `/api/me` →
  ۴ تخصیص نقش) و توضیح `SuperAdmin`/`rbac.self_operation` اضافه شد؛ گام ۷ `.http` به `["SuperAdmin", ...]`
  تغییر کرد. **دور چهارم (تأیید نهایی بازبین D):** هر دو مورد و §۱۲ تأیید شد؛ **PASS**.
  **حکم نهایی بازبینان: C = PASS (دور دوم)، D = PASS (دور چهارم).** (اصلاحات دورهای ۳ و ۴ فقط مستندات بود و
  کد/تست را تغییر نداد.)

## ۱۳. شکاف‌های باقی‌مانده

- CI شاخهٔ جدید اجرا نشد (push ممنوع).
- Compose روی HTTP است؛ جریان کوکی refresh نیازمند HTTPS است (smoke امنیتی روی HTTPS جدا انجام شد).
- دموی HTTPS محلی به گواهی توسعهٔ `localhost` (`dotnet dev-certs https --trust`) و paste دستی مقادیر در `.http`
  نیاز دارد؛ هارنس خودکار شاهد خارج از مخزن بود و در مخزن commit نشد.
- `Database__MigrateOnStartup=true` در Compose فقط برای تک‌نمونهٔ Development امن است؛ Production باید migration
  یک‌بارهٔ کنترل‌شده داشته باشد (runbook).
- Frontend و Deployment/CD خارج از دامنه‌اند.

## ۱۴. فایل‌ها و Git status

```text
## feature/phase12-production-readiness...origin/develop
 M .env.example
 M .github/workflows/ci.yml
 M README.md
 M docs/Architecture.fa.md
 M src/TaskFlow.API/Middleware/ExceptionHandlingMiddleware.cs
 M src/TaskFlow.API/Program.cs
 M src/TaskFlow.Infrastructure/Audit/AuditLogWriter.cs
 M src/TaskFlow.Infrastructure/DependencyInjection.cs
 M src/TaskFlow.Infrastructure/Identity/EmergencyRecoveryService.cs
 M src/TaskFlow.Infrastructure/Identity/SessionCleanupHostedService.cs
 M src/TaskFlow.Infrastructure/Identity/SessionCleanupService.cs
 M tests/TaskFlow.API.Tests/Phase10/Phase10EmergencyRecoveryCliTests.cs
?? compose.yaml
?? docs/adr/0015-phase12-production-readiness.md
?? docs/operations-runbook.fa.md
?? docs/phase12-deliverables.fa.md
?? docs/requests/phase12-final-demo.http
?? src/TaskFlow.API/Health/
?? src/TaskFlow.Infrastructure/Security/ConnectionStringGuard.cs
?? src/TaskFlow.Infrastructure/Security/ConnectionStringOptionsValidator.cs
?? tests/TaskFlow.API.Tests/Phase12/
```

همه unstaged هستند؛ هیچ فایل خصوصی/AGENTS در index نیست.

## ۱۵. پیشنهاد گروه‌بندی Conventional Commits (فقط پیشنهاد)

1. `feat(config): validate sql connection string at startup without echoing its value`
2. `feat(health): add liveness and database readiness endpoints`
3. `fix(logging): keep operator pii and raw exception text out of production logs and audit`
4. `test(phase12): cover startup config, error contract, log redaction, health and migrations`
5. `build(docker): add isolated development compose stack and validate it in ci`
6. `docs(phase12): add production readiness deliverables, runbook and final demo`

## ۱۶. منابع موقت باقی‌مانده و پرهزینه‌ترین مرحله

- **منابع موقت:** container `taskflow-phase12-sql` (پورت `127.0.0.1:14330`، volume `taskflow-phase12-sql-data`)،
  volume `taskflow-dev_taskflow-dev-sql-data` (از compose smoke)، LocalDB instance `TaskFlowPhase12` (بی‌استفاده)،
  imageهای `taskflow-api:phase12` و `taskflow-dev-api:latest`، پوشهٔ `%TEMP%\tf-p12-demo` (هارنس/کلید موقت).
  هیچ volume/DB دیگری حذف یا دستکاری نشد.
- **پرهزینه‌ترین مرحله:** suite یکپارچهٔ API (~۱۴۲ ثانیه از ۱۴۵ ثانیهٔ کل suite) به‌دلیل ساخت مکرر سناریو/SQL.

## ۱۷. روش اجرای سریع

```sh
dotnet restore TaskFlow.sln --locked-mode
dotnet build TaskFlow.sln -c Release --no-restore
dotnet test TaskFlow.sln -c Release --no-build --no-restore
dotnet format TaskFlow.sln --verify-no-changes --no-restore
dotnet tool restore
dotnet ef migrations has-pending-model-changes --project src/TaskFlow.Infrastructure --startup-project src/TaskFlow.API --configuration Release --no-build
dotnet package list --project TaskFlow.sln --vulnerable --include-transitive
```

اجرای فقط دستهٔ فاز ۱۲ (با SQL ایزولهٔ همین اجرا):

```sh
dotnet test tests/TaskFlow.API.Tests/TaskFlow.API.Tests.csproj -c Release --no-build --no-restore --filter "FullyQualifiedName~Phase12"
```

نمونهٔ درخواست‌ها: `docs/requests/phase12-final-demo.http`؛ راهنمای عملیات: `docs/operations-runbook.fa.md`.

## ۱۸. وضعیت نهایی

PHASE 12 — VERIFIED LOCALLY, AWAITING OWNER REVIEW
