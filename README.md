# Antigravity Switcher

**Native Windows Desktop Account Switcher for Google Antigravity** (C# WinForms, `.NET Framework 4.0.30319`) — standalone single-file executable with zero Node.js dependency for the desktop app and zero modification to `app.asar` or `language_server.exe`.

اپلیکیشن دسکتاپ مستقل ویندوز برای جابه‌جایی امن بین چند اکانت شخصی **Antigravity**، با حفظ کامل سابقهٔ چت‌ها، workspaceها و تنظیمات مشترک (`.gemini`).

---

## ویژگی‌ها (Features)

- **کاملاً دسکتاپ و تک‌فایلی:** بدون رابط وب یا پیش‌نیاز خارجی (۴ وزن فونت **Vazirmatn**، آیکون اختصاصی بدون پس‌زمینه و فایل‌های پلاگین همگی داخل `.exe` تعبیه شده‌اند).
- **سوییچ واقعی و امن با Windows DPAPI:** نشست‌های `gemini:antigravity` و `gemini:antigravity-unified` در Windows Credential Manager به‌صورت اتمی و با رمزنگاری بومی `CurrentUser` در پوشهٔ هر پروفایل ذخیره و بازیابی می‌شوند (با rollback خودکار در صورت خطا و صفر کردن بافرهای حافظه).
- **چت و workspace مشترک:** هر اکانت یک `--user-data-dir` مجزا در `%LOCALAPPDATA%\AntigravitySwitcher\profiles\` دارد و `%USERPROFILE%\.gemini\` مشترک و دست‌نخورده می‌ماند.
- **قفل همزمانی (`switcher.agylock`):** پیش از جابه‌جایی، بسته شدن کامل `Antigravity.exe` و `language_server.exe` بررسی می‌شود.
- **سهمیه و مدل‌های در دسترس (Read-Only):** دریافت درصد سهمیهٔ ۵ ساعته و هفتگی، زمان ریست و مدل‌های پایه (بدون سطوح تلاش `High/Low/...`) از ابزار رسمی `agy.exe`:
  - دکمهٔ به‌روزرسانی (`↻`) داخل کارت هر اکانت (حتی اکانت‌های غیرفعال، بدون بستن Antigravity)
  - دکمهٔ **Sync All / همگام‌سازی همه** در پایین پنجره
- **دوزبانه و چندتم:**
  - زبان پیش‌فرض **English (LTR)** با سوییچ زنده به **فارسی (RTL)** از طریق سلکت‌باکس پرچم ایران/بریتانیا (هم در اپ دسکتاپ و هم داخل پلاگین)
  - تم **Dark / Light / System** با نوار عنوان بومی ویندوز
  - حالت **Privacy / Hide Emails** برای ماسک کردن آدرس جیمیل
  - **افزودن اکانت یک‌کلیکه** با تشخیص خودکار آدرس جیمیل پس از ورود در Antigravity
- **پلاگین رسمی اختیاری داخل Antigravity:** دکمهٔ **Add to Antigravity / افزودن به Antigravity** پلاگین سراسری `account-switcher` را در `%USERPROFILE%\.gemini\config\plugins\account-switcher\` نصب می‌کند (بدون دستکاری `app.asar` و مقاوم در برابر آپدیت‌های Antigravity).

## امنیت و حریم خصوصی

- هیچ توکن، کوکی، کلید یا رمز عبوری خوانده، لاگ، اکسپورت یا در Git ذخیره نمی‌شود.
- فایل‌های `profiles.json`، `*.dpapi`، `*.agylock`، `*.bak` و `*.log` همگی خارج از مخزن و در `%LOCALAPPDATA%\AntigravitySwitcher\` نگهداری می‌شوند.

## پارامترهای خط فرمان (CLI)

- `Antigravity Switcher.exe --version` — نمایش نسخهٔ برنامه
- `Antigravity Switcher.exe --list` — لیست پروفایل‌ها و ایمیل نمایشی
- `Antigravity Switcher.exe --status` — وضعیت اجرای Antigravity و تعداد ورودی‌های Credential Manager
- `Antigravity Switcher.exe --sync-quota [profile-id]` — همگام‌سازی سهمیهٔ یک اکانت
- `Antigravity Switcher.exe --sync-all` — همگام‌سازی سهمیهٔ همهٔ اکانت‌ها
- `Antigravity Switcher.exe --switch <profile-id>` — جابه‌جایی امن به پروفایل مشخص
- `Antigravity Switcher.exe --tray` — اجرا در System Tray

## دانلود و نصب (Releases)

از صفحهٔ [GitHub Releases](https://github.com/RahmanTabeshan/Antigravity-Switcher/releases) یکی از دو گزینه را دانلود کنید:
- **نصاب ویندوز (پیشنهادی):** `Antigravity-Switcher-Setup-1.12.0.exe` (نصب در مسیر ثابت `%LOCALAPPDATA%\Programs\Antigravity Switcher\` بدون نیاز به دسترسی Admin، همراه با تیک اختیاری نصب پلاگین داخل Antigravity)
- **نسخهٔ پرتابل تک‌فایلی:** `Antigravity-Switcher-Portable-1.12.0.exe`

## بیلد از سورس (Build from Source)

```powershell
# Build both Installer (Setup.exe) and Portable executable (requires Inno Setup 6)
powershell -ExecutionPolicy Bypass -File scripts/build-release.ps1

# Or compile only the standalone executable
powershell -ExecutionPolicy Bypass -File scripts/build.ps1
```

## نصب/حذف دستی پلاگین سراسری

```powershell
powershell -ExecutionPolicy Bypass -File scripts/install-plugin.ps1
# Remove:
powershell -ExecutionPolicy Bypass -File scripts/install-plugin.ps1 -Uninstall
```

## License

[MIT](LICENSE) © 2026 Rahman Tabeshan
