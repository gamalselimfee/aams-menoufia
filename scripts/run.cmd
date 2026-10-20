@echo off
chcp 65001 >nul
REM ============================================================
REM  تشغيل المنظومة محليًا (الواجهة البرمجية + الواجهة المبنية)
REM  الاستخدام:  run.cmd [اسم السيرفر]
REM  ثم افتح المتصفح على: http://localhost:5080
REM ============================================================
set SERVER=%1
if "%SERVER%"=="" set SERVER=localhost
set ConnectionStrings__Default=Server=%SERVER%;Database=AAMS;Trusted_Connection=True;TrustServerCertificate=True
set ASPNETCORE_ENVIRONMENT=Development
cd /d "%~dp0..\backend\AAMS.Api"
start "" http://localhost:5080
dotnet run --urls http://localhost:5080
