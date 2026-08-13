param(
  [string]$RepositoryRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'
$checker = Join-Path $RepositoryRoot 'tools/check-stage1-source.ps1'
Import-Module (Join-Path $RepositoryRoot 'tools/ci-safety.psm1') -Force
$temporaryBase = [IO.Path]::GetTempPath()
$testRoot = Join-Path $temporaryBase "nk-stage1-source-check-$([Guid]::NewGuid().ToString('N'))"
$canary = 'API' + '_KEY=' + ('z' * 40)

function Invoke-ScannerCase {
  param(
    [Parameter(Mandatory = $true)]
    [string]$Name,

    [Parameter(Mandatory = $true)]
    [hashtable]$Files,

    [Parameter(Mandatory = $true)]
    [bool]$ShouldPass,

    [string]$ExpectedFinding,

    [string]$ExpectedSource,

    [scriptblock]$AfterStage,

    [switch]$Release
  )

  $caseRoot = Join-Path $testRoot $Name
  New-Item -ItemType Directory -Path $caseRoot -Force | Out-Null
  & git -C $caseRoot init --quiet
  if ($LASTEXITCODE -ne 0) { throw "Unable to initialize scanner self-test repository: $Name" }
  [IO.File]::WriteAllText(
    (Join-Path $caseRoot '.gitattributes'),
    "* text=auto eol=lf`n",
    [Text.UTF8Encoding]::new($false))

  foreach ($entry in $Files.GetEnumerator()) {
    $path = Join-Path $caseRoot $entry.Key
    $parent = Split-Path -Parent $path
    if ($parent) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
    [IO.File]::WriteAllText($path, ([string]$entry.Value).Replace("`r`n", "`n"), [Text.UTF8Encoding]::new($false))
  }

  & git -C $caseRoot add --all
  if ($LASTEXITCODE -ne 0) { throw "Unable to stage scanner self-test files: $Name" }

  if ($AfterStage) {
    & $AfterStage $caseRoot $canary
  }

  $arguments = @('-NoProfile', '-File', $checker, '-RepositoryRoot', $caseRoot)
  if ($Release) { $arguments += '-Release' }
  $output = (& pwsh @arguments 2>&1 | Out-String)
  $exitCode = $LASTEXITCODE
  if ($ShouldPass -and $exitCode -ne 0) {
    throw "Scanner self-test '$Name' should pass but failed:`n$output"
  }
  if (-not $ShouldPass -and $exitCode -eq 0) {
    throw "Scanner self-test '$Name' should reject its canary but passed."
  }
  if ($ExpectedFinding -and $output -notmatch [Regex]::Escape($ExpectedFinding)) {
    throw "Scanner self-test '$Name' did not report $ExpectedFinding.`n$output"
  }
  if ($ExpectedSource -and $output -notmatch [Regex]::Escape($ExpectedSource)) {
    throw "Scanner self-test '$Name' did not report source $ExpectedSource.`n$output"
  }
}

try {
  New-Item -ItemType Directory -Path $testRoot -Force | Out-Null

  foreach ($template in @('.env.example', '.env.production.example', 'settings.yaml.example')) {
    Invoke-ScannerCase -Name ($template -replace '[^A-Za-z0-9]', '-') -Files @{
      $template = $canary
    } -ShouldPass $false -ExpectedFinding $template
  }

  Invoke-ScannerCase -Name 'github-token' -Files @{
    'config/provider.yaml.example' = ('GITHUB_TOKEN=ghp_' + [Guid]::NewGuid().ToString('N') + 'Ab7Z')
  } -ShouldPass $false -ExpectedFinding 'Maintained Gitleaks scan'

  Invoke-ScannerCase -Name 'aws-secret-access-key' -Files @{
    'config/aws.env.example' = ('AWS_SECRET_ACCESS_KEY=' + [Convert]::ToBase64String([Guid]::NewGuid().ToByteArray()) + 'Ab7Zq9')
  } -ShouldPass $false -ExpectedFinding 'Maintained Gitleaks scan'

  Invoke-ScannerCase -Name 'authorization-header' -Files @{
    'config/client.conf.example' = ('Authorization: Bearer ' + [Guid]::NewGuid().ToString('N') + '.Ab7Zq9')
  } -ShouldPass $false -ExpectedFinding 'Maintained Gitleaks scan'

  Invoke-ScannerCase -Name 'database-url-credential' -Files @{
    'config/database.conf.example' = ('DATABASE_URL=postgresql://service:' + [Guid]::NewGuid().ToString('N') + 'Ab7Z@database.invalid/nk')
  } -ShouldPass $false -ExpectedFinding 'Maintained Gitleaks scan'

  Invoke-ScannerCase -Name 'secret-in-archive' -Files @{
    'README.md' = 'Archive-scanning regression fixture.'
  } -ShouldPass $false -ExpectedFinding 'Maintained Gitleaks scan' -AfterStage {
    param($caseRoot, $unusedCanary)
    $archiveSource = Join-Path $caseRoot 'archive-source.txt'
    $archivePath = Join-Path $caseRoot 'config/secrets.zip'
    New-Item -ItemType Directory -Path (Split-Path -Parent $archivePath) -Force | Out-Null
    [IO.File]::WriteAllText(
      $archiveSource,
      ('GITHUB_TOKEN=ghp_' + [Guid]::NewGuid().ToString('N') + 'Ab7Z'),
      [Text.UTF8Encoding]::new($false))
    Compress-Archive -LiteralPath $archiveSource -DestinationPath $archivePath
    Remove-Item -LiteralPath $archiveSource -Force
    & git -C $caseRoot add -- 'config/secrets.zip'
    if ($LASTEXITCODE -ne 0) { throw 'Unable to stage the archive scanner fixture.' }
  }

  Invoke-ScannerCase -Name 'staged-secret-clean-working-copy' -Files @{
    '.env.example' = $canary
  } -ShouldPass $false -ExpectedFinding '.env.example' -ExpectedSource '[index]' -AfterStage {
    param($caseRoot, $unusedCanary)
    [IO.File]::WriteAllText(
      (Join-Path $caseRoot '.env.example'),
      'API_KEY=REPLACE_WITH_A_PLACEHOLDER',
      [Text.UTF8Encoding]::new($false))
  }

  Invoke-ScannerCase -Name 'clean-index-dirty-working-secret' -Files @{
    '.env.example' = 'API_KEY=REPLACE_WITH_A_PLACEHOLDER'
  } -ShouldPass $false -ExpectedFinding '.env.example' -ExpectedSource '[working tree/untracked]' -AfterStage {
    param($caseRoot, $caseCanary)
    [IO.File]::WriteAllText(
      (Join-Path $caseRoot '.env.example'),
      $caseCanary,
      [Text.UTF8Encoding]::new($false))
  }

  Invoke-ScannerCase -Name 'added-file-with-spaces' -Files @{
    'config/new settings.example' = $canary
  } -ShouldPass $false -ExpectedFinding 'config/new settings.example' -ExpectedSource '[index]'

  Invoke-ScannerCase -Name 'renamed-file' -Files @{
    'config/original settings.example' = 'API_KEY=REPLACE_WITH_A_PLACEHOLDER'
  } -ShouldPass $false -ExpectedFinding 'config/renamed settings.example' -ExpectedSource '[index]' -AfterStage {
    param($caseRoot, $caseCanary)
    & git -C $caseRoot config user.name 'NK Source Scanner Test'
    & git -C $caseRoot config user.email 'source-scanner@example.invalid'
    & git -C $caseRoot commit --quiet -m 'safe source baseline'
    if ($LASTEXITCODE -ne 0) { throw 'Unable to commit the rename scanner baseline.' }
    & git -C $caseRoot mv -- 'config/original settings.example' 'config/renamed settings.example'
    if ($LASTEXITCODE -ne 0) { throw 'Unable to rename the scanner test file.' }
    [IO.File]::WriteAllText(
      (Join-Path $caseRoot 'config/renamed settings.example'),
      $caseCanary,
      [Text.UTF8Encoding]::new($false))
    & git -C $caseRoot add --all
    if ($LASTEXITCODE -ne 0) { throw 'Unable to stage the renamed scanner test file.' }
  }

  Invoke-ScannerCase -Name 'deleted-file' -Files @{
    'config/deleted.example' = $canary
  } -ShouldPass $true -AfterStage {
    param($caseRoot, $unusedCanary)
    & git -C $caseRoot config user.name 'NK Source Scanner Test'
    & git -C $caseRoot config user.email 'source-scanner@example.invalid'
    & git -C $caseRoot commit --quiet -m 'file to delete'
    if ($LASTEXITCODE -ne 0) { throw 'Unable to commit the deletion scanner baseline.' }
    & git -C $caseRoot rm --quiet -- 'config/deleted.example'
    if ($LASTEXITCODE -ne 0) { throw 'Unable to stage the scanner test deletion.' }
  }

  Invoke-ScannerCase -Name 'clean-release-head' -Files @{
    '.env.example' = 'API_KEY=REPLACE_WITH_A_PLACEHOLDER'
    'config/empty.example' = ''
    'config/public.pem' = "-----BEGIN CERTIFICATE-----`npublic-certificate-canary`n-----END CERTIFICATE-----"
  } -ShouldPass $true -Release -AfterStage {
    param($caseRoot, $unusedCanary)
    & git -C $caseRoot config user.name 'NK Source Scanner Test'
    & git -C $caseRoot config user.email 'source-scanner@example.invalid'
    & git -C $caseRoot commit --quiet -m 'clean release source'
    if ($LASTEXITCODE -ne 0) { throw 'Unable to commit the release scanner baseline.' }
  }

  Invoke-ScannerCase -Name 'encrypted-pkcs8-private-key' -Files @{
    'config/client.pem' = ("-----BEGIN " + "ENCRYPTED PRIVATE KEY-----`nscanner-canary`n-----END ENCRYPTED PRIVATE KEY-----")
  } -ShouldPass $false -ExpectedFinding 'config/client.pem'

  Invoke-ScannerCase -Name 'openssh-private-key' -Files @{
    'config/client.key' = ("-----BEGIN " + "OPENSSH PRIVATE KEY-----`nscanner-canary`n-----END OPENSSH PRIVATE KEY-----")
  } -ShouldPass $false -ExpectedFinding 'config/client.key'

  Invoke-ScannerCase -Name 'public-material' -Files @{
    'config/server.pem' = "-----BEGIN CERTIFICATE-----`npublic-certificate-canary`n-----END CERTIFICATE-----"
    'config/server.key' = "-----BEGIN PUBLIC KEY-----`npublic-key-canary`n-----END PUBLIC KEY-----"
  } -ShouldPass $true

  Invoke-ScannerCase -Name 'legitimate-placeholders' -Files @{
    '.gitignore' = "infra/local/.env`n"
    'infra/local/.env.example' = 'NK_POSTGRES_PASSWORD=REPLACE_WITH_A_LONG_RANDOM_LOCAL_ONLY_VALUE'
    'infra/local/.env' = $canary
  } -ShouldPass $true

  Write-Output 'Stage 1 source-security scanner regression tests passed.'
}
finally {
  $resolvedTemporaryBase = [IO.Path]::GetFullPath($temporaryBase)
  $resolvedTestRoot = [IO.Path]::GetFullPath($testRoot)
  if (
    (Test-Path -LiteralPath $resolvedTestRoot) -and
    $resolvedTestRoot -ne $resolvedTemporaryBase
  ) {
    $safeTestRoot = Resolve-StrictDescendantPath -Root $resolvedTemporaryBase -Candidate $resolvedTestRoot -RejectReparsePoints
    Remove-Item -LiteralPath $safeTestRoot -Recurse -Force
  }
}
