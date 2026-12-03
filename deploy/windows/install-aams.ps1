<#
.SYNOPSIS
  One-shot installer for AAMS (Menoufia University Academic Advising Management System)
  on a clean Windows Server / Windows 10-11 machine.

.DESCRIPTION
  Installs and configures everything AAMS needs, then deploys it on IIS:
    1. IIS + WebSocket Protocol + management console
    2. .NET 8 SDK (to build the API on this machine) and the ASP.NET Core 8 Hosting Bundle
    3. SQL Server Express (instance SQLEXPRESS, Windows authentication; Microsoft's link currently serves 2025)
    4. Builds the API from source (the React front end is already built into wwwroot)
    5. Creates the AAMS database (01_schema + 02_seed_reference, optional 03_demo_data)
    6. IIS application pool "AAMS" (No Managed Code) + site on HTTP 80 / HTTPS 443
       with a self-signed certificate (or your own certificate by thumbprint)
    7. Secrets (connection string, JWT key) stored in IIS applicationHost.config, not in the site folder
    8. Database access for the app pool identity (db_datareader + db_datawriter only)
    9. Firewall rule for 80/443, daily database backup task (02:00, 14-day retention)
   10. Health check on https://localhost/api/health

  Safe to re-run: every step checks what is already in place and skips it.
  Log: C:\AAMS\logs\install-<timestamp>.log

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File C:\AAMS\install-aams.ps1
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File C:\AAMS\install-aams.ps1 -HostName advising.menofia.edu.eg -DemoData no
#>
[CmdletBinding()]
param(
    # Name users will type in the browser. Used for the certificate and CORS.
    [string]$HostName = $env:COMPUTERNAME.ToLower(),
    [string]$InstallPath = 'C:\inetpub\aams',
    [string]$WorkDir = 'C:\AAMS',
    # SQL Server instance. '.\SQLEXPRESS' is installed if missing. Use '.' for an existing default instance.
    [string]$SqlInstance = '.\SQLEXPRESS',
    [ValidateSet('ask', 'yes', 'no')]
    [string]$DemoData = 'ask',
    # Source code: zip next to this script, otherwise downloaded from GitHub.
    [string]$SourceZip = '',
    [string]$RepoZipUrl = 'https://github.com/gamalselimfee/aams-menoufia/archive/refs/heads/main.zip',
    # Thumbprint of a real certificate already in LocalMachine\My. Empty = create a self-signed one.
    [string]$CertThumbprint = '',
    [int]$HttpPort = 80,
    [int]$HttpsPort = 443,
    [switch]$SkipFirewall,
    [switch]$SkipBackupTask
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # makes Invoke-WebRequest much faster
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$SiteName = 'AAMS'
$PoolName = 'AAMS'
$DbName = 'AAMS'
$Downloads = Join-Path $WorkDir 'downloads'
$LogDir = Join-Path $WorkDir 'logs'
$ConfigDir = Join-Path $WorkDir 'config'
$SrcDir = Join-Path $WorkDir 'src'
$BackupDir = Join-Path $WorkDir 'backups'
$DotnetExe = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'

$Urls = @{
    DotnetSdk     = 'https://aka.ms/dotnet/8.0/dotnet-sdk-win-x64.exe'
    HostingBundle = 'https://aka.ms/dotnet/8.0/dotnet-hosting-win.exe'
    SqlExpress    = 'https://go.microsoft.com/fwlink/p/?linkid=2216019'   # Microsoft's current SQL Server Express bootstrapper (2025 as of Dec 2026)
}

# ---------------------------------------------------------------- helpers
$script:stepNo = 0
function Step([string]$text) {
    $script:stepNo++
    Write-Host ''
    Write-Host ("[{0:00}] {1}" -f $script:stepNo, $text) -ForegroundColor Cyan
}
function Info([string]$t) { Write-Host "     $t" }
function Ok([string]$t) { Write-Host "     OK  $t" -ForegroundColor Green }
function Warn([string]$t) { Write-Host "     !!  $t" -ForegroundColor Yellow }

function Get-File([string]$url, [string]$fileName) {
    $out = Join-Path $Downloads $fileName
    if (Test-Path $out) { Info "Using cached $fileName"; return $out }
    Info "Downloading $fileName ..."
    Invoke-WebRequest -Uri $url -OutFile "$out.part" -UseBasicParsing
    Move-Item "$out.part" $out -Force
    return $out
}

function Invoke-Installer([string]$exe, [string]$arguments, [string]$label) {
    Info "Running $label (this can take several minutes) ..."
    $p = Start-Process -FilePath $exe -ArgumentList $arguments -Wait -PassThru -NoNewWindow
    $ok = @(0, 1638, 1641, 3010)   # 3010/1641 = success, reboot pending; 1638 = newer version already installed
    if ($ok -notcontains $p.ExitCode) { throw "$label failed with exit code $($p.ExitCode)" }
    if ($p.ExitCode -in 1641, 3010) { $script:rebootPending = $true; Warn "$label asks for a reboot (will continue; reboot when finished)" }
    Ok $label
}

function Invoke-SqlBatches([string]$sql, [string]$database = 'master', [switch]$Quiet) {
    $cs = "Server=$SqlInstance;Database=$database;Integrated Security=True;Connect Timeout=60;Application Name=AAMS-Installer"
    $conn = New-Object System.Data.SqlClient.SqlConnection $cs
    if (-not $Quiet) {
        $conn.add_InfoMessage({ param($s, $e) foreach ($m in $e.Errors) { Write-Host "     sql> $($m.Message)" -ForegroundColor DarkGray } })
    }
    $conn.Open()
    try {
        $batches = [regex]::Split($sql, '^\s*GO\s*;?\s*$', [Text.RegularExpressions.RegexOptions]'Multiline, IgnoreCase')
        foreach ($b in $batches) {
            if ([string]::IsNullOrWhiteSpace($b)) { continue }
            $cmd = $conn.CreateCommand()
            $cmd.CommandText = $b
            $cmd.CommandTimeout = 0
            [void]$cmd.ExecuteNonQuery()
        }
    } finally { $conn.Close() }
}

function Invoke-SqlFile([string]$path) {
    Info "Running $(Split-Path $path -Leaf) ..."
    $text = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)
    Invoke-SqlBatches $text
    Ok (Split-Path $path -Leaf)
}

function Get-SqlScalar([string]$query, [string]$database = 'master') {
    $cs = "Server=$SqlInstance;Database=$database;Integrated Security=True;Connect Timeout=60"
    $conn = New-Object System.Data.SqlClient.SqlConnection $cs
    $conn.Open()
    try { $c = $conn.CreateCommand(); $c.CommandText = $query; return $c.ExecuteScalar() } finally { $conn.Close() }
}

function New-RandomSecret([int]$length = 64) {
    $bytes = New-Object byte[] ($length)
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    return ([Convert]::ToBase64String($bytes) -replace '[^A-Za-z0-9]', '').Substring(0, [Math]::Min($length, 60))
}

function Test-IsServer { return [bool](Get-Command Install-WindowsFeature -ErrorAction SilentlyContinue) }

# ---------------------------------------------------------------- start
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script as Administrator (right-click PowerShell > Run as administrator).'
}

foreach ($d in $WorkDir, $Downloads, $LogDir, $ConfigDir, $BackupDir) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
$log = Join-Path $LogDir ("install-{0:yyyyMMdd-HHmmss}.log" -f (Get-Date))
Start-Transcript -Path $log | Out-Null
$script:rebootPending = $false

try {
Write-Host '=================================================================' -ForegroundColor White
Write-Host ' AAMS - Menoufia University Academic Advising System - installer' -ForegroundColor White
Write-Host "  Host name : $HostName"
Write-Host "  Site path : $InstallPath"
Write-Host "  SQL       : $SqlInstance"
Write-Host "  Log       : $log"
Write-Host '=================================================================' -ForegroundColor White

if ($DemoData -eq 'ask') {
    $a = Read-Host 'Load DEMO data (8 faculties, ~150 users, ~2100 students; for testing/training only)? [y/N]'
    $DemoData = if ($a -match '^(y|yes)$') { 'yes' } else { 'no' }
}

# ---------------------------------------------------------------- 1. IIS
Step 'IIS with WebSocket Protocol'
if (Test-IsServer) {
    $features = 'Web-Server', 'Web-WebServer', 'Web-Common-Http', 'Web-Default-Doc', 'Web-Static-Content', 'Web-Http-Errors',
                'Web-Http-Logging', 'Web-Stat-Compression', 'Web-Filtering', 'Web-WebSockets', 'Web-Mgmt-Console', 'Web-Scripting-Tools'
    $missing = $features | Where-Object { -not (Get-WindowsFeature $_).Installed }
    if ($missing) {
        Info "Installing: $($missing -join ', ')"
        $r = Install-WindowsFeature -Name $missing -IncludeManagementTools
        if ($r.RestartNeeded -eq 'Yes') { $script:rebootPending = $true }
    }
} else {
    $features = 'IIS-WebServerRole', 'IIS-WebServer', 'IIS-CommonHttpFeatures', 'IIS-DefaultDocument', 'IIS-StaticContent',
                'IIS-HttpErrors', 'IIS-HttpLogging', 'IIS-HttpCompressionStatic', 'IIS-RequestFiltering', 'IIS-WebSockets',
                'IIS-ManagementConsole', 'IIS-ManagementScriptingTools'
    $missing = $features | Where-Object { (Get-WindowsOptionalFeature -Online -FeatureName $_).State -ne 'Enabled' }
    if ($missing) {
        Info "Enabling: $($missing -join ', ')"
        Enable-WindowsOptionalFeature -Online -All -NoRestart -FeatureName $missing | Out-Null
    }
}
Ok 'IIS ready'

# ---------------------------------------------------------------- 2. .NET
Step '.NET 8 SDK and ASP.NET Core 8 Hosting Bundle'
$sdks = if (Test-Path $DotnetExe) { & $DotnetExe --list-sdks } else { @() }
if (-not ($sdks -match '^8\.0\.')) {
    $f = Get-File $Urls.DotnetSdk 'dotnet-sdk-8-win-x64.exe'
    Invoke-Installer $f '/install /quiet /norestart' '.NET 8 SDK'
} else { Ok '.NET 8 SDK already installed' }

$ancm = Test-Path 'HKLM:\SOFTWARE\Microsoft\IIS Extensions\IIS AspNetCore Module V2'
$aspRuntimes = & $DotnetExe --list-runtimes
if (-not $ancm -or -not ($aspRuntimes -match 'Microsoft\.AspNetCore\.App 8\.0\.')) {
    $f = Get-File $Urls.HostingBundle 'dotnet-hosting-8-win.exe'
    Invoke-Installer $f '/install /quiet /norestart' 'ASP.NET Core 8 Hosting Bundle'
    Info 'Restarting IIS so it picks up the ASP.NET Core module ...'
    & net stop was /y | Out-Null
    & net start w3svc | Out-Null
} else { Ok 'Hosting Bundle already installed' }
$env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

# ---------------------------------------------------------------- 3. SQL Server
Step "SQL Server ($SqlInstance)"
$instanceName = if ($SqlInstance -match '\\(.+)$') { $Matches[1] } else { 'MSSQLSERVER' }
$svcName = if ($instanceName -eq 'MSSQLSERVER') { 'MSSQLSERVER' } else { 'MSSQL$' + $instanceName }
$svc = Get-Service -Name $svcName -ErrorAction SilentlyContinue
if (-not $svc) {
    if ($instanceName -ne 'SQLEXPRESS') { throw "SQL instance $SqlInstance not found. Install it first or use the default -SqlInstance .\SQLEXPRESS" }
    $ssei = Get-File $Urls.SqlExpress 'SQL-SSEI-Expr.exe'
    $media = Join-Path $Downloads 'sqlmedia'
    $expr = Get-ChildItem $media -Filter 'SQLEXPR*.exe' -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $expr) {
        Invoke-Installer $ssei "/ACTION=Download /MEDIAPATH=`"$media`" /MEDIATYPE=Core /QUIET /ENU" 'SQL Server Express media download'
        $expr = Get-ChildItem $media -Filter 'SQLEXPR*.exe' -Recurse | Select-Object -First 1
        if (-not $expr) { throw "SQL Express media not found in $media" }
    }
    $setupDir = Join-Path $Downloads 'sqlsetup'
    if (-not (Test-Path (Join-Path $setupDir 'setup.exe'))) {
        Invoke-Installer $expr.FullName "/q /x:`"$setupDir`"" 'SQL Server media extract'
    }
    $me = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    # /SECURITYMODE is omitted on purpose: setup only accepts SQL (mixed mode); leaving it out means Windows authentication only
    $sqlArgs = "/Q /ACTION=Install /IACCEPTSQLSERVERLICENSETERMS /ENU /UPDATEENABLED=0 /FEATURES=SQLEngine " +
            "/INSTANCENAME=SQLEXPRESS /INSTANCEID=SQLEXPRESS " +
            "/SQLSYSADMINACCOUNTS=`"BUILTIN\Administrators`" `"$me`" /TCPENABLED=0 /NPENABLED=0"
    Invoke-Installer (Join-Path $setupDir 'setup.exe') $sqlArgs 'SQL Server Express'
    $svc = Get-Service -Name $svcName
}
if ($svc.Status -ne 'Running') { Start-Service $svcName; $svc.WaitForStatus('Running', '00:01:00') }
Set-Service -Name $svcName -StartupType Automatic
Ok "SQL Server service $svcName running"

# ---------------------------------------------------------------- 4. Source + build
Step 'Get source code and build the API'
if (-not $SourceZip) { $SourceZip = Join-Path $PSScriptRoot 'aams-source.zip' }
if (-not (Test-Path $SourceZip)) {
    Info "No $SourceZip - downloading from GitHub"
    $SourceZip = Join-Path $Downloads 'aams-main.zip'
    Invoke-WebRequest -Uri $RepoZipUrl -OutFile $SourceZip -UseBasicParsing
}
if (Test-Path $SrcDir) { Remove-Item $SrcDir -Recurse -Force }
Expand-Archive -Path $SourceZip -DestinationPath $SrcDir -Force
$csproj = Get-ChildItem $SrcDir -Filter 'AAMS.Api.csproj' -Recurse | Select-Object -First 1
if (-not $csproj) { throw 'AAMS.Api.csproj not found in the source zip' }
$repoRoot = $csproj.Directory.Parent.Parent.FullName
$dbDir = Join-Path $repoRoot 'database'
if (-not (Test-Path (Join-Path $csproj.Directory.FullName 'wwwroot\index.html'))) {
    throw 'Front end build (wwwroot\index.html) missing from the source. Build it with "npm run build" in frontend\ first.'
}

Import-Module WebAdministration
$poolExists = Test-Path "IIS:\AppPools\$PoolName"
if ($poolExists -and (Get-WebAppPoolState $PoolName).Value -eq 'Started') {
    Info 'Stopping app pool for the update ...'
    Stop-WebAppPool $PoolName
    Start-Sleep -Seconds 3
}
New-Item -ItemType Directory -Force -Path $InstallPath | Out-Null
Info "dotnet publish -> $InstallPath (first build downloads NuGet packages)"
& $DotnetExe publish $csproj.FullName -c Release -o $InstallPath --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit $LASTEXITCODE)" }
foreach ($d in 'App_Data\uploads', 'logs') { New-Item -ItemType Directory -Force -Path (Join-Path $InstallPath $d) | Out-Null }
Ok 'API built and published'

# ---------------------------------------------------------------- 5. Database
Step "Database $DbName"
$dbExists = $null -ne (Get-SqlScalar "SELECT DB_ID(N'$DbName')" | Where-Object { $_ -isnot [DBNull] })
$tableCount = if ($dbExists) { [int](Get-SqlScalar 'SELECT COUNT(*) FROM sys.tables' $DbName) } else { 0 }
if ($tableCount -eq 0) {
    Invoke-SqlFile (Join-Path $dbDir '01_schema.sql')
} else { Ok "Schema already present ($tableCount tables) - skipped 01_schema.sql" }
$roles = [int](Get-SqlScalar 'SELECT COUNT(*) FROM dbo.Roles' $DbName)
if ($roles -eq 0) {
    Invoke-SqlFile (Join-Path $dbDir '02_seed_reference.sql')
} else { Ok 'Reference data already present - skipped 02_seed_reference.sql' }
if ($DemoData -eq 'yes') {
    $fac = [int](Get-SqlScalar 'SELECT COUNT(*) FROM dbo.Faculties' $DbName)
    if ($fac -eq 0) { Invoke-SqlFile (Join-Path $dbDir '03_demo_data.sql') } else { Ok 'Faculties already exist - skipped demo data' }
}

# ---------------------------------------------------------------- 6. IIS site + HTTPS
Step "IIS application pool and site ($SiteName)"
if (-not $poolExists) { New-WebAppPool -Name $PoolName | Out-Null }
Set-ItemProperty "IIS:\AppPools\$PoolName" -Name managedRuntimeVersion -Value ''
Set-ItemProperty "IIS:\AppPools\$PoolName" -Name processModel.loadUserProfile -Value $true
Set-ItemProperty "IIS:\AppPools\$PoolName" -Name startMode -Value 'AlwaysRunning'

$default = Get-Website -Name 'Default Web Site' -ErrorAction SilentlyContinue
if ($default -and $default.State -eq 'Started') {
    Info 'Stopping "Default Web Site" (it uses port 80)'
    Stop-Website 'Default Web Site'
    Set-ItemProperty 'IIS:\Sites\Default Web Site' -Name serverAutoStart -Value $false
}
if (-not (Get-Website -Name $SiteName -ErrorAction SilentlyContinue)) {
    New-Website -Name $SiteName -PhysicalPath $InstallPath -ApplicationPool $PoolName -Port $HttpPort -IPAddress '*' | Out-Null
} else {
    Set-ItemProperty "IIS:\Sites\$SiteName" -Name physicalPath -Value $InstallPath
    Set-ItemProperty "IIS:\Sites\$SiteName" -Name applicationPool -Value $PoolName
}

if ($CertThumbprint) {
    $cert = Get-Item "Cert:\LocalMachine\My\$CertThumbprint"
} else {
    $cert = Get-ChildItem Cert:\LocalMachine\My | Where-Object { $_.FriendlyName -eq 'AAMS self-signed' -and $_.NotAfter -gt (Get-Date).AddDays(30) } | Select-Object -First 1
    if (-not $cert) {
        $dns = @($HostName, $env:COMPUTERNAME, 'localhost') | Select-Object -Unique
        $cert = New-SelfSignedCertificate -DnsName $dns -CertStoreLocation 'Cert:\LocalMachine\My' -FriendlyName 'AAMS self-signed' -NotAfter (Get-Date).AddYears(3)
        $cer = Join-Path $ConfigDir 'aams-selfsigned.cer'
        Export-Certificate -Cert $cert -FilePath $cer | Out-Null
        Import-Certificate -FilePath $cer -CertStoreLocation 'Cert:\LocalMachine\Root' | Out-Null
        Info "Self-signed certificate created for: $($dns -join ', ') (trusted on this machine; $cer can be imported on client PCs)"
    }
}
if (-not (Get-WebBinding -Name $SiteName -Protocol https)) {
    New-WebBinding -Name $SiteName -Protocol https -Port $HttpsPort -IPAddress '*' | Out-Null
}
try { Remove-Item "IIS:\SslBindings\0.0.0.0!$HttpsPort" -ErrorAction Stop } catch { }
(Get-WebBinding -Name $SiteName -Protocol https).AddSslCertificate($cert.Thumbprint, 'My')
Ok "Site $SiteName -> http://*:$HttpPort and https://*:$HttpsPort (cert $($cert.Thumbprint))"

# ---------------------------------------------------------------- 7. Settings (outside the site folder)
Step 'Application settings (stored in IIS applicationHost.config)'
$jwtFile = Join-Path $ConfigDir 'jwt.key'
if (Test-Path $jwtFile) { $jwt = (Get-Content $jwtFile -Raw).Trim() } else {
    $jwt = New-RandomSecret 60
    Set-Content -Path $jwtFile -Value $jwt -NoNewline
}
& icacls $ConfigDir /inheritance:r /grant:r 'Administrators:(OI)(CI)F' 'SYSTEM:(OI)(CI)F' | Out-Null

$server = if ($SqlInstance -eq '.' -or $SqlInstance -eq 'localhost') { '.' } else { $SqlInstance }
$origin = if ($HttpsPort -eq 443) { "https://$HostName" } else { "https://${HostName}:$HttpsPort" }
$settings = [ordered]@{
    'ASPNETCORE_ENVIRONMENT'     = 'Production'
    'ConnectionStrings__Default' = "Server=$server;Database=$DbName;Integrated Security=True;TrustServerCertificate=True;Encrypt=True"
    'Jwt__Key'                   = $jwt
    'Cors__Origins__0'           = $origin
    'App__ForceHttps'            = 'true'
}
$pspath = 'MACHINE/WEBROOT/APPHOST'
$filter = 'system.webServer/aspNetCore/environmentVariables'
foreach ($k in $settings.Keys) {
    try { Remove-WebConfigurationProperty -PSPath $pspath -Location $SiteName -Filter $filter -Name '.' -AtElement @{ name = $k } -ErrorAction Stop } catch { }
    Add-WebConfigurationProperty -PSPath $pspath -Location $SiteName -Filter $filter -Name '.' -Value @{ name = $k; value = $settings[$k] }
}
Set-WebConfigurationProperty -PSPath $pspath -Location $SiteName -Filter 'system.webServer/security/requestFiltering/requestLimits' -Name maxAllowedContentLength -Value 12582912
Ok 'Connection string, JWT key, CORS origin and upload limit set'

# ---------------------------------------------------------------- 8. Permissions
Step 'Permissions for the app pool identity'
$appIdentity = "IIS AppPool\$PoolName"
& icacls (Join-Path $InstallPath 'App_Data') /grant "${appIdentity}:(OI)(CI)M" | Out-Null
& icacls (Join-Path $InstallPath 'logs') /grant "${appIdentity}:(OI)(CI)M" | Out-Null
Invoke-SqlBatches @"
IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'$appIdentity')
    CREATE LOGIN [$appIdentity] FROM WINDOWS WITH DEFAULT_DATABASE = [$DbName];
GO
USE [$DbName];
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'$appIdentity')
    CREATE USER [$appIdentity] FOR LOGIN [$appIdentity];
ALTER ROLE db_datareader ADD MEMBER [$appIdentity];
ALTER ROLE db_datawriter ADD MEMBER [$appIdentity];
"@ -Quiet
Ok "${appIdentity}: write access to App_Data\uploads and logs; db_datareader + db_datawriter on $DbName"

# ---------------------------------------------------------------- 9. Firewall + backups
if (-not $SkipFirewall) {
    Step 'Windows Firewall'
    if (-not (Get-NetFirewallRule -DisplayName 'AAMS web (HTTP/HTTPS)' -ErrorAction SilentlyContinue)) {
        New-NetFirewallRule -DisplayName 'AAMS web (HTTP/HTTPS)' -Direction Inbound -Protocol TCP -LocalPort $HttpPort, $HttpsPort -Action Allow | Out-Null
    }
    Ok "Inbound TCP $HttpPort, $HttpsPort allowed"
}

if (-not $SkipBackupTask) {
    Step 'Daily database backup (02:00, keeps 14 days)'
    & icacls $BackupDir /grant "NT Service\${svcName}:(OI)(CI)M" | Out-Null
    Invoke-SqlBatches @"
IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'NT AUTHORITY\SYSTEM')
    CREATE LOGIN [NT AUTHORITY\SYSTEM] FROM WINDOWS;
GO
USE [$DbName];
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'NT AUTHORITY\SYSTEM')
    CREATE USER [NT AUTHORITY\SYSTEM] FOR LOGIN [NT AUTHORITY\SYSTEM];
ALTER ROLE db_backupoperator ADD MEMBER [NT AUTHORITY\SYSTEM];
"@ -Quiet
    $backupScript = Join-Path $WorkDir 'backup-aams.ps1'
    @"
# AAMS daily full backup (SQL Server Express has no SQL Agent, so Windows Task Scheduler runs this)
`$ErrorActionPreference = 'Stop'
`$file = Join-Path '$BackupDir' ('AAMS_FULL_{0:yyyyMMdd_HHmm}.bak' -f (Get-Date))
`$conn = New-Object System.Data.SqlClient.SqlConnection 'Server=$server;Database=master;Integrated Security=True'
`$conn.Open()
`$cmd = `$conn.CreateCommand()
`$cmd.CommandTimeout = 0
`$cmd.CommandText = "BACKUP DATABASE [$DbName] TO DISK = N'`$file' WITH CHECKSUM, INIT, NAME = N'AAMS Full'"
[void]`$cmd.ExecuteNonQuery()
`$conn.Close()
Get-ChildItem '$BackupDir' -Filter 'AAMS_FULL_*.bak' | Where-Object { `$_.LastWriteTime -lt (Get-Date).AddDays(-14) } | Remove-Item -Force
"@ | Set-Content -Path $backupScript -Encoding UTF8
    $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -ExecutionPolicy Bypass -File `"$backupScript`""
    $trigger = New-ScheduledTaskTrigger -Daily -At '02:00'
    Register-ScheduledTask -TaskName 'AAMS Daily Backup' -Action $action -Trigger $trigger -User 'SYSTEM' -RunLevel Highest -Force | Out-Null
    Ok "Task 'AAMS Daily Backup' -> $BackupDir"
}

# ---------------------------------------------------------------- 10. Start + health check
Step 'Start site and check health'
Start-WebAppPool $PoolName -ErrorAction SilentlyContinue
Start-Website $SiteName -ErrorAction SilentlyContinue
# curl.exe (built into Windows Server 2019+/Windows 10+) uses Schannel directly; PowerShell 5.1's web client
# can fail the handshake against a fresh HTTP.sys binding even when browsers and TLS 1.2/1.3 clients succeed.
$health = $null
for ($i = 1; $i -le 10 -and -not $health; $i++) {
    $raw = & curl.exe -sk --max-time 30 "https://localhost:$HttpsPort/api/health"
    if ($LASTEXITCODE -eq 0 -and $raw) { try { $health = $raw | ConvertFrom-Json } catch { } }
    if (-not $health) { Info "waiting for the app to start ($i/10) ..."; Start-Sleep -Seconds 5 }
}
if ($health -and $health.db -eq 'ok') {
    Ok "API healthy, database: $($health.db), version $($health.version)"
} elseif ($health) {
    Warn "API is up but database status is '$($health.db)'. Check the connection string and SQL permissions."
} else {
    Warn "Health check failed. See $InstallPath\logs and Event Viewer > Windows Logs > Application (source: IIS AspNetCore Module V2)."
}

Write-Host ''
Write-Host '=================================================================' -ForegroundColor Green
Write-Host ' AAMS deployed' -ForegroundColor Green
Write-Host "  Open      : $origin   (or https://localhost on this machine)"
Write-Host '  Admin     : admin@menofia.edu.eg  /  Admin@12345  (you must change it at first login)'
if ($DemoData -eq 'yes') { Write-Host '  Demo users: adm@ uau@ uam@ fau@ fam@ hod@ dco@ adv@ std@ + demo.menofia.edu.eg  /  Aams@2026' }
Write-Host "  Secrets   : $ConfigDir (JWT key), IIS applicationHost.config (connection string)"
Write-Host "  Backups   : $BackupDir (daily 02:00)"
Write-Host "  Log       : $log"
if ($script:rebootPending) { Write-Host '  A reboot is pending from one of the installers. Reboot when convenient.' -ForegroundColor Yellow }
Write-Host '=================================================================' -ForegroundColor Green
}
catch {
    Write-Host ''
    Write-Host "FAILED at step $($script:stepNo): $($_.Exception.Message)" -ForegroundColor Red
    Write-Host "Full log: $log" -ForegroundColor Red
    Write-Host 'Fix the cause and run the script again; finished steps are skipped.' -ForegroundColor Red
    throw
}
finally {
    Stop-Transcript | Out-Null
}
