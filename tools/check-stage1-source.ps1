param(
  [string]$RepositoryRoot = (Split-Path -Parent $PSScriptRoot),
  [switch]$Release
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $RepositoryRoot).Path
$errors = [System.Collections.Generic.List[string]]::new()
$gitleaksImage = 'ghcr.io/gitleaks/gitleaks:v8.30.1@sha256:c00b6bd0aeb3071cbcb79009cb16a60dd9e0a7c60e2be9ab65d25e6bc8abbb7f'
$gitleaksConfig = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../.gitleaks.toml'))
$scanBase = Join-Path ([IO.Path]::GetTempPath()) "nk-stage1-gitleaks-$([Guid]::NewGuid().ToString('N'))"

function Invoke-GitCapture {
  param(
    [Parameter(Mandatory = $true)]
    [string[]]$Arguments
  )

  $startInfo = [Diagnostics.ProcessStartInfo]::new()
  $startInfo.FileName = 'git'
  $startInfo.UseShellExecute = $false
  $startInfo.CreateNoWindow = $true
  $startInfo.RedirectStandardOutput = $true
  $startInfo.RedirectStandardError = $true
  $startInfo.ArgumentList.Add('-C')
  $startInfo.ArgumentList.Add($root)
  foreach ($argument in $Arguments) {
    $startInfo.ArgumentList.Add($argument)
  }

  $process = [Diagnostics.Process]::new()
  $process.StartInfo = $startInfo
  if (-not $process.Start()) {
    throw 'Unable to start Git for the Stage 1 source-security check.'
  }

  $standardOutput = $process.StandardOutput.ReadToEndAsync()
  $standardError = $process.StandardError.ReadToEndAsync()
  $process.WaitForExit()
  $output = $standardOutput.GetAwaiter().GetResult()
  $errorOutput = $standardError.GetAwaiter().GetResult()
  $exitCode = $process.ExitCode
  $process.Dispose()

  if ($exitCode -ne 0) {
    $detail = $errorOutput.Trim()
    if ([string]::IsNullOrWhiteSpace($detail)) { $detail = 'Git returned no diagnostic output.' }
    throw "Git source inspection failed: $detail"
  }

  return $output
}

function Get-NulSeparatedPaths {
  param(
    [Parameter(Mandatory = $true)]
    [string[]]$Arguments
  )

  $output = Invoke-GitCapture -Arguments $Arguments
  if ([string]::IsNullOrEmpty($output)) { return @() }
  return @($output.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries))
}

$envTemplatePattern = '(?i)^\.env(?:\.[A-Za-z0-9_-]+)*\.(?:example|sample|template)$'
$forbiddenExtensions = @('.pfx', '.p12', '.jks')
$textExtensions = @(
  '.cs', '.csproj', '.props', '.targets', '.sql', '.ts', '.tsx', '.js', '.mjs',
  '.json', '.yaml', '.yml', '.toml', '.xml', '.config', '.conf', '.ini', '.md',
  '.txt', '.ps1', '.pem', '.key', '.crt', '.cer'
)
$secretPatterns = @(
  @{ Name = 'private key'; Pattern = '-----BEGIN (?:ENCRYPTED |RSA |EC |DSA |OPENSSH )?PRIVATE KEY-----' },
  @{ Name = 'credential assignment'; Pattern = '(?i)(password|client[_-]?secret|api[_-]?key|access[_-]?token|refresh[_-]?token)\s*[:=]\s*["'']?(?!REPLACE|example|placeholder|Development)[A-Za-z0-9/+_.-]{20,}' }
)
$portalPatterns = @(
  @{ Name = 'browser storage'; Pattern = '(?i)\b(localStorage|sessionStorage)\b' },
  @{ Name = 'direct document cookie access'; Pattern = '(?i)\bdocument\.cookie\b' },
  @{ Name = 'raw HTML injection'; Pattern = '(?i)\bdangerouslySetInnerHTML\b' },
  @{ Name = 'browser token field'; Pattern = '(?i)\b(access_token|refresh_token|id_token)\b' }
)
$operationalRoots = @('agents', 'gateways', 'services/job-orchestrator')
$operationalExtensions = @('.cs', '.csproj', '.ts', '.tsx', '.js', '.mjs', '.ps1', '.exe', '.dll')

function Test-SourcePathPolicy {
  param(
    [Parameter(Mandatory = $true)][string]$RelativePath,
    [Parameter(Mandatory = $true)][string]$SourceLabel
  )

  $normalized = $RelativePath.Replace('\', '/')
  $leaf = [IO.Path]::GetFileName($RelativePath)
  $extension = [IO.Path]::GetExtension($RelativePath).ToLowerInvariant()

  if ($leaf -match '(?i)^\.env(?:\.|$)' -and $leaf -notmatch $envTemplatePattern) {
    $errors.Add("Local or secret-bearing configuration is intended source: $RelativePath [$SourceLabel]")
  }

  if ($forbiddenExtensions -contains $extension) {
    $errors.Add("Private-key or keystore format is intended source: $RelativePath [$SourceLabel]")
  }

  foreach ($area in $operationalRoots) {
    if (
      $normalized.StartsWith("$area/", [StringComparison]::OrdinalIgnoreCase) -and
      $operationalExtensions -contains $extension
    ) {
      $errors.Add("Stage 2+ operational code is present: $RelativePath [$SourceLabel]")
      break
    }
  }
}

function Test-IsTextCandidate([string]$RelativePath) {
  $leaf = [IO.Path]::GetFileName($RelativePath)
  $extension = [IO.Path]::GetExtension($RelativePath).ToLowerInvariant()
  $isEnvironmentTemplate = $leaf -match $envTemplatePattern
  $isExampleConfiguration = $leaf.EndsWith('.example', [StringComparison]::OrdinalIgnoreCase)
  return $textExtensions -contains $extension -or
    $isEnvironmentTemplate -or
    $isExampleConfiguration -or
    $leaf -in @('Dockerfile', '.gitignore', '.gitattributes', '.editorconfig')
}

function Test-SourceContent {
  param(
    [Parameter(Mandatory = $true)][string]$RelativePath,
    [Parameter(Mandatory = $true)][AllowNull()][AllowEmptyString()][string]$Content,
    [Parameter(Mandatory = $true)][string]$SourceLabel
  )

  if ($null -eq $Content) { $Content = '' }
  if ($Content.IndexOf([char]0) -ge 0) {
    return
  }

  foreach ($check in $secretPatterns) {
    if ($Content -match $check.Pattern) {
      $errors.Add("Possible $($check.Name) in $RelativePath [$SourceLabel]")
    }
  }

  $normalized = $RelativePath.Replace('\', '/')
  if ($normalized.StartsWith('apps/portal/src/', [StringComparison]::OrdinalIgnoreCase)) {
    foreach ($check in $portalPatterns) {
      if ($Content -match $check.Pattern) {
        $errors.Add("Disallowed $($check.Name) in portal source: $RelativePath [$SourceLabel]")
      }
    }
  }
}

function Test-GitBlobSource {
  param(
    [Parameter(Mandatory = $true)][string]$RelativePath,
    [Parameter(Mandatory = $true)][string]$ObjectName,
    [Parameter(Mandatory = $true)][string]$SourceLabel
  )

  Test-SourcePathPolicy -RelativePath $RelativePath -SourceLabel $SourceLabel
  if (-not (Test-IsTextCandidate $RelativePath)) { return }
  $content = Invoke-GitCapture -Arguments @('cat-file', 'blob', $ObjectName)
  Test-SourceContent -RelativePath $RelativePath -Content $content -SourceLabel $SourceLabel
}

function Test-WorkingTreeSource {
  param(
    [Parameter(Mandatory = $true)][string]$RelativePath
  )

  $fullPath = Join-Path $root $RelativePath
  if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) { return }
  Test-SourcePathPolicy -RelativePath $RelativePath -SourceLabel 'working tree/untracked'
  if (-not (Test-IsTextCandidate $RelativePath)) { return }
  $content = [IO.File]::ReadAllText($fullPath)
  Test-SourceContent -RelativePath $RelativePath -Content $content -SourceLabel 'working tree/untracked'
}

function Get-MaterializedPath {
  param(
    [Parameter(Mandatory = $true)][string]$ScanRoot,
    [Parameter(Mandatory = $true)][string]$RelativePath
  )

  $candidate = [IO.Path]::GetFullPath((Join-Path $ScanRoot $RelativePath))
  $prefix = [IO.Path]::GetFullPath($ScanRoot).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
  if (-not $candidate.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Git returned a path outside the isolated source scan: $RelativePath"
  }
  return $candidate
}

function Copy-GitBlobForScan {
  param(
    [Parameter(Mandatory = $true)][string]$ScanRoot,
    [Parameter(Mandatory = $true)][string]$RelativePath,
    [Parameter(Mandatory = $true)][string]$ObjectName
  )

  $destination = Get-MaterializedPath -ScanRoot $ScanRoot -RelativePath $RelativePath
  $parent = Split-Path -Parent $destination
  New-Item -ItemType Directory -Path $parent -Force | Out-Null

  $startInfo = [Diagnostics.ProcessStartInfo]::new()
  $startInfo.FileName = 'git'
  $startInfo.UseShellExecute = $false
  $startInfo.CreateNoWindow = $true
  $startInfo.RedirectStandardOutput = $true
  $startInfo.RedirectStandardError = $true
  foreach ($argument in @('-C', $root, 'cat-file', 'blob', $ObjectName)) {
    $startInfo.ArgumentList.Add($argument)
  }

  $process = [Diagnostics.Process]::new()
  $process.StartInfo = $startInfo
  if (-not $process.Start()) { throw 'Unable to start Git blob materialization.' }
  try {
    $errorRead = $process.StandardError.ReadToEndAsync()
    $file = [IO.File]::Open($destination, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try { $process.StandardOutput.BaseStream.CopyTo($file) }
    finally { $file.Dispose() }
    $process.WaitForExit()
    $errorOutput = $errorRead.GetAwaiter().GetResult()
    if ($process.ExitCode -ne 0) {
      throw "Git blob materialization failed: $($errorOutput.Trim())"
    }
  }
  finally {
    $process.Dispose()
  }
}

function Copy-WorkingFileForScan {
  param(
    [Parameter(Mandatory = $true)][string]$ScanRoot,
    [Parameter(Mandatory = $true)][string]$RelativePath
  )

  $source = Join-Path $root $RelativePath
  if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { return }
  if ((Get-Item -LiteralPath $source -Force).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
    throw "Reparse-point source files are not accepted by the source scan: $RelativePath"
  }
  $destination = Get-MaterializedPath -ScanRoot $ScanRoot -RelativePath $RelativePath
  $parent = Split-Path -Parent $destination
  New-Item -ItemType Directory -Path $parent -Force | Out-Null
  [IO.File]::Copy($source, $destination, $false)
}

function Invoke-MaintainedSecretScan {
  param(
    [Parameter(Mandatory = $true)][string]$ScanRoot,
    [Parameter(Mandatory = $true)][string]$SourceLabel
  )

  if (-not (Get-ChildItem -LiteralPath $ScanRoot -File -Recurse -Force | Select-Object -First 1)) { return }
  if (-not (Test-Path -LiteralPath $gitleaksConfig -PathType Leaf)) {
    throw 'The pinned Gitleaks configuration is missing.'
  }

  $scanMount = "type=bind,source=$ScanRoot,target=/scan,readonly"
  $configMount = "type=bind,source=$gitleaksConfig,target=/config/.gitleaks.toml,readonly"
  $output = @(& docker run --rm --mount $scanMount --mount $configMount $gitleaksImage dir /scan `
      --config /config/.gitleaks.toml --redact=100 --no-banner --no-color `
      --max-archive-depth 2 --max-decode-depth 5 --log-level error 2>&1)
  $exitCode = $LASTEXITCODE
  if ($exitCode -eq 1) {
    $errors.Add("Maintained Gitleaks scan detected a possible credential in $SourceLabel source; findings were redacted.")
  }
  elseif ($exitCode -ne 0) {
    $diagnostic = ($output | ForEach-Object { $_.ToString() }) -join ' '
    throw "The pinned Gitleaks scan failed for $SourceLabel source: $diagnostic"
  }
}

try {
  New-Item -ItemType Directory -Path $scanBase -Force | Out-Null
  if ($Release) {
    $releaseScan = Join-Path $scanBase 'head'
    New-Item -ItemType Directory -Path $releaseScan -Force | Out-Null
    $releaseFiles = Get-NulSeparatedPaths -Arguments @('ls-tree', '-r', '-z', '--name-only', 'HEAD')
    foreach ($relative in $releaseFiles) {
      Test-GitBlobSource -RelativePath $relative -ObjectName "HEAD:$relative" -SourceLabel 'HEAD'
      Copy-GitBlobForScan -ScanRoot $releaseScan -RelativePath $relative -ObjectName "HEAD:$relative"
    }
    Invoke-MaintainedSecretScan -ScanRoot $releaseScan -SourceLabel 'committed HEAD'
    $checkedCount = $releaseFiles.Count
    $checkedDescription = 'committed HEAD files'
  }
  else {
    $indexScan = Join-Path $scanBase 'index'
    $workingScan = Join-Path $scanBase 'working'
    New-Item -ItemType Directory -Path $indexScan -Force | Out-Null
    New-Item -ItemType Directory -Path $workingScan -Force | Out-Null
    $indexFiles = Get-NulSeparatedPaths -Arguments @('ls-files', '--cached', '-z')
    foreach ($relative in $indexFiles) {
      Test-GitBlobSource -RelativePath $relative -ObjectName ":$relative" -SourceLabel 'index'
      Copy-GitBlobForScan -ScanRoot $indexScan -RelativePath $relative -ObjectName ":$relative"
    }
    Invoke-MaintainedSecretScan -ScanRoot $indexScan -SourceLabel 'index'

    $workingFiles = Get-NulSeparatedPaths -Arguments @('ls-files', '--modified', '--others', '--exclude-standard', '-z') |
      Sort-Object -Unique
    foreach ($relative in $workingFiles) {
      Test-WorkingTreeSource -RelativePath $relative
      Copy-WorkingFileForScan -ScanRoot $workingScan -RelativePath $relative
    }
    Invoke-MaintainedSecretScan -ScanRoot $workingScan -SourceLabel 'modified/untracked working tree'

    $checkedCount = $indexFiles.Count + $workingFiles.Count
    $checkedDescription = 'index and modified/untracked working-tree files'
  }
}
finally {
  $resolvedScanBase = [IO.Path]::GetFullPath($scanBase)
  $resolvedTemporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
  if (
    (Test-Path -LiteralPath $resolvedScanBase) -and
    $resolvedScanBase.StartsWith($resolvedTemporaryRoot, [StringComparison]::OrdinalIgnoreCase)
  ) {
    Remove-Item -LiteralPath $resolvedScanBase -Recurse -Force
  }
}

$localEnv = Join-Path $root 'infra/local/.env'
if (Test-Path -LiteralPath $localEnv -PathType Leaf) {
  & git -C $root check-ignore --quiet -- 'infra/local/.env'
  if ($LASTEXITCODE -ne 0) {
    $errors.Add('infra/local/.env exists but is not ignored by Git.')
  }
}

if ($errors.Count -gt 0) {
  $errors | Sort-Object -Unique | ForEach-Object { Write-Error $_ -ErrorAction Continue }
  exit 1
}

Write-Output "Stage 1 source-security checks passed for $checkedCount $checkedDescription."
