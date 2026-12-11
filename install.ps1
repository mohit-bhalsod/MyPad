# install.ps1 - installs Mypad for the current user only (no admin rights needed).
#
# What it does:
#   1. Checks that publish\Mypad.exe exists (stops with a message if not).
#   2. Copies Mypad.exe to %LOCALAPPDATA%\Programs\Mypad, overwriting any older copy.
#   3. Adds that folder to the USER PATH (not the system PATH) so `mypad <file>` works from any
#      terminal. Already-open terminals need to be restarted to see the change.
#   4. Creates a Start menu shortcut (Mypad.lnk) in %APPDATA%\Microsoft\Windows\Start Menu\Programs.
#
# What it does NOT do: touch the registry (beyond the PATH variable), install services,
# or change file associations.
#
# To build and install (run from the project folder; close Mypad first when updating):
#   dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
#   powershell -ExecutionPolicy Bypass -File install.ps1
#
# To uninstall: delete the install folder and the Start menu shortcut, then remove the
# install folder from your user PATH (Environment Variables dialog).

$ErrorActionPreference = 'Stop'
$source  = Join-Path $PSScriptRoot 'publish\Mypad.exe'
$target  = Join-Path $env:LOCALAPPDATA 'Programs\Mypad'

# Step 1: make sure the build output exists
if (-not (Test-Path $source)) { throw "Not found: $source. Run dotnet publish first." }

# Step 2: copy the exe into the install folder
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item $source $target -Force

# Step 3: add the install folder to the user PATH if it's not already there
$userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
if (($userPath -split ';') -notcontains $target) {
    [Environment]::SetEnvironmentVariable('Path', ($userPath.TrimEnd(';') + ';' + $target), 'User')
    Write-Host "Added $target to your PATH."
}

# Step 4: create the Start menu shortcut
$lnk = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Mypad.lnk'
$sh = New-Object -ComObject WScript.Shell
$s = $sh.CreateShortcut($lnk)
$s.TargetPath = Join-Path $target 'Mypad.exe'
$s.Save()

Write-Host "Installed to $target. Open a NEW terminal and run: mypad <file>"

# Step 5: how to run
# powershell -ExecutionPolicy Bypass -File install.ps1
