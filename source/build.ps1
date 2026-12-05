param([string]$HostDll = '', [string]$HostProject = '', [string]$HostApiRoot = '')
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$version = ([xml](Get-Content 'CalendarPlanner.csproj' -Raw)).Project.PropertyGroup.Version
if (-not $version -or $version -notmatch '^\d+\.\d+\.\d+$') { throw '项目版本号无效。' }
if (-not ((Get-Content 'README.md' -Raw).Contains("版本：$version"))) { throw 'README 版本号与项目不一致。' }
if (-not ((Get-Content 'MARKETPLACE.md' -Raw).Contains(('版本：`{0}`' -f $version)))) { throw '市场版本号与项目不一致。' }
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw '需要 .NET 10 SDK。仅安装插件不需要 SDK。' }
$argsList = @('build','CalendarPlanner.csproj','-c','Release','-t:Rebuild','-o','artifacts/build')
if ($HostDll) { $argsList += "-p:HostDll=$((Resolve-Path $HostDll).Path)" }
elseif ($HostProject) { $argsList += "-p:HostProject=$((Resolve-Path $HostProject).Path)" }
elseif (-not (Test-Path '../NotchPeninsula/NotchPeninsula.csproj')) { throw '请传入 -HostDll 或 -HostProject，使用 NotchPeninsula 2.2 宿主。' }
if (-not $HostApiRoot) {
    $hostSource = if ($HostProject) { Split-Path (Resolve-Path $HostProject).Path } else { (Join-Path $PSScriptRoot '../NotchPeninsula') }
    $HostApiRoot = Join-Path $hostSource 'Plugin'
}
$HostApiRoot = (Resolve-Path $HostApiRoot).Path
if (-not (Test-Path (Join-Path $HostApiRoot 'LiveWindowApi.cs')) -or -not (Test-Path (Join-Path $HostApiRoot 'PluginApi.cs'))) {
    throw '完整验证需要 2.2 宿主的 Plugin/LiveWindowApi.cs 和 Plugin/PluginApi.cs，请传入 -HostApiRoot。'
}
if (Test-Path 'artifacts/build') { Remove-Item 'artifacts/build' -Recurse -Force }
& dotnet @argsList
if ($LASTEXITCODE -ne 0) { throw '编译失败。' }
& dotnet run --project tests/CoreChecks.csproj -c Release
if ($LASTEXITCODE -ne 0) { throw '核心检查失败。' }
& dotnet run --project tests/ProductivityChecks.csproj -c Release
if ($LASTEXITCODE -ne 0) { throw '便签与时间工具检查失败。' }
& dotnet run --project tests/UiChecks.csproj -c Release "-p:HostApiPath=$HostApiRoot/PluginApi.cs"
if ($LASTEXITCODE -ne 0) { throw '界面检查失败。' }
& dotnet run --project tests/UiChecks.csproj -c Release "-p:HostApiPath=$HostApiRoot/PluginApi.cs" -- --performance-checks
if ($LASTEXITCODE -ne 0) { throw '按需加载、缓存或优化开关检查失败。' }
& dotnet run --project tests/LiveChecks.csproj -c Release "-p:HostApiRoot=$HostApiRoot"
if ($LASTEXITCODE -ne 0) { throw '实况窗检查失败。' }
& dotnet run --project tests/PackageChecks.csproj -c Release -- 'artifacts/build/CalendarPlanner.dll'
if ($LASTEXITCODE -ne 0) { throw '安装包版本、清单、大小或哈希校验失败。' }
Write-Host "完成：artifacts/CalendarPlanner-v$version.zip，核验记录在 artifacts/package-audit.txt。"
