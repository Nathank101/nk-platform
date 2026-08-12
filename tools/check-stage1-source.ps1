param(
  [string]$RepositoryRoot = (Split-Path -Parent $PSScriptRoot),
  [switch]$Release
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $RepositoryRoot).Path
$errors = [System.Collections.Generic.List[string]]::new()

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

if ($Release) {
  $releaseFiles = Get-NulSeparatedPaths -Arguments @('ls-tree', '-r', '-z', '--name-only', 'HEAD')
  foreach ($relative in $releaseFiles) {
    Test-GitBlobSource -RelativePath $relative -ObjectName "HEAD:$relative" -SourceLabel 'HEAD'
  }
  $checkedCount = $releaseFiles.Count
  $checkedDescription = 'committed HEAD files'
}
else {
  $indexFiles = Get-NulSeparatedPaths -Arguments @('ls-files', '--cached', '-z')
  foreach ($relative in $indexFiles) {
    Test-GitBlobSource -RelativePath $relative -ObjectName ":$relative" -SourceLabel 'index'
  }

  $workingFiles = Get-NulSeparatedPaths -Arguments @('ls-files', '--modified', '--others', '--exclude-standard', '-z') |
    Sort-Object -Unique
  foreach ($relative in $workingFiles) {
    Test-WorkingTreeSource -RelativePath $relative
  }

  $checkedCount = $indexFiles.Count + $workingFiles.Count
  $checkedDescription = 'index and modified/untracked working-tree files'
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
