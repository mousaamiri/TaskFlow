# ADR 0015 — آمادگی تولید: اعتبارسنجی پیکربندی در startup، endpointهای سلامت و Compose توسعه

- **وضعیت:** پیشنهادی برای بازبینی مالک (همراه با تحویل فاز ۱۲)
- **تاریخ:** 2026-12-25
- **دامنه:** `TaskFlow.Infrastructure`، `TaskFlow.API`، `compose.yaml`، `.github/workflows/ci.yml`

## مسئله

برای اینکه بازبین بتواند در محیط تازه API و SQL Server را راه‌اندازی کند و رفتار امن را ببیند، سه شکاف وجود داشت:

1. نبود/نامعتبر بودن `ConnectionStrings:TaskFlow` فقط به‌صورت یک استثنای ثبت‌شده در `AddInfrastructure` بررسی
   می‌شد و اعتبارسنجی نحوی (سرور/DB/AttachDbFilename) نداشت.
2. endpoint عمومی سلامت وجود نداشت تا liveness (زنده بودن فرایند) از readiness (اتصال DB) جدا شود.
3. Compose توسعه‌ای برای API + SQL Server با volume پایدار، service DNS و health check وجود نداشت.

## گزینه‌ها

- **اعتبارسنجی اتصال:** (الف) بررسی اتصال واقعی در startup؛ (ب) اعتبارسنجی نحوی در زمان ثبت DI؛ (ج) اعتبارسنجی
  نحوی با `IValidateOptions` + `ValidateOnStart`.
- **Health:** (الف) افزودن بستهٔ `Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore`؛ (ب) پیاده‌سازی
  `IHealthCheck` سفارشی روی `TaskFlowDbContext` بدون بستهٔ جدید.
- **Compose:** (الف) استفاده از container/volume موجود؛ (ب) پروژهٔ ایزولهٔ `taskflow-dev` با پورت/volume مجزا و
  migration تک‌نمونه در Development.

## تصمیم

1. **اعتبارسنجی نحوی در startup:** `ConnectionStringGuard` + `ConnectionStringOptionsValidator` با `ValidateOnStart`
   (و guard دفاعی هنگام ساخت DbContext). فقط نبود/خالی/نامعتبر/AttachDbFilename رد می‌شود؛ **اتصال واقعی بررسی
   نمی‌شود** تا قطعی موقت DB با پیکربندی نامعتبر اشتباه نشود. پیام خطا فقط نام کلید را می‌گوید.
2. **Health سفارشی بدون بستهٔ جدید:** `DatabaseReadinessHealthCheck` با `SELECT 1` و timeout 5 ثانیه؛
   `/health/live` بدون DB و `/health/ready` وابسته به DB؛ هر دو `AllowAnonymous` و با بدنهٔ حداقلی
   `{"status":"Healthy"|"Unhealthy"}` و بدون افشای connection string/SQL/سرور/استثنا.
3. **Compose ایزوله:** `compose.yaml` با `name: taskflow-dev`، SQL روی `127.0.0.1:14331` با volume (کلید Compose:
   `taskflow-dev-sql-data`؛ نام واقعی Docker: `taskflow-dev_taskflow-dev-sql-data`)، API روی `127.0.0.1:18080`،
   `depends_on: service_healthy`، DNS سرویس `sqlserver,1433`،
   و `Database__MigrateOnStartup=true` فقط برای تک‌نمونهٔ Development. اسرار فقط از متغیرهای محیطی/`.env` محلی.
4. **CI حداقلی:** فقط گام `docker compose -f compose.yaml config --quiet` به `docker-build` افزوده شد؛ بدون CD،
   بدون secret جدید و بدون حذف/تضعیف checks.

## پیامدها

- **مثبت:** پیکربندی نامعتبر پیش از پذیرش درخواست متوقف می‌شود؛ liveness/readiness قابل پایش و بدون افشا؛ محیط
  توسعهٔ تکرارپذیر؛ بدون وابستگی NuGet جدید یا تغییر schema/قرارداد عمومی.
- **منفی/محدودیت:** Compose روی HTTP است (کوکی `Secure` فقط روی HTTPS)؛ migration خودکار startup فقط برای
  تک‌نمونهٔ Development امن است و Production به migration یک‌بارهٔ کنترل‌شده نیاز دارد (runbook)؛ اعتبارسنجی نحوی
  اتصال واقعی را تضمین نمی‌کند و این وظیفهٔ readiness است.
