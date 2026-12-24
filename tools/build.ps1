# 构建并发布「开始菜单图标工作室」
#   - 运行时文件发布到 App\（自包含，目标机无需安装 .NET）
#   - 在仓库根目录生成「开始菜单图标工作室.lnk」，双击即启动
# 用法： pwsh tools\build.ps1 [-Configuration Release] [-NoClean]

[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [switch]$NoClean
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\StartIconStudio\StartIconStudio.csproj'
$appDir = Join-Path $root 'App'
$exe = Join-Path $appDir 'StartIconStudio.exe'
$shortcut = Join-Path $root '开始菜单图标工作室.lnk'

if (-not $NoClean -and (Test-Path $appDir)) {
    Remove-Item $appDir -Recurse -Force
}

Write-Host "构建 $Configuration ..." -ForegroundColor Cyan
& dotnet publish $project -c $Configuration -o $appDir --nologo
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish 失败（退出码 $LASTEXITCODE）"
}

if (-not (Test-Path $exe)) {
    throw "未生成 $exe"
}

# 附带使用说明，方便整目录拷走。
$readme = Join-Path $root 'README.md'
if (Test-Path $readme) {
    Copy-Item $readme (Join-Path $appDir 'README.md') -Force
}

# 根目录快捷方式：双击即启动（不用进 App\ 找 exe）
$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut($shortcut)
$link.TargetPath = $exe
$link.WorkingDirectory = $appDir
$link.IconLocation = (Join-Path $appDir 'Assets\app.ico') + ',0'
$link.Description = '开始菜单图标工作室'
$link.Save()

$size = (Get-ChildItem $appDir -Recurse -File | Measure-Object -Property Length -Sum).Sum / 1MB
Write-Host ("完成：{0}（运行时 {1:N1} MB）" -f $shortcut, $size) -ForegroundColor Green
