# ترجمه فارسی رسمی بازی RimWorld

<div align="center">

[![RimWorld Version](https://img.shields.io/badge/RimWorld-1.7%20(Waylith)-blue.svg?logo=steam)](https://rimworldgame.com/)
[![Latest Release](https://img.shields.io/github/v/release/Ludeon/RimWorld-Farsi?color=success&logo=github)](https://github.com/Ludeon/RimWorld-Farsi/releases)
[![CI/CD Pipeline](https://img.shields.io/github/actions/workflow/status/Ludeon/RimWorld-Farsi/ci.yml?branch=rimworld-1.7&label=CI%20Validation&logo=githubactions)](https://github.com/Ludeon/RimWorld-Farsi/actions/workflows/ci.yml)
[![Python Version](https://img.shields.io/badge/Python-3.11%20%7C%203.12%20%7C%203.13-3776AB.svg?logo=python&logoColor=white)](https://www.python.org/)
[![Code Style: Ruff](https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/astral-sh/ruff/main/assets/badge/v2.json)](https://github.com/astral-sh/ruff)
[![Type Checked: Mypy](https://img.shields.io/badge/type%20checked-mypy-blue.svg)](https://mypy-lang.org/)
[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)

[![Translation Coverage](docs/badges/coverage.svg)](https://Ludeon.github.io/RimWorld-Farsi/)
[![QA Status](docs/badges/qa_status.svg)](https://Ludeon.github.io/RimWorld-Farsi/)
[![Corpus](docs/badges/corpus.svg)](https://Ludeon.github.io/RimWorld-Farsi/)
[![Engine](docs/badges/engine.svg)](https://Ludeon.github.io/RimWorld-Farsi/)

**[English Documentation (README.md)](README.md)** • **[پورتال آنلاین مستندات](https://Ludeon.github.io/RimWorld-Farsi/)**

</div>

---

<div dir="rtl">

این مخزن شامل **بسته رسمی ترجمه فارسی بازی RimWorld** است که با پشتیبانی استودیوی **Ludeon** ایجاد شده و توسط جامعه بازیکنان و مترجمان فارسی‌زبان به‌طور مداوم نگهداری و توسعه داده می‌شود.

> [!NOTE]
> این شاخه (`rimworld-1.7`) ویژه نسخه **RimWorld 1.7 (موتور Waylith / .NET 10.0)** با رندرینگ بومی FreeType و HarfBuzz طراحی شده است. برای نسخه‌های `1.5` و `1.6` از شاخه‌های `master` یا `beta` استفاده کنید.

---

## مرکز راهنماها و مستندات پروژه

| راهنما | توضیحات | مخاطب |
| :--- | :--- | :--- |
| **[پورتال مستندات (GitHub Pages)](https://Ludeon.github.io/RimWorld-Farsi/)** | پایگاه تعاملی با زمین‌بازی گرامر، واژه‌نامه قابل جست‌وجو و راهنمای نصب. | همگان |
| **[سند نقشه راه PEP 2026](docs/TODO.md)** | معماری راهبردی پروژه و ماتریس کامل فازهای اجرا. | مشارکت‌کنندگان |
| **[راهنمای جهان داستانی و لحن](docs/LORE_AND_STYLE_GUIDE.md)** | واژه‌گذاری رسمی دنیاهای بازی، آرکوتک‌ها، جناح‌ها و لحن متن‌ها. | مترجمان و نویسندگان |
| **[راهنمای شیوه‌نامه ترجمه](docs/TRANSLATION_GUIDE.md)** | اصول حروف‌چینی فارسی، نیم‌فاصله، متغیرها و واژه‌نامه تخصصی. | مترجمان و بازبین‌ها |
| **[چالش‌های فنی و موتور بازی](docs/TECHNICAL_CHALLENGES.md)** | محدودیت‌های Unity IMGUI، رندرینگ راست‌به‌چپ و معماری دولایه. | توسعه‌دهندگان |
| **[گردش کار توسعه و ابزارها](docs/DEVELOPER_WORKFLOW.md)** | راه‌اندازی محیط پایتون، Ruff، Mypy، Pytest و `run_qa.py`. | توسعه‌دهندگان |
| **[راهنمای مشارکت](CONTRIBUTING.md)** | قواعد شاخه‌بندی گیت، استاندارد کامیت و ارسال Pull Request. | همگان |
| **[مشخصات عامل‌های هوش مصنوعی](AGENTS.md)** | قوانین زبانی و کیفیت کد برای مشارکت‌کنندگان انسانی و AI. | توسعه‌دهندگان و AI |

---

## نصب آسان و سریع

### روش ۱: نصب‌کننده تک‌فایل خودکار (پیشنهادی)

تنها فایل نصب‌کننده سیستم‌عامل خود را از [صفحه آخرین انتشار](https://github.com/Ludeon/RimWorld-Farsi/releases/latest) دریافت و اجرا کنید. اسکریپت پس از دریافت بسته مناسب و تایید هش SHA-256، امکان انتخاب بین ۳ نسخه را فراهم می‌کند:

- **ویندوز:** دریافت و اجرای `autoinstall-windows.bat` (یا اجرای `install.bat` در مخزن کلون‌شده).
- **لینوکس، استیم‌دک و مک:** دریافت و اجرای `autoinstall-linux.sh` با دستور زیر:
  `chmod +x autoinstall-linux.sh && ./autoinstall-linux.sh`

---

### روش ۲: بسته‌های آفلاین و نصب دستی

۱. آرشیو متناسب با سیستم‌عامل و نسخه دلخواه خود را از [Releases](https://github.com/Ludeon/RimWorld-Farsi/releases/latest) دریافت کنید:
- `RimWorld-Farsi-With-RTL-Mod-<version>-windows.zip` / `-linux.zip` — متن فارسی خام UTF-8 + پوشه `Strings/` انگلیسی + ماد `RTL_Persian_Support` با قلم وزیرمتن و موتور بومی Waylith (FreeType/HarfBuzz)
- `RimWorld-Farsi-Essential-<version>-windows.zip` / `-linux.zip` — نسخه پیش‌پردازش‌شده آفلاین برای منوها + `Strings/` انگلیسی (بدون نیاز به ماد)
- `RimWorld-Farsi-Full-<version>-windows.zip` / `-linux.zip` — ترجمه کامل پیش‌پردازش‌شده (بدون نیاز به ماد)

۲. فایل فشرده را استخراج کرده و `install-windows.bat` یا `./install-linux.sh` را اجرا کنید، یا هر ماژول (`Core`, `Royalty`, `Ideology`, `Biotech`, `Anomaly`, `Odyssey`) را به مسیر زیر منتقل نمایید:  
`<RimWorld>/Data/<DLC>/Languages/Persian (فارسی)`

۳. در نسخه همراه با ماد، پوشه `mods/RTL_Persian_Support` را در `<RimWorld>/Mods/RTL_Persian_Support` کپی کرده و در منوی **Mods** بازی ماد **Persian RTL Support** را فعال نمایید؛ همچنین فایل‌های کش `Persian (فارسی).tar` موجود در پوشه `Languages/` را پاک کنید.
   > **نکتهٔ Harmony در نسخهٔ ۱.۷ (`.NET 10`)**: ماد `RTL_Persian_Support` نسخهٔ سازگار با `.NET 10` کتابخانهٔ **`0Harmony.dll` (`2.4.3`)** را در پوشهٔ `Assemblies/` خود دارد؛ بنابراین **ماد کارگاهی Harmony نسخهٔ ۱.۶ را نصب نکنید** (نسخه‌های قدیمی روی `.NET 10` با خطای `PlatformNotSupportedException` متوقف می‌شوند). اگر خودتان از نسخهٔ خارجی سازگار با ۱.۷ استفاده می‌کنید، ماد **Persian RTL Support** را بعد از آن قرار دهید.

---

## فعال‌سازی درون بازی

۱. بازی **RimWorld 1.7** را اجرا کنید.
۲. در صورت استفاده از نسخه ماد، در منوی **Mods** مطمئن شوید **Persian RTL Support** فعال است (و تنها در صورت داشتن ماد خارجیِ Harmony سازگار با ۱.۷، بعد از آن چیده شده باشد).
۳. در منوی اصلی، وارد **Options** شوید یا روی آیکون **پرچم زبان** کلیک کنید و زبان **Persian (فارسی)** را انتخاب نمایید. رابط کاربری بلافاصله بارگذاری می‌شود.

> [!TIP]
> **سازگاری ۱۰۰٪ با فایل‌های ذخیره (Save Game):** نصب یا حذف این بسته زبان هیچ تغییری در منطق گیم‌پلی ایجاد نمی‌کند و به سیوهای قبلی آسیب نمی‌رساند.

---

## جدول سازگاری و وضعیت بسته‌های الحاقی

| بسته الحاقی | وضعیت | مسیر در مخزن | مسیر مقصد در بازی |
| :--- | :---: | :---: | :--- |
| **RimWorld Core (پایه)** | پشتیبانی کامل | `Core/` | `<RimWorld>/Data/Core/Languages/Persian (فارسی)` |
| **Royalty DLC** | پشتیبانی کامل | `Royalty/` | `<RimWorld>/Data/Royalty/Languages/Persian (فارسی)` |
| **Ideology DLC** | پشتیبانی کامل | `Ideology/` | `<RimWorld>/Data/Ideology/Languages/Persian (فارسی)` |
| **Biotech DLC** | پشتیبانی کامل | `Biotech/` | `<RimWorld>/Data/Biotech/Languages/Persian (فارسی)` |
| **Anomaly DLC** | پشتیبانی کامل | `Anomaly/` | `<RimWorld>/Data/Anomaly/Languages/Persian (فارسی)` |
| **Odyssey** | پشتیبانی کامل | `Odyssey/` | `<RimWorld>/Data/Odyssey/Languages/Persian (فارسی)` |

---

## پیش‌نمایش محیط بازی

<div align="center">
  <img src="docs/assets/preview.jpg" alt="نمایش محیط فارسی RimWorld 1.7" width="569" />
</div>

---

## نکات معماری و موتور راست‌به‌چپ

در **RimWorld 1.7** رندرینگ رابط کاربری بازی به موتور جدید **Waylith** (`.NET 10.0`) مهاجرت کرده است، اما برای نمایش و ویرایش صحیح متون فارسی همچنان شکل‌دهی راست‌به‌چپ و مدیریت مکان‌نمای دوجهته لازم است. پروژه برای پوشش هم‌زمان نسخه‌های با ماد و بدون ماد از **معماری دولایه** استفاده می‌کند:

۱. **پیش‌پردازش استاتیک فرم‌های یونی‌کد (`tools/rtl-processor/`):** تبدیل متون خام به اشکال متصل (**Arabic Presentation Forms A & B**؛ `U+FB50–U+FDFF` و `U+FE70–U+FEFC`) و مرتب‌سازی خطوط برای اجرای آفلاین بدون نیاز به ماد.
۲. **ماد بومی Waylith (`mods/RTL_Persian_Support/`):** یکپارچگی با پایپ‌لاین **`ImGuiGuiBackend` / `IGuiBackend`** موتور Waylith (`RtlGuiBackend` و `WaylithGuiHooks`) همراه با اطلس پایدار RGBA32 در **FreeType 2.15** (`NativeFreeTypeAtlas` سازگار با چرخهٔ Vulkan)، موتور **HarfBuzz / SheenBidi** (`UAX #9`) در `RtlTextLayoutEngine`، قلم **وزیرمتن (`Vazirmatn.ttf`)** با فالبک خودکار نمادهای `Assets.zip` و سیستم‌عامل، باندل `0Harmony.dll` (`2.4.3` مخصوص `.NET 10`)، پچ‌های ویرایش متن دوجهته (`TextField`/`TextArea`، مکان‌نما، مستطیل‌های انتخاب و مرز نیم‌فاصله `ZWNJ`)، شکل‌دهی `WorldFeatureTextMesh_TextMeshPro` در نقشه جهان، تنظیم اندازه قلم درون بازی، بازخوانی زنده با `Ctrl+F5` و موتور دستوری `LanguageWorker_Persian` (اضافه و جمع خودکار).

راهنمای ساخت ماد نسخه ۱.۷ در **[mods/RTL_Persian_Support/README.txt](mods/RTL_Persian_Support/README.txt)** و پیشینه فنی معماری قبلی (Unity IMGUI) در **[docs/TECHNICAL_CHALLENGES.md](docs/TECHNICAL_CHALLENGES.md)** موجود است.

---

## موارد باقی‌مانده به انگلیسی برای پایداری

برای حفظ سازگاری با ماد‌ها و جلوگیری از خطاهای درون بازی:
- **نام شخصیت‌ها و القاب ازپیش‌تعیین‌شده:** در بخش‌هایی که کلید بومی‌سازی داخلی در بازی وجود ندارد دست‌نخورده مانده‌اند.
- **حالت توسعه‌دهنده و گزارش‌های خطا (Dev Mode / Logs):** برای عیب‌یابی فنی به انگلیسی اصلی باقی مانده‌اند.
- **شناسه‌های کلیدهای میانبر:** برای تطابق با کلیدهای فیزیکی صفحه‌کلید حفظ شده‌اند.
- **اسامی در تیتراژ سازندگان:** عناوین و نقش‌ها در `Core/Keyed/Credits.xml` به فارسی ترجمه شده‌اند و نام سازندگان و مترجمان به شکل اصلی باقی می‌ماند.
- **مرجع انگلیسی (`src/english/`):** فایل‌های زبان اصلی انگلیسی برای مقایسه تغییرات نسخه‌های جدید و ابزارهای ترجمه در این پوشه نگهداری می‌شوند.

---

## مشارکت‌کنندگان و پروانه

- **نگهدارنده و مترجم اصلی:** دانیال پهلوان ([@DanialPahlavan](https://github.com/DanialPahlavan))
- **مشارکت‌کنندگان پیشین:** سید عبداللهی ([@SeyedAbdollahi](https://github.com/SeyedAbdollahi))
- **قدردانی:** استودیوی Ludeon و پیشگامان ابزارهای RTL در پروژه عربی ([@mtimoustafa](https://github.com/mtimoustafa) و [@asidsx](https://github.com/asidsx)).

این پروژه تحت مجوز **GNU General Public License v3.0** منتشر شده است ([LICENSE](LICENSE)).

</div>
