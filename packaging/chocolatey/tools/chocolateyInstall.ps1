$ErrorActionPreference = 'Stop'

$toolsDir = Split-Path -Parent $MyInvocation.MyCommand.Definition

$packageArgs = @{
  packageName   = $env:ChocolateyPackageName
  unzipLocation = $toolsDir
  url           = 'https://github.com/MBCY65/KDG-Gold-Scanner/releases/download/v1.36.1/KDG_Gold_Scanner_1.36.1.zip'
  checksum      = '32eec65902344dde6608312fc03e60f86c2dc622dac2b3ae61981a910f6e6715'
  checksumType  = 'sha256'
}
Install-ChocolateyZipPackage @packageArgs

$exe = Join-Path $toolsDir 'KDG_Gold_Scanner\KDG_Gold_Scanner.exe'

# The program has a window: the shim must not wait for it to close
New-Item -ItemType File -Path "$exe.gui" -Force | Out-Null

# Another copy of the program may already have a shortcut with this name: leave it alone
$shortcut = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'KDG Gold Scanner.lnk'
if (-not (Test-Path $shortcut)) {
  Install-ChocolateyShortcut -ShortcutFilePath $shortcut -TargetPath $exe -WorkingDirectory (Split-Path -Parent $exe)
}
