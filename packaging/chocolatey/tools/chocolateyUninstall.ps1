$ErrorActionPreference = 'Stop'

$toolsDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
$shortcut = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'KDG Gold Scanner.lnk'

# Remove the shortcut only if it points to this package
if (Test-Path $shortcut) {
  $target = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut).TargetPath
  if ($target -like "$toolsDir\*") { Remove-Item $shortcut -Force }
}
