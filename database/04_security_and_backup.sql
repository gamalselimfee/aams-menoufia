/* =====================================================================
   04_security_and_backup.sql
   1) حساب قاعدة بيانات بأقل صلاحيات للتطبيق
   2) النسخ الاحتياطي والاستعادة (NFR-008)
   عدّل كلمة المرور والمسارات قبل التشغيل.
   ===================================================================== */
USE master;
GO
-- ---------- 1) حساب التطبيق ----------
IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'aams_app')
    CREATE LOGIN aams_app WITH PASSWORD = N'CHANGE_ME_Strong#Password2026', CHECK_POLICY = ON;
GO
USE AAMS;
GO
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'aams_app')
    CREATE USER aams_app FOR LOGIN aams_app;
ALTER ROLE db_datareader ADD MEMBER aams_app;
ALTER ROLE db_datawriter ADD MEMBER aams_app;
-- التطبيق لا يحتاج صلاحيات تعديل هيكل الجداول
GO

-- ---------- 2) النسخ الاحتياطي ----------
-- نسخة كاملة يومية + نسخة تفاضلية كل 6 ساعات + سجل المعاملات كل 30 دقيقة
ALTER DATABASE AAMS SET RECOVERY FULL;
GO

-- أمر النسخة الكاملة (يمكن تشغيله يدويًا أو من مهمة SQL Server Agent)
-- BACKUP DATABASE AAMS TO DISK = N'D:\Backups\AAMS\AAMS_FULL.bak' WITH COMPRESSION, CHECKSUM, INIT, NAME = N'AAMS Full';

USE msdb;
GO
IF EXISTS (SELECT 1 FROM msdb.dbo.sysjobs WHERE name = N'AAMS - Daily Full Backup')
    EXEC msdb.dbo.sp_delete_job @job_name = N'AAMS - Daily Full Backup';
EXEC msdb.dbo.sp_add_job @job_name = N'AAMS - Daily Full Backup', @enabled = 1, @description = N'نسخة احتياطية كاملة يومية لمنظومة الإرشاد الأكاديمي';
EXEC msdb.dbo.sp_add_jobstep @job_name = N'AAMS - Daily Full Backup', @step_name = N'Full backup', @subsystem = N'TSQL', @database_name = N'master',
    @command = N'DECLARE @f NVARCHAR(400) = N''D:\Backups\AAMS\AAMS_FULL_'' + CONVERT(CHAR(8), GETDATE(), 112) + N''.bak'';
BACKUP DATABASE AAMS TO DISK = @f WITH COMPRESSION, CHECKSUM, INIT, NAME = N''AAMS Full'';
-- حذف النسخ الأقدم من 14 يومًا
DECLARE @old DATETIME = DATEADD(DAY, -14, GETDATE());
EXEC master.dbo.xp_delete_file 0, N''D:\Backups\AAMS\'', N''bak'', @old, 0;';
EXEC msdb.dbo.sp_add_schedule @schedule_name = N'AAMS Daily 02:00', @freq_type = 4, @freq_interval = 1, @active_start_time = 020000;
EXEC msdb.dbo.sp_attach_schedule @job_name = N'AAMS - Daily Full Backup', @schedule_name = N'AAMS Daily 02:00';
EXEC msdb.dbo.sp_add_jobserver @job_name = N'AAMS - Daily Full Backup';
GO

IF EXISTS (SELECT 1 FROM msdb.dbo.sysjobs WHERE name = N'AAMS - Log Backup')
    EXEC msdb.dbo.sp_delete_job @job_name = N'AAMS - Log Backup';
EXEC msdb.dbo.sp_add_job @job_name = N'AAMS - Log Backup', @enabled = 1;
EXEC msdb.dbo.sp_add_jobstep @job_name = N'AAMS - Log Backup', @step_name = N'Log backup', @subsystem = N'TSQL', @database_name = N'master',
    @command = N'DECLARE @f NVARCHAR(400) = N''D:\Backups\AAMS\AAMS_LOG_'' + FORMAT(GETDATE(), ''yyyyMMdd_HHmm'') + N''.trn'';
BACKUP LOG AAMS TO DISK = @f WITH COMPRESSION, CHECKSUM;';
EXEC msdb.dbo.sp_add_schedule @schedule_name = N'AAMS Every 30 min', @freq_type = 4, @freq_interval = 1, @freq_subday_type = 4, @freq_subday_interval = 30;
EXEC msdb.dbo.sp_attach_schedule @job_name = N'AAMS - Log Backup', @schedule_name = N'AAMS Every 30 min';
EXEC msdb.dbo.sp_add_jobserver @job_name = N'AAMS - Log Backup';
GO

/* ---------- الاستعادة (مثال) ----------
USE master;
ALTER DATABASE AAMS SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
RESTORE DATABASE AAMS FROM DISK = N'D:\Backups\AAMS\AAMS_FULL_20261020.bak' WITH NORECOVERY, REPLACE;
RESTORE LOG AAMS FROM DISK = N'D:\Backups\AAMS\AAMS_LOG_20261020_1030.trn' WITH RECOVERY;
ALTER DATABASE AAMS SET MULTI_USER;
*/
PRINT N'تم إعداد حساب التطبيق ومهام النسخ الاحتياطي';
