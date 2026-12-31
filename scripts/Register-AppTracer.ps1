<#
.SYNOPSIS
  Installs the elevated app tracer and its task. MUST RUN ELEVATED:
  Install.ps1 -AppTracer starts it for you, behind one UAC prompt.
  Uninstall.ps1 removes both.

.DESCRIPTION
    NAND Watch App Tracer   as SYSTEM, from the PC's start for as long as it is
                            on. Runs
                            %ProgramFiles%\NAND Watch App Tracer\NandWatchAppTracer.exe,
                            which listens to Windows' own disk trace and keeps
                            how much each program wrote and read, one file a
                            day, in %ProgramData%\NAND Watch App Tracer\days.

  A kernel trace needs an administrator, which is the only reason this is
  elevated. The safeguards are the RST reader's (Register-RstReader.ps1 says
  why for each):
  - the exe is under %ProgramFiles%, one file, checked against the hash of the
    build before it is put to use;
  - the task runs as SYSTEM with arguments fixed here, and reads nothing a
    user can write;
  - the output folder is created with its ACL in one call (SYSTEM and
    Administrators write, the user reads) and read back.
  It has folders of its own, because installing the RST reader empties that
  one's.

  An update keeps the days already there, when their folder still has the ACL
  set here: a day not yet collected would otherwise be lost.

  Keep this file pure ASCII, in Windows PowerShell 5.1 syntax.

.PARAMETER Source
  The folder with the published NandWatchAppTracer.exe.
.PARAMETER ExpectedHash
  Its SHA-256, as Install.ps1 built it.
.PARAMETER UserSid
  The account that may read the days and see the task.
#>
param(
  [string]$Source,
  [string]$ExpectedHash,
  [string]$UserSid
)
$ErrorActionPreference = 'Stop'

$taskName = 'NAND Watch App Tracer'
$programDir = Join-Path $env:ProgramFiles 'NAND Watch App Tracer'
$dataRoot = Join-Path $env:ProgramData 'NAND Watch App Tracer'
$daysDir = Join-Path $dataRoot 'days'
$exeName = 'NandWatchAppTracer.exe'
$exe = Join-Path $programDir $exeName
$admins = [Security.Principal.SecurityIdentifier]'S-1-5-32-544'

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) { throw 'Register-AppTracer.ps1 must run elevated. Run Install.ps1 -AppTracer, which asks for elevation for this step only.' }

function Test-Link([string]$dir) {
  return [bool]((Get-Item -LiteralPath $dir -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)
}

function Remove-Dir([string]$dir) {
  # rd, not Remove-Item -Recurse: rd removes a junction instead of following it.
  if (Test-Path -LiteralPath $dir) {
    & cmd.exe /d /c rd /s /q "`"$dir`"" | Out-Null
    if (Test-Path -LiteralPath $dir) { throw "Could not remove $dir." }
  }
}

# Only a folder Administrators own (or SYSTEM, or TrustedInstaller) is touched.
function Test-AdminOwned([string]$dir) {
  $owner = (Get-Acl -LiteralPath $dir).GetOwner([Security.Principal.SecurityIdentifier]).Value
  return $owner -in @('S-1-5-32-544', 'S-1-5-18', 'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464')
}

# Whether only SYSTEM and Administrators can write in the data folder, and it is no link.
function Test-DataFolder {
  if ((Test-Link $dataRoot) -or -not (Test-AdminOwned $dataRoot)) { return $false }
  $acl = Get-Acl -LiteralPath $dataRoot
  if (-not $acl.AreAccessRulesProtected) { return $false }
  $read = [int][System.Security.AccessControl.FileSystemRights]'ReadAndExecute, Synchronize'
  foreach ($rule in $acl.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])) {
    if ($rule.IdentityReference.Value -in 'S-1-5-18', 'S-1-5-32-544') { continue }
    if ($rule.IdentityReference.Value -ne $UserSid -or ([int]$rule.FileSystemRights -band (-bnot $read))) { return $false }
  }
  return $true
}

$built = Join-Path $Source $exeName
if (-not (Test-Path -LiteralPath $built)) { throw "No $exeName in $Source." }
if (-not $ExpectedHash) { throw '-ExpectedHash is required.' }
if (-not $UserSid) { throw '-UserSid is required.' }
foreach ($dir in $programDir, $dataRoot) {
  if ((Test-Path -LiteralPath $dir) -and -not (Test-AdminOwned $dir)) { throw "$dir exists and is not owned by Administrators. Remove it and re-run." }
}

# ---- 1. The one running now ----------------------------------------------------
if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
  Stop-ScheduledTask -TaskName $taskName
  Get-Process NandWatchAppTracer -ErrorAction SilentlyContinue | Where-Object { $_.Path -and ($_.Path -ieq $exe) } |
    ForEach-Object { if (-not $_.WaitForExit(10000)) { Stop-Process -Id $_.Id -Force; $_.WaitForExit(5000) | Out-Null } }
}

# ---- 2. The program, under Program Files --------------------------------------
Remove-Dir $programDir
New-Item -ItemType Directory -Path $programDir | Out-Null
if (Test-Link $programDir) { throw "$programDir is a link." }
Copy-Item -LiteralPath $built -Destination $exe -Force
$copied = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
if ($copied -ne $ExpectedHash) {
  Remove-Dir $programDir
  throw "The copied $exeName is not the one Install.ps1 built (hash $copied, expected $ExpectedHash). It was not installed."
}
Write-Host "Installed $exe"

# ---- 3. The output folder, created with its ACL in one call -------------------
if ((Test-Path -LiteralPath $dataRoot) -and -not (Test-DataFolder)) { Remove-Dir $dataRoot }
if (-not (Test-Path -LiteralPath $dataRoot)) {
  $security = New-Object System.Security.AccessControl.DirectorySecurity
  $security.SetAccessRuleProtection($true, $false)
  $security.SetOwner($admins)
  $inherit = [System.Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit'
  foreach ($grant in @(
      @('S-1-5-18', 'FullControl'),       # SYSTEM: the tracer writes here
      @('S-1-5-32-544', 'FullControl'),   # Administrators
      @($UserSid, 'ReadAndExecute')       # the collector reads the days
    )) {
    $security.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule(
          [Security.Principal.SecurityIdentifier]$grant[0],
          [System.Security.AccessControl.FileSystemRights]$grant[1],
          $inherit, [System.Security.AccessControl.PropagationFlags]::None, [System.Security.AccessControl.AccessControlType]::Allow)))
  }
  [System.IO.Directory]::CreateDirectory($dataRoot, $security) | Out-Null
  if (-not (Test-DataFolder)) { throw "$dataRoot was not created with the ACL set here (something else made it first). Remove it and re-run." }
}
[System.IO.Directory]::CreateDirectory($daysDir) | Out-Null
if (Test-Link $daysDir) { throw "$daysDir is a link." }

# ---- 4. The task: SYSTEM, from the start, and once an hour in case it ended -----
$hourly = New-ScheduledTaskTrigger -Once -At (Get-Date).Date -RepetitionInterval (New-TimeSpan -Hours 1)
# Priority 5 is an ordinary program's. A task's own default is below that, and a trace read too slowly loses events.
Register-ScheduledTask -TaskName $taskName `
  -Action (New-ScheduledTaskAction -Execute $exe -Argument "--out `"$daysDir`"" -WorkingDirectory $programDir) `
  -Trigger @((New-ScheduledTaskTrigger -AtStartup), $hourly) `
  -Principal (New-ScheduledTaskPrincipal -UserId 'S-1-5-18' -LogonType ServiceAccount -RunLevel Highest) `
  -Settings (New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew -ExecutionTimeLimit ([TimeSpan]::Zero) -Priority 5) `
  -Description 'Keeps how much each program writes to and reads from each drive, for NAND Watch. Listens to Windows'' disk trace, which needs an administrator; it changes nothing.' `
  -Force | Out-Null

# Let the installing user see it (GR), so the app can say whether it runs.
$service = New-Object -ComObject Schedule.Service
$service.Connect()
$task = $service.GetFolder('\').GetTask($taskName)
$dacl = $task.GetSecurityDescriptor(4)   # DACL_SECURITY_INFORMATION
if ($dacl -notmatch [regex]::Escape(";;;$UserSid)")) { $task.SetSecurityDescriptor($dacl + "(A;;GR;;;$UserSid)", 0) }

Start-ScheduledTask -TaskName $taskName
Start-Sleep -Seconds 5
if ((Get-ScheduledTask -TaskName $taskName).State -ne 'Running') {
  $why = Join-Path $daysDir 'tracer.log'
  if (Test-Path -LiteralPath $why) { Write-Host (Get-Content -LiteralPath $why -Raw) -ForegroundColor Yellow }
  throw "'$taskName' was registered but did not stay running."
}
Write-Host "Registered '$taskName' - as SYSTEM, running now and from every start."
exit 0
