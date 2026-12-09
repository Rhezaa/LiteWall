# Build LiteWall memakai compiler C# bawaan Windows (tidak perlu install Visual Studio).
#   bin\                    program siap pakai (untuk dicoba di komputer ini)
#   dist\LiteWall-Setup.exe installer satu file untuk komputer lain
#   dist\LiteWall-Portable.zip  versi tanpa instal (ekstrak lalu jalankan LiteWall.exe)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$src  = Join-Path $root 'src'
$out  = Join-Path $root 'bin'
$dist = Join-Path $root 'dist'
$icon = Join-Path $src 'LiteWall.ico'
New-Item -ItemType Directory -Force $out, "$out\demo", $dist | Out-Null
if (-not (Test-Path $icon)) { & (Join-Path $root 'tools\make-icon.ps1') }

& $csc /nologo /target:winexe /optimize+ /platform:anycpu "/win32manifest:$src\app.manifest" "/win32icon:$icon" `
    "/out:$out\LiteWall.exe" "$src\LiteWall.cs" "$src\Interact.cs" "$src\Cdp.cs"
if ($LASTEXITCODE -ne 0) { throw 'Build LiteWall gagal' }
Copy-Item "$src\LiteWall.exe.config" "$out\LiteWall.exe.config" -Force

& $csc /nologo /target:winexe /optimize+ "/win32manifest:$src\app.manifest" "/win32icon:$icon" `
    "/out:$out\demo\DemoWallpaper.exe" "$src\DemoWallpaper.cs"
if ($LASTEXITCODE -ne 0) { throw 'Build DemoWallpaper gagal' }

# Installer: semua file program disisipkan sebagai resource.
& $csc /nologo /target:winexe /optimize+ /platform:anycpu "/win32manifest:$src\app.manifest" "/win32icon:$icon" `
    "/resource:$out\LiteWall.exe,LiteWall.exe" "/resource:$out\LiteWall.exe.config,LiteWall.exe.config" `
    "/resource:$out\demo\DemoWallpaper.exe,DemoWallpaper.exe" "/resource:$root\README.md,README.md" `
    "/out:$dist\LiteWall-Setup.exe" "$src\Setup.cs"
if ($LASTEXITCODE -ne 0) { throw 'Build Setup gagal' }

# Versi portable: tanpa LiteWall.ini / log dari komputer ini.
$stage = Join-Path $env:TEMP ('LiteWall-portable-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force "$stage\LiteWall\demo" | Out-Null
Copy-Item "$out\LiteWall.exe", "$out\LiteWall.exe.config", "$root\README.md" "$stage\LiteWall"
Copy-Item "$out\demo\DemoWallpaper.exe" "$stage\LiteWall\demo"
Compress-Archive -Path "$stage\LiteWall" -DestinationPath "$dist\LiteWall-Portable.zip" -Force
Remove-Item $stage -Recurse -Force

Write-Host "Selesai:"
Write-Host "  $out\LiteWall.exe"
Write-Host "  $dist\LiteWall-Setup.exe"
Write-Host "  $dist\LiteWall-Portable.zip"
