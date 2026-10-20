/* =====================================================================
   02_seed_reference.sql : البيانات المرجعية الأساسية (مطلوب)
   الأدوار، الصلاحيات، مصفوفة الصلاحيات، الإعدادات، حساب مدير النظام
   ===================================================================== */
USE AAMS;
SET NOCOUNT ON;
GO
IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE Code='ADM') INSERT dbo.Roles(Code,NameAr,SortOrder) VALUES ('ADM',N'مدير النظام',1);
IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE Code='UAU') INSERT dbo.Roles(Code,NameAr,SortOrder) VALUES ('UAU',N'مدير الوحدة المركزية',2);
IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE Code='UAM') INSERT dbo.Roles(Code,NameAr,SortOrder) VALUES ('UAM',N'عضو الوحدة المركزية',3);
IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE Code='FAU') INSERT dbo.Roles(Code,NameAr,SortOrder) VALUES ('FAU',N'مدير وحدة الكلية',4);
IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE Code='FAM') INSERT dbo.Roles(Code,NameAr,SortOrder) VALUES ('FAM',N'عضو وحدة الكلية',5);
IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE Code='HOD') INSERT dbo.Roles(Code,NameAr,SortOrder) VALUES ('HOD',N'رئيس القسم',6);
IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE Code='DCO') INSERT dbo.Roles(Code,NameAr,SortOrder) VALUES ('DCO',N'منسق القسم',7);
IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE Code='ADV') INSERT dbo.Roles(Code,NameAr,SortOrder) VALUES ('ADV',N'المرشد الأكاديمي',8);
IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE Code='STD') INSERT dbo.Roles(Code,NameAr,SortOrder) VALUES ('STD',N'الطالب',9);
IF NOT EXISTS (SELECT 1 FROM dbo.Permissions WHERE Code='dashboard') INSERT dbo.Permissions(Code,NameAr,SortOrder) VALUES ('dashboard',N'لوحة المعلومات',1);
IF NOT EXISTS (SELECT 1 FROM dbo.Permissions WHERE Code='users') INSERT dbo.Permissions(Code,NameAr,SortOrder) VALUES ('users',N'إدارة المستخدمين',2);
IF NOT EXISTS (SELECT 1 FROM dbo.Permissions WHERE Code='permissions') INSERT dbo.Permissions(Code,NameAr,SortOrder) VALUES ('permissions',N'إدارة الصلاحيات',3);
IF NOT EXISTS (SELECT 1 FROM dbo.Permissions WHERE Code='structure') INSERT dbo.Permissions(Code,NameAr,SortOrder) VALUES ('structure',N'الكليات والأقسام والبرامج',4);
IF NOT EXISTS (SELECT 1 FROM dbo.Permissions WHERE Code='advisors') INSERT dbo.Permissions(Code,NameAr,SortOrder) VALUES ('advisors',N'إدارة المرشدين',5);
IF NOT EXISTS (SELECT 1 FROM dbo.Permissions WHERE Code='distribution') INSERT dbo.Permissions(Code,NameAr,SortOrder) VALUES ('distribution',N'توزيع الطلاب',6);
IF NOT EXISTS (SELECT 1 FROM dbo.Permissions WHERE Code='units') INSERT dbo.Permissions(Code,NameAr,SortOrder) VALUES ('units',N'وحدات الإرشاد بالكليات',7);
IF NOT EXISTS (SELECT 1 FROM dbo.Permissions WHERE Code='central') INSERT dbo.Permissions(Code,NameAr,SortOrder) VALUES ('central',N'متابعة الوحدة المركزية',8);
IF NOT EXISTS (SELECT 1 FROM dbo.Permissions WHERE Code='reports') INSERT dbo.Permissions(Code,NameAr,SortOrder) VALUES ('reports',N'التقارير',9);
IF NOT EXISTS (SELECT 1 FROM dbo.Permissions WHERE Code='messages') INSERT dbo.Permissions(Code,NameAr,SortOrder) VALUES ('messages',N'المراسلات',10);
IF NOT EXISTS (SELECT 1 FROM dbo.Permissions WHERE Code='meetings') INSERT dbo.Permissions(Code,NameAr,SortOrder) VALUES ('meetings',N'الاجتماعات',11);
IF NOT EXISTS (SELECT 1 FROM dbo.Permissions WHERE Code='stats') INSERT dbo.Permissions(Code,NameAr,SortOrder) VALUES ('stats',N'التقارير الإحصائية',12);
IF NOT EXISTS (SELECT 1 FROM dbo.Permissions WHERE Code='audit') INSERT dbo.Permissions(Code,NameAr,SortOrder) VALUES ('audit',N'سجل التدقيق',13);
IF NOT EXISTS (SELECT 1 FROM dbo.Permissions WHERE Code='integration') INSERT dbo.Permissions(Code,NameAr,SortOrder) VALUES ('integration',N'واجهات التكامل',14);
DELETE FROM dbo.RolePermissions;
INSERT dbo.RolePermissions(RoleId,PermissionId,AccessLevel)
SELECT ro.Id, pe.Id, v.Lvl FROM (VALUES
 ('ADM','dashboard',2),
 ('ADM','users',2),
 ('ADM','permissions',2),
 ('ADM','structure',2),
 ('ADM','advisors',2),
 ('ADM','distribution',2),
 ('ADM','units',2),
 ('ADM','central',2),
 ('ADM','reports',2),
 ('ADM','messages',2),
 ('ADM','meetings',2),
 ('ADM','stats',2),
 ('ADM','audit',2),
 ('ADM','integration',2),
 ('UAU','dashboard',2),
 ('UAU','users',0),
 ('UAU','permissions',0),
 ('UAU','structure',1),
 ('UAU','advisors',2),
 ('UAU','distribution',2),
 ('UAU','units',2),
 ('UAU','central',2),
 ('UAU','reports',2),
 ('UAU','messages',2),
 ('UAU','meetings',2),
 ('UAU','stats',2),
 ('UAU','audit',1),
 ('UAU','integration',0),
 ('UAM','dashboard',2),
 ('UAM','users',0),
 ('UAM','permissions',0),
 ('UAM','structure',1),
 ('UAM','advisors',2),
 ('UAM','distribution',2),
 ('UAM','units',2),
 ('UAM','central',2),
 ('UAM','reports',2),
 ('UAM','messages',2),
 ('UAM','meetings',2),
 ('UAM','stats',2),
 ('UAM','audit',0),
 ('UAM','integration',0),
 ('FAU','dashboard',2),
 ('FAU','users',0),
 ('FAU','permissions',0),
 ('FAU','structure',1),
 ('FAU','advisors',2),
 ('FAU','distribution',2),
 ('FAU','units',2),
 ('FAU','central',0),
 ('FAU','reports',2),
 ('FAU','messages',2),
 ('FAU','meetings',2),
 ('FAU','stats',2),
 ('FAU','audit',0),
 ('FAU','integration',0),
 ('FAM','dashboard',2),
 ('FAM','users',0),
 ('FAM','permissions',0),
 ('FAM','structure',1),
 ('FAM','advisors',2),
 ('FAM','distribution',2),
 ('FAM','units',2),
 ('FAM','central',0),
 ('FAM','reports',2),
 ('FAM','messages',2),
 ('FAM','meetings',2),
 ('FAM','stats',2),
 ('FAM','audit',0),
 ('FAM','integration',0),
 ('HOD','dashboard',2),
 ('HOD','users',0),
 ('HOD','permissions',0),
 ('HOD','structure',0),
 ('HOD','advisors',1),
 ('HOD','distribution',2),
 ('HOD','units',0),
 ('HOD','central',0),
 ('HOD','reports',1),
 ('HOD','messages',2),
 ('HOD','meetings',1),
 ('HOD','stats',1),
 ('HOD','audit',0),
 ('HOD','integration',0),
 ('DCO','dashboard',2),
 ('DCO','users',0),
 ('DCO','permissions',0),
 ('DCO','structure',0),
 ('DCO','advisors',2),
 ('DCO','distribution',2),
 ('DCO','units',0),
 ('DCO','central',0),
 ('DCO','reports',2),
 ('DCO','messages',2),
 ('DCO','meetings',2),
 ('DCO','stats',2),
 ('DCO','audit',0),
 ('DCO','integration',0),
 ('ADV','dashboard',2),
 ('ADV','users',0),
 ('ADV','permissions',0),
 ('ADV','structure',0),
 ('ADV','advisors',1),
 ('ADV','distribution',1),
 ('ADV','units',0),
 ('ADV','central',0),
 ('ADV','reports',1),
 ('ADV','messages',2),
 ('ADV','meetings',1),
 ('ADV','stats',0),
 ('ADV','audit',0),
 ('ADV','integration',0),
 ('STD','dashboard',0),
 ('STD','users',0),
 ('STD','permissions',0),
 ('STD','structure',0),
 ('STD','advisors',0),
 ('STD','distribution',0),
 ('STD','units',0),
 ('STD','central',0),
 ('STD','reports',0),
 ('STD','messages',0),
 ('STD','meetings',0),
 ('STD','stats',0),
 ('STD','audit',0),
 ('STD','integration',0)
) v(R,P,Lvl) JOIN dbo.Roles ro ON ro.Code=v.R JOIN dbo.Permissions pe ON pe.Code=v.P;

MERGE dbo.SystemSettings AS t USING (VALUES
 ('ReportDeadlineDay', N'5', N'اليوم من الشهر التالي الذي يمثل آخر موعد لرفع التقرير الشهري'),
 ('DefaultMaxLoad', N'30', N'العبء الإرشادي الافتراضي للمرشد'),
 ('TargetLoad', N'30', N'الحد المستهدف لعدد الطلاب لكل مرشد في مؤشرات الأداء'),
 ('UniversityName', N'جامعة المنوفية', NULL)
) AS s(K,V,D) ON t.SettingKey=s.K
WHEN NOT MATCHED THEN INSERT (SettingKey,SettingValue,Description) VALUES (s.K,s.V,s.D);

IF NOT EXISTS (SELECT 1 FROM dbo.AcademicTerms)
BEGIN
    DECLARE @y INT = YEAR(GETDATE()) - CASE WHEN MONTH(GETDATE()) < 9 THEN 1 ELSE 0 END;
    INSERT dbo.AcademicTerms(Name,StartDate,EndDate,IsCurrent)
    VALUES (CONCAT(N'الفصل الأول ', @y, '/', @y+1), DATEFROMPARTS(@y,9,1), DATEFROMPARTS(@y+1,1,31), CASE WHEN MONTH(GETDATE()) >= 9 OR MONTH(GETDATE()) = 1 THEN 1 ELSE 0 END),
           (CONCAT(N'الفصل الثاني ', @y, '/', @y+1), DATEFROMPARTS(@y+1,2,1), DATEFROMPARTS(@y+1,6,30), CASE WHEN MONTH(GETDATE()) BETWEEN 2 AND 8 THEN 1 ELSE 0 END);
END

-- حساب مدير النظام الافتراضي: admin@menofia.edu.eg / Admin@12345  (يُطلب تغييرها عند أول دخول)
IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email=N'admin@menofia.edu.eg')
BEGIN
    INSERT dbo.Users(FullName,Email,PasswordHash,MustChangePassword) VALUES (N'مدير النظام', N'admin@menofia.edu.eg', N'PBKDF2-SHA256$100000$V1zdbQNOvk5L6gTRTs6t/g==$ocIDKB4/Gt6VLsZU9xICYlMF6LhtgGoAKmGodQL4Xmc=', 1);
    INSERT dbo.UserRoles(UserId,RoleId) SELECT u.Id, r.Id FROM dbo.Users u CROSS JOIN dbo.Roles r WHERE u.Email=N'admin@menofia.edu.eg' AND r.Code='ADM';
END
GO
PRINT N'تم إدخال البيانات المرجعية';
