# ۰۰۰۷ — اعتبارسنجی Bearer و Pipeline احراز هویت

- **وضعیت:** پذیرفته‌شده
- **تاریخ:** ۲۰۲۶-۱۲-۲۱
- **دامنه:** فاز ۰۴ (اعتبارسنجی درخواست و ترتیب Middleware)

## مسئله

پس از صدور توکن، سرویس باید هدر `Authorization: Bearer <token>` را در هر درخواست اعتبارسنجی کند،
درخواست بدون هویت معتبر را با `401` رد کند، پاسخ‌های `401`/`403` را با فرمت `application/problem+json`
هماهنگ با بقیهٔ API برگرداند و Endpoint محافظت‌شده‌ای برای نمایش حداقلی هویت فراهم کند — بدون اضافه
کردن مجوزدهی مبتنی بر نقش که متعلق به فازهای بعد است.

## گزینه‌ها

1. **اعتبارسنجی دستی توکن در هر Controller:** تکراری، مستعد خطا و ناسازگار با pipeline استاندارد
   ASP.NET Core.
2. **`AddAuthentication().AddJwtBearer()` استاندارد + Middleware کوچک برای یکسان‌سازی پاسخ `401`:**
   اعتبارسنجی واقعی و کامل توسط JwtBearer، و پاسخ ProblemDetails هماهنگ با بقیهٔ API.
3. **افزودن `[Authorize(Roles=...)]`/policy از همین حالا:** خارج از Scope فاز ۰۴؛ فاز ۶/۷.

## تصمیم

- **گزینهٔ ۲ انتخاب شد.**
- **ثبت احراز هویت:** `services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer()`
  در Infrastructure، با `TokenValidationParameters` کامل: بررسی Issuer، Audience، Lifetime، امضای
  کلید عمومی، `RequireSignedTokens`، `ValidAlgorithms = [RS256]` و `ClockSkew`. روی `JwtBearerOptions`
  نیز `MapInboundClaims = false`، `IncludeErrorDetails = false` و `SaveToken = false` تنظیم شدند.
- **`AddAuthorization()`** در API ثبت شد و سیاست پیش‌فرض همان authenticated است؛ هیچ policy یا نقش
  جدیدی تعریف نشد.
- **Endpoint محافظت‌شده: `GET /api/me`** با `[Authorize]`. پاسخ موفق `200` با بدنهٔ حداقلی
  `{ "userId": "..." }` است که `userId` را از claim `sub` می‌خواند. نبود یا نامعتبر بودن توکن (یا نبود
  claim `sub`) `401` با `WWW-Authenticate: Bearer` می‌دهد. هیچ claim نقش/Permission یا دادهٔ اضافه
  برگردانده نمی‌شود.
- **رد توکن بدون `sub`:** در `JwtBearerEvents.OnTokenValidated` اگر claim `sub` وجود نداشته باشد، توکن
  با `context.Fail` رد می‌شود.
- **Endpointهای موجود بدون تغییر:** Projects و Auth همچنان عمومی می‌مانند؛ هیچ `[Authorize]` جدیدی روی
  آن‌ها اضافه نشد.
- **یکسان‌سازی پاسخ‌های خطا:** `AuthenticationProblemMiddleware` هر پاسخ `401`/`403` بدون بدنه را به
  `application/problem+json` با کد `auth.unauthorized` (۴۰۱) یا `auth.forbidden` (۴۰۳) تبدیل می‌کند و
  هدر `WWW-Authenticate` را حفظ می‌کند. `ApiProblem.ReasonPhrase` برای ۴۰۱/۴۰۳/۴۲۹ تکمیل شد.
- **پاسخ `429`:** در `Program.cs` (`OnRejected`) با `application/problem+json` و کد `rate.limited` نوشته
  می‌شود.
- **رد اعتبارنامهٔ ورود:** `AccountService.LoginAsync` خطای `Error.Unauthorized("auth.denied", ...)`
  برمی‌گرداند و `ApiProblem.FromError` آن را به `401` با `application/problem+json` نگاشت می‌کند (بدون
  رشتهٔ جادویی در Controller).
- **ترتیب Pipeline:**
  `RequestLogging → ExceptionHandling → (dev: migration/OpenAPI) → HttpsRedirection → Routing →
  Authentication → AuthenticationProblemMiddleware → RateLimiter → Authorization → MapControllers`.
- **OpenAPI:** طرح امنیتی `Bearer` از نوع `http`/`bearer`/`JWT` مستند شد؛ الزام امنیتی فقط روی
  Endpointهای `[Authorize]` (یعنی `/api/me`) اعمال شد و `/api/projects` و `/api/auth/*` بدون الزام
  امنیتی‌اند. پاسخ‌های `401`/`429` با نوع `ProblemDetails` و `200`/`401` ورود مستند شدند.
- **خارج از Scope:** RBAC، Permission، policy پویا، مجوز منبع، 2FA، Refresh، Logout، ابطال و
  AccessVersion.

## پیامدها

- اعتبارسنجی روی کتابخانهٔ استاندارد JwtBearer تکیه دارد و با `ValidAlgorithms` و کلید عمومی، توکن
  دست‌کاری‌شده، منقضی، با Issuer/Audience اشتباه یا الگوریتم غیرمجاز (مثل `HS256`) رد می‌شود.
- پاسخ‌های `401`/`403` با بقیهٔ API هم‌فرمت‌اند و جزئیات حساس (stack trace، کلید، توکن) افشا نمی‌شود.
- چون `Authentication` پیش از `Authorization` و RateLimiter قرار دارد، هویت پیش از تصمیم دسترسی و
  محدودیت نرخ آماده است؛ RateLimiter عمومی فعلی دست‌نخورده ماند.
- افزودن سیاست‌های نقش/Permission در فاز ۶/۷ فقط با تعریف policy و `[Authorize(Policy=...)]` روی
  Endpointهای جدید انجام می‌شود.
