# =====================================================================
# بناء ونشر منظومة الإرشاد الأكاديمي على Windows Server / IIS
# التشغيل من جذر المشروع:  powershell -ExecutionPolicy Bypass -File deploy\publish.ps1
# المتطلبات: Node.js 20+ و .NET 8 SDK على جهاز البناء
# =====================================================================
param(
    [string]$Output = "C:\inetpub\aams"
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

Write-Host "1) بناء واجهة React..." -ForegroundColor Cyan
Push-Location "$root\frontend"
npm ci
npm run build          # ينتج الملفات داخل backend\AAMS.Api\wwwroot
Pop-Location

Write-Host "2) نشر الواجهة البرمجية .NET 8..." -ForegroundColor Cyan
dotnet publish "$root\backend\AAMS.Api\AAMS.Api.csproj" -c Release -o $Output

Write-Host "3) إنشاء مجلد المرفقات والسجلات..." -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path "$Output\App_Data\uploads" | Out-Null
New-Item -ItemType Directory -Force -Path "$Output\logs" | Out-Null

if (-not (Test-Path "$Output\appsettings.Production.json")) {
    Copy-Item "$PSScriptRoot\web.config" "$Output\web.config" -Force
    Write-Host "تم نسخ web.config النموذجي: عدّل سلسلة الاتصال ومفتاح JWT بداخله." -ForegroundColor Yellow
}

Write-Host "تم النشر في $Output" -ForegroundColor Green
Write-Host "تذكير: اضبط متغيرات البيئة (سلسلة الاتصال ومفتاح JWT) في إعدادات موقع IIS قبل التشغيل."
