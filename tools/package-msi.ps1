# 发布 Books 应用并生成 MSI 安装包（自包含 win-x64）
$ErrorActionPreference = "Stop"

$repoRoot = Split-Path $PSScriptRoot -Parent
$appProject = Join-Path $repoRoot "src\YueDuq.App\YueDuq.App.csproj"
$wixSource = Join-Path $repoRoot "installer\Books.wxs"
$iconPath = Join-Path $repoRoot "src\YueDuq.App\Assets\Books.ico"
$distDir = Join-Path $repoRoot "dist"
$publishDir = Join-Path $distDir "publish-win-x64"
$outMsi = Join-Path $distDir "Books-1.1.0-x64.msi"

New-Item -ItemType Directory -Force -Path $distDir | Out-Null
if (Test-Path $publishDir) {
    Remove-Item -Recurse -Force $publishDir
}

Write-Host "[1/2] 发布自包含应用（Release / win-x64）..."
dotnet publish $appProject `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:Platform=x64 `
    -p:DebugType=none `
    -o $publishDir
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish 失败（退出码 $LASTEXITCODE）"
}

# 移除调试符号（部分 NuGet 包自带的 pdb 无法通过构建参数去除）
Get-ChildItem $publishDir -Recurse -Filter *.pdb -ErrorAction SilentlyContinue | Remove-Item -Force

Write-Host "[2/2] 生成 MSI 安装包..."
wix build $wixSource -arch x64 -d "PublishDir=$publishDir" -d "IconPath=$iconPath" -o $outMsi
if ($LASTEXITCODE -ne 0) {
    throw "wix build 失败（退出码 $LASTEXITCODE）"
}

$msi = Get-Item $outMsi
Write-Host ""
Write-Host "打包完成：$($msi.FullName)"
Write-Host ("体积：{0:N1} MB" -f ($msi.Length / 1MB))
