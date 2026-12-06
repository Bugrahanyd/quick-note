# Builds HizliNot.exe, adds it to Windows startup and starts it.
$ErrorActionPreference = "Stop"
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe = Join-Path $dir "HizliNot.exe"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

Get-Process HizliNot -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 300

& $csc /nologo /codepage:65001 /target:winexe /optimize+ "/out:$exe" `
  /r:System.Windows.Forms.dll /r:System.Drawing.dll (Join-Path $dir "HizliNot.cs")
if ($LASTEXITCODE -ne 0) { throw "Build failed" }

$startup = [Environment]::GetFolderPath("Startup")
$shell = New-Object -ComObject WScript.Shell
$lnk = $shell.CreateShortcut((Join-Path $startup "Hizli Not.lnk"))
$lnk.TargetPath = $exe
$lnk.WorkingDirectory = $dir
$lnk.Description = "Hizli Not (AltGr+O)"
$lnk.Save()

Start-Process $exe
Write-Output "Hizli Not hazir: AltGr+O"
