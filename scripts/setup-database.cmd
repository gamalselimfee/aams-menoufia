@echo off
chcp 65001 >nul
REM ============================================================
REM  تهيئة قاعدة بيانات منظومة الإرشاد الأكاديمي
REM  الاستخدام:  setup-database.cmd [اسم السيرفر]
REM  مثال:       setup-database.cmd localhost
REM              setup-database.cmd .\SQLEXPRESS
REM ============================================================
set SERVER=%1
if "%SERVER%"=="" set SERVER=localhost
set DB=%~dp0..\database
REM إصدارات sqlcmd الحديثة (18+) تحتاج -C للثقة في شهادة السيرفر المحلي
set TRUST=
sqlcmd -? 2>nul | findstr /C:"-C " >nul && set TRUST=-C

echo.
echo [1/3] إنشاء قاعدة البيانات والجداول على %SERVER% ...
sqlcmd -S %SERVER% -E %TRUST% -b -f 65001 -i "%DB%\01_schema.sql" || goto :err

echo [2/3] إدخال البيانات الأساسية (الأدوار والصلاحيات وحساب المدير) ...
sqlcmd -S %SERVER% -E %TRUST% -b -f 65001 -i "%DB%\02_seed_reference.sql" || goto :err

echo.
set /p DEMO=[3/3] هل تريد تحميل البيانات التجريبية للتدريب؟ (Y/N): 
if /I "%DEMO%"=="Y" (
  sqlcmd -S %SERVER% -E %TRUST% -b -f 65001 -i "%DB%\03_demo_data.sql" || goto :err
)
echo.
echo تمت تهيئة قاعدة البيانات بنجاح.
goto :eof

:err
echo.
echo حدث خطأ. تأكد من تشغيل SQL Server ومن صحة اسم السيرفر، ومن أن حسابك على ويندوز له صلاحية sysadmin.
exit /b 1
