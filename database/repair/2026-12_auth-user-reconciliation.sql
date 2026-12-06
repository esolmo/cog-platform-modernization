/*
  Reconciliation: admin-service users -> auth-service (review finding #20, phase 4)

  admin-service kept its own copy of operator users and roles. Only creation was ever sent
  to auth-service, which issues the tokens. Before admin-service becomes a facade over
  auth-service, this script compares the two stores and reports every difference.

  Agreed rule (2026-12-05): auth-service wins. The project owner reviews this report
  before running it with Apply=1.

  What Apply=1 changes (in auth-service only; admin-service is never written):
    A. Users only in admin-service are created in auth-service as INACTIVE, with a password
       nobody knows (a BCrypt hash of a discarded random secret). Password hashes are not
       copied. An administrator activates each account and sets a password with
       "Reset password" in admin-ui, which forces a new password.
       They get every role whose name exists in auth-service; other roles are listed in 2.
    B. Users in both stores: auth-service's values are kept. Only an EMPTY auth-service
       e-mail, first name or last name is filled from admin-service (nothing to conflict with).
  Everything else is a report for a person to decide on.

  Both databases must be on the same SQL Server instance.

  Usage (sqlcmd). All four variables are required; Apply=0 is a dry run that changes nothing.
  (They are not defaulted in the script: a :setvar here would override the command line.)
  AdminSchema is dbo until admin-service's migration RetireUserAndRoleTables (phase 4b step 4)
  has run, and admin_backup after it (for one release). Once DropAdminBackupTables
  (003_DropAdminBackupTables.sql) has dropped the backups, this script cannot run any more.
    sqlcmd -S <server> -U <user> -P <password> -i 2026-12_auth-user-reconciliation.sql ^
           -v AdminDb=CogAdmin AdminSchema=dbo AuthDb=CogAuth Apply=0

  Output:
    1. Users only in admin-service (created by A).
    2. Their roles with no auth-service role of the same name (not assigned; decide by hand).
    3. Users in both stores whose values differ, and what happens to each value.
    4. Users in both stores whose roles differ (auth-service kept; decide by hand).
    5. Employee logins only in auth-service (review; agents and customers are expected there).
    6. admin-service roles with no auth-service role of the same name.
  The script is idempotent: a second run with Apply=1 creates and fills nothing.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Apply bit = $(Apply);

-- BCrypt (work factor 12) of a random secret that was generated once and thrown away.
-- No password matches it, so these accounts cannot log in until an administrator resets it.
DECLARE @LockedPasswordHash nvarchar(200) = N'$2a$12$qcLAOMWj2mOPHLWCeAefE.0D2QldLJYQ1HF49qUHL11cV.SvxFyLe';
DECLARE @EmployeeUserType int = 3;   -- auth-service UserType.Employee
DECLARE @Actor nvarchar(100) = N'reconciliation-2026-12';

IF OBJECT_ID('tempdb..#AdminUsers') IS NOT NULL DROP TABLE #AdminUsers;
IF OBJECT_ID('tempdb..#AdminUserRoles') IS NOT NULL DROP TABLE #AdminUserRoles;
IF OBJECT_ID('tempdb..#AuthUserRoles') IS NOT NULL DROP TABLE #AuthUserRoles;

SELECT u.Id, u.Username COLLATE DATABASE_DEFAULT AS LoginName, u.Email COLLATE DATABASE_DEFAULT AS Email,
       u.FirstName COLLATE DATABASE_DEFAULT AS FirstName, u.LastName COLLATE DATABASE_DEFAULT AS LastName,
       u.IsActive, u.MaxAccessLevel COLLATE DATABASE_DEFAULT AS MaxAccessLevel,
       au.Id AS AuthUserId
INTO #AdminUsers
FROM [$(AdminDb)].[$(AdminSchema)].ApplicationUsers u
LEFT JOIN [$(AuthDb)].dbo.Users au ON au.LoginName COLLATE DATABASE_DEFAULT = u.Username COLLATE DATABASE_DEFAULT;

SELECT au.LoginName, r.Name COLLATE DATABASE_DEFAULT AS RoleName
INTO #AdminUserRoles
FROM #AdminUsers au
JOIN [$(AdminDb)].[$(AdminSchema)].UserRoles ur ON ur.UserId = au.Id
JOIN [$(AdminDb)].[$(AdminSchema)].Roles r      ON r.Id = ur.RoleId;

SELECT u.LoginName COLLATE DATABASE_DEFAULT AS LoginName, r.Name COLLATE DATABASE_DEFAULT AS RoleName
INTO #AuthUserRoles
FROM [$(AuthDb)].dbo.Users u
JOIN [$(AuthDb)].dbo.UserRoles ur ON ur.UserId = u.Id
JOIN [$(AuthDb)].dbo.Roles r      ON r.Id = ur.RoleId
WHERE u.LoginName COLLATE DATABASE_DEFAULT IN (SELECT LoginName FROM #AdminUsers);

DECLARE @Mode nvarchar(40) = CASE WHEN @Apply = 1 THEN N'APPLYING' ELSE N'DRY RUN, nothing changed' END;

PRINT '== 1. Users only in admin-service: created in auth-service, inactive, password must be reset (' + @Mode + ')';
SELECT LoginName, Email, FirstName, LastName, IsActive AS ActiveInAdmin,
       MaxAccessLevel AS AdminAccessLevelNotCopied
FROM #AdminUsers WHERE AuthUserId IS NULL ORDER BY LoginName;

PRINT '== 2. Roles of those users with no auth-service role of the same name: NOT assigned, decide by hand';
SELECT ar.LoginName, ar.RoleName
FROM #AdminUserRoles ar
JOIN #AdminUsers au ON au.LoginName = ar.LoginName AND au.AuthUserId IS NULL
WHERE NOT EXISTS (SELECT 1 FROM [$(AuthDb)].dbo.Roles r WHERE r.Name COLLATE DATABASE_DEFAULT = ar.RoleName)
ORDER BY ar.LoginName, ar.RoleName;

PRINT '== 3. Users in both stores with different values (auth-service wins; empty auth values are filled)';
SELECT d.LoginName, d.Field, d.AdminValue, d.AuthValue,
       CASE WHEN d.AuthValue IS NULL AND d.Field IN ('Email', 'FirstName', 'LastName')
            THEN 'fill from admin-service' ELSE 'keep auth-service' END AS Action
FROM (
    SELECT a.LoginName, v.Field, v.AdminValue, v.AuthValue
    FROM #AdminUsers a
    JOIN [$(AuthDb)].dbo.Users u ON u.Id = a.AuthUserId
    CROSS APPLY (VALUES
        ('Email',     a.Email,                                     u.Email COLLATE DATABASE_DEFAULT),
        ('FirstName', a.FirstName,                                 u.FirstName COLLATE DATABASE_DEFAULT),
        ('LastName',  a.LastName,                                  u.LastName COLLATE DATABASE_DEFAULT),
        ('IsActive',  CAST(a.IsActive AS nvarchar(5)),             CAST(u.IsActive AS nvarchar(5)))
        -- MaxAccessLevel is not compared: admin's "Standard/Full" and auth's MaxLevel (an agent
        -- hierarchy cap) are different things. Section 1 shows the admin value for reference.
    ) v(Field, AdminValue, AuthValue)
    WHERE ISNULL(v.AdminValue, N'') <> ISNULL(v.AuthValue, N'')
      AND v.AdminValue IS NOT NULL AND v.AdminValue <> N''   -- nothing to report when admin has no value
) d
ORDER BY d.LoginName, d.Field;

PRINT '== 4. Users in both stores whose roles differ (auth-service kept; decide by hand)';
SELECT COALESCE(ad.LoginName, au.LoginName) AS LoginName,
       COALESCE(ad.RoleName, au.RoleName)   AS RoleName,
       CASE WHEN au.RoleName IS NULL THEN 'only in admin-service' ELSE 'only in auth-service' END AS Difference
FROM (SELECT r.* FROM #AdminUserRoles r JOIN #AdminUsers u ON u.LoginName = r.LoginName AND u.AuthUserId IS NOT NULL) ad
FULL JOIN #AuthUserRoles au ON au.LoginName = ad.LoginName AND au.RoleName = ad.RoleName
WHERE ad.RoleName IS NULL OR au.RoleName IS NULL
ORDER BY 1, 2;

PRINT '== 5. Employee logins only in auth-service (review)';
SELECT u.LoginName, u.Email, u.IsActive, u.CreatedBy, u.CreatedAt
FROM [$(AuthDb)].dbo.Users u
WHERE u.UserType = @EmployeeUserType
  AND u.LoginName COLLATE DATABASE_DEFAULT NOT IN (SELECT LoginName FROM #AdminUsers)
ORDER BY u.LoginName;

PRINT '== 6. admin-service roles with no auth-service role of the same name';
SELECT r.Name AS AdminRole, r.IsSystemRole, COUNT(ur.UserId) AS Users
FROM [$(AdminDb)].[$(AdminSchema)].Roles r
LEFT JOIN [$(AdminDb)].[$(AdminSchema)].UserRoles ur ON ur.RoleId = r.Id
WHERE NOT EXISTS (SELECT 1 FROM [$(AuthDb)].dbo.Roles ar WHERE ar.Name COLLATE DATABASE_DEFAULT = r.Name COLLATE DATABASE_DEFAULT)
GROUP BY r.Name, r.IsSystemRole
ORDER BY r.Name;

IF @Apply = 1
BEGIN
    BEGIN TRANSACTION;

    -- A. Create the users that exist only in admin-service.
    INSERT INTO [$(AuthDb)].dbo.Users
        (LoginName, PasswordHash, UserType, IsActive, Email, FirstName, LastName, MaxLevel, CreatedAt, CreatedBy)
    SELECT a.LoginName, @LockedPasswordHash, @EmployeeUserType, 0, a.Email, a.FirstName, a.LastName,
           NULL,   -- MaxLevel is an agent hierarchy cap; admin's MaxAccessLevel means something else
           SYSUTCDATETIME(), @Actor
    FROM #AdminUsers a
    WHERE a.AuthUserId IS NULL;
    DECLARE @Created int = @@ROWCOUNT;

    INSERT INTO [$(AuthDb)].dbo.UserRoles (UserId, RoleId, AssignedAt, AssignedBy)
    SELECT u.Id, r.Id, SYSUTCDATETIME(), @Actor
    FROM #AdminUsers a
    JOIN #AdminUserRoles ar           ON ar.LoginName = a.LoginName
    JOIN [$(AuthDb)].dbo.Users u      ON u.LoginName COLLATE DATABASE_DEFAULT = a.LoginName
    JOIN [$(AuthDb)].dbo.Roles r      ON r.Name COLLATE DATABASE_DEFAULT = ar.RoleName
    WHERE a.AuthUserId IS NULL
      AND NOT EXISTS (SELECT 1 FROM [$(AuthDb)].dbo.UserRoles x WHERE x.UserId = u.Id AND x.RoleId = r.Id);
    DECLARE @RolesAssigned int = @@ROWCOUNT;

    -- B. Fill empty profile fields of users in both stores.
    UPDATE u SET
        Email     = COALESCE(NULLIF(u.Email, N''),     NULLIF(a.Email, N'')),
        FirstName = COALESCE(NULLIF(u.FirstName, N''), NULLIF(a.FirstName, N'')),
        LastName  = COALESCE(NULLIF(u.LastName, N''),  NULLIF(a.LastName, N''))
    FROM [$(AuthDb)].dbo.Users u
    JOIN #AdminUsers a ON a.AuthUserId = u.Id
    WHERE (NULLIF(u.Email, N'')     IS NULL AND NULLIF(a.Email, N'')     IS NOT NULL)
       OR (NULLIF(u.FirstName, N'') IS NULL AND NULLIF(a.FirstName, N'') IS NOT NULL)
       OR (NULLIF(u.LastName, N'')  IS NULL AND NULLIF(a.LastName, N'')  IS NOT NULL);
    DECLARE @Filled int = @@ROWCOUNT;

    COMMIT TRANSACTION;

    PRINT CONCAT('Applied: ', @Created, ' user(s) created (inactive), ', @RolesAssigned,
                 ' role assignment(s) added, ', @Filled, ' user(s) with empty fields filled.');
END
