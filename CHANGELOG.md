# Changelog

All notable changes to **Antigravity Switcher** will be documented in this file.
The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/).

## [1.22.2] - 2026-12-22

### Fixed
- **رفع خطای نحوی اسکریپت داخلی پنل پلاگین MCP (`plugin/mcp_server.js`):** کاراکترهای `\n\n` در عبارت `'\\n\\nSkipped: '` داخل template literal تابع `buildLauncherHtml()` به‌صورت newline واقعی در رشتهٔ تک‌کوتیشن `<script>` تولید می‌شدند و کل اسکریپت پنل Account Switcher را با `SyntaxError: Invalid or unexpected token` از کار می‌انداختند (رگرسیون `v1.22.1`). اکنون به‌صورت `\\n\\n` escape شده‌اند.
- **تست خودکار اسکریپت داخلی HTML (`tests/RunTests.ps1`):** استخراج `<script>...</script>` از خروجی واقعی `resources/read` و اجرای `node --check` روی آن تا این نوع باگ در تست‌ها و CI هرگز تکرار نشود.

## [1.22.1] - 2026-12-22

### Security
- **ترتیب ایمن Rollback و پایداری ژورنال سوییچ (`src/Program.cs`، `src/ProfileStore.cs`، `src/CredentialVault.cs`):**
  - بازطراحی rollback در `PerformSwitch`: حفظ `switch.pending.dpapi` تا پس از اجرای موفق `Launcher.LaunchProfile`، بررسی و برگرداندن `profiles.json` **پیش از** بازگردانی `CredMan`، و جلوگیری از بازنویسی `profiles.json` سالم با `.bak` کهنه از طریق `RollbackFromBackup(expectedActiveProfileId)`.
  - افزودن envelope `AGYSJ1` (`previousActiveId` + `targetId`)، تعویق بازیابی هنگام ناسازگاری `ActiveProfileId` یا ناقص‌بودن متادیتا، توقف `Load()` در `Main` تا بازیابی کامل ژورنال‌ها، و fail-closed کردن بررسی/حذف ژورنال‌ها به‌جای `File.Exists`.
  - مسدودسازی استفادهٔ مجدد از پوشه‌های یتیم در `profiles\` هنگام افزودن اکانت جدید (`ProfileSlotOccupied` همراه با سقف ۱۰۰۰۰ تلاش و پرتاب خطای ACL/IO)، محدودسازی مجدد ID پس از پسوند تکراری در `Normalize` به ۶۴ کاراکتر، fallback به JSON فشرده هنگام عبور `PrettyPrintJson` از سقف ۸ MB، و رد ورودی `null`/خالی در `ApplyLiveCredentials` پیش از هر تغییر در `CredMan`.
- **ایزوله‌سازی پردازه و امضای آپدیت (`src/NativeProcess.cs`، `src/UpdateChecker.cs`، `scripts/init-signing-key.ps1`، `scripts/sign-release.ps1`، `.gitignore`):**
  - استفاده از `CREATE_SUSPENDED` + Job Object + `PROC_THREAD_ATTRIBUTE_HANDLE_LIST` (`STARTUPINFOEXW`) + `SafeKernelHandle` با `DangerousAddRef`/`DangerousRelease` و `PipeSpawnLock`؛ ترتیب صحیح `DeleteProcThreadAttributeList` پیش از `handleListPin.Free()`.
  - اصلاح پرچم اشتباه `0x10` (`WTD_REVOCATION_CHECK_NONE`) به `0x1000` (`WTD_CACHE_ONLY_URL_RETRIEVAL`) در `WinVerifyTrust`، بررسی کامل `Assert-NoReparsePointInAncestors`، regex عددی ASCII برای `tag_name`، `Get-AgySha256` سازگار با PS 2.0 (`$fs.Close()`/`$sha.Clear()`) و `Test-HasReparsePoint` در اسکریپت جایگزینی پرتابل.
  - ایجاد فایل کلید و `.bak` با DACL اتمیک و `FileMode.CreateNew`، اعتبارسنجی مسیرهای reparse point پیش از ساخت پوشه و بررسی `$ChecksumsPath`، استفاده از `CreateEphemeralKey`، پاک‌سازی `.bak` ناقص و گسترش `.gitignore` (`*.private.xml*`، `*-private.xml*`، `*.xml.bak.*`).

### Fixed
- **سهمیه، `ProcessGuard` و `LanguageServerQuota`:** افزودن `out bool enumerationFailed` به `CloseAntigravityGracefully` و استفاده از آخرین وضعیت `poll`؛ توقف سریع `ExecuteQuotaSwap` روی شکست `beforeStatOk` و تشخیص `1601-01-01Z` (`FILETIME 0`) در `TryGetDefaultAppStorageWriteTimeUtc`؛ ست‌کردن `skipFallback` هنگام `fatalSwapFailure`؛ fail-closed روی فلگ‌های `--user-data-dir` تکراری/کوتیشن‌شده/نسبی و `CommandLine` خالی/whitespace؛ تطبیق دقیق مالک اعتبارنامه در `TrySaveRefreshedLiveVault`؛ صفرکردن قطعی `loadedTargetEntries` در `finally`؛ و رفع پیمایش بازگشتی `.gemini` در `CleanupStaleQuotaTempDirs`.
- **رابط کاربری (`src/MainForm.cs`، `src/Dialogs.cs`، `src/AccountCard.cs`، `src/Theme.cs`):** رفع گیرکردن دائمی `_pendingAppearanceApply` پس از بستن مودال، بازساخت کامل منوی tray با `RecreateTrayMenu()` پس از بسته‌شدن آن، `UseMnemonic = false` / `NoPrefix` روی متن‌های پویا و `MeasureText`، `volatile bool _closing` در `UpdateDialog` و برش امن surrogate در `MaskEmail` و یادداشت‌های انتشار.
- **پلاگین MCP، اسکریپت‌های بیلد و CI (`plugin/mcp_server.js`، `scripts/build-release.ps1`، `.github/workflows/ci.yml`):** رفع قفل‌شدن دائمی `syncAllInFlight`، فلاش `StringDecoder` در `runSetLanguageCli`، رفع حلقهٔ بی‌نهایت احتمالی در `logSwitchEvent`، بافر `O(N)` روی `stdin` و تخلیهٔ `stdout` پیش از خروج، `fs.realpathSync.native`، افزودن `form-action 'none'` به CSP، و اصلاح تشخیص نسخهٔ `ISCC.exe` (که `FileVersionInfo` را `0.0.0.0` گزارش می‌دهد) با کوئری مستقیم ماکروی `VER` کامپایلر به همراه `choco upgrade innosetup` و بررسی دینامیک BOM/پارس PS 5.1 در CI.
- **تست‌ها:** افزودن تست‌های رگرسیون `Cycle2.HardeningRegressions` و بررسی‌های `id: null` / `-32600` / `-32700` / `sync_all_no_latch` / پاک‌سازی `.rot.*.tmp` در `tests/RunTests.ps1` — مجموعاً **۵۰ تست C# PASS**.

## [1.22.0] - 2026-12-22

### Security
- **ایزوله‌سازی کامل متغیرهای محیطی پردازهٔ فرزند (`src/NativeProcess.cs`):** جایگزینی جهش موقت محیط والد (`ProcessEnvLock`) با بلوک محیط Unicode مستقل و `CreateProcessW` (`CREATE_UNICODE_ENVIRONMENT | CREATE_NO_WINDOW`)، به‌همراه Job Object (`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`)، خواندن محدود stdout/stderr سازگار با `.NET 4.0`، و استفاده از مسیر مطلق `powershell.exe` و `taskkill.exe`.
- **سخت‌گیری در به‌روزرسانی خودکار و امضای دیجیتال مستقل (`src/UpdateChecker.cs`، `src/Dialogs.cs`، `scripts/init-signing-key.ps1`، `scripts/sign-release.ps1`):** افزودن راستی‌آزمایی اجباری امضای مستقل **RSA-3072 / SHA-256** (`SHA256SUMS.txt.sig`) با کلید عمومی پین‌شده (`PinnedReleasePublicKeyXml`) روی بایت‌های خام `SHA256SUMS.txt` پیش از دانلود/اجرای فایل اجرایی، به‌همراه اسکریپت‌های ساخت کلید آفلاین و امضای انتشار (`build-release.ps1 -Sign`) و مسدودسازی پسوندهای کلید خصوصی در `.gitignore`؛ بازنویسی اسکریپت جایگزینی نسخهٔ پرتابل با `$ErrorActionPreference = 'Stop'`، اعتبارسنجی SHA-256 قبل از جابه‌جایی، rollback ایمن، انتقال مسیرها از طریق متغیر محیطی، پوشش نقل‌قول‌های Unicode، پوشهٔ staging اختصاصی با ACL محدود به مالک/SYSTEM/Admins، غیرفعال‌کردن ریدایرکت خودکار با بررسی هر hop و authority/URL، رد پیش‌نسخه‌ها و draftها، رد هش‌های تکراری متناقض، بررسی غیرمسدودکنندهٔ امضای Authenticode با `WinVerifyTrust` و رفع race لغو دانلود.
- **مقابله با جابه‌جایی ناخواسته و نشت نشست (`src/LanguageServerQuota.cs`، `src/Program.cs`، `src/QuotaService.cs`، `src/ProcessGuard.cs`، `src/ProfileStore.cs`، `src/CredentialVault.cs`):**
  - مسدودسازی تکیه‌بر `app_storage.json` پیش‌فرض هنگام فعال بودن `QuotaSwap` یا وجود `switch.pending.dpapi` / `quotaswap.marker`.
  - افزودن ژورنال بازیابی کرش `switch.pending.dpapi` برای سوییچ اکانت، تفکیک `Missing`/`IoError`/`Corrupt` در `LoadStatus` بدون بازنویسی `.bak` سالم هنگام بازیابی، و حالت فقط‌خواندنی `LoadReadOnly()` برای `--list`/`--status`.
  - نوشتن اتمی و بازخوانی/تأیید `quotaswap.marker` پیش از تغییر وضعیت درون‌حافظه، نگهداری قفل لاگ توکن‌محور و چرخش اتمی لاگ بدون حذف پیش‌دستانهٔ `.old`.
  - ردیابی `TrackedProcess` (PID + زمان شروع UTC + نام پردازه) پیش از `CloseMainWindow`/`Kill`، استفاده از `GetLongPathNameW` در مرز دایرکتوری و بررسی reparse point پیش از حذف بازگشتی.
  - تشخیص صحیح `ERROR_NOT_FOUND` در `CredReadW` و کنترل دقیق طول blob در `DeserializeEntries`.
- **سخت‌گیری در پلاگین MCP و نصاب (`plugin/mcp_server.js`، `src/PluginInstaller.cs`، `installer/AntigravitySwitcher.iss`):** انتقال آرگومان‌ها از طریق متغیر محیطی به PowerShell، اعتبارسنجی JSON-RPC و سقف `1 MiB` برای stdin، رد symlink/UNC، CSP سخت‌گیرانه و بررسی `ev.source !== window.parent` در پنل، بررسی `isError` و نمایش هشدارهای `Skipped:` و هشدار همگام‌سازی حین باز بودن Antigravity، اجرای `Antigravity Switcher.exe` با بررسی نام دقیق فایل در `PluginInstaller`، حذف `PrivilegesRequiredOverridesAllowed=dialog` برای نصب تماماً per-user و مشروط‌کردن اجرای مجدد بی‌صدا به `/RELAUNCH=1`.

### Fixed
- **پایداری و دسترس‌پذیری رابط کاربری (`src/MainForm.cs`، `src/Theme.cs`، `src/AccountCard.cs`، `src/Dialogs.cs`، `src/I18n.cs`):** کش‌کردن فونت‌های مشترک (`GetCachedFont`/`GetCachedMonoFont`) در تمام تخصیص‌های بدون مالکیت منوها، `ModelChip` و دیالوگ‌ها بدون dispose شدن فونت‌های مالکیت‌دار، `volatile` برای زبان/پرچم‌های worker، رفع هم‌پوشانی متن/نوار در RTL و مقادیر `NaN`/`Infinity`، افزودن `NoPrefix` و نقش/وضعیت دسترس‌پذیری (`ModernToggle`، swatchها، `ProgressBar`)، هم‌راستاکردن منوی `⋯` در LTR داخل پنجره، آزادسازی امن منابع در `Dispose(bool)` و reverse-dispose کارت‌ها، تعویق reload ظاهری/آپدیت حین باز بودن پنجرهٔ مودال، و استفاده از مسیر مطلق `explorer.exe`.
- **پاک‌سازی کدهای مرده، CI و مستندات:** حذف توابع بدون استفادهٔ `language_server` در حال اجرا و اسکن TCP/لاگ از `src/LanguageServerQuota.cs`، سخت‌گیری `.github/workflows/ci.yml` (`permissions`، `concurrency`، `timeout-minutes`، پین‌کردن اکشن‌های `actions/checkout` و `actions/setup-node` به SHA واقعی و نسخهٔ پین‌شدهٔ Inno Setup `6.4.1`)، بررسی فایل‌های اجباری در `scripts/build.ps1` و `-LiteralPath` در `scripts/build-release.ps1` و `scripts/generate-icon.ps1`، و به‌روزرسانی `README.md` و `README.en.md`.
- **تست‌ها:** افزودن تست راستی‌آزمایی امضای مستقل `UpdateChecker.ReleaseSignatureVerification`، تست یکپارچهٔ واقعی `LanguageServerQuota.RunTempLanguageServerQuota` (با stub درون‌خطی برای حالت‌های `200 OK`، `HTTP 401` و خروج زودرس `42` همراه بررسی env/CSRF/پاک‌سازی `templs.pids`) و تست‌های واحد `NativeProcess.CleanEnvBlockDedup`، `QuotaService.NonFiniteAndNullSafety`، `ProfileStore.ReservedIdsAndReadOnly`، تضاد هش `SHA256SUMS`، `draft`/`prerelease`، نقل‌قول‌های Unicode، بای‌پس `quotaswap.marker` و ثبت هم‌زمان PID — مجموعاً **۴۹ تست C# PASS**.

## [1.21.1] - 2026-12-21

### Changed
- **حذف کامل اسکن حافظهٔ پردازه از روش جایگزین سهمیه (`src/LanguageServerQuota.cs`):** حذف تمام فراخوانی‌های `OpenProcess` / `VirtualQueryEx` / `ReadProcessMemory`؛ روش B اکنون همواره یک `language_server` موقت و ایزوله با توکن CSRF تولیدی خود برنامه (`Guid.NewGuid()`) اجرا می‌کند.
- **همگام‌سازی نام اکانت با ایمیل جیمیل:** پس از شناسایی ایمیل اکانت در ورود یا همگام‌سازی، `ProfileItem.Name` به‌طور خودکار با جیمیل به‌روز می‌شود.
- **هشدار درون‌برنامه‌ای همگام‌سازی حین باز بودن Antigravity:** نمایش نوار هشدار زردرنگ دوزبانه در `MainForm.UpdateSectionHint()` که یادآوری می‌کند همگام‌سازی اکانت غیرفعال در زمان باز بودن Antigravity ممکن است موقتاً نشست زنده را جابه‌جا کند.

### Fixed
- تطابق اکانت فعال وقتی Antigravity با پروفایل دیگری ولی با همان ایمیل اجرا شده است (`agy.onboarding.lastLoginUsername` در `app_storage.json`)، با حفظ نشست زنده در vault پروفایل هدف پس از موفقیت.
- افزودن `ProcessEnvLock`، قفل SHA-256 برای رجیستری PIDهای موقت و `ReadStreamCappedUtf8` با سقف `2 MB`.

## [1.21.0] - 2026-12-21

### Added
- **روش B برای اکانت فعال حتی وقتی Antigravity بسته است یا با پروفایل دیگری اجرا می‌شود:** در نبود `language_server` در حال اجرای همان پروفایل، یک `language_server` موقت با اعتبارنامه‌های زندهٔ همان اکانت اجرا می‌شود (بدون swap) و فقط اگر پروفایل دیگری در حال اجرا باشد و vault موجود باشد، نشست اکانت فعال موقتاً swap می‌شود.
- **تشخیص و ردیابی `language_server` موقت:** ثبت PID در فایل `templs.pids`، حذف آن از `ProcessGuard.CheckRunning` و از انتخابگر LS فعال، و پاک‌سازی خودکار پوشه‌های قدیمی `~/.gemini/agy-quota-*` هنگام شروع GUI.
- ۵ تست واحد جدید (`LanguageServerQuota.CsrfRetryOnUnauthorized`، `PrioritizedUuidScan`، `MainInstanceAndProfileMatch`، `TempPidRegistryAndCleanup`، `PortEnumerationAndLockedLog`) — مجموعاً **۴۶ تست C# PASS**.

### Fixed
- **حلقهٔ توکن CSRF (روش B):** هر پاسخ `401/403` (حتی با بدنهٔ `unauthorized` بدون کلمهٔ `csrf`) «توکن اشتباه» تلقی می‌شود و کاندیدهای بعدی روی پورت لاگ امتحان می‌شوند؛ با سقف ۴۰۰ کاندید و بودجهٔ زمانی ۱۵ ثانیه، اولویت‌دهی به UUIDهای نزدیک به `csrf` و پوشش UUIDهای مرزی بین chunkهای اسکن حافظه.
- **تشخیص پروفایل در حال اجرا:** پردازهٔ کمکی `Antigravity.exe --import=... main.mjs` و پردازه‌های `--type=` نادیده گرفته می‌شوند تا پروفایل `default` خطای مثبت کاذب نداشته باشد.
- **شکاف rollback در سوییچ اکانت:** `credentialsModified` پیش از `ApplyLiveCredentials` ست می‌شود تا خطای نیمه‌کارهٔ اعتبارنامه‌ها هم rollback شود.
- **جلوگیری از همگام‌سازی هم‌زمان در GUI:** در حین هر sync (تکی یا همگانی) دکمه‌های رفرش سایر کارت‌ها غیرفعال می‌شوند و `SyncSingleProfileAsync` با `HasAnySyncing()` محافظت می‌شود.
- **تایم‌اوت `runSyncAll` پلاگین:** افزایش به `max(90s, min(600s, N×80s + 30s))` برای پوشش بدترین حالت روش B.
- **موارد کیفی:** بررسی خروج `language_server` موقت و ثبت لاگ، حذف نسخهٔ هاردکد `2.42.0`، حذف لاگ تکراری `QuotaSync methodB OK`، تلاش غیرمسدودکننده برای قفل در تیک تایمر UI، اعمال تغییرات ظاهری/زبان/حریم خصوصی فقط پس از موفقیت ذخیرهٔ تنظیمات، همگام‌سازی thread-safe پوشهٔ موقت آپدیت، و افزودن `.workbuddy-ai/` به `.gitignore`.
- **یافتن پورت `language_server` در حال اجرا (باگ کشف‌شده در اعتبارسنجی زنده):** خواندن `language_server.log` با `FileShare.ReadWrite | FileShare.Delete` انجام می‌شود (قبلاً `File.ReadAllText` به‌خاطر باز بودن لاگ توسط LS خطای sharing می‌داد و پورت لاگ نادیده گرفته می‌شد)؛ شمارش پورت‌های Listen هر PID با P/Invoke `iphlpapi!GetExtendedTcpTable` انجام می‌شود و دیگر به `powershell.exe`/`Get-NetTCPConnection` با تایم‌اوت ۶ ثانیه وابسته نیست.
- **رفع شکست روش B موقت در محیط‌هایی با متغیرهای محیطی هم‌نام با حروف بزرگ/کوچک:** اگر پردازهٔ والد هر دو `HTTPS_PROXY` و `https_proxy` (یا مشابه آن) را داشته باشد، `ProcessStartInfo.EnvironmentVariables` استثنای «Item has already been added» می‌داد و روش B موقت همیشه شکست می‌خورد؛ اکنون تکراری‌ها موقتاً حذف و پس از ساخت پردازه بازگردانده می‌شوند.
- **اعتبارسنجی فایل `SHA256SUMS.txt` در `scripts/build-release.ps1`:** پس از نوشتن، محتوای فایل بازخوانی و با هش‌های محاسبه‌شده مقایسه می‌شود تا فایل خالی/صفرشده (مشاهده‌شده در بیلد ۱.۲۱.۰) بی‌صدا منتشر نشود.

## [1.20.0] - 2026-12-21

### Added
- **روش جایگزین خودکار سهمیه از `language_server` (Fallback) هنگام خطای `agy.exe`:**
  - هر دو مسیر رفرش تکی (`↻`) و همگانی (Sync All) و دستورهای CLI (`--sync-quota` / `--sync-all`) ابتدا **روش A** (`agy.exe usage --json` + `agy.exe models`) را اجرا می‌کنند؛ اگر خطا بدهد (مثل `Eligibility check failed` / کشور پشتیبانی‌نشده)، به‌صورت خودکار **روش B** یعنی RPC لوکال `exa.language_server_pb.LanguageServerService/RetrieveUserQuotaSummary` با `forceRefresh: true` اجرا می‌شود (ماژول جدید `src/LanguageServerQuota.cs`).
  - **اکانت فعال:** اگر Antigravity با همان پروفایل در حال اجرا باشد، سهمیه از همان `language_server` در حال اجرا خوانده می‌شود (تأیید تطابق `--user-data-dir`، کش توکن CSRF بر اساس PID/زمان شروع، و اسکن فقط‌خواندنی حافظه برای UUID توکن CSRF که با هر اجرای Antigravity عوض می‌شود).
  - **اکانت غیرفعال:** نشست ذخیره‌شدهٔ اکانت موقتاً از vault اعمال و یک `language_server` موقت و ایزوله (با `--app_data_dir` یکتا و توکن CSRF اختصاصی خود برنامه) اجرا می‌شود، سهمیه خوانده و در پایان پردازه بسته، پوشهٔ موقت حذف و نشست اکانت فعال بازیابی می‌شود؛ از همان ژورنال بازیابی/قفل `ExecuteQuotaSwap` استفاده می‌شود و در صورت refresh شدن توکن توسط LS، نسخهٔ به‌روز در vault اکانت ذخیره می‌گردد.
  - در حالت fallback لیست مدل‌های قبلی همان پروفایل (`AvailableModels`) حفظ می‌شود تا نشانگر مدل‌ها صفر نشود.
  - پیام خطای نهایی در صورت شکست هر دو روش، خطای روش A را همراه با علت شکست روش جایگزین نمایش می‌دهد.
- افزودن ۴ تست واحد جدید (`LanguageServerQuota.ParseQuotaJson`، `LanguageServerQuota.UuidV4Scan`، `LanguageServerQuota.ExeDiscovery`، `QuotaService.PreserveAvailableModels`) — مجموعاً **۴۱ تست C# PASS**.
- افزایش timeout پویا در `runSyncAll` پلاگین MCP (۷۵ تا ۴۸۰ ثانیه) برای پوشش زمان اجرای fallback در اکانت‌های متعدد.
- به‌روزرسانی مستندات `README.md` و `README.en.md` برای توضیح روش جایگزین.

## [1.19.3] - 2026-12-21

### Fixed
- **سخت‌سازی و پاک‌سازی ماژول آپدیت (`src/UpdateChecker.cs` و `src/Dialogs.cs`):**
  - پاک‌سازی خودکار پوشه‌های قدیمی `%TEMP%\AntigravitySwitcherUpdate\` هنگام اجرای GUI (`CleanupStaleTempDirs`)، حذف فلگ زائد `/RESTARTAPPLICATIONS` هنگام اجرای نصاب (بازراه‌اندازی توسط `skipifnotsilent` انجام می‌شود) و پاک‌سازی `_tempDir` در همهٔ حالات لغو/خطا (`!_launchingUpdate`).
  - پاک‌سازی نام فایل asset با `SanitizeAssetFileName` (`Path.GetFileName`)، بررسی دستی تمام تغییرمسیرهای (redirect) دانلود با `IsTrustedDownloadHost` (`AllowAutoRedirect = false`)، بررسی `api.github.com` و محدودکردن حجم پاسخ JSON به `1 MB` (`TryReadCappedUtf8`).
  - جلوگیری از باز شدن خودکار پنجرهٔ مودال آپدیت حین اجرای سوییچ یا همگام‌سازی (فقط چراغ قرمز هدر روشن می‌شود).
  - اصلاح متن پرسش در `UpdateDialog` وقتی `canAutoInstall` برابر `false` است، و نگه داشتن `Enabled = _canAutoInstall` در `ResetUiAfterFailure`.
- **بهبود ظاهری دکمهٔ وضعیت آپدیت (`src/Theme.cs` و `src/MainForm.cs`):**
  - حفظ ته‌رنگ سبز/قرمز/زرد دکمه در حالت hover، و افزایش سقف عرض پویا از `138px` به `168px` برای سازگاری با شماره‌نسخه‌های طولانی آینده.

## [1.19.2] - 2026-12-21

### Changed
- جمع‌وجور شدن عرض دکمهٔ وضعیت آپدیت در هدر در **همهٔ حالت‌ها** (از جمله **در حال بررسی… / Checking…**، آماده و خطای بررسی) بر اساس عرض واقعی متن (`96–138px`).

## [1.19.1] - 2026-12-21

### Changed
- در حالت‌های **سبز** (`به‌روز هستید` / `Up to date`) و **قرمز** (`آپدیت vX.Y.Z` / `Update vX.Y.Z`) عرض دکمهٔ وضعیت آپدیت در هدر به‌صورت دقیق و جمع‌وجورتر تنظیم شد و اندازهٔ فونت متن آن از `8.1pt` به `9.0pt` افزایش یافت.

## [1.19.0] - 2026-12-21

### Added
- **بررسی خودکار آپدیت هنگام اجرا با چراغ وضعیت در هدر:**
  - هنگام شروع GUI (با کلید اختیاری **چک آپدیت / Auto Update** با پیش‌فرض روشن در نوار پایین)، آخرین نسخه از GitHub Releases بررسی می‌شود (در حالت `--tray` با Balloon Tip اعلان می‌شود).
  - نمایش چراغ وضعیت کوتاه در هدر: **چراغ سبز** (`به‌روز هستید` / `Up to date`)، **چراغ قرمز** (`آپدیت vX.Y.Z` / `Update vX.Y.Z`)، **چراغ زرد** (`خطای بررسی` / `Check failed`).
- **دانلود درون‌برنامه‌ای + تأیید SHA-256 + نصب/جایگزینی امن (گزینه ۱):**
  - تشخیص خودکار حالت نصب (**Setup** با `unins000.exe` یا **Portable**)، دانلود فایل متناسب + `SHA256SUMS.txt` در `%TEMP%` با نوار پیشرفت و دکمهٔ لغو، اعتبارسنجی اجباری SHA-256 و هاست‌های مجاز (`github.com` / `*.githubusercontent.com`)، حذف فایل در صورت عدم تطابق هش، جلوگیری از آپدیت هنگام اجرای Switch/Sync، و بازراه‌اندازی خودکار پس از نصب.
  - افزودن `skipifnotsilent` در `installer/AntigravitySwitcher.iss` تا آپگرید `/SILENT` برنامه را دوباره اجرا کند.
  - افزودن ۲ تست واحد جدید (`UpdateChecker.Sha256HostAndScript` و `SwitcherConfig.AutoCheckUpdatesBackCompat`) — مجموعاً **۳۷ تست C# PASS**.

## [1.18.1] - 2026-12-21

### Changed
- افزایش حداقل عرض پنجرهٔ اصلی از `860` به `960` پیکسل (`MinimumSize = 960×560` و اندازهٔ اولیه `960×650`) برای فضای بهتر در هدر و کارت‌ها.

## [1.18.0] - 2026-12-21

### Added
- **بررسی دستی آپدیت (Update Checker):**
  - افزودن دکمهٔ **بررسی آپدیت** (و کلیک روی نشانگر نسخه و منوی System Tray) با ماژول جدید `src/UpdateChecker.cs` و دیالوگ مدرن `UpdateDialog`.
  - بررسی آخرین نسخه از GitHub Releases API (فقط هنگام کلیک کاربر، با پشتیبانی TLS 1.2 روی `.NET Framework 4.0+` و اعتبارسنجی دقیق دامین/مسیر لینک‌های `https://github.com/RahmanTabeshan/Antigravity-Switcher/`).
- افزودن مرحلهٔ کامپایل Inno Setup (`installer/AntigravitySwitcher.iss`) به CI در `.github/workflows/ci.yml`.

### Fixed
- **ثبت `quotaswap.marker` حین بازیابی crash (`QuotaService.RecoverPendingQuotaSwapUnderLock`):** جلوگیری از بازنویسی ایمیل `default` پس از بازیابی از `quotaswap.pending.dpapi`.
- **قفل‌گذاری کامل نوشتن‌های `profiles.json` در GUI (`ProfileStore.MutateConfigLocked` و `RefreshAccountEmailsLocked`)** و خواندنی نگه‌داشتن دستورهای `--list` و `--status` (اجرای `RefreshAccountEmails` فقط در GUI).
- **بررسی `null` در `QuotaDetailDialog` و `QuotaGroupCard`** (`Dialogs.cs`) و محافظت در برابر خروج ناگهانی از برنامه (دکمهٔ X / Tray Exit) هنگام اجرای سوییچ یا همگام‌سازی.
- **تک‌خطی‌کردن خروجی‌های `ERROR` و `SKIP\t` در CLI (`Program.OneLine`)** تا خط دوم پیام `Eligibility check failed` در پلاگین MCP حذف نشود، و رد کردن آرگومان سوم ناشناخته در `--switch`.
- **رفع جزئیات UI و دسترسی‌پذیری:** تاریخ‌های `CultureInfo.InvariantCulture` در `Theme.FormatRelativePast`، ناوبری کیبورد و کنتراست Light Mode برای انتخاب رنگ کارت (`ColorSwatchControl`)، رعایت `PrivacyMode` در `AccessibleName` کارت و گسترش نوار سهمیه هنگام وجود فقط یکی از محدودیت‌های `5h`/`weekly`، همگام‌سازی زندهٔ `CloseToTray`، و `CloseApplications=yes` در نصب‌کننده.
- **پلاگین و تست‌ها:** تلاش مجدد قفل در `logSwitchEvent` پلاگین، به‌روزرسانی متن وضعیت `Switch` و `SKILL.md`، محدودکردن fallback تطبیق `language_server` به `\antigravity\resources\`، و افزودن تست‌های رگرسیون جدید در `tests/CoreTests.cs` (۳۵ تست PASS).

## [1.17.0] - 2026-12-21

### Fixed
- **رفع بازنویسی تنظیمات با نسخهٔ کهنه در CLI و GUI (`Program.MergeQuotaSnapshot`):**
  - `--sync-quota`، `--sync-all` و همگام‌سازی‌های GUI اکنون سهمیه را داخل `switcher.agylock` با reload مجدد `profiles.json` فقط روی فیلد `Quota` ادغام می‌کنند تا تغییرات هم‌زمان `ActiveProfileId`، زبان یا تم هیچ‌گاه بازنویسی نشوند.
- **ایمن‌سازی `QuotaSwap` با ژورنال بازیابی رمزگذاری‌شده و Rollback واقعی:**
  - پیش از دست‌زدن به Credential Manager زنده، وضعیت فعلی (حتی اگر خالی باشد) با DPAPI در `quotaswap.pending.dpapi` ذخیره می‌شود و در اجرای بعدی به‌صورت خودکار بازیابی می‌گردد.
  - پرچم `attemptSwap` پیش از `ApplyLiveCredentials(targetCreds)` ست می‌شود تا شکست‌های جزئی نیز به نشست قبلی بازگردانده شوند.
  - شکست بازیابی در `finally` یک بار retry می‌شود؛ در صورت شکست مجدد، ژورنال بازیابی نگه داشته شده و پیام خطای صادقانه نمایش داده می‌شود.
- **قفل‌گذاری و مسدودسازی دوطرفه در `QuotaService` و `MainForm`:**
  - `FetchQuotaForProfile` حتی برای اکانت فعال نیز `switcher.agylock` را می‌گیرد و `ActiveProfileId` معتبر را از دیسک می‌خواند.
  - `SwitchToProfileAsync` هنگام اجرای sync تکی یا جمعی، و `SyncAllProfilesAsync` هنگام اجرای sync تکی مسدود می‌شوند و دسترسی به `_syncingIds` با قفل (`_syncingIdsLock`) thread-safe شده است.
- **محافظت cross-process از ایمیل پروفایل `default`:**
  - نشانگر زمان تغییر `app_storage.json` اکنون علاوه بر حافظه، روی دیسک (`quotaswap.marker`) ذخیره می‌شود و همراه با `quotaswap.pending.dpapi` بین CLI و GUI همگام است.
- **سخت‌سازی پلاگین MCP (`plugin/mcp_server.js`):**
  - محاسبهٔ پویای timeout در `runSyncAll` متناسب با تعداد اکانت‌ها (۶۰ تا ۳۰۰ ثانیه) و پیام خطای شفاف‌تر.
  - افزودن دستور `--set-language <fa|en>` به CLI و واگذاری تغییر زبان پلاگین به آن؛ در مسیر fallback نیز نتیجهٔ `waitForSwitcherLockIfPresent` بررسی شده و `profiles.json.bak` به‌روزرسانی می‌شود.
  - فیلتر کردن ورودی‌های `null` در `Profiles` و افزودن `--from-plugin` به `switch_account` / `app_switch_account` تا حتی در صورت بسته بودن Antigravity نیز دیالوگ تأیید نمایش داده شود.
- **سایر اصلاحات ایمنی و کیفیت:**
  - حذف ورودی‌های `null`، یکتاسازی شناسه‌های تکراری و اعتبارسنجی `ActiveProfileId` در `ProfileStore.Normalize` و افزودن بررسی `null` در `FindById` و `FormatDetailedReport`.
  - نمایش دیالوگ تأیید «Safe Restart» هنگام سوییچ از System Tray (حتی وقتی پنجره مخفی است).
  - جداسازی مسیر لاگ تست‌ها (`Program.LogDirectoryOverride`) تا اجرای تست‌ها `switch.log` واقعی را آلوده نکند.
  - یکسان‌سازی تاریخ‌های `switch.log` و فایل‌های `.corrupt.*` با UTC میلادی (`CultureInfo.InvariantCulture`) و هماهنگ‌سازی `switch.log.lock` بین C# و پلاگین.
  - پیام بومی‌شدهٔ روشن‌تر برای timeout (`-2`) و خطای `Eligibility check failed` در `QuotaService.cs` و جلوگیری از انتظار نامحدود روی `outTask`/`errTask`.
  - دقیق‌سازی عبارت امنیتی در `README.md` و مستندسازی رفتار `QuotaSwap` و sign-out.
  - افزودن ۹ تست رگرسیون جدید در `tests/CoreTests.cs` و تست‌های `null` و `.bak` در `tests/RunTests.ps1`.

## [1.16.2] - 2026-12-21

### Fixed
- **رفع باگ بازنویسی نام نمایشی (`AccountEmail`) اکانت پیش‌فرض و اکانت‌های غیرفعال:**
  - وقتی ابزارهای بیرونی مثل `agy.exe` روی اکانت دیگری اجرا می‌شدند، مقدار `agy.onboarding.lastLoginUsername` در فایل سیستم `AppData\Roaming\Antigravity\app_storage.json` تغییر می‌کرد و `ProfileStore.RefreshAccountEmails()` نام نمایشی پروفایل `default` را با ایمیل اکانت دیگر جایگزین می‌کرد (نمایش ایمیل تکراری روی دو کارت).
  - اکنون `RefreshAccountEmails` هیچ‌گاه ایمیل پروفایل `default` را وقتی غیرفعال است نمی‌خواند، ایمیل ازپیش‌ثبت‌شدهٔ هیچ پروفایل غیرفعالی را بازنویسی نمی‌کند، هنگام `QuotaSwap` (یا وقتی زمان تغییر فایل `default\app_storage.json` متعلق به `QuotaSwap` یا قدیمی‌تر از `LastUsedAt` باشد) از آن صرف‌نظر می‌کند.
  - افزودن تست‌های رگرسیون کامل در `ProfileStore.RefreshAccountEmails` (`tests/CoreTests.cs`).

## [1.16.1] - 2026-12-21

### Fixed
- **پلاگین MCP ([plugin/mcp_server.js](plugin/mcp_server.js)):**
  - اجرای rotation در `logSwitchEvent` فقط هنگام در دست داشتن واقعی قفل (`if (lockFd !== null)`)
  - افزودن گارد `fellBack` در `spawnOutsideJob` برای جلوگیری از اجرای مضاعف `fallback`
  - افزودن `.on('error', () => {})` روی `taskkill.exe` در timeout تابع `runSyncAll`
  - افزودن پیام حالت خالی (دوزبانه) در پنل پلاگین وقتی هیچ اکانتی ذخیره نشده است

## [1.16.0] - 2026-12-21

### Fixed
- **پلاگین MCP ([plugin/mcp_server.js](plugin/mcp_server.js)):**
  - رفع race در `spawnDetachedChecked` (منتظر ماندن برای رویداد `spawn` قبل از `resolve()` تا `reject()` در `error` بی‌اثر نباشد) و بررسی `path.isAbsolute` در `getSwitcherExe()`
  - تبدیل `sleepSync` (busy-wait) به `delay` ناهمگام (`setTimeout`) و برگرداندن `isError: true` واقعی در `app_set_language` هنگام شکست نوشتن یا خراب بودن `profiles.json`
  - استفاده از `taskkill.exe /T /F /PID` هنگام timeout در `runSyncAll` برای جلوگیری از یتیم ماندن `agy.exe`
  - یکتاسازی نام مدل‌های پایه (`getDistinctBaseModelCount`) هم‌تراز با `QuotaService.cs`
  - اعمال `PrivacyMode` در خروجی پنل پلاگین و `list_accounts`
  - افزودن lockfile موقت (`switch.log.lock` با پاک‌سازی قفل کهنه) هنگام rotation لاگ
- **هسته و CLI:**
  - پردازش دستورهای خالص `--version`/`-v`، `--help`/`-h`، `--install-plugin` و `--uninstall-plugin` پیش از `store.Load()` در `Program.cs` (بدون ایجاد فایل روی دیسک)
  - خطای مشخص با کد خروج `1` برای فلگ‌های ناشناخته و `--switch` بدون آرگومان (به‌جای باز شدن بی‌صدای GUI)
  - نمایش پیام شفاف «اجرای مجدد اکانت فعال» هنگام سوییچ به پروفایلی که از قبل فعال است
  - قفل‌گذاری `_syncRoot` در `ProfileStore.Load()` و `RollbackFromBackup()` برای یکدستی کامل هم‌زمانی

### Changed
- به‌روزرسانی خودکار پلاگین ازپیش‌نصب‌شده هنگام ارتقای نسخه در `installer/AntigravitySwitcher.iss` (`ShouldAutoUpdatePlugin`)
- تغییر نام `$args` به `$cscArgs` در `scripts/build.ps1` (حذف shadowing متغیر رزروشدهٔ PowerShell)
- تقویت `tests/RunTests.ps1` با timeout سخت `15s`، بستن تمیز `rl`، تست یکتاسازی `modelCount`، تست `PrivacyMode`، تست خطای `app_set_language` و بررسی پاک شدن `switch.log.lock`

## [1.15.0] - 2026-12-21

### Fixed
- محافظت `try/catch/finally` روی workerهای غیرمسدودکنندهٔ `SwitchToProfileAsync`، `SyncSingleProfileAsync` و `SyncAllProfilesAsync` در `MainForm.cs` تا `_isSwitchRunning`، `_isSyncAllRunning` و `_syncingIds` هیچ‌گاه روی حالت قفل باقی نمانند
- جلوگیری از اجرای هم‌زمان `Sync` / `Sync All` در حین سوییچ اکانت در `MainForm.cs`
- انتقال `SanitizeProfileId` به داخل بلوک `try` و بررسی/لاگ واقعی نتیجهٔ rollback در `Program.PerformSwitch` (نمایش پیام صادقانه در صورت شکست بازیابی)
- رفع نشت مداوم `ToolStripMenuItem` و `Font` در `RebuildTrayMenu()` (`MainForm.cs`) و آزادسازی `_trayBoldFont` در `OnFormClosing`
- سخت‌سازی `CredentialVault.cs`: بررسی `IsManagedTarget` در `ApplyLiveCredentials`، صفر کردن بافر داخلی `MemoryStream` در `SerializeEntries` و بررسی دقیق `ERROR_NOT_FOUND` (`1168`) در `DeleteGenericCredential`
- رعایت کامل `PrivacyMode` در پیام حذف پروفایل، خلاصهٔ خطای `Sync All` و پیام خطای `PerformSwitch`
- نقل‌قول کردن مسیر پوشه‌ها هنگام فراخوانی `explorer.exe` در `MainForm.cs`

### Changed
- یکپارچه‌سازی `scripts/install-plugin.ps1` با فراخوانی مستقیم `Antigravity Switcher.exe --install-plugin` / `--uninstall-plugin` (حذف منطق تکراری و غیراتمی)
- افزودن تست‌های `CredentialVault.ApplyRejectsUnmanagedTarget` و `Program.PerformSwitchMissingTarget` در `tests/CoreTests.cs`

## [1.14.0] - 2026-12-20

### Added
- همگام‌سازی زندهٔ `profiles.json` در `MainForm` (`ReloadConfigIfChangedOnDisk` و `SaveConfigAndTrack`) برای جلوگیری از بازنویسی تغییرات بیرونی پلاگین یا `--switch` روی دادهٔ داخل حافظه
- قفل بین‌پروسسی `Local\AntigravitySwitcher.LogLock` برای چرخش امن `switch.log`
- پشتیبانی کامل از ناوبری کیبورد (`TabStop`، فوکوس قابل مشاهده، `Enter`/`Space`، `AccessibleRole` و `AccessibleName`) در `ModernButton`، `ModernSelectBox`، `ModernToggle` و `AccountCard`
- گسترش تست‌های خودکار (`ProfileStore.TryReloadExisting`، `ProcessGuard.IsInsideDirectory` و contention قفل، `Launcher.FindAntigravityExe`، نصب/حذف ایمن `PluginInstaller` در پوشهٔ موقت، `QuotaService` snapshot، بررسی نبود UTF-8 BOM در `VERSION`، اعتبارسنجی `targetId` و نام فایل اجرایی و چرخش لاگ در `mcp_server.js`)

### Changed
- اجرای غیرمسدودکنندهٔ (Async) جابه‌جایی اکانت در `MainForm` (هم از کارت و هم از System Tray) با بازگرداندن موقعیت اسکرول در `RefreshProfilesUi`
- ذخیرهٔ فایل `VERSION` بدون UTF-8 BOM در `scripts/build.ps1`
- ارتقای اکشن‌های CI به `actions/checkout@v7` و `actions/setup-node@v7` (Node 22) و افزودن `paths-ignore` برای تغییرات صرفاً مستنداتی
- ذکر صریح پیش‌نیاز `Node.js` فقط برای پلاگین اختیاری داخل `README.md` و `README.en.md`
- حذف متد بلااستفادهٔ `Theme.GetModeLabel` و پارامتر اضافی `antigravityExePath` در `ShortcutHelper.CreateProfileShortcut`

### Fixed
- خارج کردن دیالوگ‌های تأیید **Close & Switch** و **Force Close** از داخل قفل `switcher.agylock` در `Program.PerformSwitch` و reload آخرین تنظیمات پس از گرفتن قفل
- ارسال snapshot ثابت `activeProfileId` به `QuotaService.FetchQuotaForProfile` روی ترد پس‌زمینه برای حذف race condition هنگام تغییر هم‌زمان پروفایل فعال
- رفع نشت handleهای `Font` و `Icon` در `ModernDialog` و آزادسازی `ContextMenuStrip` / `Bitmap` منوها هنگام بسته شدن در `MainForm`
- نمایش خطای واقعی به‌جای `catch { }` خاموش در ذخیره‌سازی تنظیمات داخل `MainForm`
- اصلاح شرط ایمنی واقعی در `PluginInstaller.UninstallFrom` (مقایسه با پوشهٔ والد `plugins` و رد کردن symlink/junction) و جایگزینی `EscapeJsonString` با `JavaScriptSerializer`
- اصلاح تطبیق مرز پوشه در `ProcessGuard.IsInsideDirectory` (جلوگیری از match اشتباه `Antigravity-Backup`)
- اعتبارسنجی سخت‌گیرانهٔ `targetId` (`^[a-z0-9_-]{1,64}$`)، بررسی نام فایل `Antigravity Switcher.exe` و گزارش خطای واقعی WMI/fallback در `plugin/mcp_server.js`
- اصلاح چیدمان RTL/LTR در `ProfileEditDialog` (`_noteBox`، رنگ‌ها و دکمه‌ها)، `QuotaDetailDialog` و `QuotaGroupCard`
- عبور دادن `profile.Id` از `ProfileStore.SanitizeProfileId` در `ShortcutHelper.cs`

## [1.13.0] - 2026-12-20

### Added
- مجموعهٔ تست خودکار بدون وابستگی (`tests/CoreTests.cs` و `tests/RunTests.ps1`) شامل تست‌های `ProfileStore`، رمزنگاری/بازیابی DPAPI در `CredentialVault`، `QuotaService`، `I18n`، `Theme` و تست smoke JSON-RPC پلاگین `mcp_server.js` همراه با بررسی یکپارچگی نسخه
- گردش‌کار GitHub Actions CI (`.github/workflows/ci.yml`) روی `windows-latest` برای بیلد، تست خودکار، `node --check` و تست CLI
- فایل `.gitattributes` برای یکدست‌سازی پایان خطوط (LF/CRLF) و فایل‌های باینری

### Changed
- همگام‌سازی خودکار نسخه در `VERSION`، `src/AssemblyInfo.cs`، `plugin/plugin.json`، `plugin/mcp_server.js` (`SERVER_INFO.version` و `appInfo.version`) و `installer/AntigravitySwitcher.iss` از طریق `scripts/build.ps1`
- بومی‌سازی کامل تمام پیام‌های خطای باقیمانده (از جمله `ProfileStore`، `CredentialVault`، `Launcher`، `PluginInstaller`، `ProcessGuard`، `ShortcutHelper`، `QuotaService`، `Program` و `Theme.GetModeLabel`) بر پایهٔ `I18n`
- چرخش خودکار `switch.log` در سقف `256 KB` به `switch.log.old` در هم برنامهٔ دسکتاپ و هم `mcp_server.js`
- افزودن `EventWaitHandle` (`Local\AntigravitySwitcher.ShowWindow`) برای بیدار کردن و نمایش پنجرهٔ موجود هنگام اجرای مجدد فایل `.exe` از حالت System Tray
- افزودن `README.en.md` به فایل نصبی Inno Setup و یادداشت توضیحی دربارهٔ اجرای `[UninstallRun]` فقط در حذف کامل (نه ارتقا)
- حذف فایل نمونهٔ استفاده‌نشدهٔ `plugin/mcp_config.json` (این فایل هنگام نصب به‌صورت پویا ساخته می‌شود)

### Fixed
- رفع نشت handle گرافیکی (GDI) در `Theme.LoadAppIcon()` (`DestroyIcon` و `Dispose`) و فونت‌ها در `ModernDialog` و آزادسازی صحیح منابع در `MainForm.OnFormClosing` و تعویض `_trayMenu`
- قفل هم‌زمانی (`_syncRoot`) و تلاش مجدد در `ProfileStore.SaveAtomic`، همچنین قفل‌سنجی/retry در `updateLanguageSetting` و دریافت `stdout`/`stderr` در `runSyncAll` داخل `mcp_server.js`
- انتقال نوشتن `capture.Quota` و `SaveAtomic` به رشتهٔ رابط کاربری (`BeginInvoke`) در `SyncAllProfilesAsync`
- جلوگیری از حذف پروفایل فعال هم در منطق `ProfileStore.RemoveProfileFromList` و هم در منوی کارت (`MainForm`)
- دقیق‌تر کردن بررسی مسیر حذف در `PluginInstaller.Uninstall()` (مقایسهٔ دقیق `string.Equals` به‌جای `EndsWith`)
- افزودن `taskkill.exe /T /F /PID` هنگام timeout در `QuotaService.RunProcess` و اصلاح `PrettyPrintJson` برای فشرده نگه داشتن `{}` و `[]` خالی

## [1.12.0] - 2026-12-20

### Added
- اسکریپت ساخت نصاب رسمی ویندوز با **Inno Setup** (`installer/AntigravitySwitcher.iss`) و اسکریپت `scripts/build-release.ps1` برای تولید هم‌زمان **فایل نصبی (`Setup.exe`)**، **فایل پرتابل (`Portable.exe`)** و `SHA256SUMS.txt`
- تیک اختیاری **«Add optional shortcut plugin inside Antigravity»** داخل ویزارد نصاب و حذف تمیز پلاگین در هنگام Uninstall (با حفظ پروفایل‌های ذخیره‌شده)
- پارامترهای خط فرمان `--install-plugin` و `--uninstall-plugin` در `Program.cs`

## [1.11.1] - 2026-12-20

### Changed
- تغییر زبان پیش‌فرض برنامهٔ دسکتاپ (`Models.cs` و `I18n.cs`) و پلاگین (`mcp_server.js`) به **انگلیسی (`en`)**

## [1.11.0] - 2026-12-20

### Added
- دکمهٔ تغییر زبان دوزبانه (پرچم ایران / بریتانیا: **`فارسی` ↔ `EN`**) داخل خود پنل پلاگین `Account Switcher` با همگام‌سازی خودکار با تنظیم زبان برنامهٔ دسکتاپ (`app_set_language` و به‌روزرسانی اتمی `Language` در `profiles.json`)

## [1.10.3] - 2026-12-20

### Fixed
- رفع پنهان ماندن مودال تأیید سوییچ پشت پنجرهٔ Antigravity هنگام اجرا از طریق پلاگین یا شورتکات (`--switch`): فعال‌سازی `TopMost = true`، `ShowInTaskbar = true`، آیکون برنامه و `SetForegroundWindow` وقتی `owner == null` است
- فراخوانی `Application.EnableVisualStyles()` پیش از نمایش دیالوگ در حالت `--switch`
- به‌روزرسانی متن وضعیت داخل پنل پلاگین پس از باز شدن پنجرهٔ تأیید

## [1.10.2] - 2026-12-20

### Added
- افزودن لاگ تشخیصی بدون اطلاعات حساس (`%LOCALAPPDATA%\AntigravitySwitcher\switch.log`) در `Program.cs` و `mcp_server.js` (فقط زمان، مرحله و کد خروج — بدون هیچ توکن یا ایمیل)
- استفاده از `-EncodedCommand` (UTF-16LE Base64) در فراخوانی WMI `Win32_Process.Create` برای حذف هرگونه خطای escaping مسیرها و آرگومان‌ها

## [1.10.1] - 2026-12-20

### Fixed
- رفع باگ بسته شدن Antigravity بدون باز شدن اکانت جدید هنگام سوییچ از داخل پلاگین: اجرای `Antigravity Switcher.exe --switch <id>` از طریق WMI (`Win32_Process.Create`) تا کاملاً **خارج از Windows Job Object** پردازه‌های `Antigravity.exe` / `language_server.exe` اجرا شود و با بسته شدن Antigravity متوقف نشود

## [1.10.0] - 2026-12-20

### Added
- پلاگین رسمی سراسری `account-switcher` (`plugin/plugin.json`, `plugin/mcp_server.js`, `plugin/assets/logo.svg`, `plugin/skills/account-switcher/SKILL.md`) با ورودی سریع در **نوار کناری (`global`)** و **پنل کناری (`aux_pane`)** Antigravity، بدون نیاز به پکیج npm و با اجرای **`detached`** فایل `Antigravity Switcher.exe`
- دکمهٔ اختیاری **«افزودن به Antigravity»** (`Add to Antigravity`) داخل داک پایین برنامه با کلاس `PluginInstaller.cs` (فایل‌های پلاگین داخل خود `.exe` تعبیه شده‌اند) همراه با امکان به‌روزرسانی، بازکردن پوشهٔ پلاگین و حذف در هر زمان
- اسکریپت CLI `scripts/install-plugin.ps1` برای نصب یا حذف دستی پلاگین

## [1.9.0] - 2026-12-20

### Added
- دکمهٔ برداری **به‌روزرسانی (`↻`)** داخل کارت **هر اکانت** برای همگام‌سازی غیرمسدودکنندهٔ (Async) سهمیه و مدل‌های همان اکانت (حتی برای اکانت‌های غیرفعال، با جابه‌جایی موقت و امن تحت قفل `switcher.agylock` و بازیابی تضمینی در `finally`)
- ارتقای دکمهٔ پایین پنجره به **«همگام‌سازی همه» (`Sync All`)** برای به‌روزرسانی سهمیه و مدل‌های تمام اکانت‌های متصل همراه با خلاصهٔ نتیجه
- پشتیبانی از `--sync-quota <profile-id>` و `--sync-all` در خط فرمان

## [1.8.2] - 2026-12-20

### Changed
- حذف قاب/حاشیه و پس‌زمینهٔ آیکون برنامه و بزرگ‌تر کردن قوس‌های دولایهٔ Antigravity روی پس‌زمینهٔ کاملاً شفاف (`assets/app.ico`) تا در نمایش دسکتاپ هم‌اندازه و هماهنگ با لوگوی اصلی Antigravity باشد

## [1.8.1] - 2026-12-20

### Changed
- بازطراحی آیکون اختصاصی برنامه (`assets/app.ico`) با الهام مستقیم از قوس رنگین‌کمانی لوگوی **Antigravity** (آبی / سبز / طلایی / نارنجی-قرمز) به‌صورت دولایه داخل قاب تیرهٔ گرد با نشانگر دایره‌ای **`⇄`** تا هم کاملاً مرتبط با Antigravity باشد و هم در Taskbar و دسکتاپ فوراً از آن متمایز شود

## [1.8.0] - 2026-12-20

### Added
- طراحی و تولید آیکون اختصاصی و کاملاً متمایز از Antigravity (`assets/app.ico` در ۷ اندازهٔ `16` تا `256` پیکسل با تم زمردی-فیروزه‌ای-آبی، دو پروفایل لایه‌ای و نشانگر طلایی سوییچ) با اسکریپت `scripts/generate-icon.ps1`
- تعبیهٔ آیکون به‌صورت `/win32icon:` داخل فایل `.exe` و هماهنگ‌سازی کامل آیکون هدر، Taskbar، نوار عنوان، System Tray و شورتکات‌های دسکتاپ/استارت‌منو
- اضافه شدن پرچم برداری ایران (برای **فارسی**) و بریتانیا (برای **English**) داخل سلکت‌باکس تغییر زبان و منوی بازشوی آن

## [1.7.2] - 2026-12-20

### Fixed
- رفع باگ آینه‌سازی `RightToLeft.Yes` + `TextAlign` در WinForms و راست‌چین شدن واقعی تیتر و متن مودال‌ها (`ModernDialog` با رندر مستقیم `TextRenderer.DrawText`)، برچسب‌های پنجره‌های ویرایش/جزئیات و نوار عنوان لیست اکانت‌ها در حالت فارسی

## [1.7.1] - 2026-12-20

### Fixed
- یکدست‌سازی عنوان نوار پنجرهٔ مودال‌ها (`Antigravity Switcher`) و رفع به‌هم‌ریختگی Bidi در متن فارسی مودال تأیید سوییچ

## [1.7.0] - 2026-12-20

### Added
- کامپوننت مودال هماهنگ با UI برنامه (`ModernDialog`) با فونت وزیرمتن، پشتیبانی زنده از تم تاریک/روشن، زبان فارسی/انگلیسی و نوار عنوان بومی ویندوز

### Changed
- جایگزینی تمام پنجره‌های پیش‌فرض `MessageBox.Show` ویندوز (شامل مودال تأیید سوییچ، بستن امن/اجباری، افزودن اکانت، حذف و خطاها) با `ModernDialog`
- نمایش ایمیل/نام نمایشی واقعی (`target.DisplayName`) و رعایت حالت مخفی‌سازی در مودال تأیید سوییچ
- حذف `+` از دکمهٔ **«افزودن اکانت»** (`Add Account`)، بزرگ‌تر کردن فونت متن (`9.6pt Bold`) و تیره‌تر کردن رنگ سبز دکمه (`#047857` / `#065F46`) برای خوانایی بالاتر

## [1.6.1] - 2026-12-20

### Fixed
- نمایش صحیح کاراکتر `&` در زیرعنوان انگلیسی (`UseMnemonic = false`)

## [1.6.0] - 2026-12-20

### Added
- پشتیبانی کامل دوزبانه (**فارسی RTL / English LTR**) با ماژول `I18n.cs`، سوییچ زنده بدون نیاز به ری‌استارت و ذخیرهٔ انتخاب زبان در `profiles.json`
- کامپوننت `ModernSelectBox` با آیکون برداری (ماه / خورشید / مانیتور / کرهٔ زمین) و فلش بازشو برای انتخاب **تم** و **زبان**

### Changed
- انتقال سلکت‌باکس مدرن انتخاب تم به گوشهٔ کامل سمت راست هدر و قرار دادن انتخابگر زبان و دکمهٔ مخفی‌سازی کنار آن
- حذف نشانگر `در حال اجرا • N پردازه` از هدر برای سادگی و فضای تنفس بیشتر

### Fixed
- حذف کامل اسکرول افقی تصادفی در لیست اکانت‌ها با `NoHScrollPanel` و محاسبهٔ دقیق عرض کارت هنگام نمایش اسکرول عمودی

## [1.5.0] - 2026-12-20

### Added
- دکمهٔ انتخاب حالت پوسته در هدر (**تاریک / روشن / مطابق سیستم**) با تغییر زنده (بدون نیاز به ری‌استارت) روی تمام کارت‌ها، دکمه‌ها، منوی System Tray و نوار عنوان بومی ویندوز
- پیروی خودکار از تغییر تم ویندوز (`AppsUseLightTheme`) هنگام انتخاب حالت **«مطابق سیستم»**
- ذخیرهٔ انتخاب تم در `profiles.json` (`ThemeMode`)

## [1.4.2] - 2026-12-20

### Changed
- حذف سطوح تلاش `(High / XHigh / Medium / Low / Max / Extra / None)` از نام مدل‌ها و یکتاسازی آن‌ها در `QuotaService.cs`، کارت اکانت، KPI و پنجرهٔ جزئیات (نمایش دقیقاً ۲ مدل پایه: `Gemini Helium` و `Gemini Hydrogen`)

## [1.4.1] - 2026-12-20

### Fixed
- اصلاح چینش دوزبانه (Bidi) خلاصهٔ سهمیه در کارت KPI (`۵ ساعته: ... • هفتگی: ...`) و انتقال تعداد مدل‌ها به خط زیرین
- یکدست‌سازی حاشیهٔ رنگی کناری کارت‌ها (inset rounded accent bar) و گرد کردن نشانگر نسخه (`v1.4.1`) در هدر
- پاک‌سازی متن فارسی زیرعنوان هدر و برچسب وضعیت اجرای Antigravity

## [1.4.0] - 2026-12-20

### Changed
- بازطراحی کامل رابط کاربری دسکتاپ به تم تاریک مدرن (Layered Slate Dark Theme) با نوار عنوان تاریک بومی ویندوز (`DwmSetWindowAttribute`)، حفظ دکمه‌های استاندارد پنجره در سمت راست و نام انگلیسی `Antigravity Switcher` + نسخه در سمت چپ
- استفاده از فونت **Vazirmatn** (وزیرمتن) با ۴ وزن (`Regular`, `Medium`, `SemiBold`, `Bold`) به‌صورت تعبیه‌شده (embedded) داخل خود فایل اجرایی با `AddFontMemResourceEx` و `PrivateFontCollection`
- جایگزینی لیست ساده با کارت‌های مدرن پروفایل (با الهام از `Antigravity-Manager`، `agy-switch` و `TcNo Account Switcher`) شامل آواتار دایره‌ای، نشانگر وضعیت «فعال»/«در انتظار ورود»، نوار پیشرفت دوتایی سهمیهٔ ۵ ساعته و هفتگی با رنگ‌بندی هوشمند (سبز/نارنجی/قرمز) و شمارندهٔ معکوس ریست، چیپ تعداد مدل‌ها و منوی **`⋯`** روی هر کارت
- افزودن نوار خلاصهٔ ۳کارتی (تعداد اکانت‌ها، اکانت فعال، سهمیهٔ اکانت فعال) و دکمهٔ **«مخفی‌سازی» (Privacy / Streamer Mode)** برای ماسک کردن آدرس ایمیل در اسکرین‌شات/استریم
- افزودن پنجره‌های تاریک اختصاصی برای **ویرایش رنگ و یادداشت** (`ProfileEditDialog`) و **جزئیات سهمیه و چیپ مدل‌ها** (`QuotaDetailDialog`)، همراه با منوی راست‌کلیک تاریک System Tray

## [1.3.1] - 2026-12-20

### Fixed
- انتقال دکمه‌های استاندارد پنجره (بستن، بزرگ/کوچک کردن) به سمت راست با غیرفعال کردن `RightToLeftLayout` روی فرم اصلی
- نمایش نام انگلیسی `Antigravity Switcher` و نسخهٔ `v1.3.1` در سمت چپ نوار عنوان و هدر (در حالی که محتوای فارسی همچنان RTL است)

## [1.3.0] - 2026-12-20

### Changed
- یک‌کلیکه شدن دکمهٔ **«افزودن اکانت»** (حذف مودال اجباری نام/توضیحات) با تخصیص خودکار شناسه و رنگ و پیشنهاد سوییچ فوری برای لاگین
- نمایش خودکار آدرس جیمیل بلافاصله پس از ورود در Antigravity

## [1.2.1] - 2026-12-20

### Changed
- به‌روزرسانی خودکار نام نمایشی اکانت (ایمیل جیمیل) بلافاصله پس از لاگین در Antigravity از طریق تایمر بررسی وضعیت (هر ۲.۵ ثانیه)
- نمایش وضعیت «در انتظار ورود در Antigravity...» برای پروفایل‌هایی که هنوز لاگین نشده‌اند

## [1.2.0] - 2026-12-20

### Added
- سیستم ورژن‌بندی استاندارد (SemVer) با فایل مرجع `VERSION`، تزریق خودکار به `AssemblyInfo.cs` در `scripts/build.ps1`، نمایش نسخه در عنوان پنجره و پارامتر `--version`
- ماژول `QuotaService.cs` برای خواندن فقط‌خواندنی سهمیه (`5h` و `weekly`)، زمان ریست و لیست مدل‌های در دسترس از طریق `agy.exe usage --json` و `agy.exe models`
- پارامتر خط فرمان `--sync-quota` و ذخیرهٔ کش غیرحساس سهمیه در `profiles.json`
- دکمهٔ **«سهمیه و مدل‌ها»** و نمایش خلاصهٔ سهمیه در ردیف هر پروفایل
- خواندن خودکار نام نمایشی اکانت (آدرس جیمیل) از کلید غیرحساس `agy.onboarding.lastLoginUsername` در فایل `app_storage.json` هر پروفایل

## [1.1.0] - 2026-12-20

### Added
- ماژول امن `CredentialVault.cs` برای ذخیره و جابه‌جایی اتمی نشست‌های `gemini:antigravity` و `gemini:antigravity-unified` در Windows Credential Manager با رمزنگاری بومی **DPAPI (`CurrentUser`)**
- فایل‌های رمزگذاری‌شدهٔ مجزا (`credentials.dpapi` و `.bak`) در پوشهٔ هر پروفایل همراه با صفر کردن بافرهای حافظه پس از استفاده
- بازیابی خودکار (Rollback) نشست Credential Manager و `ActiveProfileId` در صورت بروز خطا
- شمارندهٔ `live_creds` در خروجی `--status`

## [1.0.0] - 2026-12-20

### Added
- اپلیکیشن دسکتاپ بومی ویندوز با C# WinForms (بدون Node.js و بدون رابط وب)
- رابط کاربری فارسی RTL همراه با پشتیبانی از System Tray
- مدیریت پروفایل‌های مجزا از طریق `--user-data-dir` با حفظ پوشهٔ مشترک `%USERPROFILE%\.gemini\`
- قفل cross-process (`switcher.agylock`) و بررسی/بستن امن `Antigravity.exe` و `language_server.exe`
- ذخیره‌سازی اتمی `profiles.json` همراه با بکاپ و بازیابی خودکار (`profiles.json.bak`)
- ساخت شورتکات دسکتاپ و استارت‌منو برای هر پروفایل
- اسکریپت بیلد `scripts/build.ps1` با `csc.exe` داخلی `.NET Framework 4.0.30319`
- پارامترهای خط فرمان `--list`، `--status`، `--switch` و `--tray`
