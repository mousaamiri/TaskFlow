# ۰۰۰۶ — عمر توکن، Claimها، Issuer/Audience و Clock Skew

- **وضعیت:** پذیرفته‌شده
- **تاریخ:** ۲۰۲۶-۱۲-۲۱
- **دامنه:** فاز ۰۴ (محتوای توکن و بازهٔ اعتبار)

## مسئله

توکن صادرشده باید مشخص کند چه کسی صادرکننده است، برای کدام مخاطب است، چه مدت معتبر است و چه
ادعاهایی (claim) را حمل می‌کند. باید بین «حداقل claim لازم برای فاز ۰۴» و «claimهای فازهای بعد
(نقش، Permission، AccessVersion)» مرز روشنی گذاشته شود تا دامنهٔ فاز گسترش نیابد.

## گزینه‌ها

1. **حمل همهٔ claimها از همین حالا (نقش، Permission، AccessVersion):** آماده برای آینده، ولی فازهای
   ۶ و ۸ را زودتر از موعد وارد می‌کند و سطح حمله و پیچیدگی را بالا می‌برد.
2. **حداقل claim لازم:** `sub`، `jti`، `iss`، `aud`، `iat`، `nbf`، `exp` و تنظیمات Issuer/Audience/عمر/skew.
   کافی برای احراز هویت پایه و Endpoint `/api/me`.
3. **توکن بدون `exp`:** نامناسب و ناامن؛ توکن هرگز منقضی نمی‌شود.

## تصمیم

- **گزینهٔ ۲ انتخاب شد.**
- **Issuer = `TaskFlow`، Audience = `TaskFlow.API`** و هر دو از پیکربندی خوانده می‌شوند (نه hardcode در
  کد). این مقادیر در `JwtOptions` و `appsettings.json` (بدون سر) تنظیم می‌شوند.
- **عمر Access Token: ۶۰۰ ثانیه (۱۰ دقیقه).** `AccessTokenLifetimeSeconds` قابل تنظیم است و
  `JwtOptionsValidator` سقف ۶۰۰ ثانیه را اعمال می‌کند تا عمر بیش از حد مجاز نشود.
- **Clock Skew: ۳۰ ثانیه.** `ClockSkewSeconds` قابل تنظیم (بازهٔ ۰ تا ۶۰) و در
  `TokenValidationParameters.ClockSkew` اعمال می‌شود.
- **زمان از `TimeProvider`** گرفته می‌شود؛ `JwtTokenService` برای `iat`/`nbf`/`exp` از همان `TimeProvider`
  تزریق‌شده استفاده می‌کند تا تست‌ها ساعت کنترل‌شده داشته باشند.
- **Claimهای payload:** `sub` (شناسهٔ کاربر)، `jti` (شناسهٔ یکتای توکن برای ردیابی/ابطال آینده)،
  `iss`، `aud`، `iat`، `nbf` (زمان شروع اعتبار از `TimeProvider`) و `exp`.
  هیچ Email، نام، security stamp خام، نقش، Permission یا کلید امضا در payload نیست.
- **`MapInboundClaims = false`** و `NameClaimType = "sub"`، `RoleClaimType = "role"` صریح تنظیم شدند تا
  ASP.NET Core نام claimها را بازنویسی نکند و `sub` بدون تغییر در `ClaimsPrincipal` بماند. صدور فعلی
  claim نام یا نقش تولید نمی‌کند؛ این دو فقط نقشه‌برداری `ClaimsPrincipal` را تعیین می‌کنند و نقش‌ها در
  فاز ۶ اضافه می‌شوند.
- **AccessVersion به تعویق افتاد:** هیچ claim یا منطق نسخهٔ دسترسی در این فاز نیست؛ فقط به‌عنوان نیاز
  فاز ۸/۹ مستند شده است.
- **`RequireExpirationTime = true`** و `ValidateLifetime = true`؛ توکن بدون `exp` یا منقضی رد می‌شود.

## پیامدها

- توکن کوچک، بی‌افشای اطلاعات شخصی و کافی برای `/api/me` است.
- Endpointهای Projects و Auth بدون تغییر در دسترسی باقی ماندند؛ فقط `/api/me` محافظت‌شده است.
- افزودن نقش/Permission در فاز ۶ و AccessVersion در فاز ۸ فقط با گسترش `JwtTokenService` و
  `TokenValidationParameters` انجام می‌شود، بدون تغییر معماری.
- چون `exp` کوتاه است، در فاز ۹ Refresh Token برای تجربهٔ کاربری طولانی‌تر لازم خواهد بود.
- توکن Stateless است و تا پیش از `exp` قابل ابطال نیست؛ Logout، Revocation و AccessVersion در فاز ۴ وجود ندارند.
