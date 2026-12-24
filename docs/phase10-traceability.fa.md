# Requirements Traceability Matrix — فاز ۱۰

ستون‌ها: شناسه، شرح الزام، منبع، بخش/صفحه/خط، طبقه‌بندی، محل پیاده‌سازی، معیار پذیرش، شاهد تست خودکار، وضعیت.

طبقه‌بندی‌ها: `BRIEF REQUIRED`، `ARCHITECTURE REQUIRED`، `EXISTING CONTRACT`، `PROJECT OWNER DECISION`، `NECESSARY IMPLEMENTATION DETAIL`، `DEFERRED`، `OUT OF SCOPE`.

| ID | شرح الزام | منبع | بخش/صفحه | طبقه‌بندی | محل پیاده‌سازی | معیار پذیرش | شاهد تست | وضعیت |
|---|---|---|---|---|---|---|---|---|
| P10-01 | غیرفعال‌سازی حساب | Brief | ص ۵، Phase 10 | BRIEF REQUIRED | `AccountStatusService`, `DeactivateAccount*`, `AdminController.Deactivate` | مدیر مجاز حساب را غیرفعال می‌کند؛ حساب فیزیکی حذف نمی‌شود | `Phase10DeactivationApiTests` | DONE |
| P10-02 | حساب غیرفعال حتی با نشست قبلی رد می‌شود | Architecture | §۸ | ARCHITECTURE REQUIRED | `AccessStateValidationMiddleware`, `SessionService.RefreshAsync` | پس از commit، JWT/refresh/session/challenge/login رد می‌شوند | `Phase10DeactivationApiTests` | DONE |
| P10-03 | 2FA واقعی با TOTP و Identity | Architecture | §۸ | ARCHITECTURE REQUIRED | `TwoFactorService`, `AuthenticatorTokenProvider` | ثبت، تأیید، ورود دومرحله‌ای با کد معتبر | `Phase10TwoFactorEnrollmentApiTests` | DONE |
| P10-04 | تأیید راه‌اندازی Authenticator | Architecture | §۸ | ARCHITECTURE REQUIRED | `BeginSetupAsync`, `ConfirmSetupAsync` | setup ناقص عامل فعال را تغییر نمی‌دهد؛ تأیید مالکیت لازم است | `Phase10TwoFactorEnrollmentApiTests` | DONE |
| P10-05 | Recovery Code یک‌بارمصرف | Architecture | §۸ | ARCHITECTURE REQUIRED | `TwoFactorService.CompleteLoginAsync` (شاخهٔ recovery) | مصرف یک‌باره، اتمیک، تولید مجدد مجموعهٔ قبلی را باطل می‌کند | `Phase10RecoveryCodeApiTests` | DONE |
| P10-06 | فرایند بازیابی ممیزی‌شده | Architecture | §۸ | ARCHITECTURE REQUIRED | `AuditLogWriter` + رویدادهای recovery | استفاده/رد/تولید مجدد ثبت می‌شود | `Phase10AuditCoverageApiTests`, `Phase10RecoveryCodeApiTests` | DONE |
| P10-07 | 2FA اجباری برای SuperAdmin و Admin | Architecture + Owner | DECISION 02/03 | PROJECT OWNER DECISION | `TwoFactorPolicy`, `AccountService.LoginAsync` | رمز به‌تنهایی نشست مدیر نمی‌سازد | `Phase10AdminPolicyApiTests` | DONE |
| P10-08 | ProjectManager اجباری نیست و مجوز مدیریت هویت ندارد | Owner | DECISION 02 §3.3 | PROJECT OWNER DECISION | `RbacCatalog` (بدون تغییر), `TwoFactorPolicy` | ورود عادی و 403 روی مسیرهای مدیریتی | `Phase10AdminPolicyApiTests` | DONE |
| P10-09 | محافظت از آخرین SuperAdmin (از جمله هم‌زمان) | Brief + Architecture | §۸، §3.1 | ARCHITECTURE REQUIRED | `AccountStatusService`, قفل `TaskFlow:SuperAdmin` | دو درخواست هم‌زمان حداکثر یکی موفق | `Phase10DeactivationApiTests` | DONE |
| P10-10 | SecurityStamp مرتبط با وضعیت امنیتی | Brief | ص ۵، Phase 10 | BRIEF REQUIRED | `AccountStatusService`, `TwoFactorService`, `RbacStore` | ماتریس §۷ ADR 0014 | `Phase10SecurityStateTransitionTests` | DONE |
| P10-11 | حفظ سازگاری AccessVersion (فاز ۰۸) | Architecture | §۸ | EXISTING CONTRACT | `AccessVersionService`, `ExecuteUpdateAsync` | نسخهٔ دسترسی در رویدادهای امنیتی افزایش می‌یابد | `AccessVersion*Tests` (رگرسیون) + `Phase10SecurityStateTransitionTests` | DONE |
| P10-12 | حفظ سازگاری Session Management (فاز ۰۹) | Architecture | §۹ | EXISTING CONTRACT | `SessionService` (بدون تغییر قرارداد rotate/reuse) | تست‌های فاز ۰۹ سبز می‌مانند | `RefreshSessionApiTests`, `RefreshSessionHardeningApiTests` | DONE |
| P10-13 | ثبت Security Audit | Brief | ص ۵ | BRIEF REQUIRED | `AuditLog`, `AuditLogWriter`, `AuditLogs` | مدل مصوب، UTC، بدون cascade، append-only | `Phase10AuditApiTests`, `Phase10AuditAppendOnlyTests`, `Phase10AuditCoverageApiTests` | DONE |
| P10-14 | Audit فقط افزودنی (برنامه و DB) | Owner | §۹ | PROJECT OWNER DECISION | `AuditLogSaveChangesInterceptor`, trigger migration | UPDATE/DELETE رد می‌شوند | `Phase10AuditAppendOnlyTests` | DONE |
| P10-15 | Audit موفق اتمیک؛ ردشده مستقل از rollback | Owner | §۹ | PROJECT OWNER DECISION | `IAuditLogWriter.Add` / `TryWriteIndependentAsync` | شکست audit موفق را برمی‌گرداند؛ ردشده می‌ماند | `Phase10AuditApiTests`, `Phase10AuditCoverageApiTests`, `Phase10AtomicityFaultInjectionTests` | DONE |
| P10-16 | حفظ ابطال reuse حتی با شکست audit | Owner | §۹ | PROJECT OWNER DECISION | `SessionService.HandleReuseAsync` | ابطال commit سپس audit مستقل | `RefreshSessionHardeningApiTests`, `Phase10AuditCoverageApiTests` | DONE |
| P10-17 | Challenge کوتاه‌عمر، یک‌بارمصرف، محدود به کاربر/هدف/تلاش | Brief + Owner | §۳ الف، §۴ | ARCHITECTURE REQUIRED | `TwoFactorChallenge`, `TwoFactorService` | انقضا، مصرف یک‌باره، حداکثر ۵ تلاش | `Phase10ChallengeApiTests` | DONE |
| P10-18 | جلوگیری از replay کد TOTP روی دو challenge | Execution Prompt §3 | §۳ الف | ARCHITECTURE REQUIRED | `ApplicationUser.LastAcceptedTwoFactorCodeHashes` (حلقهٔ ۵ digest) + ستون قدیمی `LastAcceptedTwoFactorCodeHash`, `TwoFactorService` | هر تکرار عضو حلقه بی‌قید زمان رد می‌شود؛ پنجرهٔ ۹۰ ثانیه فقط برای تک‌هش قدیمی | `Phase10ChallengeApiTests` | DONE |
| P10-19 | تکمیل هم‌زمان challenge → یک نشست | Execution Prompt §3 | §۳ الف | ARCHITECTURE REQUIRED | قفل کاربر + `challenge.Consume` با concurrency token | دو درخواست هم‌زمان → یک نشست | `Phase10ConcurrencyApiTests` | DONE |
| P10-20 | مدیر قدیمی v0.9 بدون 2FA فقط مسیر ثبت محدود | Owner | DECISION 03 | PROJECT OWNER DECISION | `LoginAsync` → `requiresEnrollment` | هیچ نشست/دسترسی مدیریتی صادر نمی‌شود | `Phase10AdminPolicyApiTests` | DONE |
| P10-21 | نشست ممتاز قدیمی بدون اثبات 2FA رد شود | Execution Prompt §3 | §۳ ب | ARCHITECTURE REQUIRED | `RefreshSession.TwoFactorVerifiedAtLogin`, middleware, refresh | access و refresh هر دو 401 | `Phase10AdminPolicyApiTests`, `Phase10RecoveryCodeApiTests` | DONE |
| P10-22 | ارتقای نقش در میانهٔ نشست/challenge دسترسی ممتاز ندهد | Execution Prompt §3 | §۳ ب | ARCHITECTURE REQUIRED | بررسی زندهٔ نقش ممتاز + snapshot نسخه | نشست قدیمی رد؛ challenge باطل | `Phase10AdminPolicyApiTests` | DONE |
| P10-23 | غیرفعال‌سازی 2FA اجباری برای مدیر مجاز نیست | Execution Prompt §3 | §۳ ب | ARCHITECTURE REQUIRED | `TwoFactorService.DisableAsync` | `403 twofactor.mandatory` | `Phase10AdminPolicyApiTests` | DONE |
| P10-24 | بازیابی اضطراری CLI حداقلی | Owner | DECISION 04 (ب) | PROJECT OWNER DECISION | `EmergencyRecoveryService`, `Program.cs` | ۳۴ الزام §۵.۲؛ بدون endpoint HTTP | `Phase10EmergencyRecoveryTests`, `Phase10EmergencyRecoveryCliTests` | DONE |
| P10-25 | مجوز ثبت مجدد محدود به حساب/هدف/زمان/مصرف | Owner | §۵.۲ بند ۲۸ | PROJECT OWNER DECISION | `TwoFactorRecoveryAuthorizationHash` | پس از reset، رمز به‌تنهایی کافی نیست | `Phase10EmergencyRecoveryTests`, `Phase10EmergencyRecoveryCliTests` | DONE |
| P10-26 | Cleanup Job واقعی در host | Owner | DECISION 05 §6.3 | PROJECT OWNER DECISION | `SessionCleanupService`, `SessionCleanupHostedService` | اجرای زمان‌بندی‌شده + دسته‌ای | `SessionCleanupTests` (شامل شکست/بازیابی DB) | DONE |
| P10-27 | Retention = 30 روز پس از انقضای مطلق (قابل تنظیم) | Owner | DECISION 05 | PROJECT OWNER DECISION | `SessionCleanupOptions` | مرز دقیق؛ نشست فعال حفظ؛ audit حفظ | `SessionCleanupTests` | DONE |
| P10-28 | Cleanup هرگز Audit/User/Business را حذف نکند | Owner | §۶.۴ | PROJECT OWNER DECISION | `SessionCleanupService` | audit و کاربران دست‌نخورده | `SessionCleanupTests` | DONE |
| P10-29 | Migration تازه + ارتقا از v0.9.0 | Owner | §۱۳ | PROJECT OWNER DECISION | `AddPhase10IdentityHardening`, `AddPhase10ReplayRing` | دادهٔ قبلی حفظ؛ `has-pending-model-changes` خالی | `Phase10MigrationUpgradeTests` | DONE |
| P10-30 | قرارداد 401/403/400/429 و ProblemDetails پایدار | Brief | §۷ ص ۶ | EXISTING CONTRACT | `ApiProblem`, controllers | کد پایدار + traceId | `Phase10*ApiTests` + رگرسیون | DONE |
| P10-31 | no-store، CSRF، کوکی امن، CORS صریح | Brief | §۷ ص ۶ | EXISTING CONTRACT | `AuthController`, `RefreshCookieService`, API DI | حفظ قرارداد فاز ۰۹ | `AuthApiTests`, `RefreshSessionApiTests` | DONE |
| P10-32 | OpenAPI به‌روز | Brief | §۸ | BRIEF REQUIRED | `OpenApi/*Transformer`, `OpenApiDocumentTests` | مسیرها/پاسخ‌ها مستند | `OpenApiDocumentTests` | DONE |
| P10-33 | Smoke واقعی HTTPS | Owner | §۱۵ | PROJECT OWNER DECISION | هارنس موقت خارج از مخزن | جریان‌های ۰۹ + ۱۰ روی HTTPS | Smoke خودکار ۲۰/۲۰ PASS روی DB ایزوله | DONE |
| P10-34 | Frontend واقعی و single-flight کلاینت | Brief | §۳ ز، Acceptance 11 | DEFERRED | — | — | — | DEFERRED BY PROJECT OWNER — FRONTEND PROJECT |
| P10-35 | هماهنگی چندتب مرورگر | Brief | §۳ ز | DEFERRED | — | — | — | DEFERRED BY PROJECT OWNER — FRONTEND PROJECT |
| P10-36 | Audit Dashboard / Public Audit API / SIEM | Owner | §۹ | OUT OF SCOPE | — | — | — | OUT OF SCOPE |
| P10-37 | Helpdesk / Multi-Admin Approval / Break-Glass Framework | Owner | DECISION 04 | OUT OF SCOPE | — | — | — | OUT OF SCOPE |
| P10-38 | نقش یا permission جدید | Owner | DECISION 02 | OUT OF SCOPE | — | — | — | OUT OF SCOPE |
| P10-39 | فاز ۱۱ (ماتریس جامع) و فاز ۱۲ (سایر موارد) | Owner | §۱۷ | OUT OF SCOPE (Docker/CI با تأیید مالک به فاز ۱۰ منتقل شد) | — | — | — | OUT OF SCOPE |
| P10-40 | CI (GitHub Actions) | Owner | §۱۵ | PROJECT OWNER DECISION | `.github/workflows/ci.yml`, `.gitleaks.toml`, `Dockerfile`, `tests/TaskFlow.Architecture.Tests` | locked restore، build، format، architecture، tests روی SQL Server، migration، vulnerability، secret scan، Docker build | CI سبز روی PR #8 (GitHub Actions) | DONE |

> وضعیت‌های `DONE` پس از اجرای واقعی تست‌ها و Gateها در گزارش نهایی با شاهد به‌روزرسانی می‌شوند؛ این ماتریس سند طراحی/ردیابی است و به‌تنهایی اثبات اجرا نیست.


> به‌روزرسانی پس از بازبینی مستقل: شاهدهای P10-06، P10-13، P10-15 و P10-16 اصلاح شدند (یافتهٔ R11-08). شاهد واقعی `Phase10AuditCoverageApiTests` است که ورود موفق دومرحله‌ای، مصرف recovery code، رد ورود حساب ناشناس/غیرفعال و ماندگاری شمارندهٔ Lockout را با assert واقعی می‌سنجد.

> باقی‌مانده‌های صادقانه (که در اصلاحات پایانی رفع شدند): (الف) بازگشت تراکنش در صورت شکست ثبت Audit اکنون با `Phase10AtomicityFaultInjectionTests` (تزریق خطای واقعی + assert نوع استثنا و شمارندهٔ interceptor) اثبات می‌شود؛ (ب) ابطال reuse در صورت شکست audit مستقل اکنون با `Reuse_revocation_survives_an_independent_audit_failure` پوشش دارد.

> به‌روزرسانی پس از رفع (تست‌های افزوده و رفع عیب migration): (الف) `Phase10AuditAppendOnlyTests` اکنون رد DELETE در سطح interceptor و پذیرش ردیف تازه را نیز می‌سنجد. (ب) `Phase10MigrationUpgradeTests` با تست جدید `Migrations_roll_back_to_v090_removing_only_the_phase10_schema` مسیر `Down` هر دو migration را واقعاً اجرا می‌کند؛ همین تست عیب واقعی `DROP TRIGGER [TR_AuditLogs_AppendOnly] ON [AuditLogs]` را کشف کرد و اصلاح شد. (ج) `Phase10EmergencyRecoveryTests` مقدار `TraceId = cli:<operator>@<machine>` را assert می‌کند. (د) `SessionCleanupTests` مرز دقیق retention برای challenge و اجرای هم‌زمان refresh/logout با cleanup را پوشش می‌دهد. (ه) `Phase10DeactivationApiTests` برای رد وضعیت خود، ردیف Audit «SensitiveDenial/Denied» را assert می‌کند.

> به‌روزرسانی پس از اصلاحات پایانی فاز ۱۰ (رفع باقی‌مانده‌ها): (و) سناریوی شکست پایگاه‌داده و بازیابی Cleanup با trigger موقت SQL تست شد (`Cleanup_rolls_back_on_a_real_database_failure_and_recovers_on_the_next_run`)؛ (ز) شمارش تلاش ناموفق `VerifyPasswordAsync` زیر قفل کاربر و در تراکنش کوتاه انجام می‌شود و Lost Update رفع شد (`Phase10ConcurrencyApiTests`)؛ (ح) ناپایداری `Concurrent_logout_during_cleanup` ریشه‌یابی و با غیرفعال‌کردن cleanup پس‌زمینه در host مشترک تست رفع شد (۲۰/۲۰ تکرار موازی موفق)؛ (ط) اتمیک‌بودن عملیات امنیتی + Audit با Fault Injection و Rollback واقعی اثبات شد (`Phase10AtomicityFaultInjectionTests`)؛ (ی) مسیر CLI بازیابی اضطراری به‌صورت Full-Process روی DB ایزوله بدون نشت راز تست شد (`Phase10EmergencyRecoveryCliTests`)؛ (ک) R10-06، Kuhn-F2 و Kuhn-F5 تعیین تکلیف شدند: R10-06 = نشست ممتاز بدون اثبات 2FA رد می‌شود؛ Kuhn-F2 = چرخش `SecurityStamp` روی مصرف recovery code و یک‌بارمصرف‌بودن مجوز بازیابی اضطراری؛ Kuhn-F5 = خروجی یک‌بارمصرف مجوز روی stdout مستند شد.

> Baseline شمارش تست: عدد نهایی **۸۸۷** (Domain 143، Application 350، API 383، Architecture 11) است. اعداد پیشین ۷۲۳ (پایان فاز ۰۹) و ۸۳۲ (اسنپ‌شات میانی فاز ۱۰) با این عدد جایگزین می‌شوند؛ ۶۴۵ مربوط به فاز ۸ است.
