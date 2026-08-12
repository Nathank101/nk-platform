param(
  [string]$RepositoryRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $RepositoryRoot 'tools/ci-safety.psm1') -Force
$temporaryBase = [IO.Path]::GetTempPath()
$testRoot = Join-Path $temporaryBase "nk-ci-safety-$([Guid]::NewGuid().ToString('N'))"

function Assert-Throws {
  param([scriptblock]$Action, [string]$Message)
  try {
    & $Action
  }
  catch {
    return
  }

  throw $Message
}

function New-TestRepository([string]$Name) {
  $path = Join-Path $testRoot $Name
  New-Item -ItemType Directory -Path $path -Force | Out-Null
  & git -C $path init --quiet
  if ($LASTEXITCODE -ne 0) { throw "Unable to initialize temporary Git repository $Name." }
  & git -C $path config user.name 'NK CI Safety Test'
  & git -C $path config user.email 'ci-safety@example.invalid'
  & git -C $path config core.autocrlf false
  [IO.File]::WriteAllText(
    (Join-Path $path 'clean.txt'),
    "clean`n",
    [Text.UTF8Encoding]::new($false))
  & git -C $path add clean.txt
  & git -C $path commit --quiet -m 'clean root'
  if ($LASTEXITCODE -ne 0) { throw "Unable to create root commit in $Name." }
  return $path
}

try {
  New-Item -ItemType Directory -Path $testRoot -Force | Out-Null
  $outputRoot = Join-Path $testRoot 'artifacts'
  $validChild = Join-Path $outputRoot 'stage1-ci'
  $siblingPrefix = Join-Path $testRoot 'artifacts-escape'
  New-Item -ItemType Directory -Path $validChild, $siblingPrefix -Force | Out-Null

  $resolved = Resolve-StrictDescendantPath -Root $outputRoot -Candidate $validChild -RejectReparsePoints
  if ($resolved -ne [IO.Path]::GetFullPath($validChild)) { throw 'Valid descendant was not resolved canonically.' }
  Assert-Throws { Resolve-StrictDescendantPath -Root $outputRoot -Candidate $outputRoot } 'Output root was accepted.'
  Assert-Throws { Resolve-StrictDescendantPath -Root $outputRoot -Candidate (Split-Path -Parent $outputRoot) } 'Parent was accepted.'
  Assert-Throws { Resolve-StrictDescendantPath -Root $outputRoot -Candidate $siblingPrefix } 'Sibling-prefix path was accepted.'
  Assert-Throws { Resolve-StrictDescendantPath -Root $outputRoot -Candidate (Join-Path $outputRoot '..\escape') } 'Traversal was accepted.'
  Assert-Throws { Resolve-StrictDescendantPath -Root $outputRoot -Candidate ([IO.Path]::GetPathRoot($outputRoot)) } 'Filesystem root was accepted.'

  $outside = Join-Path $testRoot 'junction-target'
  $junction = Join-Path $outputRoot 'junction'
  New-Item -ItemType Directory -Path $outside -Force | Out-Null
  try {
    New-Item -ItemType Junction -Path $junction -Target $outside -ErrorAction Stop | Out-Null
    Assert-Throws {
      Resolve-StrictDescendantPath -Root $outputRoot -Candidate (Join-Path $junction 'escape') -RejectReparsePoints
    } 'Junction escape was accepted.'
  }
  finally {
    if (Test-Path -LiteralPath $junction) { Remove-Item -LiteralPath $junction -Force }
  }

  $stagedRepo = New-TestRepository 'staged-whitespace'
  Set-Content -LiteralPath (Join-Path $stagedRepo 'staged.txt') -Value 'staged trailing spaces   ' -Encoding utf8NoBOM
  & git -C $stagedRepo add staged.txt
  Assert-Throws { Invoke-GitWhitespaceChecks -RepositoryRoot $stagedRepo } 'Staged whitespace was accepted.'

  $unstagedRepo = New-TestRepository 'unstaged-whitespace'
  Set-Content -LiteralPath (Join-Path $unstagedRepo 'clean.txt') -Value 'unstaged trailing spaces   ' -Encoding utf8NoBOM
  Assert-Throws { Invoke-GitWhitespaceChecks -RepositoryRoot $unstagedRepo } 'Unstaged whitespace was accepted.'

  $untrackedRepo = New-TestRepository 'untracked-whitespace'
  [IO.File]::WriteAllText(
    (Join-Path $untrackedRepo 'new source file.txt'),
    "untracked trailing spaces   `n",
    [Text.UTF8Encoding]::new($false))
  Assert-Throws { Invoke-GitWhitespaceChecks -RepositoryRoot $untrackedRepo } 'Untracked whitespace was accepted.'

  $ignoredRepo = New-TestRepository 'ignored-whitespace'
  [IO.File]::WriteAllText(
    (Join-Path $ignoredRepo '.gitignore'),
    "artifacts/`n.env`n",
    [Text.UTF8Encoding]::new($false))
  & git -C $ignoredRepo add .gitignore
  & git -C $ignoredRepo commit --quiet -m 'ignore generated and local files'
  if ($LASTEXITCODE -ne 0) { throw 'Unable to commit ignored-path test configuration.' }
  New-Item -ItemType Directory -Path (Join-Path $ignoredRepo 'artifacts') -Force | Out-Null
  [IO.File]::WriteAllText(
    (Join-Path $ignoredRepo 'artifacts/generated.txt'),
    "ignored artifact trailing spaces   `n",
    [Text.UTF8Encoding]::new($false))
  [IO.File]::WriteAllText(
    (Join-Path $ignoredRepo '.env'),
    "IGNORED_LOCAL_VALUE=trailing-spaces   `n",
    [Text.UTF8Encoding]::new($false))
  Invoke-GitWhitespaceChecks -RepositoryRoot $ignoredRepo | Out-Null

  $cleanRootRepo = New-TestRepository 'clean-root-release'
  Invoke-GitWhitespaceChecks -RepositoryRoot $cleanRootRepo -Release | Out-Null

  $badRootRepo = Join-Path $testRoot 'bad-root-release'
  New-Item -ItemType Directory -Path $badRootRepo -Force | Out-Null
  & git -C $badRootRepo init --quiet
  & git -C $badRootRepo config user.name 'NK CI Safety Test'
  & git -C $badRootRepo config user.email 'ci-safety@example.invalid'
  & git -C $badRootRepo config core.autocrlf false
  Set-Content -LiteralPath (Join-Path $badRootRepo 'bad.txt') -Value 'root trailing spaces   ' -Encoding utf8NoBOM
  & git -C $badRootRepo add bad.txt
  & git -C $badRootRepo commit --quiet -m 'bad root'
  Assert-Throws { Invoke-GitWhitespaceChecks -RepositoryRoot $badRootRepo -Release } 'Root-commit whitespace was accepted.'

  Write-Output 'CI path and whitespace safety regression tests passed.'
}
finally {
  if (Test-Path -LiteralPath $testRoot) {
    $safeTestRoot = Resolve-StrictDescendantPath -Root $temporaryBase -Candidate $testRoot -RejectReparsePoints
    Remove-Item -LiteralPath $safeTestRoot -Recurse -Force
  }
}
