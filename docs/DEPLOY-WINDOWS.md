# تثبيت منظومة الإرشاد الأكاديمي (AAMS) على Windows بخطوة واحدة

يقوم المثبّت `deploy/windows/install-aams.ps1` بتجهيز جهاز Windows نظيف (Windows Server 2019/2022 أو Windows 10/11) ونشر المنظومة عليه بالكامل.

## ما يقوم به المثبّت

| # | الخطوة | التفاصيل |
|---|---|---|
| 1 | IIS | خادم الويب + **WebSocket Protocol** (للإشعارات الفورية) + أدوات الإدارة |
| 2 | ‎.NET 8 | ‎.NET 8 SDK (لبناء الواجهة البرمجية على الجهاز) + **ASP.NET Core 8 Hosting Bundle** |
| 3 | SQL Server | **SQL Server Express** (رابط Microsoft يثبّت حاليًا إصدار 2025) باسم `SQLEXPRESS` بمصادقة Windows (يُتخطّى إن كان مثبتًا) |
| 4 | البناء | فك الكود من `aams-source.zip` (أو تنزيله من GitHub) ثم `dotnet publish` إلى `C:\inetpub\aams` |
| 5 | قاعدة البيانات | `01_schema.sql` ثم `02_seed_reference.sql`، و`03_demo_data.sql` اختياريًا |
| 6 | IIS | Application Pool باسم `AAMS` (No Managed Code) وموقع `AAMS` على المنفذين 80 و443 بشهادة ذاتية التوقيع (أو شهادتك) |
| 7 | الإعدادات السرية | سلسلة الاتصال ومفتاح JWT تُحفظ في `applicationHost.config` الخاص بـ IIS، وليس في مجلد الموقع |
| 8 | الصلاحيات | هوية `IIS AppPool\AAMS` تحصل على `db_datareader` و`db_datawriter` فقط، وصلاحية كتابة على `App_Data\uploads` و`logs` |
| 9 | الجدار الناري والنسخ الاحتياطي | فتح المنفذين 80/443، ومهمة مجدولة `AAMS Daily Backup` يوميًا الساعة 02:00 تحتفظ بآخر 14 يومًا في `C:\AAMS\backups` |
| 10 | التحقق | فحص `https://localhost/api/health` والتأكد من `"db":"ok"` |

> يمكن تشغيل المثبّت أكثر من مرة بأمان: كل خطوة تتحقق مما هو موجود وتتخطاه. لتحديث المنظومة بنسخة أحدث من الكود، ضع `aams-source.zip` الجديد وأعد التشغيل.

## طريقة التشغيل

1. ضع الملفات في `C:\AAMS`:
   - `install-aams.ps1` و`install-aams.cmd`
   - `aams-source.zip` (اختياري؛ إن لم يوجد يُنزَّل الكود من GitHub)
2. اضغط مرتين على `install-aams.cmd` (سيطلب صلاحيات المدير)، أو من PowerShell كمسؤول:
   ```powershell
   powershell -ExecutionPolicy Bypass -File C:\AAMS\install-aams.ps1
   ```
3. أجب عن سؤال البيانات التجريبية (`y` لجهاز اختبار، `N` للإنتاج).
4. يستغرق التثبيت الأول نحو 20–40 دقيقة حسب سرعة الإنترنت (حجم التنزيلات قرابة 1 جيجابايت).
5. افتح `https://<اسم الجهاز>` أو `https://localhost` وادخل بحساب `admin@menofia.edu.eg` / `Admin@12345`، وغيّر كلمة المرور فورًا.

## خيارات مفيدة

```powershell
# اسم الدومين الحقيقي + بدون بيانات تجريبية
.\install-aams.ps1 -HostName advising.menofia.edu.eg -DemoData no

# استخدام شهادة SSL حقيقية مثبتة مسبقًا في LocalMachine\My
.\install-aams.ps1 -HostName advising.menofia.edu.eg -CertThumbprint <THUMBPRINT>

# استخدام نسخة SQL Server موجودة (Default instance)
.\install-aams.ps1 -SqlInstance .
```

| المعامل | الافتراضي | الوصف |
|---|---|---|
| `-HostName` | اسم الجهاز | الاسم الذي يكتبه المستخدمون في المتصفح (للشهادة وCORS) |
| `-InstallPath` | `C:\inetpub\aams` | مجلد الموقع |
| `-SqlInstance` | `.\SQLEXPRESS` | نسخة SQL Server |
| `-DemoData` | `ask` | `yes` / `no` / `ask` |
| `-CertThumbprint` | فارغ | شهادة حقيقية بدل الذاتية التوقيع |
| `-SkipFirewall` / `-SkipBackupTask` | — | تخطي فتح المنافذ أو مهمة النسخ الاحتياطي |

## أماكن الملفات بعد التثبيت

| المسار | المحتوى |
|---|---|
| `C:\inetpub\aams` | الموقع المنشور |
| `C:\inetpub\aams\App_Data\uploads` | المرفقات |
| `C:\AAMS\config\jwt.key` | مفتاح JWT (للمسؤولين فقط) + `aams-selfsigned.cer` |
| `C:\AAMS\backups` | النسخ الاحتياطية اليومية |
| `C:\AAMS\logs` | سجلات المثبّت |

## ملاحظات

- **الشهادة الذاتية التوقيع** موثوقة على الجهاز نفسه فقط. لأجهزة المستخدمين: استورد `C:\AAMS\config\aams-selfsigned.cer` في "Trusted Root Certification Authorities"، أو الأفضل ربط شهادة حقيقية للدومين بالمعامل `-CertThumbprint`.
- **SQL Server Express** لا يحتوي على SQL Agent، لذلك يتولى Windows Task Scheduler النسخ الاحتياطي بدل مهام `04_security_and_backup.sql`. حدود Express: 10 جيجابايت لكل قاعدة بيانات في إصدار 2022، و50 جيجابايت في إصدار 2025، وهي كافية للمرحلة الأولى. للإنتاج الموسّع استخدم SQL Server Standard مع `-SqlInstance`.
- لا يُستخدم حساب SQL باسم وكلمة مرور: التطبيق يتصل بهوية Application Pool عبر Windows Authentication، فلا توجد كلمة مرور قاعدة بيانات تحتاج للحماية.
- عند الفشل يطبع المثبّت رقم الخطوة ومسار السجل. أصلح السبب وأعد التشغيل.
- لمشكلات تشغيل الموقع: `C:\inetpub\aams\logs` و Event Viewer ← Windows Logs ← Application (المصدر: IIS AspNetCore Module V2).
