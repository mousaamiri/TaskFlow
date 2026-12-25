# TaskFlow | راهنمای عملیات (Operations Runbook)

این راهنما برای اجرای محلی و آماده‌سازی انتشار است. هیچ استقرار واقعی، CD یا دسترسی به محیط تولید در این فاز
انجام نمی‌شود. آستانه‌های پیشنهادی باید توسط مالک تصویب شوند.

## ۱. پیش‌نیازها و نسخه‌های سازگار

- SDK `10.0.405` (باند `10.0.4xx`، مطابق `global.json`)، هدف `net10.0`/C# 14.
- SQL Server 2022 (container یا LocalDB) و ابزار محلی `dotnet-ef 10.0.16` (`dotnet tool restore`).
- Docker `29.10.1` و Docker Compose `v5.8.1` برای اجرای کانتینری محلی.
- نسخهٔ سازگار برنامه و schema: آخرین migration `20261223150827_AddPhase10ReplayRing` (نسخهٔ `v0.11.0`).
  rollback برنامه فقط با schema سازگار مجاز است.

## ۲. پیکربندی و اسرار

- منابع به ترتیب تقدم: `appsettings.json` → `appsettings.{Environment}.json` → User Secrets (Development) →
  متغیرهای محیطی (`__` به‌جای `:`) → secret store محیط عملیاتی.
- کلیدهای حیاتی: `ConnectionStrings:TaskFlow`، `Jwt:*` (از جمله `Jwt:SigningKeys:0:*` و `Jwt:ActiveKeyId`)،
  `RefreshCookie:*`، `Cors:AllowedOrigins`، `Rbac:MaxGrantLifetimeDays`، `SessionCleanup:*`،
  `DataProtection:KeysPath`.
- **اعتبارسنجی startup:** نبود/نامعتبر بودن connection string یا گزینه‌های JWT برنامه را پیش از پذیرش درخواست
  متوقف می‌کند و پیام خطا فقط نام کلید را می‌گوید. سرور موقتاً غیرقابل‌دسترس باعث شکست startup نمی‌شود (readiness
  آن را نشان می‌دهد).
- **تعویض امن اسرار:** کلید امضا را در secret store/متغیر محیطی نگه دارید. برای چرخش در **یک تغییر پیکربندی**:
  کلید جدید را با `IsActive=true` اضافه کنید، `IsActive` کلید قبلی را `false` کنید و `ActiveKeyId` را به `Kid`
  کلید جدید تغییر دهید؛ کلید عمومی قبلی را برای اعتبارسنجی توکن‌های صادرشده نگه دارید. (`JwtOptionsValidator`
  دقیقاً یک کلید فعال با `Kid` برابر `ActiveKeyId` می‌خواهد؛ اگر کلید جدید `IsActive=false` بماند یا `ActiveKeyId`
  هم‌زمان جابه‌جا نشود، startup متوقف می‌شود.) رمز SQL و کلید خصوصی هرگز در repo، لاگ یا گزارش قرار نمی‌گیرند.
  `.env.example` فقط placeholder دارد. توجه: `docker compose config` بدون `--quiet` مقادیر interpolateشده (از جمله
  رمز SQL و کلید خصوصی) را چاپ می‌کند؛ فقط `docker compose config --quiet` را اجرا کنید و خروجی config را به
  اشتراک نگذارید.

## ۳. پیش‌بررسی (Pre-flight)

```sh
dotnet --version
dotnet tool restore
dotnet restore TaskFlow.sln --locked-mode
dotnet build TaskFlow.sln -c Release --no-restore
dotnet test TaskFlow.sln -c Release --no-build --no-restore
dotnet format TaskFlow.sln --verify-no-changes --no-restore
dotnet ef migrations has-pending-model-changes --project src/TaskFlow.Infrastructure --startup-project src/TaskFlow.API --configuration Release --no-build
dotnet package list --project TaskFlow.sln --vulnerable --include-transitive
```

پیش از هر اجرای متصل به DB: instance/نام DB/دسترسی محدود را تأیید کنید. آزمون‌ها فقط روی DB ایزولهٔ
`TaskFlow_Tests` و instance موقتِ همین اجرا مجازند؛ هیچ DB موجودی reset یا خالی نمی‌شود.

## ۴. پشتیبان‌گیری و بازیابی (Backup / Restore)

- **پشتیبان منطقی:** `BACKUP DATABASE [TaskFlow] TO DISK = '<backup-path>' WITH COPY_ONLY, CHECKSUM, COMPRESSION;`
  (مسیر خارج از repo؛ رمز/کلید در پشتیبان نیست ولی دسترسی فایل را محدود کنید).
- **آزمون بازیابی:** پشتیبان را روی DB ایزولهٔ تازه `RESTORE DATABASE [TaskFlow_RestoreCheck] FROM DISK = ... WITH
  MOVE ...` بازیابی و `DBCC CHECKDB` و شمارش migrationها را بررسی کنید.
- **پیش از migration:** پشتیبان تازه بگیرید و اندازه/زمان تقریبی را ثبت کنید. rollback مخرب اجرا نکنید.

## ۵. ترتیب Migration و Rollout

1. پشتیبان تازه.
2. migration را **یک‌بار و کنترل‌شده** اجرا کنید (یک runner؛ هرگز هم‌زمان از چند replica):
   `dotnet ef database update --project src/TaskFlow.Infrastructure --startup-project src/TaskFlow.API --configuration Release --no-build`
   یا در Development تک‌نمونه با `Database:MigrateOnStartup=true`.
3. SQL تولیدی را پیش از اعمال بازبینی کنید. migration باید idempotent/بی‌اثر در اجرای دوباره باشد.
4. نسخهٔ برنامهٔ سازگار با schema را rollout کنید (کد جدید ← schema جدید؛ برای تغییر ناسازگار: ستون تازه، انتقال
   داده، حذف قدیمی در انتشار بعدی).
5. smoke پس از rollout (بخش ۶).

## ۶. Smoke پس از Rollout

- `GET /health/live` → `200 {"status":"Healthy"}` (فقط زنده بودن فرایند).
- `GET /health/ready` → `200 {"status":"Healthy"}` (اتصال DB برقرار)؛ در قطع DB → `503`.
- یک ورود واقعی + `GET /api/me`، یک خواندن محدود پروژه، و بررسی `AuditLogs` برای رخداد ورود.
- بررسی نبود 5xx در لاگ درخواست و تطبیق `traceId` یک نمونه.

## ۷. پایش (Observability)

- **latency / 5xx / رد دسترسی ۴۰۳:** خط لاگ درخواست
  `HTTP {Method} {RouteTemplate} responded {StatusCode} in {ElapsedMs} ms (TraceId=...)`.
- **ورود ناموفق / lockout / رد 2FA / مصرف recovery / refresh reuse / رد مجوز:** ردیف‌های `AuditLogs`
  (`Action`, `Outcome`, `TraceId`) — مثلاً `auth.login.failed`، `auth.account.locked`،
  `session.refresh.reuse_detected`، `authorization.denied`.
- **تطبیق:** `traceId` پاسخ problem با `TraceId` لاگ/audit.
- هیچ‌کدام از این‌ها رمز، توکن، کوکی، کد 2FA/recovery، ایمیل یا connection string را برچسب/ثبت نمی‌کنند.

## ۸. معیار توقف (Stop Criteria — پیشنهادی، نیازمند تصویب مالک)

- نرخ 5xx در پنجرهٔ rollout از آستانهٔ مصوب بیشتر شود.
- `/health/ready` پایدار ۵۰۳ بدهد یا خطای اتصال DB تکرارشونده باشد.
- افزایش ناگهانی `auth.login.failed`/`auth.account.locked`/`session.refresh.reuse_detected` یا `authorization.denied`.
- هرگونه نشانهٔ نشت secret در لاگ/audit.

## ۹. تصمیم بازگشت (Rollback)

- **برنامه:** بازگشت به image/نسخهٔ قبلیِ سازگار با schema فعلی؛ rollback برنامه فقط با schema سازگار.
- **schema:** rollback مخرب (حذف ستون/جدول) اجرا نکنید؛ در صورت نیاز، اسکریپت down بازبینی‌شده روی DB ایزوله تمرین
  شود و ابتدا پشتیبان تازه گرفته شود.
- **پس از بازگشت:** smoke و پایش مجدد؛ ثبت علت و تصمیم.

## ۱۰. اجرای محلی با Docker Compose (توسعه)

```sh
# متغیرهای placeholder را در .env محلی (ignore‌شده) یا محیط شل تنظیم کنید:
# TASKFLOW_SQL_PASSWORD, TASKFLOW_JWT_ACTIVE_KEY_ID, TASKFLOW_JWT_SIGNING_KEY_0_KID,
# TASKFLOW_JWT_SIGNING_KEY_0_PRIVATE_KEY_PEM, TASKFLOW_JWT_SIGNING_KEY_0_PUBLIC_KEY_PEM
docker compose -f compose.yaml up -d --build
docker compose -f compose.yaml ps
curl http://127.0.0.1:18080/health/live
curl http://127.0.0.1:18080/health/ready
docker compose -f compose.yaml down
```

- پروژهٔ `taskflow-dev`، SQL روی `127.0.0.1:14331`، API روی `127.0.0.1:18080`، volume (کلید Compose:
  `taskflow-dev-sql-data`؛ نام واقعی Docker: `taskflow-dev_taskflow-dev-sql-data`، پایدار). `docker compose down`
  (بدون `-v`) volume را حفظ می‌کند.
- `Database__MigrateOnStartup=true` فقط برای تک‌نمونهٔ Development است. Compose روی HTTP است؛ کوکی `Secure`
  فقط روی HTTPS کار می‌کند.

## ۱۱. CI

- `.github/workflows/ci.yml`: `build-test` (locked restore، build، format، architecture، unit/integration روی SQL
  ایزوله، migration validation، vulnerability scan)، `docker-build` (build، بررسی non-root، اعتبارسنجی
  `compose.yaml`) و `secret-scan` (gitleaks).
- CD و استقرار واقعی خارج از دامنه است.
