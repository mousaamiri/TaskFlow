# ۰۰۰۴ — راهبرد JWT و مسئولیت تولید توکن

- **وضعیت:** پذیرفته‌شده
- **تاریخ:** ۲۰۲۶-۱۲-۲۱
- **دامنه:** فاز ۰۴ (صدور و اعتبارسنجی Bearer)

## مسئله

فاز ۳ ورود را فقط تا حد بررسی اعتبارنامه پیش برد و پاسخ `204` بدون توکن داد. فاز ۰۴ باید پس از
ورود موفق یک Access Token قابل استفاده برای Endpointهای محافظت‌شده صادر کند و آن را در درخواست‌های
بعدی اعتبارسنجی نماید. پرسش عملی: «توکن را کجا و با چه قراردادی تولید کنیم تا لایهٔ Application به
کتابخانهٔ JWT وابسته نشود، پاسخ ورود قابل استفاده باشد و هیچ قابلیت خارج از Scope (Refresh، Logout،
AccessVersion) وارد نشود؟»

## گزینه‌ها

1. **تولید توکن در Controller:** ساده، ولی منطق امنیتی را به لایهٔ HTTP می‌برد و تست واحد آن را سخت
   می‌کند؛ با اصل «Controller فقط تبدیل می‌کند» ناسازگار است.
2. **قرارداد `ITokenService` در Application و پیاده‌سازی در Infrastructure:** Application فقط یک
   قرارداد و مدل خروجی ساده می‌شناسد؛ تولید واقعی JWT و کتابخانهٔ IdentityModel در Infrastructure
   می‌ماند. `AccountService` پس از ورود موفق توکن را می‌سازد.
3. **استفاده از `JwtSecurityTokenHandler` و `System.IdentityModel.Tokens.Jwt`:** رایج، ولی API قدیمی‌تر
   است و وابستگی اضافه می‌آورد؛ `JsonWebTokenHandler` مدرن‌تر و کافی است.

## تصمیم

- **گزینهٔ ۲ انتخاب شد.**
- **قرارداد Application:**
  - `TaskFlow.Application.Abstractions.ITokenService` با متد `AccessToken Generate(TokenSubject subject)`.
  - `TaskFlow.Application.Contracts.AccessToken(string Token, DateTimeOffset ExpiresAtUtc)`.
  - `TaskFlow.Application.Contracts.TokenSubject(Guid UserId)`.
  - `IAccountService.LoginAsync` از `Task<Result>` به `Task<Result<AccessToken>>` تغییر کرد و
    `AuthHandler` برای `Login` حالا `ICommandHandler<Login, AccessToken>` است.
- **پیاده‌سازی Infrastructure:** `JwtTokenService` با `JsonWebTokenHandler` و
  `Microsoft.IdentityModel.JsonWebTokens` / `Microsoft.IdentityModel.Tokens` نسخهٔ `8.19.2`. امضا با
  `SigningCredentials` و الگوریتم `RS256` انجام می‌شود.
- **الگوریتم امضا: RS256 (نامتقارن).** کلید خصوصی امضا می‌کند و کلید عمومی اعتبارسنجی؛ `HS256` پذیرفته
  نیست. جزئیات کلید در [تصمیم ۰۰۰۵](0005-signing-keys-and-secret-management.md).
- **پاسخ ورود: `200 OK`** با بدنهٔ JSON
  `{ "accessToken": "...", "tokenType": "Bearer", "expiresAtUtc": "..." }`. این تغییر از `204` به
  `200` یک تغییر قرارداد آگاهانه و مصوب است و تست‌ها، OpenAPI و مستندات هم‌زمان به‌روز می‌شوند.
- **`AuthCommand` بازآرایی شد:** کلاس پایه دیگر `ICommand` را پیاده نمی‌کند (چون `Login` پاسخ نوع‌دار
  دارد). Commandهای بدون پاسخ (`Register`، `ConfirmEmail`، `ResendConfirmation`، `ForgotPassword`،
  `ResetPassword`) صریحاً `ICommand` و `Login` صریحاً `ICommand<AccessToken>` را پیاده می‌کنند. CQRS،
  MediatR، `ValidationBehavior` و `UnitOfWorkBehavior` بدون تغییر رفتار حفظ شدند.
- **AccessVersion به‌صراحت به تعویق افتاد:** هیچ بررسی نسخهٔ دسترسی، claim، ستون پایگاه‌داده، Migration
  یا placeholder در این فاز اضافه نشد. این قابلیت یک نیاز فازهای بعد است و در بخش محدودیت‌ها ثبت شده است.
- **خارج از Scope:** Refresh Token، Logout، چرخش کلید، نشست/ابطال، RBAC، Permission، policy پویا،
  مجوز منبع و 2FA. کنترل‌های امنیتی فاز ۳ (قفل حساب، تأیید ایمیل، Rate Limit) دست‌نخورده باقی ماندند.

## پیامدها

- لایهٔ Application هیچ ارجاعی به کتابخانهٔ JWT ندارد؛ تست‌های Handler با یک `ITokenService` جعلی
  ساده می‌مانند.
- پاسخ `login` از `204` به `200` تغییر کرد؛ کلاینت‌های قدیمی باید بدنهٔ توکن را بخوانند.
- `Login` اکنون یک `ICommand<AccessToken>` است؛ `UnitOfWorkBehavior` آن را درخواست نوشتن می‌داند و
  پس از موفقیت `SaveChangesAsync` را صدا می‌زند که چون تغییری ردیابی نشده، بی‌اثر و بی‌خطر است.
- `ITokenService` نقطهٔ واحد تولید توکن است؛ افزودن claimهای بیشتر در فاز ۵ یا چرخش کلید در فاز عملیاتی (فاز ۱۲)
  بدون تغییر Controller انجام می‌شود.
- هیچ تغییری در Schema دیتابیس و Migrationها رخ نداد.
