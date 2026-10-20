@echo off
REM تشغيل واجهة React في وضع التطوير (للمبرمجين فقط) على http://localhost:5173
REM يجب أن يكون run.cmd يعمل في نافذة أخرى
cd /d "%~dp0..\frontend"
if not exist node_modules call npm install
npm run dev
