<div align="center">
  <img src="assets/app-icon-preview.png" alt="Antigravity Switcher" width="96" />

  <h1>Antigravity Switcher</h1>

  <p>
    <strong>ابزار دسکتاپ مستقل ویندوز برای جابه‌جایی سریع و امن بین چند اکانت Google Antigravity</strong><br/>
    با حفظ کامل سابقهٔ چت‌ها، workspaceها، پلاگین‌ها و تنظیمات مشترک (<code>.gemini</code>)
  </p>

  <p>
    <a href="README.md"><b>فارسی</b></a> •
    <a href="README.en.md">English</a>
  </p>

  <p>
    <a href="https://github.com/RahmanTabeshan/Antigravity-Switcher/releases/latest">
      <img src="https://img.shields.io/badge/Release-v1.22.1-2563EB?style=flat-square" alt="Release" />
    </a>
    <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11-0891B2?style=flat-square" alt="Windows" />
    <img src="https://img.shields.io/badge/.NET%20Framework-4.0%2B-047857?style=flat-square" alt=".NET Framework" />
    <img src="https://img.shields.io/badge/License-MIT-475569?style=flat-square" alt="MIT License" />
  </p>
</div>

---

## معرفی

**Antigravity Switcher** یک اپلیکیشن دسکتاپ بومی و سبک ویندوز (ساخته‌شده با C# WinForms و کامپایل‌شده با `csc.exe` داخلی ویندوز) است که بدون دستکاری `app.asar` یا `language_server.exe` امکان مدیریت و سوییچ سریع بین چند اکانت شخصی **Google Antigravity** را فراهم می‌کند.

---

## ویژگی‌های کلیدی

| ویژگی | توضیح |
| :--- | :--- |
| **اپ دسکتاپ بومی و سبک** | تک‌فایلی، بدون نیاز به Node.js یا رابط وب، همراه با فونت **Vazirmatn** |
| **سوییچ امن با DPAPI** | نشست‌های `gemini:antigravity` و `gemini:antigravity-unified` در Windows Credential Manager به‌صورت اتمی و با رمزنگاری بومی `CurrentUser` ذخیره و بازیابی می‌شوند |
| **چت و workspace مشترک** | هر اکانت `--user-data-dir` مجزا در `%LOCALAPPDATA%\AntigravitySwitcher\profiles\` دارد و پوشهٔ `%USERPROFILE%\.gemini\` مشترک می‌ماند |
| **قفل همزمانی و Rollback** | پیش از جابه‌جایی، قفل `switcher.agylock` گرفته می‌شود و بسته شدن کامل `Antigravity.exe` و `language_server.exe` بررسی می‌شود |
| **سهمیه و مدل‌های در دسترس** | نمایش سهمیهٔ ۵ ساعته، هفتگی، زمان ریست و مدل‌های پایه از طریق `agy.exe`؛ در صورت خطای `agy.exe` (مثل خطای eligibility/کشور) به‌صورت خودکار از یک `language_server.exe` موقت و ایزوله (بدون اسکن حافظه) خوانده می‌شود |
| **به‌روزرسانی تکی و همگانی** | دکمهٔ `↻` داخل کارت هر اکانت و دکمهٔ **همگام‌سازی همه** (با هشدار عدم کار با Antigravity تا پایان همگام‌سازی) |
| **افزودن اکانت یک‌کلیکه** | ساخت پروفایل با یک کلیک و تشخیص خودکار آدرس جیمیل پس از ورود در Antigravity |
| **دوزبانه و چندتم** | پشتیبانی از **English** (پیش‌فرض) و **فارسی (RTL)** + تم **Dark / Light / System** |
| **حالت مخفی‌سازی (Privacy Mode)** | ماسک کردن آدرس ایمیل‌ها در کارت‌ها و مودال‌ها برای اسکرین‌شات یا اشتراک صفحه |
| **بررسی و نصب خودکار آپدیت (امضای RSA-3072 + SHA-256)** | بررسی اختیاری هنگام اجرا با چراغ وضعیت سبز/قرمز در هدر، دانلود درون‌برنامه‌ای همراه با تأیید امضای آفلاین **RSA-3072** (`SHA256SUMS.txt.sig`) و **SHA-256**، و نصب/جایگزینی امن (نسخهٔ نصبی و پرتابل) |
| **پلاگین اختیاری داخل Antigravity** | دکمهٔ **Add to Antigravity** پلاگین سراسری `account-switcher` را در مسیر رسمی پلاگین‌ها نصب می‌کند (فقط این پلاگین اختیاری نیاز به **Node.js** دارد) |

---

## نصب و راه‌اندازی

از صفحهٔ [**GitHub Releases**](https://github.com/RahmanTabeshan/Antigravity-Switcher/releases/latest) دانلود کنید:

1. **نصاب ویندوز (پیشنهادی):** `Antigravity-Switcher-Setup-1.22.1.exe`
   - نصب کاملاً per-user (`PrivilegesRequired=lowest`) در مسیر `%LOCALAPPDATA%\Programs\Antigravity Switcher\` بدون نیاز به دسترسی Admin
   - ساخت شورتکات دسکتاپ و منوی استارت با آیکون اختصاصی
   - گزینهٔ اختیاری **«Add optional shortcut plugin inside Antigravity»** داخل ویزارد نصب (فایل `mcp_config.json` هنگام انتخاب این گزینه یا وجود پلاگین قبلی ساخته/به‌روز می‌شود)
   - حذف استاندارد از **Add/Remove Programs** (با حفظ اکانت‌ها و پروفایل‌های ذخیره‌شده)
2. **نسخهٔ پرتابل تک‌فایلی:** `Antigravity-Switcher-Portable-1.22.1.exe`

> **نکته:** آپدیتر داخلی اکنون پیش از دانلود و اجرای هر نسخه، امضای مستقل **RSA-3072 / SHA-256** (`SHA256SUMS.txt.sig`) را با کلید عمومی پین‌شده داخل برنامه راستی‌آزمایی می‌کند و سپس هش `SHA256SUMS.txt` را می‌سنجد؛ بنابراین برای **کاربران فعلی** که از آپدیتر داخلی استفاده می‌کنند، حتی در صورت نفوذ به مخزن یا CI، آپدیت جعلی مسدود می‌شود (دانلودهای دستی جدید یا بیلد از مخزن آسیب‌دیده همچنان نیازمند اعتماد به سورس/CI هستند). با این حال چون فایل اجرایی فعلاً بدون گواهی Authenticode است (وضعیت امضا بررسی و لاگ می‌شود)، Windows SmartScreen در اجرای دستی اول ممکن است هشدار دهد که می‌توانید پس از بررسی هش با زدن **More info → Run anyway** ادامه دهید. نصاب `Setup.exe` برای ویندوز **x64/ARM64** (`x64compatible`) است. تغییرات کامل هر نسخه در [CHANGELOG.md](CHANGELOG.md) ثبت شده است.

---

## راهنمای سریع استفاده

### ۱. افزودن اکانت جدید
1. برنامه را اجرا کنید و روی **Add Account / افزودن اکانت** بزنید.
2. پروفایل جدید با شناسه و رنگ خودکار ساخته می‌شود؛ در مودال ظاهرشده **Switch & Sign In / سوییچ و ورود** را بزنید.
3. در Antigravity با اکانت جدید گوگل وارد شوید. آدرس جیمیل به‌صورت خودکار به‌عنوان نام نمایشی در برنامه ظاهر می‌شود.

<p align="center">
  <img src="docs/screenshots/main-en-dark.png" alt="داشبورد اصلی Antigravity Switcher — زبان پیش‌فرض انگلیسی" width="74%" />
</p>

### ۲. جابه‌جایی بین اکانت‌ها
- روی دکمهٔ **Switch / سوییچ و اجرا** در کارت اکانت مقصد بزنید (یا روی کارت دابل‌کلیک کنید).
- مودال تأیید **Safe Restart Required** ظاهر می‌شود؛ با تأیید آن:
  1. `Antigravity.exe` و `language_server.exe` به‌صورت امن بسته می‌شوند.
  2. نشست اکانت فعلی با رمزنگاری **DPAPI** به‌صورت اتمی در `credentials.dpapi` ذخیره می‌شود.
  3. نشست اکانت مقصد بازیابی و Antigravity با `--user-data-dir` اختصاصی آن اجرا می‌شود.

<p align="center">
  <img src="docs/screenshots/modal-switch-fa.png" alt="مودال تأیید سوییچ امن" width="52%" />
</p>

### ۳. بررسی سهمیه و مدل‌های در دسترس
- برای دریافت خودکار سهمیه و مدل‌ها، ابتدا ابزار رسمی **`agy` CLI** (`%LOCALAPPDATA%\agy\bin\agy.exe`) استفاده می‌شود:
  - روی دکمهٔ **`↻`** داخل هر کارت بزنید تا فقط سهمیهٔ همان اکانت به‌روزرسانی شود.
  - یا دکمهٔ **Sync All / همگام‌سازی همه** در پایین پنجره را بزنید.
  - با کلیک روی نشانگر تعداد مدل‌ها (مثلاً **`2 models`** / **`2 مدل`**)، پنجرهٔ جزئیات سهمیه و لیست مدل‌ها باز می‌شود.
- **روش جایگزین خودکار (بدون اسکن حافظه):** اگر `agy.exe` خطا بدهد (مثلاً `Eligibility check failed` / کشور پشتیبانی نمی‌شود)، برنامه یک `language_server.exe` موقت و ایزوله با توکن CSRF خودساخته (`Guid.NewGuid()`) اجرا می‌کند و سهمیه را از RPC لوکال `RetrieveUserQuotaSummary` می‌خواند:
  - برای **اکانت فعال** (یا اجرای Antigravity با همان ایمیل تأییدشده توسط `agy.onboarding.lastLoginUsername` و بدون تداخل `quotaswap.marker`): `language_server` موقت با اعتبارنامه‌های زنده (بدون swap) اجرا می‌شود.
  - برای **اکانت غیرفعال**: موقتاً نشست آن اکانت از vault اعمال، `language_server` موقت اجرا و سهمیه خوانده، و سپس نشست فعال بازیابی می‌شود (با ژورنال بازیابی QuotaSwap).
  - در طول همگام‌سازی یک هشدار کهربایی نمایش داده می‌شود تا کاربر تا پایان کار با Antigravity تعامل نکند (چون `QuotaSwap` موقتاً از Windows Credential Manager مشترک استفاده می‌کند).
  - لیست مدل‌ها در این حالت از کش قبلی همان پروفایل حفظ می‌شود.

<p align="center">
  <img src="docs/screenshots/modal-quota-en.png" alt="جزئیات سهمیه و مدل‌های در دسترس" width="52%" />
</p>

### ۴. شورتکات داخل خود Antigravity (اختیاری)
- پیش‌نیاز این بخش اختیاری: نصب بودن **Node.js** در `PATH` (اپلیکیشن دسکتاپ اصلی نیازی به Node.js ندارد).
- روی دکمهٔ **Add to Antigravity / افزودن به Antigravity** در داک پایین پنجره بزنید و یک بار Antigravity را باز و بسته کنید.
- از آن پس **`Account Switcher`** در نوار کناری Antigravity ظاهر می‌شود و به‌صورت زنده از همان `profiles.json` می‌خواند (با اضافه کردن اکانت جدید در اپ دسکتاپ، بدون نیاز به نصب مجدد داخل پلاگین هم دیده می‌شود).
- امکان تغییر زبان بین **English** و **فارسی** داخل پنل پلاگین نیز وجود دارد.

<p align="center">
  <img src="docs/screenshots/plugin-panel-en.png" alt="پنل پلاگین Account Switcher داخل Antigravity" width="84%" />
</p>

### ۵. تغییر زبان، تم و حالت مخفی‌سازی
- از گوشهٔ هدر می‌توانید زبان را بین **English** (پیش‌فرض) و **فارسی (RTL)** تغییر دهید و تم را روی **Dark / Light / System** بگذارید.
- با فعال‌سازی حالت مخفی‌سازی، آدرس ایمیل‌ها در کارت‌ها و مودال‌ها برای اسکرین‌شات یا اشتراک صفحه ماسک می‌شوند.

<p align="center">
  <img src="docs/screenshots/main-fa-dark.png" alt="رابط فارسی — حالت تاریک" width="49%" />
  <img src="docs/screenshots/main-fa-light.png" alt="رابط فارسی — حالت روشن" width="49%" />
</p>

---

## معماری و امنیت

```text
%LOCALAPPDATA%\AntigravitySwitcher\          # خارج از Git و کاملاً محلی
├── profiles.json                            # فهرست پروفایل‌ها، رنگ، زبان، تم و کش غیرحساس سهمیه
├── profiles.json.bak                        # آخرین نسخهٔ سالم برای بازیابی خودکار
├── switcher.agylock                         # قفل همزمانی cross-process
├── switch.log                               # لاگ تشخیصی بدون هیچ دادهٔ حساس (+ .old / .lock)
├── switch.pending.dpapi                     # ژورنال بازیابی کرش موقت برای سوییچ
├── quotaswap.pending.dpapi                  # ژورنال بازیابی کرش موقت برای QuotaSwap
├── quotaswap.marker                         # نشانگر زمانی برای جلوگیری از آلودگی ایمیل پیش‌فرض
├── templs.pids                              # فهرست PIDهای language_server موقت در حال اجرا
└── profiles\
    ├── default\credentials.dpapi (+ .bak)   # نشست رمزگذاری‌شده با Windows DPAPI
    └── <profile-id>\                        # --user-data-dir مجزا + credentials.dpapi

%USERPROFILE%\.gemini\                       # مشترک و دست‌نخورده بین همهٔ اکانت‌ها
├── antigravity\conversations\               # سابقهٔ چت‌ها
├── antigravity\brain\                       # آرتیفکت‌ها و حافظهٔ گفتگوها
└── config\plugins\account-switcher\         # پلاگین رسمی اختیاری (مقاوم در برابر آپدیت)
```

- توکن‌ها و اعتبارنامه‌ها فقط برای ذخیرهٔ محلی رمزگذاری‌شده با **Windows DPAPI** (`CurrentUser`) در حافظه خوانده/بازیابی می‌شوند و هرگز لاگ، اکسپورت، به‌صورت متن ساده ذخیره یا در Git ثبت نمی‌شوند.
- تغییرات فایل‌های تنظیمات و `credentials.dpapi` همگی به‌صورت اتمی (`tmp` + `File.Replace` + `.bak`) انجام می‌شوند و در صورت بروز خطا **rollback** می‌شوند.
- حین همگام‌سازی سهمیهٔ اکانت‌های غیرفعال (`QuotaSwap`)، یک ژورنال بازیابی رمزگذاری‌شده (`quotaswap.pending.dpapi`) ساخته می‌شود تا اگر پروسه ناگهانی متوقف شود، نشست زنده در اجرای بعدی به‌صورت خودکار بازیابی شود. (اگر خود Antigravity دقیقاً در همان چند ثانیه توکن را تازه‌سازی کند، ممکن است آن تازه‌سازی نیاز به یک همگام‌سازی مجدد داشته باشد؛ همچنین برای محافظت در برابر خواندن خالی موقت Credential Manager، خروج از حساب vault قبلی را به‌طور خودکار پاک نمی‌کند.)
- هیچ تغییری در `app.asar` یا `language_server.exe` اعمال نمی‌شود.

---

## پارامترهای خط فرمان (CLI)

| دستور | عملکرد |
| :--- | :--- |
| `--version` / `-v` | نمایش نسخهٔ برنامه |
| `--help` / `-h` | نمایش راهنمای دستورات خط فرمان |
| `--list` | نمایش فهرست پروفایل‌ها و پروفایل فعال |
| `--status` | وضعیت اجرای Antigravity و تعداد ورودی‌های Credential Manager |
| `--sync-quota [profile-id]` | همگام‌سازی سهمیهٔ یک اکانت مشخص |
| `--sync-all` | همگام‌سازی سهمیهٔ همهٔ اکانت‌ها |
| `--set-language <fa\|en>` | تغییر امن زبان رابط کاربری زیر قفل `switcher.agylock` |
| `--switch <profile-id> [--from-plugin]` | جابه‌جایی امن به پروفایل مشخص (با `--from-plugin` حتی در حالت بسته هم تأیید می‌گیرد) |
| `--tray` | اجرا به‌صورت مستقیم در System Tray |
| `--install-plugin` | نصب پلاگین سراسری `account-switcher` |
| `--uninstall-plugin` | حذف پلاگین سراسری `account-switcher` |

---

## بیلد از سورس

**پیش‌نیاز:** ویندوز ۱۰/۱۱ (کامپایلر داخلی `.NET Framework 4.0.30319 csc.exe` — بدون نیاز به Visual Studio یا Node.js). برای ساخت نصاب ویندوز، **Inno Setup 6.3+** مورد نیاز است.

```powershell
# کامپایل فایل اجرایی مستقل (تک‌فایلی)
powershell -ExecutionPolicy Bypass -File scripts/build.ps1

# اجرای تست‌های خودکار (بدون دست زدن به داده‌های واقعی کاربر)
powershell -ExecutionPolicy Bypass -File tests/RunTests.ps1

# تولید هم‌زمان فایل نصبی (Setup.exe)، پرتابل و SHA256SUMS.txt (سوییچ -Sign فقط برای منتشرکنندهٔ دارای کلید خصوصی است)
powershell -ExecutionPolicy Bypass -File scripts/build-release.ps1 -Version 1.22.1

# (اختیاری) بازتولید آیکون اختصاصی assets/app.ico
powershell -ExecutionPolicy Bypass -File scripts/generate-icon.ps1
```

---

## پرسش‌های متداول (FAQ)

- **آیا با آپدیت Antigravity اکانت‌ها یا پلاگین پاک می‌شوند؟**
  خیر؛ پروفایل‌ها در `%LOCALAPPDATA%\AntigravitySwitcher\` و پلاگین در `%USERPROFILE%\.gemini\config\plugins\account-switcher\` ذخیره می‌شوند و آپدیتر Antigravity به این مسیرها دست نمی‌زند.
- **اگر پوشهٔ نسخهٔ پرتابل `.exe` را جابه‌جا کردم چه کار کنم؟**
  یک بار `.exe` را از مسیر جدید اجرا کنید و از دکمهٔ **In Antigravity ✓** ← **Update Shortcut** مسیر جدید را ثبت کنید.
- **چرا همگام‌سازی سهمیه به `agy.exe` نیاز دارد و روش جایگزین چیست؟**
  مسیر اصلی، ابزار رسمی `agy.exe usage --json` و `agy.exe models` است. اگر `agy.exe` خطا بدهد (مثلاً خطای eligibility/کشور)، برنامه به‌صورت خودکار از یک `language_server.exe` موقت و ایزوله با توکن CSRF خودساخته (بدون اسکن حافظه) استفاده می‌کند و `RetrieveUserQuotaSummary` را روی loopback HTTP می‌خواند (با اعتبارنامه زنده وقتی مالکیت اکانت تأیید شود، یا با swap موقت vault برای اکانت غیرفعال). هیچ توکنی لاگ، چاپ یا به‌صورت متن ساده ذخیره نمی‌شود.

---

## لایسنس

[MIT](LICENSE) © 2026 Rahman Tabeshan
