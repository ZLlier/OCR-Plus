param(
    [string]$ModelSource = "",
    [string]$RuntimeSource = "",
    [string]$OutDir = "dist\offline-ocr",
    [string]$ZipPath = "",
    [string]$RepoRoot = ""
)

$ErrorActionPreference = "Stop"

if (-not $RepoRoot) {
    $RepoRoot = Split-Path -Parent $PSScriptRoot
}
if (-not (Test-Path (Join-Path $RepoRoot "docs\offline-ocr-component\LICENSE-RapidOCR.txt"))) {
    throw "Repo root not found or license sources missing: $RepoRoot"
}

$models = @(
    @{ Name = "PP-OCRv6_det_small.onnx"; Rel = "models/PP-OCRv6_det_small.onnx"; Size = 9929594; Sha = "090f04abcd9d9a7498bc4ebf677e4cb9bdce1fe4197ddb7e529f1ef44e1ff94f"; Url = "https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv6/det/PP-OCRv6_det_small.onnx" },
    @{ Name = "PP-OCRv6_rec_small.onnx"; Rel = "models/PP-OCRv6_rec_small.onnx"; Size = 21234383; Sha = "6f327246b50388f3c176ae304bd95767ea6dc0c9ae92153ef8cbe210b3c14884"; Url = "https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv6/rec/PP-OCRv6_rec_small.onnx" },
    @{ Name = "ch_ppocr_mobile_v2.0_cls_mobile.onnx"; Rel = "models/ch_ppocr_mobile_v2.0_cls_mobile.onnx"; Size = 585532; Sha = "e47acedf663230f8863ff1ab0e64dd2d82b838fceb5957146dab185a89d6215c"; Url = "https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv4/cls/ch_ppocr_mobile_v2.0_cls_mobile.onnx" }
)
$runtimeFiles = @("msvcp140.dll", "msvcp140_1.dll", "vcruntime140.dll", "vcruntime140_1.dll")
$licenseFiles = @("LICENSE-RapidOCR.txt", "MODEL_LICENSES.md", "LICENSE-ONNXRuntime.txt", "ThirdPartyNotices-ONNXRuntime.txt", "NOTICE-MSVC-Runtime.txt")

function Get-Sha256Lower([string]$path) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $fs = [System.IO.File]::OpenRead($path)
        try { return ([BitConverter]::ToString($sha.ComputeHash($fs))).Replace("-", "").ToLowerInvariant() }
        finally { $fs.Dispose() }
    } finally { $sha.Dispose() }
}

function Ensure-OfflineDir([string]$path) {
    if (Test-Path $path) {
        Remove-Item -Recurse -Force $path
    }
    New-Item -ItemType Directory -Path $path | Out-Null
}

$outFull = if ([System.IO.Path]::IsPathRooted($OutDir)) { [System.IO.Path]::GetFullPath($OutDir) } else { [System.IO.Path]::GetFullPath((Join-Path (Get-Location).Path $OutDir)) }
if ($outFull -eq [System.IO.Path]::GetPathRoot($outFull) -or $outFull -eq [System.IO.Path]::GetFullPath($RepoRoot)) {
    throw "Refusing to use unsafe OutDir: $outFull"
}
Ensure-OfflineDir $outFull
New-Item -ItemType Directory -Path (Join-Path $outFull "models") | Out-Null

# 1) Models
$tempDownload = $null
foreach ($m in $models) {
    $src = $null
    if ($ModelSource) {
        $candidate = Join-Path $ModelSource $m.Name
        if (-not (Test-Path $candidate)) { throw "Missing model in ModelSource: $candidate" }
        $src = $candidate
    } else {
        if (-not $tempDownload) {
            $tempDownload = Join-Path ([System.IO.Path]::GetTempPath()) ("ocrplus_models_" + [Guid]::NewGuid().ToString("N"))
            New-Item -ItemType Directory -Path $tempDownload | Out-Null
        }
        $dst = Join-Path $tempDownload $m.Name
        Write-Host "Downloading $($m.Name) ..."
        Invoke-WebRequest -Uri $m.Url -OutFile $dst -UseBasicParsing
        $src = $dst
    }
    $fi = Get-Item $src
    if ($fi.Length -ne $m.Size) { throw "Size mismatch for $($m.Name): $($fi.Length) != $($m.Size)" }
    $actual = Get-Sha256Lower $src
    if ($actual -ne $m.Sha) { throw "SHA-256 mismatch for $($m.Name): $actual != $($m.Sha)" }
    Copy-Item $src (Join-Path $outFull $m.Rel)
    Write-Host "Model OK: $($m.Rel) ($($m.Size) bytes)"
}
if ($tempDownload -and (Test-Path $tempDownload)) { Remove-Item -Recurse -Force $tempDownload }

# 2) Runtime DLLs (required so local OCR works even when Windows has an old MSVC runtime)
if (-not $RuntimeSource) { throw "RuntimeSource is required (directory containing msvcp140.dll, msvcp140_1.dll, vcruntime140.dll, vcruntime140_1.dll)" }
$rtOut = Join-Path $outFull "runtime"
New-Item -ItemType Directory -Path $rtOut | Out-Null
foreach ($f in $runtimeFiles) {
    $src = Join-Path $RuntimeSource $f
    if (-not (Test-Path $src)) { throw "Missing runtime DLL: $src" }
    Copy-Item $src (Join-Path $rtOut $f)
}
Write-Host "Runtime DLLs copied."

# 3) Licenses + README
foreach ($f in $licenseFiles) {
    $src = Join-Path $RepoRoot ("docs\offline-ocr-component\" + $f)
    if (-not (Test-Path $src)) { throw "Missing license source: $src" }
    Copy-Item $src (Join-Path $outFull $f)
}
Copy-Item (Join-Path $RepoRoot "docs\offline-ocr-install.md") (Join-Path $outFull "README.txt")

# 4) Manifest (component.json): list all files except component.json itself
$fileEntries = @()
Get-ChildItem -Path $outFull -Recurse -File | Sort-Object FullName | ForEach-Object {
    if ($_.Name -eq "component.json") { return }
    $rel = $_.FullName.Substring($outFull.Length + 1).Replace("\", "/")
    $fileEntries += [ordered]@{
        file = $rel
        size = $_.Length
        sha256 = (Get-Sha256Lower $_.FullName)
    }
}
$manifest = [ordered]@{
    schema = "ocrplus-offline-ocr-component"
    apiVersion = 1
    componentVersion = "1.0.0"
    name = "OCR+ Offline OCR (PaddleOCR PP-OCRv6 small, ONNX Runtime CPU)"
    minAppVersion = "1.6.0"
    engine = [ordered]@{
        runtime = "onnxruntime"
        runtimeVersion = "1.32.0"
        executionProvider = "CPUExecutionProvider"
        det = "PP-OCRv6_det_small.onnx"
        rec = "PP-OCRv6_rec_small.onnx"
        cls = "ch_ppocr_mobile_v2.0_cls_mobile.onnx"
        detLimitType = "max"
        detLimitSideLen = 960
    }
    files = $fileEntries
}
$json = $manifest | ConvertTo-Json -Depth 8
[System.IO.File]::WriteAllText((Join-Path $outFull "component.json"), $json, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "component.json written ($($fileEntries.Count) files)."

# 5) Optional zip: archive with top-level offline-ocr\ folder
if ($ZipPath) {
    $zipFull = if ([System.IO.Path]::IsPathRooted($ZipPath)) { [System.IO.Path]::GetFullPath($ZipPath) } else { [System.IO.Path]::GetFullPath((Join-Path (Get-Location).Path $ZipPath)) }
    $zipDir = Split-Path -Parent $zipFull
    if ($zipDir -and -not (Test-Path $zipDir)) { New-Item -ItemType Directory -Path $zipDir | Out-Null }
    $stage = Join-Path ([System.IO.Path]::GetTempPath()) ("ocrplus_zip_" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path (Join-Path $stage "offline-ocr") | Out-Null
    Copy-Item (Join-Path $outFull "*") (Join-Path $stage "offline-ocr") -Recurse -Force
    if (Test-Path $zipFull) { Remove-Item -Force $zipFull }
    Compress-Archive -Path (Join-Path $stage "offline-ocr") -DestinationPath $zipFull -Force
    Remove-Item -Recurse -Force $stage
    Write-Host "Zip written: $zipFull ($((Get-Item $zipFull).Length) bytes)"
}

Write-Host "Done: $outFull"
Write-Host "Install: extract OCRPlus-offline-ocr-1.0.0.zip next to OCRPlus.exe so that offline-ocr\ is a sibling folder."