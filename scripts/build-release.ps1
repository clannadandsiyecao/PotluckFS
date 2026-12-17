param(
    [string]$Version = '0.2.4'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$artifacts = Join-Path $root 'artifacts'
$publishDir = Join-Path $artifacts 'publish'
$portableDir = Join-Path $artifacts 'portable'
$releaseDir = Join-Path $root 'release'
$candidates = @()
$dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
if ($dotnetCmd) { $candidates += $dotnetCmd.Source }
if (Test-Path 'C:\tmp\dotnet8sdk\dotnet.exe') { $candidates += 'C:\tmp\dotnet8sdk\dotnet.exe' }
$dotnet = $null
foreach ($candidate in ($candidates | Select-Object -Unique)) {
    $sdks = & $candidate --list-sdks 2>$null
    if ($LASTEXITCODE -eq 0 -and $sdks) { $dotnet = $candidate; break }
}
if (-not $dotnet) { throw '未找到带 SDK 的 dotnet，请安装 .NET 8 SDK' }

New-Item -ItemType Directory -Path $releaseDir -Force | Out-Null
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
if (Test-Path $portableDir) { Remove-Item $portableDir -Recurse -Force }
New-Item -ItemType Directory -Path $publishDir, $portableDir -Force | Out-Null

& $dotnet publish (Join-Path $root 'src\PotluckFS.App\PotluckFS.App.csproj') `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None -p:DebugSymbols=false `
    -o $publishDir --nologo
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish 失败' }

$exe = Join-Path $publishDir 'PotluckFS.exe'
if (-not (Test-Path $exe)) { throw '未生成 PotluckFS.exe' }

# 1) 便携版
Copy-Item $exe (Join-Path $portableDir 'PotluckFS.exe') -Force
$guide = @"
PotluckFS v$Version 便携版

1. 解压整个文件夹。
2. 双击 PotluckFS.exe 即可运行，无需安装 .NET。
3. 双击 PotluckFS.exe 即可正常运行，无需安装 .NET，也不需要“以管理员身份运行”；创建共享、发布共享、修复系统项或开启局域网发现时才会单独弹出管理员授权（UAC）。
4. 数据默认保存在 %ProgramData%\PotluckFS（不可写时回退到 %LocalAppData%\PotluckFS）。
5. 安装版 Setup.exe 会安装到当前用户的 LocalAppData\Programs\PotluckFS，并创建桌面和开始菜单快捷方式。
"@
Set-Content -LiteralPath (Join-Path $portableDir '使用说明.txt') -Value $guide -Encoding UTF8

$portableZip = Join-Path $releaseDir "PotluckFS-v$Version-win-x64-portable.zip"
if (Test-Path $portableZip) { Remove-Item $portableZip -Force }
Compress-Archive -Path (Join-Path $portableDir '*') -DestinationPath $portableZip -CompressionLevel Optimal

# 2) 安装版（内嵌自包含程序）
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw '未找到 .NET Framework csc.exe，无法生成安装器' }
$stub = Join-Path $artifacts 'SetupStub.exe'
& $csc /nologo /target:winexe /codepage:65001 /out:$stub `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll (Join-Path $root 'installer\Setup.cs')
if ($LASTEXITCODE -ne 0) { throw '安装器编译失败' }

$setup = Join-Path $releaseDir "PotluckFS-v$Version-win-x64-Setup.exe"
if (Test-Path $setup) { Remove-Item $setup -Force }

$in = [IO.File]::OpenRead($exe)
$out = [IO.File]::Open($setup, [IO.FileMode]::Create)
try {
    $stubBytes = [IO.File]::ReadAllBytes($stub)
    $out.Write($stubBytes, 0, $stubBytes.Length)
    $buffer = New-Object byte[] 1048576
    while (($n = $in.Read($buffer, 0, $buffer.Length)) -gt 0) {
        $out.Write($buffer, 0, $n)
    }
    $length = [int64](Get-Item $exe).Length
    $out.Write([BitConverter]::GetBytes($length), 0, 8)
    $out.Write([Text.Encoding]::ASCII.GetBytes('PFSETUP1'), 0, 8)
}
finally {
    $in.Close()
    $out.Close()
}

# 3) 校验安装包内嵌程序与发布版一致
$testDir = Join-Path $artifacts 'installer-test'
if (Test-Path $testDir) { Remove-Item $testDir -Recurse -Force }
$p = Start-Process -FilePath $setup -ArgumentList '/test', $testDir -Wait -PassThru
if ($p.ExitCode -ne 0) { throw "安装器自检失败，退出码 $($p.ExitCode)" }
$hashSource = (Get-FileHash $exe -Algorithm SHA256).Hash
$hashInstalled = (Get-FileHash (Join-Path $testDir 'PotluckFS.exe') -Algorithm SHA256).Hash
if ($hashSource -ne $hashInstalled) { throw '安装包内嵌程序校验不一致' }
Remove-Item $testDir -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $stub -Force -ErrorAction SilentlyContinue

Get-ChildItem $releaseDir | Where-Object { $_.Name -like "PotluckFS-v$Version-win-x64-*" } |
    Select-Object Name, @{n='SizeMB';e={[math]::Round($_.Length / 1MB, 1)}}