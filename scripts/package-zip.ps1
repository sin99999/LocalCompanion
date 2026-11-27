# 配布用 ZIP（publish 出力フォルダ丸ごと）を dist に作成
# ZIP 名: LocalCompanion-{Version}.zip（-user 接尾辞は使わない）
param(
    [string]$Configuration = "Release",
    [string]$Platform = "x64"
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8
$Root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$DistDir = Join-Path $Root "dist\LocalCompanion"

# csproj の <Version> を ZIP 名に使う（アプリ内表示・exe プロパティと一致させる）
$csprojXml = [xml](Get-Content (Join-Path $Root "LocalCompanion.csproj") -Raw)
$Version = ($csprojXml.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ }) | Select-Object -First 1
if (-not $Version) { $Version = "0.0.0" }
$ZipPath = Join-Path $Root "dist\LocalCompanion-$Version.zip"

function Test-DistributionFolder {
    param([string]$Folder)

    if (-not (Test-Path $Folder)) {
        throw "配布フォルダがありません: $Folder"
    }

    $required = @(
        "LocalCompanion.exe",
        "appsettings.json",
        "vec0.dll",
        "Assets\AppIcon.ico",
        "scripts\install-llama-cpp.ps1",
        "scripts\llama-server.ps1",
        "scripts\stop-llama.ps1",
        "models\README.md",
        "characters\README.md",
        "LICENSE",
        "THIRD-PARTY-NOTICES.txt",
        "CHANGELOG.md",
        "README.md",
        "CONTRIBUTING.md",
        "SECURITY.md",
        "docs\Troubleshooting.md",
        "docs\code-signing.md",
        "docs\help\help.css",
        "docs\help\app-icon.png",
        "docs\help\licenses.ja.html",
        "docs\help\licenses.en.html",
        "docs\help\troubleshooting.ja.html",
        "docs\help\troubleshooting.en.html"
    )

    foreach ($rel in $required) {
        $full = Join-Path $Folder $rel
        if (-not (Test-Path $full)) {
            throw "配布フォルダに必要なファイルがありません: $rel"
        }
    }

    foreach ($rel in @("AGENTS.md", ".cursor", ".env", "appsettings.local.json", "remote-access.json", "remote-access.dat", "data", "tools")) {
        $full = Join-Path $Folder $rel
        if (Test-Path $full) {
            throw "配布フォルダに開発者向けファイル／個人データが含まれています: $rel"
        }
    }

    Get-ChildItem -Path $Folder -Include ".env*", "remote-access.*", "*.jks", "*.keystore" -Recurse -File -Force -ErrorAction SilentlyContinue |
        ForEach-Object { throw "配布フォルダに秘密設定ファイルが含まれています: $($_.FullName.Substring($Folder.Length).TrimStart('\','/'))" }

    $distSettings = Join-Path $Folder "appsettings.json"
    $distSettingsRaw = Get-Content -LiteralPath $distSettings -Raw -Encoding UTF8
    $distIpMatches = [regex]::Matches($distSettingsRaw, '(?<![0-9.])(\d{1,3}(?:\.\d{1,3}){3})(?![0-9.])')
    foreach ($m in $distIpMatches) {
        $ipText = $m.Groups[1].Value
        $parsedIp = $null
        if (-not [System.Net.IPAddress]::TryParse($ipText, [ref]$parsedIp)) { continue }
        if ($parsedIp.AddressFamily -ne [System.Net.Sockets.AddressFamily]::InterNetwork) { continue }
        if ($ipText -ne '127.0.0.1') {
            throw "配布フォルダの appsettings.json にループバック以外の IP アドレスが含まれています: $ipText"
        }
    }

    $selectionJson = Join-Path $Folder "models\selection.json"
    if (Test-Path $selectionJson) {
        throw "配布フォルダに個人モデル選択が含まれています: models\selection.json"
    }

    Get-ChildItem -Path (Join-Path $Folder "models") -Filter "*.gguf" -ErrorAction SilentlyContinue |
        ForEach-Object { throw "配布フォルダに個人モデルが含まれています: models\$($_.Name)" }
    Get-ChildItem -Path (Join-Path $Folder "characters") -Filter "*.json" -ErrorAction SilentlyContinue |
        ForEach-Object { throw "配布フォルダに個人キャラクター設定が含まれています: characters\$($_.Name)" }
    Get-ChildItem -Path $Folder -Filter "rag.db" -Recurse -ErrorAction SilentlyContinue |
        ForEach-Object { throw "配布フォルダに個人 RAG DB が含まれています: $($_.FullName.Substring($Folder.Length).TrimStart('\','/'))" }
}

Write-Host "=== package ZIP ===" -ForegroundColor Cyan

& (Join-Path $Root "scripts\publish-win.ps1") -Configuration $Configuration -Platform $Platform -AlsoDist
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Test-DistributionFolder -Folder $DistDir

$stageParent = Join-Path $Root "dist"
$zipItem = Join-Path $stageParent "LocalCompanion"
if (Test-Path $ZipPath) { Remove-Item $ZipPath -Force }

# 旧名（…-user.zip）が残っていたら消す（同バージョン）
$legacyZip = Join-Path $Root "dist\LocalCompanion-$Version-user.zip"
if (Test-Path $legacyZip) {
    Remove-Item $legacyZip -Force
    Write-Host "[..] 旧名を削除: LocalCompanion-$Version-user.zip" -ForegroundColor DarkGray
}

# publish 直後はウイルス対策のスキャンで一時的にファイルが開かれることがあるためリトライする
$maxAttempts = 3
for ($attempt = 1; $attempt -le $maxAttempts; $attempt++) {
    try {
        Compress-Archive -Path $zipItem -DestinationPath $ZipPath -Force -ErrorAction Stop
        break
    }
    catch {
        if ($attempt -eq $maxAttempts) { throw }
        Write-Host "[..] 圧縮リトライ ($attempt/$maxAttempts): $($_.Exception.Message)" -ForegroundColor Yellow
        if (Test-Path $ZipPath) { Remove-Item $ZipPath -Force -ErrorAction SilentlyContinue }
        Start-Sleep -Seconds 10
    }
}

$sizeMb = [math]::Round((Get-Item $ZipPath).Length / 1MB, 1)
Write-Host "[OK] $ZipPath (${sizeMb} MB)" -ForegroundColor Green

try {
    & (Join-Path $Root "scripts\apply-desktop-install.ps1") -SourceDir $DistDir
    if ($LASTEXITCODE -ne 0) {
        Write-Host "[!!] デスクトップへの適用で失敗した。ZIP 自体はできている。" -ForegroundColor Yellow
    }
}
catch {
    Write-Host "[!!] デスクトップへの適用で失敗した。ZIP 自体はできている。$($_.Exception.Message)" -ForegroundColor Yellow
}

Write-Host ""
Write-Host "利用者手順:" -ForegroundColor Cyan
Write-Host "  1. ZIP を任意のフォルダに解凍" -ForegroundColor DarkGray
Write-Host "  2. 解凍先の LocalCompanion\LocalCompanion.exe を起動" -ForegroundColor DarkGray
Write-Host "  3. .NET 10 Desktop Runtime (x64) が必要（未インストールなら https://dotnet.microsoft.com/download/dotnet/10.0 ）" -ForegroundColor DarkGray
Write-Host "  4. WebView2 Runtime が必須（未インストールなら https://developer.microsoft.com/microsoft-edge/webview2/ ）。Win11 は通常 OS 同梱。ZIP 非同梱" -ForegroundColor DarkGray
Write-Host "  5. 初回起動で llama.cpp / 既定モデルを自動 DL（ネット接続・空き容量が必要）" -ForegroundColor DarkGray
Write-Host "  GitHub Release 文案: docs\release-notes-template.md（WebView2 必須を忘れない）" -ForegroundColor DarkGray
