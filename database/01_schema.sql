/* =====================================================================
   منظومة الإرشاد الأكاديمي - جامعة المنوفية (AAMS) - المرحلة الأولى
   01_schema.sql : إنشاء قاعدة البيانات والجداول والعلاقات والفهارس
   SQL Server 2019 أو أحدث
   ===================================================================== */
SET NOCOUNT ON;
GO
IF DB_ID(N'AAMS') IS NULL
BEGIN
    CREATE DATABASE AAMS COLLATE Arabic_100_CI_AS;
END
GO
USE AAMS;
GO

/* ------------------------- الهيكل الأكاديمي ------------------------- */
CREATE TABLE dbo.Faculties (
    Id              INT IDENTITY(1,1) CONSTRAINT PK_Faculties PRIMARY KEY,
    Code            NVARCHAR(20)  NOT NULL CONSTRAINT UQ_Faculties_Code UNIQUE,
    Name            NVARCHAR(200) NOT NULL,
    UnitEmail       NVARCHAR(200) NULL,
    UnitPhone       NVARCHAR(50)  NULL,
    UnitLocation    NVARCHAR(300) NULL,
    UnitFormedOn    DATE          NULL,
    IsActive        BIT           NOT NULL CONSTRAINT DF_Faculties_IsActive DEFAULT (1),
    CreatedAt       DATETIME2(0)  NOT NULL CONSTRAINT DF_Faculties_CreatedAt DEFAULT (SYSUTCDATETIME())
);

CREATE TABLE dbo.Departments (
    Id              INT IDENTITY(1,1) CONSTRAINT PK_Departments PRIMARY KEY,
    FacultyId       INT           NOT NULL CONSTRAINT FK_Departments_Faculties REFERENCES dbo.Faculties(Id),
    Code            NVARCHAR(30)  NULL,
    Name            NVARCHAR(200) NOT NULL,
    HeadUserId      INT           NULL,   -- FK يضاف بعد إنشاء جدول المستخدمين
    LevelsCount     TINYINT       NOT NULL CONSTRAINT DF_Departments_Levels DEFAULT (4),
    IsActive        BIT           NOT NULL CONSTRAINT DF_Departments_IsActive DEFAULT (1),
    CreatedAt       DATETIME2(0)  NOT NULL CONSTRAINT DF_Departments_CreatedAt DEFAULT (SYSUTCDATETIME())
);
CREATE INDEX IX_Departments_Faculty ON dbo.Departments(FacultyId);

CREATE TABLE dbo.Programs (
    Id              INT IDENTITY(1,1) CONSTRAINT PK_Programs PRIMARY KEY,
    DepartmentId    INT           NOT NULL CONSTRAINT FK_Programs_Departments REFERENCES dbo.Departments(Id),
    Name            NVARCHAR(250) NOT NULL,
    IsActive        BIT           NOT NULL CONSTRAINT DF_Programs_IsActive DEFAULT (1)
);
CREATE INDEX IX_Programs_Department ON dbo.Programs(DepartmentId);

CREATE TABLE dbo.AcademicTerms (
    Id              INT IDENTITY(1,1) CONSTRAINT PK_AcademicTerms PRIMARY KEY,
    Name            NVARCHAR(100) NOT NULL,
    StartDate       DATE          NOT NULL,
    EndDate         DATE          NOT NULL,
    IsCurrent       BIT           NOT NULL CONSTRAINT DF_AcademicTerms_IsCurrent DEFAULT (0)
);
CREATE UNIQUE INDEX UX_AcademicTerms_Current ON dbo.AcademicTerms(IsCurrent) WHERE IsCurrent = 1;

/* ------------------------- المستخدمون والصلاحيات ------------------------- */
CREATE TABLE dbo.Roles (
    Id              INT IDENTITY(1,1) CONSTRAINT PK_Roles PRIMARY KEY,
    Code            VARCHAR(10)   NOT NULL CONSTRAINT UQ_Roles_Code UNIQUE,   -- ADM, UAU, UAM, FAU, FAM, HOD, DCO, ADV, STD
    NameAr          NVARCHAR(100) NOT NULL,
    SortOrder       INT           NOT NULL CONSTRAINT DF_Roles_Sort DEFAULT (0)
);

CREATE TABLE dbo.Permissions (
    Id              INT IDENTITY(1,1) CONSTRAINT PK_Permissions PRIMARY KEY,
    Code            VARCHAR(30)   NOT NULL CONSTRAINT UQ_Permissions_Code UNIQUE,
    NameAr          NVARCHAR(150) NOT NULL,
    SortOrder       INT           NOT NULL CONSTRAINT DF_Permissions_Sort DEFAULT (0)
);

-- مستوى الصلاحية: 0 = لا يوجد، 1 = محدود (عرض / إنشاء الخاص)، 2 = كامل
CREATE TABLE dbo.RolePermissions (
    RoleId          INT     NOT NULL CONSTRAINT FK_RolePermissions_Roles REFERENCES dbo.Roles(Id),
    PermissionId    INT     NOT NULL CONSTRAINT FK_RolePermissions_Permissions REFERENCES dbo.Permissions(Id),
    AccessLevel     TINYINT NOT NULL CONSTRAINT CK_RolePermissions_Level CHECK (AccessLevel BETWEEN 0 AND 2),
    CONSTRAINT PK_RolePermissions PRIMARY KEY (RoleId, PermissionId)
);

CREATE TABLE dbo.Users (
    Id                  INT IDENTITY(1,1) CONSTRAINT PK_Users PRIMARY KEY,
    FullName            NVARCHAR(200) NOT NULL,
    Email               NVARCHAR(200) NOT NULL,
    Phone               NVARCHAR(50)  NULL,
    PasswordHash        NVARCHAR(300) NOT NULL,
    SecurityStamp       UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_Users_Stamp DEFAULT (NEWID()),
    FacultyId           INT           NULL CONSTRAINT FK_Users_Faculties REFERENCES dbo.Faculties(Id),
    DepartmentId        INT           NULL CONSTRAINT FK_Users_Departments REFERENCES dbo.Departments(Id),
    IsActive            BIT           NOT NULL CONSTRAINT DF_Users_IsActive DEFAULT (1),
    MustChangePassword  BIT           NOT NULL CONSTRAINT DF_Users_MustChange DEFAULT (1),
    FailedLoginCount    INT           NOT NULL CONSTRAINT DF_Users_Failed DEFAULT (0),
    LockoutUntil        DATETIME2(0)  NULL,
    LastLoginAt         DATETIME2(0)  NULL,
    CreatedAt           DATETIME2(0)  NOT NULL CONSTRAINT DF_Users_CreatedAt DEFAULT (SYSUTCDATETIME()),
    UpdatedAt           DATETIME2(0)  NULL
);
CREATE UNIQUE INDEX UX_Users_Email ON dbo.Users(Email);
CREATE INDEX IX_Users_Faculty ON dbo.Users(FacultyId);
CREATE INDEX IX_Users_Department ON dbo.Users(DepartmentId);

ALTER TABLE dbo.Departments ADD CONSTRAINT FK_Departments_HeadUser FOREIGN KEY (HeadUserId) REFERENCES dbo.Users(Id);

-- يمكن ربط المستخدم بأكثر من دور (FR-007)
CREATE TABLE dbo.UserRoles (
    UserId          INT NOT NULL CONSTRAINT FK_UserRoles_Users REFERENCES dbo.Users(Id) ON DELETE CASCADE,
    RoleId          INT NOT NULL CONSTRAINT FK_UserRoles_Roles REFERENCES dbo.Roles(Id),
    CONSTRAINT PK_UserRoles PRIMARY KEY (UserId, RoleId)
);

/* ------------------------- المرشدون والطلاب ------------------------- */
CREATE TABLE dbo.AdvisorProfiles (
    UserId              INT           NOT NULL CONSTRAINT PK_AdvisorProfiles PRIMARY KEY CONSTRAINT FK_AdvisorProfiles_Users REFERENCES dbo.Users(Id),
    AcademicRank        NVARCHAR(50)  NOT NULL,
    Specialization      NVARCHAR(200) NULL,
    ProgramId           INT           NULL CONSTRAINT FK_AdvisorProfiles_Programs REFERENCES dbo.Programs(Id),
    MaxLoad             INT           NOT NULL CONSTRAINT DF_AdvisorProfiles_MaxLoad DEFAULT (30) CONSTRAINT CK_AdvisorProfiles_MaxLoad CHECK (MaxLoad BETWEEN 1 AND 200),
    OfficeHours         NVARCHAR(200) NULL,
    OfficeLocation      NVARCHAR(200) NULL,
    AssignmentStart     DATE          NULL,
    AssignmentEnd       DATE          NULL,
    Status              VARCHAR(10)   NOT NULL CONSTRAINT DF_AdvisorProfiles_Status DEFAULT ('Active') CONSTRAINT CK_AdvisorProfiles_Status CHECK (Status IN ('Active','Ended')),
    UpdatedAt           DATETIME2(0)  NULL
);

CREATE TABLE dbo.Students (
    Id              INT IDENTITY(1,1) CONSTRAINT PK_Students PRIMARY KEY,
    UserId          INT           NULL CONSTRAINT FK_Students_Users REFERENCES dbo.Users(Id),   -- حساب الطالب (يُفعّل في المرحلة الثانية)
    StudentCode     NVARCHAR(30)  NOT NULL,
    FullName        NVARCHAR(200) NOT NULL,
    Gender          CHAR(1)       NULL CONSTRAINT CK_Students_Gender CHECK (Gender IN ('M','F')),
    FacultyId       INT           NOT NULL CONSTRAINT FK_Students_Faculties REFERENCES dbo.Faculties(Id),
    DepartmentId    INT           NOT NULL CONSTRAINT FK_Students_Departments REFERENCES dbo.Departments(Id),
    ProgramId       INT           NULL CONSTRAINT FK_Students_Programs REFERENCES dbo.Programs(Id),
    StudyLevel      TINYINT       NOT NULL CONSTRAINT CK_Students_Level CHECK (StudyLevel BETWEEN 1 AND 7),
    Gpa             DECIMAL(4,2)  NULL,
    AdvisorId       INT           NULL CONSTRAINT FK_Students_Advisor REFERENCES dbo.Users(Id),  -- لكل طالب مرشد واحد فقط
    ExternalRef     NVARCHAR(60)  NULL,   -- معرف الطالب في نظام ابن الهيثم (المرحلة الثالثة)
    AccountStatus   VARCHAR(15)   NOT NULL CONSTRAINT DF_Students_Account DEFAULT ('Created') CONSTRAINT CK_Students_Account CHECK (AccountStatus IN ('Created','Activated','Suspended')),
    IsActive        BIT           NOT NULL CONSTRAINT DF_Students_IsActive DEFAULT (1),
    CreatedAt       DATETIME2(0)  NOT NULL CONSTRAINT DF_Students_CreatedAt DEFAULT (SYSUTCDATETIME()),
    UpdatedAt       DATETIME2(0)  NULL
);
CREATE UNIQUE INDEX UX_Students_Code ON dbo.Students(StudentCode);
CREATE INDEX IX_Students_Advisor ON dbo.Students(AdvisorId) INCLUDE (StudyLevel, Gpa);
CREATE INDEX IX_Students_Department ON dbo.Students(DepartmentId, AdvisorId);
CREATE INDEX IX_Students_Faculty ON dbo.Students(FacultyId);

/* ------------------------- توزيع الطلاب ------------------------- */
CREATE TABLE dbo.DistributionPlans (
    Id              INT IDENTITY(1,1) CONSTRAINT PK_DistributionPlans PRIMARY KEY,
    FacultyId       INT            NOT NULL CONSTRAINT FK_Plans_Faculties REFERENCES dbo.Faculties(Id),
    DepartmentId    INT            NOT NULL CONSTRAINT FK_Plans_Departments REFERENCES dbo.Departments(Id),
    TermId          INT            NULL CONSTRAINT FK_Plans_Terms REFERENCES dbo.AcademicTerms(Id),
    Kind            VARCHAR(15)    NOT NULL CONSTRAINT CK_Plans_Kind CHECK (Kind IN ('Distribution','Transfer')),
    Status          VARCHAR(15)    NOT NULL CONSTRAINT CK_Plans_Status CHECK (Status IN ('Draft','PendingHead','PendingUnit','Approved','Returned')),
    Note            NVARCHAR(1000) NULL,
    ReturnNote      NVARCHAR(1000) NULL,
    CreatedBy       INT            NOT NULL CONSTRAINT FK_Plans_CreatedBy REFERENCES dbo.Users(Id),
    CreatedAt       DATETIME2(0)   NOT NULL CONSTRAINT DF_Plans_CreatedAt DEFAULT (SYSUTCDATETIME()),
    ApprovedAt      DATETIME2(0)   NULL
);
CREATE INDEX IX_Plans_Department ON dbo.DistributionPlans(DepartmentId, Status);

CREATE TABLE dbo.DistributionPlanItems (
    Id              INT IDENTITY(1,1) CONSTRAINT PK_DistributionPlanItems PRIMARY KEY,
    PlanId          INT NOT NULL CONSTRAINT FK_PlanItems_Plans REFERENCES dbo.DistributionPlans(Id) ON DELETE CASCADE,
    StudentId       INT NOT NULL CONSTRAINT FK_PlanItems_Students REFERENCES dbo.Students(Id),
    FromAdvisorId   INT NULL CONSTRAINT FK_PlanItems_From REFERENCES dbo.Users(Id),
    ToAdvisorId     INT NULL CONSTRAINT FK_PlanItems_To REFERENCES dbo.Users(Id),
    CONSTRAINT UQ_PlanItems UNIQUE (PlanId, StudentId)
);

CREATE TABLE dbo.PlanHistory (
    Id              INT IDENTITY(1,1) CONSTRAINT PK_PlanHistory PRIMARY KEY,
    PlanId          INT            NOT NULL CONSTRAINT FK_PlanHistory_Plans REFERENCES dbo.DistributionPlans(Id) ON DELETE CASCADE,
    ActorId         INT            NULL CONSTRAINT FK_PlanHistory_Users REFERENCES dbo.Users(Id),
    Action          NVARCHAR(200)  NOT NULL,
    Note            NVARCHAR(1000) NULL,
    CreatedAt       DATETIME2(0)   NOT NULL CONSTRAINT DF_PlanHistory_CreatedAt DEFAULT (SYSUTCDATETIME())
);
CREATE INDEX IX_PlanHistory_Plan ON dbo.PlanHistory(PlanId);

/* ------------------------- الجلسات الإرشادية ------------------------- */
CREATE TABLE dbo.AdvisingSessions (
    Id              INT IDENTITY(1,1) CONSTRAINT PK_AdvisingSessions PRIMARY KEY,
    AdvisorId       INT            NOT NULL CONSTRAINT FK_Sessions_Advisor REFERENCES dbo.Users(Id),
    SessionDate     DATE           NOT NULL,
    Kind            VARCHAR(12)    NOT NULL CONSTRAINT CK_Sessions_Kind CHECK (Kind IN ('Individual','Group')),
    Topic           NVARCHAR(200)  NOT NULL,
    Notes           NVARCHAR(2000) NULL,
    CreatedAt       DATETIME2(0)   NOT NULL CONSTRAINT DF_Sessions_CreatedAt DEFAULT (SYSUTCDATETIME())
);
CREATE INDEX IX_Sessions_Advisor ON dbo.AdvisingSessions(AdvisorId, SessionDate);

CREATE TABLE dbo.AdvisingSessionStudents (
    SessionId       INT NOT NULL CONSTRAINT FK_SessionStudents_Sessions REFERENCES dbo.AdvisingSessions(Id) ON DELETE CASCADE,
    StudentId       INT NOT NULL CONSTRAINT FK_SessionStudents_Students REFERENCES dbo.Students(Id),
    CONSTRAINT PK_AdvisingSessionStudents PRIMARY KEY (SessionId, StudentId)
);

/* ------------------------- التقارير ------------------------- */
-- المراحل: 1 المرشد، 2 منسق القسم، 3 وحدة الكلية، 4 الوحدة المركزية
CREATE TABLE dbo.Reports (
    Id                  INT IDENTITY(1,1) CONSTRAINT PK_Reports PRIMARY KEY,
    ReportType          VARCHAR(15)    NOT NULL CONSTRAINT CK_Reports_Type CHECK (ReportType IN ('Monthly','Semester','Annual','Achievement','Cases','Performance','KPI')),
    Period              CHAR(7)        NOT NULL,     -- YYYY-MM
    Title               NVARCHAR(300)  NOT NULL,
    AuthorId            INT            NOT NULL CONSTRAINT FK_Reports_Author REFERENCES dbo.Users(Id),
    AuthorRole          VARCHAR(10)    NOT NULL,
    FacultyId           INT            NULL CONSTRAINT FK_Reports_Faculties REFERENCES dbo.Faculties(Id),
    DepartmentId        INT            NULL CONSTRAINT FK_Reports_Departments REFERENCES dbo.Departments(Id),
    Status              VARCHAR(10)    NOT NULL CONSTRAINT CK_Reports_Status CHECK (Status IN ('Draft','Pending','Returned','Rejected','Approved')),
    Stage               TINYINT        NOT NULL CONSTRAINT CK_Reports_Stage CHECK (Stage BETWEEN 1 AND 4),
    Version             INT            NOT NULL CONSTRAINT DF_Reports_Version DEFAULT (1),
    ParentReportId      INT            NULL CONSTRAINT FK_Reports_Parent REFERENCES dbo.Reports(Id),
    StudentsCount       INT            NOT NULL CONSTRAINT DF_Reports_S DEFAULT (0),
    StudentsMet         INT            NOT NULL CONSTRAINT DF_Reports_M DEFAULT (0),
    IndividualSessions  INT            NOT NULL CONSTRAINT DF_Reports_I DEFAULT (0),
    GroupSessions       INT            NOT NULL CONSTRAINT DF_Reports_G DEFAULT (0),
    AtRiskStudents      INT            NOT NULL CONSTRAINT DF_Reports_R DEFAULT (0),
    ReferredCases       INT            NOT NULL CONSTRAINT DF_Reports_C DEFAULT (0),
    Activities          NVARCHAR(MAX)  NULL,
    Problems            NVARCHAR(MAX)  NULL,
    Recommendations     NVARCHAR(MAX)  NULL,
    ReturnNote          NVARCHAR(1000) NULL,
    RejectNote          NVARCHAR(1000) NULL,
    SubmittedAt         DATETIME2(0)   NULL,
    ApprovedAt          DATETIME2(0)   NULL,
    CreatedAt           DATETIME2(0)   NOT NULL CONSTRAINT DF_Reports_CreatedAt DEFAULT (SYSUTCDATETIME()),
    UpdatedAt           DATETIME2(0)   NULL
);
CREATE INDEX IX_Reports_Author ON dbo.Reports(AuthorId, Period);
CREATE INDEX IX_Reports_Workflow ON dbo.Reports(Status, Stage, FacultyId, DepartmentId);
CREATE INDEX IX_Reports_Period ON dbo.Reports(Period, ReportType, AuthorRole);

CREATE TABLE dbo.ReportHistory (
    Id              INT IDENTITY(1,1) CONSTRAINT PK_ReportHistory PRIMARY KEY,
    ReportId        INT            NOT NULL CONSTRAINT FK_ReportHistory_Reports REFERENCES dbo.Reports(Id) ON DELETE CASCADE,
    ActorId         INT            NULL CONSTRAINT FK_ReportHistory_Users REFERENCES dbo.Users(Id),
    Action          NVARCHAR(200)  NOT NULL,
    Note            NVARCHAR(1000) NULL,
    CreatedAt       DATETIME2(0)   NOT NULL CONSTRAINT DF_ReportHistory_CreatedAt DEFAULT (SYSUTCDATETIME())
);
CREATE INDEX IX_ReportHistory_Report ON dbo.ReportHistory(ReportId);

-- منع حذف التقرير بعد اعتماده (قاعدة عمل)
GO
CREATE TRIGGER dbo.TR_Reports_PreventDeleteApproved ON dbo.Reports
AFTER DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM deleted WHERE Status <> 'Draft')
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 50001, N'لا يمكن حذف تقرير بعد إرساله أو اعتماده. يتم إصدار نسخة معدلة بدلًا من ذلك.', 1;
    END
END
GO

/* ------------------------- المرفقات ------------------------- */
CREATE TABLE dbo.Attachments (
    Id              INT IDENTITY(1,1) CONSTRAINT PK_Attachments PRIMARY KEY,
    OwnerType       VARCHAR(10)    NOT NULL CONSTRAINT CK_Attachments_Owner CHECK (OwnerType IN ('Report','Message','Pending')),
    OwnerId         INT            NULL,
    FileName        NVARCHAR(260)  NOT NULL,
    StoredName      NVARCHAR(100)  NOT NULL,
    ContentType     NVARCHAR(150)  NOT NULL,
    SizeBytes       BIGINT         NOT NULL,
    UploadedBy      INT            NOT NULL CONSTRAINT FK_Attachments_Users REFERENCES dbo.Users(Id),
    UploadedAt      DATETIME2(0)   NOT NULL CONSTRAINT DF_Attachments_UploadedAt DEFAULT (SYSUTCDATETIME())
);
CREATE INDEX IX_Attachments_Owner ON dbo.Attachments(OwnerType, OwnerId);

/* ------------------------- المراسلات والإشعارات ------------------------- */
CREATE TABLE dbo.Messages (
    Id                  INT IDENTITY(1,1) CONSTRAINT PK_Messages PRIMARY KEY,
    SenderId            INT            NOT NULL CONSTRAINT FK_Messages_Sender REFERENCES dbo.Users(Id),
    Kind                VARCHAR(10)    NOT NULL CONSTRAINT CK_Messages_Kind CHECK (Kind IN ('Message','Circular','Note')),
    Subject             NVARCHAR(300)  NOT NULL,
    Body                NVARCHAR(MAX)  NOT NULL,
    IsDraft             BIT            NOT NULL CONSTRAINT DF_Messages_Draft DEFAULT (0),
    ParentMessageId     INT            NULL CONSTRAINT FK_Messages_Parent REFERENCES dbo.Messages(Id),
    SenderArchivedAt    DATETIME2(0)   NULL,
    SentAt              DATETIME2(0)   NULL,
    CreatedAt           DATETIME2(0)   NOT NULL CONSTRAINT DF_Messages_CreatedAt DEFAULT (SYSUTCDATETIME())
);
CREATE INDEX IX_Messages_Sender ON dbo.Messages(SenderId, IsDraft, SentAt);

CREATE TABLE dbo.MessageRecipients (
    MessageId       INT NOT NULL CONSTRAINT FK_MessageRecipients_Messages REFERENCES dbo.Messages(Id) ON DELETE CASCADE,
    RecipientId     INT NOT NULL CONSTRAINT FK_MessageRecipients_Users REFERENCES dbo.Users(Id),
    ReadAt          DATETIME2(0) NULL,
    ArchivedAt      DATETIME2(0) NULL,
    CONSTRAINT PK_MessageRecipients PRIMARY KEY (MessageId, RecipientId)
);
CREATE INDEX IX_MessageRecipients_Recipient ON dbo.MessageRecipients(RecipientId, ReadAt);

CREATE TABLE dbo.Notifications (
    Id              BIGINT IDENTITY(1,1) CONSTRAINT PK_Notifications PRIMARY KEY,
    UserId          INT            NOT NULL CONSTRAINT FK_Notifications_Users REFERENCES dbo.Users(Id),
    Text            NVARCHAR(500)  NOT NULL,
    Link            NVARCHAR(100)  NULL,
    IsRead          BIT            NOT NULL CONSTRAINT DF_Notifications_IsRead DEFAULT (0),
    CreatedAt       DATETIME2(0)   NOT NULL CONSTRAINT DF_Notifications_CreatedAt DEFAULT (SYSUTCDATETIME())
);
CREATE INDEX IX_Notifications_User ON dbo.Notifications(UserId, IsRead, CreatedAt DESC);

/* ------------------------- الاجتماعات ------------------------- */
CREATE TABLE dbo.Meetings (
    Id              INT IDENTITY(1,1) CONSTRAINT PK_Meetings PRIMARY KEY,
    Title           NVARCHAR(300)  NOT NULL,
    MeetingLevel    VARCHAR(12)    NOT NULL CONSTRAINT CK_Meetings_Level CHECK (MeetingLevel IN ('Department','Faculty','University')),
    FacultyId       INT            NULL CONSTRAINT FK_Meetings_Faculties REFERENCES dbo.Faculties(Id),
    DepartmentId    INT            NULL CONSTRAINT FK_Meetings_Departments REFERENCES dbo.Departments(Id),
    StartsAt        DATETIME2(0)   NOT NULL,
    Location        NVARCHAR(300)  NULL,
    OrganizerId     INT            NOT NULL CONSTRAINT FK_Meetings_Organizer REFERENCES dbo.Users(Id),
    Status          VARCHAR(10)    NOT NULL CONSTRAINT DF_Meetings_Status DEFAULT ('Scheduled') CONSTRAINT CK_Meetings_Status CHECK (Status IN ('Scheduled','Held','Cancelled')),
    Minutes         NVARCHAR(MAX)  NULL,
    CreatedAt       DATETIME2(0)   NOT NULL CONSTRAINT DF_Meetings_CreatedAt DEFAULT (SYSUTCDATETIME())
);
CREATE INDEX IX_Meetings_StartsAt ON dbo.Meetings(StartsAt);

CREATE TABLE dbo.MeetingInvitees (
    MeetingId       INT NOT NULL CONSTRAINT FK_MeetingInvitees_Meetings REFERENCES dbo.Meetings(Id) ON DELETE CASCADE,
    UserId          INT NOT NULL CONSTRAINT FK_MeetingInvitees_Users REFERENCES dbo.Users(Id),
    CONSTRAINT PK_MeetingInvitees PRIMARY KEY (MeetingId, UserId)
);
CREATE TABLE dbo.MeetingAgendaItems (
    Id              INT IDENTITY(1,1) CONSTRAINT PK_MeetingAgendaItems PRIMARY KEY,
    MeetingId       INT NOT NULL CONSTRAINT FK_Agenda_Meetings REFERENCES dbo.Meetings(Id) ON DELETE CASCADE,
    OrderNo         INT NOT NULL,
    Text            NVARCHAR(500) NOT NULL
);
CREATE TABLE dbo.MeetingRecommendations (
    Id              INT IDENTITY(1,1) CONSTRAINT PK_MeetingRecommendations PRIMARY KEY,
    MeetingId       INT NOT NULL CONSTRAINT FK_Recs_Meetings REFERENCES dbo.Meetings(Id) ON DELETE CASCADE,
    Text            NVARCHAR(1000) NOT NULL,
    CreatedAt       DATETIME2(0) NOT NULL CONSTRAINT DF_Recs_CreatedAt DEFAULT (SYSUTCDATETIME())
);
CREATE TABLE dbo.MeetingTasks (
    Id              INT IDENTITY(1,1) CONSTRAINT PK_MeetingTasks PRIMARY KEY,
    MeetingId       INT NOT NULL CONSTRAINT FK_Tasks_Meetings REFERENCES dbo.Meetings(Id) ON DELETE CASCADE,
    Text            NVARCHAR(500) NOT NULL,
    AssigneeId      INT NOT NULL CONSTRAINT FK_Tasks_Users REFERENCES dbo.Users(Id),
    DueDate         DATE NULL,
    IsDone          BIT NOT NULL CONSTRAINT DF_Tasks_IsDone DEFAULT (0),
    DoneAt          DATETIME2(0) NULL
);
CREATE INDEX IX_MeetingTasks_Assignee ON dbo.MeetingTasks(AssigneeId, IsDone);

/* ------------------------- وحدات الإرشاد بالكليات ------------------------- */
CREATE TABLE dbo.Committees (
    Id              INT IDENTITY(1,1) CONSTRAINT PK_Committees PRIMARY KEY,
    FacultyId       INT NOT NULL CONSTRAINT FK_Committees_Faculties REFERENCES dbo.Faculties(Id),
    Name            NVARCHAR(200) NOT NULL,
    Mandate         NVARCHAR(1000) NULL,
    CreatedAt       DATETIME2(0) NOT NULL CONSTRAINT DF_Committees_CreatedAt DEFAULT (SYSUTCDATETIME())
);
CREATE TABLE dbo.CommitteeMembers (
    CommitteeId     INT NOT NULL CONSTRAINT FK_CommitteeMembers_Committees REFERENCES dbo.Committees(Id) ON DELETE CASCADE,
    UserId          INT NOT NULL CONSTRAINT FK_CommitteeMembers_Users REFERENCES dbo.Users(Id),
    CONSTRAINT PK_CommitteeMembers PRIMARY KEY (CommitteeId, UserId)
);
CREATE TABLE dbo.UnitDecisions (
    Id              INT IDENTITY(1,1) CONSTRAINT PK_UnitDecisions PRIMARY KEY,
    FacultyId       INT NOT NULL CONSTRAINT FK_Decisions_Faculties REFERENCES dbo.Faculties(Id),
    Text            NVARCHAR(2000) NOT NULL,
    DecidedOn       DATE NOT NULL,
    CreatedBy       INT NOT NULL CONSTRAINT FK_Decisions_Users REFERENCES dbo.Users(Id),
    CreatedAt       DATETIME2(0) NOT NULL CONSTRAINT DF_Decisions_CreatedAt DEFAULT (SYSUTCDATETIME())
);
CREATE TABLE dbo.FacultyPlans (
    Id              INT IDENTITY(1,1) CONSTRAINT PK_FacultyPlans PRIMARY KEY,
    FacultyId       INT NOT NULL CONSTRAINT FK_FacultyPlans_Faculties REFERENCES dbo.Faculties(Id),
    TermId          INT NULL CONSTRAINT FK_FacultyPlans_Terms REFERENCES dbo.AcademicTerms(Id),
    Title           NVARCHAR(300) NOT NULL,
    TotalTasks      INT NOT NULL CONSTRAINT DF_FacultyPlans_Total DEFAULT (0),
    DoneTasks       INT NOT NULL CONSTRAINT DF_FacultyPlans_Done DEFAULT (0),
    CONSTRAINT CK_FacultyPlans_Done CHECK (DoneTasks BETWEEN 0 AND TotalTasks)
);

/* ------------------------- سجل التدقيق والإعدادات ------------------------- */
CREATE TABLE dbo.AuditLogs (
    Id              BIGINT IDENTITY(1,1) CONSTRAINT PK_AuditLogs PRIMARY KEY,
    UserId          INT            NULL,   -- بدون FK حتى لا يتأثر السجل بأي تغيير في المستخدمين
    UserName        NVARCHAR(200)  NULL,
    ActiveRole      VARCHAR(10)    NULL,
    Action          NVARCHAR(100)  NOT NULL,
    EntityType      VARCHAR(40)    NULL,
    EntityId        NVARCHAR(40)   NULL,
    Details         NVARCHAR(2000) NULL,
    IpAddress       VARCHAR(45)    NULL,
    UserAgent       NVARCHAR(300)  NULL,
    CreatedAt       DATETIME2(0)   NOT NULL CONSTRAINT DF_AuditLogs_CreatedAt DEFAULT (SYSUTCDATETIME())
);
CREATE INDEX IX_AuditLogs_CreatedAt ON dbo.AuditLogs(CreatedAt DESC);
CREATE INDEX IX_AuditLogs_User ON dbo.AuditLogs(UserId, CreatedAt DESC);
CREATE INDEX IX_AuditLogs_Action ON dbo.AuditLogs(Action, CreatedAt DESC);
GO
-- سجل التدقيق للإضافة فقط: يمنع التعديل والحذف
CREATE TRIGGER dbo.TR_AuditLogs_ReadOnly ON dbo.AuditLogs
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    THROW 50002, N'سجل التدقيق للقراءة فقط ولا يمكن تعديله أو حذفه.', 1;
END
GO

CREATE TABLE dbo.SystemSettings (
    SettingKey      VARCHAR(60)    NOT NULL CONSTRAINT PK_SystemSettings PRIMARY KEY,
    SettingValue    NVARCHAR(500)  NOT NULL,
    Description     NVARCHAR(300)  NULL
);
GO
PRINT N'تم إنشاء جداول منظومة الإرشاد الأكاديمي بنجاح';
