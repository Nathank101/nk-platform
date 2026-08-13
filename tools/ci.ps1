param(
  [switch]$AllowDirty,
  [switch]$Release,
  [string]$EvidenceDirectory = 'artifacts/stage1-ci'
)

$ErrorActionPreference = 'Stop'
if (Get-Variable -Name PSNativeCommandUseErrorActionPreference -ErrorAction SilentlyContinue) {
  $PSNativeCommandUseErrorActionPreference = $false
}

$root = Split-Path -Parent $PSScriptRoot
$root = (Resolve-Path -LiteralPath $root).Path
Import-Module (Join-Path $root 'tools/ci-safety.psm1') -Force
$evidenceRoot = if ([IO.Path]::IsPathRooted($EvidenceDirectory)) {
  [IO.Path]::GetFullPath($EvidenceDirectory)
} else {
  [IO.Path]::GetFullPath((Join-Path $root $EvidenceDirectory))
}
$artifactRoot = Resolve-StrictDescendantPath -Root $root -Candidate (Join-Path $root 'artifacts') -RejectReparsePoints
$evidenceRoot = Resolve-StrictDescendantPath -Root $artifactRoot -Candidate $evidenceRoot -RejectReparsePoints
if ($Release -and $AllowDirty) {
  throw 'Release and AllowDirty cannot be combined.'
}

$initialStatus = @(& git -C $root status --porcelain=v1 --untracked-files=all)
if ($LASTEXITCODE -ne 0) { throw 'Unable to inspect Git source state.' }
if ($initialStatus.Count -gt 0 -and -not $AllowDirty) {
  throw 'The source tree is dirty. Commit the intended revision or use -AllowDirty for explicitly non-release pre-commit evidence.'
}
if ($Release -and $initialStatus.Count -gt 0) {
  throw 'Release verification is forbidden from a dirty source tree.'
}

if (Test-Path -LiteralPath $evidenceRoot) {
  $resolvedEvidence = Resolve-StrictDescendantPath -Root $artifactRoot -Candidate $evidenceRoot -RejectReparsePoints
  foreach ($generatedItem in Get-ChildItem -LiteralPath $resolvedEvidence -Force) {
    $safeGeneratedItem = Resolve-StrictDescendantPath -Root $resolvedEvidence -Candidate $generatedItem.FullName -RejectReparsePoints
    Remove-Item -LiteralPath $safeGeneratedItem -Recurse -Force
  }
}
$reports = Join-Path $evidenceRoot 'reports'
New-Item -ItemType Directory -Path $reports -Force | Out-Null

function Invoke-LoggedStep {
  param(
    [Parameter(Mandatory = $true)][string]$Name,
    [Parameter(Mandatory = $true)][scriptblock]$Action,
    [int[]]$AcceptedExitCodes = @(0)
  )

  Write-Output "`n==> $Name"
  $logPath = Join-Path $reports "$Name.log"
  $global:LASTEXITCODE = 0
  try {
    $output = @(& $Action 2>&1)
    $exitCode = $LASTEXITCODE
  }
  catch {
    $output = @($_ | Out-String)
    $exitCode = 1
  }

  $lines = @($output | ForEach-Object { $_.ToString() })
  [IO.File]::WriteAllText($logPath, (($lines -join "`n").TrimEnd() + "`n"), [Text.UTF8Encoding]::new($false))
  $lines | ForEach-Object { Write-Output $_ }
  if ($AcceptedExitCodes -notcontains $exitCode) {
    throw "Step '$Name' failed with exit code $exitCode. See $logPath"
  }
}

Push-Location $root
try {
  $env:CI = 'true'
  $env:NEXT_TELEMETRY_DISABLED = '1'

  Invoke-LoggedStep 'tool-versions' {
    & dotnet --version
    & node --version
    & pnpm --version
    & docker version --format '{{.Server.Version}}'
    & docker compose version
    & pwsh --version
    & git --version
  }

  Invoke-LoggedStep 'stage0' { & pwsh -NoProfile -File (Join-Path $root 'tools/check-stage0.ps1') }
  Invoke-LoggedStep 'source-security' {
    $arguments = @('-NoProfile', '-File', (Join-Path $root 'tools/check-stage1-source.ps1'))
    if ($Release) { $arguments += '-Release' }
    & pwsh @arguments
  }
  Invoke-LoggedStep 'source-security-tests' { & pwsh -NoProfile -File (Join-Path $root 'tools/test-check-stage1-source.ps1') }
  Invoke-LoggedStep 'ci-safety-tests' { & pwsh -NoProfile -File (Join-Path $root 'tools/test-ci-safety.ps1') }
  Invoke-LoggedStep 'markdown-links' { & pwsh -NoProfile -File (Join-Path $root 'tools/check-markdown-links.ps1') }
  Invoke-LoggedStep 'json-schemas' { & pwsh -NoProfile -File (Join-Path $root 'tools/check-json-schemas.ps1') }

  $envFile = Join-Path $root 'infra/local/.env'
  if (-not (Test-Path -LiteralPath $envFile -PathType Leaf)) {
    throw 'infra/local/.env is required for Compose validation and PostgreSQL integration tests.'
  }
  Invoke-LoggedStep 'compose-config' {
    & docker compose --env-file $envFile -f (Join-Path $root 'infra/local/compose.yaml') config --quiet
  }
  Invoke-LoggedStep 'compose-dependencies' {
    & docker compose --env-file $envFile -f (Join-Path $root 'infra/local/compose.yaml') up -d --wait postgres nats
  }

  Invoke-LoggedStep 'dotnet-restore' { & dotnet restore (Join-Path $root 'NKPlatform.slnx') --locked-mode }
  Invoke-LoggedStep 'dotnet-format' { & dotnet format (Join-Path $root 'NKPlatform.slnx') --verify-no-changes --no-restore }
  Invoke-LoggedStep 'dotnet-build' {
    & dotnet build (Join-Path $root 'NKPlatform.slnx') --configuration Release --no-restore /p:ContinuousIntegrationBuild=true
  }
  $testResults = Join-Path $evidenceRoot 'test-results'
  Invoke-LoggedStep 'dotnet-security-tests' {
    & pwsh -NoProfile -File (Join-Path $root 'tools/dev-api.ps1') -Action Test -ResultsDirectory $testResults -ExpectedTestCount 67
  }

  Push-Location (Join-Path $root 'apps/portal')
  try {
    Invoke-LoggedStep 'portal-install' { & pnpm install --frozen-lockfile }
    Invoke-LoggedStep 'portal-lint' { & pnpm lint }
    Invoke-LoggedStep 'portal-typecheck' { & pnpm typecheck }
    Invoke-LoggedStep 'portal-tests' { & pnpm test }
    Invoke-LoggedStep 'portal-build' { & pnpm build }
    Invoke-LoggedStep 'pnpm-audit' -AcceptedExitCodes @(0, 1) { & pnpm audit --json }
  }
  finally {
    Pop-Location
  }

  Invoke-LoggedStep 'dotnet-audit' {
    & dotnet package list --project (Join-Path $root 'NKPlatform.slnx') --vulnerable --include-transitive --format json
  }

  $pnpmAuditPath = Join-Path $reports 'pnpm-audit.log'
  $pnpmAuditText = Get-Content -LiteralPath $pnpmAuditPath -Raw
  try { $pnpmAudit = $pnpmAuditText | ConvertFrom-Json }
  catch { throw 'pnpm audit did not produce parseable JSON.' }
  $pnpmProperties = @($pnpmAudit.PSObject.Properties.Name)
  if (
    $null -ne $pnpmAudit.error -or
    $pnpmProperties -notcontains 'advisories' -or
    $null -eq $pnpmAudit.metadata.vulnerabilities -or
    $null -eq $pnpmAudit.metadata.totalDependencies
  ) {
    throw 'pnpm audit did not complete a vulnerability scan.'
  }
  if ([int]$pnpmAudit.metadata.devDependencies -le 0) {
    throw 'pnpm audit evidence does not include development/build dependencies.'
  }
  $vulnerabilities = $pnpmAudit.metadata.vulnerabilities
  if ($null -ne $vulnerabilities) {
    if ([int]$vulnerabilities.critical -gt 0) { throw 'Critical pnpm dependency findings cannot be accepted.' }
    if ([int]$vulnerabilities.high -gt 0) { throw 'High pnpm dependency findings require an explicit time-bounded risk record.' }
  }

  $dotnetAuditText = Get-Content -LiteralPath (Join-Path $reports 'dotnet-audit.log') -Raw
  try { $dotnetAudit = $dotnetAuditText | ConvertFrom-Json }
  catch { throw '.NET dependency audit did not produce parseable JSON.' }
  if ($null -eq $dotnetAudit.projects) { throw '.NET dependency audit did not report scanned projects.' }
  if ([string]$dotnetAudit.parameters -notmatch '(?:^|\s)--include-transitive(?:\s|$)') {
    throw '.NET dependency audit evidence does not include transitive packages.'
  }
  $expectedProjects = @(Get-ChildItem -LiteralPath $root -Recurse -File -Filter '*.csproj' | Where-Object {
    $_.FullName -notmatch '[\\/](bin|obj|node_modules|artifacts)[\\/]'
  } | ForEach-Object { [IO.Path]::GetFullPath($_.FullName) })
  $auditedProjects = @($dotnetAudit.projects | ForEach-Object {
    if ([IO.Path]::IsPathRooted($_.path)) { [IO.Path]::GetFullPath($_.path) }
    else { [IO.Path]::GetFullPath((Join-Path $root $_.path)) }
  })
  foreach ($project in $expectedProjects) {
    if (-not ($auditedProjects | Where-Object { $_.Equals($project, [StringComparison]::OrdinalIgnoreCase) })) {
      throw ".NET dependency audit omitted project: $project"
    }
  }
  if ($dotnetAuditText -match '(?i)"severity"\s*:\s*"critical"') {
    throw 'Critical .NET dependency findings cannot be accepted.'
  }
  if ($dotnetAuditText -match '(?i)"severity"\s*:\s*"high"') {
    throw 'High .NET dependency findings require an explicit time-bounded risk record.'
  }

  $coverage = [ordered]@{
    pnpm_command = 'pnpm audit --json'
    pnpm_dev_dependencies = [int]$pnpmAudit.metadata.devDependencies
    pnpm_total_dependencies = [int]$pnpmAudit.metadata.totalDependencies
    nuget_command = 'dotnet package list --vulnerable --include-transitive --format json'
    nuget_expected_projects = $expectedProjects.Count
    nuget_audited_projects = $auditedProjects.Count
    governance_threshold = 'fail critical; fail high without an explicit time-bounded risk record'
  }
  [IO.File]::WriteAllText(
    (Join-Path $reports 'dependency-audit-coverage.json'),
    (($coverage | ConvertTo-Json -Depth 5).TrimEnd() + "`n"),
    [Text.UTF8Encoding]::new($false))

  Invoke-LoggedStep 'git-whitespace' { Invoke-GitWhitespaceChecks -RepositoryRoot $root -Release:$Release }

  $finalStatus = @(& git -C $root status --porcelain=v1 --untracked-files=all)
  if ($LASTEXITCODE -ne 0) { throw 'Unable to recheck Git source state.' }
  $initialStatusText = $initialStatus -join "`n"
  $finalStatusText = $finalStatus -join "`n"
  if ($initialStatusText -cne $finalStatusText) {
    $statusReport = Join-Path $reports 'unexpected-source-change.log'
    [IO.File]::WriteAllText($statusReport, "BEFORE`n$initialStatusText`n`nAFTER`n$finalStatusText`n", [Text.UTF8Encoding]::new($false))
    throw "Verification changed the intended source tree. See $statusReport"
  }

  Invoke-LoggedStep 'evidence-generation' {
    $arguments = @(
      '-NoProfile', '-File', (Join-Path $root 'tools/new-stage1-evidence.ps1'),
      '-RepositoryRoot', $root,
      '-OutputDirectory', $evidenceRoot
    )
    if ($Release) { $arguments += '-Release' }
    & pwsh @arguments
  }

  Write-Output "`nStage 1 provider-neutral verification passed. Evidence: $evidenceRoot"
  if ($AllowDirty) {
    Write-Warning 'This was an explicitly dirty-tree pre-commit run. Re-run with -Release from the committed clean revision.'
  }
  else {
    Write-Output 'The source tree was clean and remained unchanged during verification.'
  }
}
finally {
  Pop-Location
}
