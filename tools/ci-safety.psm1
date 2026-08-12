Set-StrictMode -Version Latest

function Invoke-GitCapture {
  param(
    [Parameter(Mandatory = $true)][string]$RepositoryRoot,
    [Parameter(Mandatory = $true)][string[]]$Arguments
  )

  $startInfo = [Diagnostics.ProcessStartInfo]::new()
  $startInfo.FileName = 'git'
  $startInfo.UseShellExecute = $false
  $startInfo.CreateNoWindow = $true
  $startInfo.RedirectStandardOutput = $true
  $startInfo.RedirectStandardError = $true
  $startInfo.ArgumentList.Add('-C')
  $startInfo.ArgumentList.Add($RepositoryRoot)
  foreach ($argument in $Arguments) {
    $startInfo.ArgumentList.Add($argument)
  }

  $process = [Diagnostics.Process]::new()
  $process.StartInfo = $startInfo
  if (-not $process.Start()) { throw 'Unable to start Git for whitespace validation.' }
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
    throw "Git whitespace inspection failed: $detail"
  }

  return $output
}

function Test-IsUntrackedTextFile {
  param(
    [Parameter(Mandatory = $true)][string]$RepositoryRoot,
    [Parameter(Mandatory = $true)][string]$RelativePath
  )

  $attributeOutput = Invoke-GitCapture -RepositoryRoot $RepositoryRoot -Arguments @(
    'check-attr', '-z', 'text', '--', $RelativePath)
  $attributeParts = @($attributeOutput.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries))
  $attributeValue = if ($attributeParts.Count -ge 3) { $attributeParts[2] } else { 'unspecified' }
  if ($attributeValue -eq 'unset') { return $false }
  if ($attributeValue -in @('set', 'auto')) { return $true }

  $leaf = [IO.Path]::GetFileName($RelativePath)
  $extension = [IO.Path]::GetExtension($RelativePath).ToLowerInvariant()
  $textExtensions = @(
    '.cs', '.csproj', '.props', '.targets', '.sql', '.ts', '.tsx', '.js', '.mjs',
    '.json', '.yaml', '.yml', '.toml', '.xml', '.config', '.conf', '.ini', '.md',
    '.txt', '.ps1', '.sh', '.env', '.example'
  )
  return $textExtensions -contains $extension -or
    $leaf -in @('Dockerfile', '.gitignore', '.gitattributes', '.editorconfig') -or
    $leaf -match '(?i)^\.env(?:\.|$)'
}

function Get-UntrackedWhitespaceErrors {
  param(
    [Parameter(Mandatory = $true)][string]$RepositoryRoot
  )

  $output = Invoke-GitCapture -RepositoryRoot $RepositoryRoot -Arguments @(
    'ls-files', '--others', '--exclude-standard', '-z')
  if ([string]::IsNullOrEmpty($output)) { return @() }
  $relativePaths = @($output.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries))
  $findings = [System.Collections.Generic.List[string]]::new()

  foreach ($relativePath in $relativePaths) {
    $fullPath = Join-Path $RepositoryRoot $relativePath
    if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) { continue }
    if (-not (Test-IsUntrackedTextFile -RepositoryRoot $RepositoryRoot -RelativePath $relativePath)) { continue }

    $bytes = [IO.File]::ReadAllBytes($fullPath)
    if ($bytes -contains [byte]0) { continue }
    try {
      $content = [Text.UTF8Encoding]::new($false, $true).GetString($bytes)
    }
    catch {
      $findings.Add("${relativePath}: untracked text source is not valid UTF-8.")
      continue
    }

    $normalized = $content.Replace("`r`n", "`n").Replace("`r", "`n")
    $lines = $normalized.Split("`n")
    for ($lineIndex = 0; $lineIndex -lt $lines.Length; $lineIndex++) {
      if ($lines[$lineIndex] -match '[ \t]+$') {
        $findings.Add("${relativePath}:$($lineIndex + 1): trailing whitespace in untracked source.")
      }
    }

    if ($normalized -match "`n`n$" -and $normalized.Length -gt 2) {
      $findings.Add("${relativePath}: new blank line at EOF in untracked source.")
    }
  }

  return $findings
}

function Resolve-StrictDescendantPath {
  [CmdletBinding()]
  param(
    [Parameter(Mandatory = $true)][string]$Root,
    [Parameter(Mandatory = $true)][string]$Candidate,
    [switch]$RejectReparsePoints
  )

  $rootPath = [IO.Path]::GetFullPath($Root).TrimEnd(
    [IO.Path]::DirectorySeparatorChar,
    [IO.Path]::AltDirectorySeparatorChar)
  $candidatePath = [IO.Path]::GetFullPath($Candidate).TrimEnd(
    [IO.Path]::DirectorySeparatorChar,
    [IO.Path]::AltDirectorySeparatorChar)
  $relative = [IO.Path]::GetRelativePath($rootPath, $candidatePath)
  $escapes = [IO.Path]::IsPathRooted($relative) -or
    $relative -eq '.' -or
    $relative -eq '..' -or
    $relative.StartsWith("..$([IO.Path]::DirectorySeparatorChar)", [StringComparison]::Ordinal) -or
    $relative.StartsWith("..$([IO.Path]::AltDirectorySeparatorChar)", [StringComparison]::Ordinal)
  if ($escapes) {
    throw "Path must be a strict descendant of the intended root: $candidatePath"
  }

  if ($RejectReparsePoints) {
    $segments = [System.Collections.Generic.List[string]]::new()
    $segments.Add($rootPath)
    $cursor = $rootPath
    foreach ($segment in $relative.Split(
      [char[]]@([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar),
      [StringSplitOptions]::RemoveEmptyEntries)) {
      $cursor = Join-Path $cursor $segment
      $segments.Add($cursor)
    }

    foreach ($segmentPath in $segments) {
      if (-not (Test-Path -LiteralPath $segmentPath)) { continue }
      $item = Get-Item -LiteralPath $segmentPath -Force
      $attributes = [IO.File]::GetAttributes($segmentPath)
      if (
        ($attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 -or
        -not [string]::IsNullOrWhiteSpace([string]$item.LinkType)
      ) {
        throw "Reparse-point paths are not valid deletion or output targets: $segmentPath"
      }
    }
  }

  return $candidatePath
}

function Invoke-GitWhitespaceChecks {
  [CmdletBinding()]
  param(
    [Parameter(Mandatory = $true)][string]$RepositoryRoot,
    [switch]$Release
  )

  $repository = [IO.Path]::GetFullPath($RepositoryRoot)
  $inside = (& git -C $repository rev-parse --is-inside-work-tree 2>&1 | Out-String).Trim()
  if ($LASTEXITCODE -ne 0 -or $inside -ne 'true') {
    throw "Whitespace checks require a Git working tree: $repository"
  }

  if ($Release) {
    $head = (& git -C $repository rev-parse --verify HEAD 2>&1 | Out-String).Trim()
    if ($LASTEXITCODE -ne 0) { throw 'Release whitespace checks require a committed revision.' }

    $parentOutput = (& git -C $repository rev-parse --verify 'HEAD^' 2>&1 | Out-String).Trim()
    $hasParent = $LASTEXITCODE -eq 0
    if ($hasParent) {
      Write-Output "whitespace-scope=committed revision; range=$parentOutput..$head"
      $output = @(& git -C $repository diff --check $parentOutput $head 2>&1)
    }
    else {
      Write-Output "whitespace-scope=committed root revision; revision=$head"
      $output = @(& git -C $repository show --check --format= $head 2>&1)
    }

    $exitCode = $LASTEXITCODE
    $output | ForEach-Object { Write-Output $_ }
    if ($exitCode -ne 0) { throw "Committed revision $head contains whitespace errors." }
    return
  }

  $head = (& git -C $repository rev-parse --verify HEAD 2>$null | Out-String).Trim()
  $indexBase = if ($LASTEXITCODE -eq 0) { $head } else { '<empty-tree>' }
  Write-Output "whitespace-scope=staged changes; range=$indexBase..index"
  $stagedOutput = @(& git -C $repository diff --cached --check 2>&1)
  $stagedExitCode = $LASTEXITCODE
  $stagedOutput | ForEach-Object { Write-Output $_ }
  if ($stagedExitCode -ne 0) { throw 'Staged changes contain whitespace errors.' }

  Write-Output 'whitespace-scope=unstaged changes; range=index..working-tree'
  $unstagedOutput = @(& git -C $repository diff --check 2>&1)
  $unstagedExitCode = $LASTEXITCODE
  $unstagedOutput | ForEach-Object { Write-Output $_ }
  if ($unstagedExitCode -ne 0) { throw 'Unstaged changes contain whitespace errors.' }

  Write-Output 'whitespace-scope=untracked nonignored text source'
  $untrackedErrors = @(Get-UntrackedWhitespaceErrors -RepositoryRoot $repository)
  $untrackedErrors | ForEach-Object { Write-Output $_ }
  if ($untrackedErrors.Count -gt 0) { throw 'Untracked source contains whitespace errors.' }
}

Export-ModuleMember -Function Resolve-StrictDescendantPath, Invoke-GitWhitespaceChecks
