param(
  [string]$RepositoryRoot = (Split-Path -Parent $PSScriptRoot),
  [string]$OutputDirectory = 'artifacts/stage1-ci',
  [switch]$Release
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $RepositoryRoot).Path
Import-Module (Join-Path $root 'tools/ci-safety.psm1') -Force
$output = if ([IO.Path]::IsPathRooted($OutputDirectory)) {
  $OutputDirectory
} else {
  Join-Path $root $OutputDirectory
}
$output = [IO.Path]::GetFullPath($output)
$artifactRoot = Resolve-StrictDescendantPath -Root $root -Candidate (Join-Path $root 'artifacts') -RejectReparsePoints
$output = Resolve-StrictDescendantPath -Root $artifactRoot -Candidate $output -RejectReparsePoints
New-Item -ItemType Directory -Path $output -Force | Out-Null

$status = @(& git -C $root status --porcelain=v1 --untracked-files=all)
if ($LASTEXITCODE -ne 0) { throw 'Unable to inspect Git status.' }
if ($Release -and $status.Count -gt 0) {
  throw 'Release evidence generation is forbidden from a dirty source tree.'
}

function Get-StringSha256([string]$Value) {
  $bytes = [Text.Encoding]::UTF8.GetBytes($Value)
  $hash = [Security.Cryptography.SHA256]::HashData($bytes)
  return [Convert]::ToHexString($hash).ToLowerInvariant()
}

function Write-DeterministicJson([object]$Value, [string]$Path, [int]$Depth = 20) {
  $json = $Value | ConvertTo-Json -Depth $Depth
  [IO.File]::WriteAllText($Path, ($json.TrimEnd() + "`n"), [Text.UTF8Encoding]::new($false))
}

$sourceFiles = @(& git -C $root ls-files --cached --others --exclude-standard) | Sort-Object -Unique
if ($LASTEXITCODE -ne 0) { throw 'Unable to enumerate intended source files.' }
$fileRecords = [System.Collections.Generic.List[object]]::new()
foreach ($relative in $sourceFiles) {
  $fullPath = Join-Path $root $relative
  if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) { continue }
  $bytes = [IO.File]::ReadAllBytes($fullPath)
  $attribute = (& git -C $root check-attr text -- $relative) -join ''
  if ($LASTEXITCODE -ne 0) { throw "Unable to inspect Git text attributes for $relative" }
  $isText = $attribute -notmatch ':\s+(unset|unspecified)$'
  if ($isText) {
    try {
      $text = [Text.UTF8Encoding]::new($false, $true).GetString($bytes)
      $bytes = [Text.UTF8Encoding]::new($false).GetBytes($text.Replace("`r`n", "`n"))
    }
    catch {
      throw "Text-normalized source is not valid UTF-8: $relative"
    }
  }
  $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).ToLowerInvariant()
  $fileRecords.Add([ordered]@{
    path = $relative.Replace('\', '/')
    length = $bytes.Length
    sha256 = $hash
  })
}

$treeInput = ($fileRecords | ForEach-Object { "$($_.path)`0$($_.length)`0$($_.sha256)" }) -join "`n"
$componentRoots = [ordered]@{
  'control-api' = 'services/control-api/'
  'portal' = 'apps/portal/'
  'contracts' = 'packages/contracts/'
  'governance-and-tools' = ''
}
$componentRecords = [System.Collections.Generic.List[object]]::new()
foreach ($entry in $componentRoots.GetEnumerator()) {
  $records = if ($entry.Value) {
    @($fileRecords | Where-Object { $_.path.StartsWith($entry.Value, [StringComparison]::Ordinal) })
  } else {
    @($fileRecords | Where-Object { -not ($_.path.StartsWith('services/control-api/') -or $_.path.StartsWith('apps/portal/') -or $_.path.StartsWith('packages/contracts/')) })
  }
  $input = ($records | ForEach-Object { "$($_.path)`0$($_.length)`0$($_.sha256)" }) -join "`n"
  $componentRecords.Add([ordered]@{
    name = $entry.Key
    file_count = $records.Count
    sha256 = Get-StringSha256 $input
  })
}

$globalConfig = Get-Content -LiteralPath (Join-Path $root 'global.json') -Raw | ConvertFrom-Json
$portalPackage = Get-Content -LiteralPath (Join-Path $root 'apps/portal/package.json') -Raw | ConvertFrom-Json
$head = (& git -C $root rev-parse HEAD).Trim()
$manifest = [ordered]@{
  schema_version = '1.0'
  artifact_type = 'nk-platform-stage1-source-manifest'
  milestone = 'Stage 1 internal pre-production foundation'
  release_eligible = [bool]($Release -and $status.Count -eq 0)
  signed = $false
  provenance_status = 'unsigned; CI identity and signing decision deferred'
  git_head = $head
  source_tree_clean = [bool]($status.Count -eq 0)
  source_tree_sha256 = Get-StringSha256 $treeInput
  toolchain = [ordered]@{
    dotnet_sdk = $globalConfig.sdk.version
    package_manager = $portalPackage.packageManager
    next = $portalPackage.dependencies.next
  }
  components = $componentRecords
  files = $fileRecords
}
Write-DeterministicJson $manifest (Join-Path $output 'artifact-manifest.json') 20

$components = @{}
function Add-Component([string]$Ecosystem, [string]$Name, [string]$Version, [string]$Source) {
  if ([string]::IsNullOrWhiteSpace($Name) -or [string]::IsNullOrWhiteSpace($Version)) { return }
  $key = "$Ecosystem|$Name|$Version"
  if (-not $components.ContainsKey($key)) {
    $purl = if ($Ecosystem -eq 'nuget') {
      "pkg:nuget/$([uri]::EscapeDataString($Name))@$([uri]::EscapeDataString($Version))"
    } elseif ($Name.StartsWith('@') -and $Name.Contains('/')) {
      $parts = $Name.Split('/', 2)
      "pkg:npm/$([uri]::EscapeDataString($parts[0]))/$([uri]::EscapeDataString($parts[1]))@$([uri]::EscapeDataString($Version))"
    } else {
      "pkg:npm/$([uri]::EscapeDataString($Name))@$([uri]::EscapeDataString($Version))"
    }
    $components[$key] = [ordered]@{
      type = 'library'
      group = if ($Name.StartsWith('@') -and $Name.Contains('/')) { $Name.Split('/', 2)[0] } else { '' }
      name = if ($Name.StartsWith('@') -and $Name.Contains('/')) { $Name.Split('/', 2)[1] } else { $Name }
      version = $Version
      purl = $purl
      properties = @([ordered]@{ name = 'nk:lock-source'; value = $Source })
    }
  }
}

Get-ChildItem -LiteralPath $root -Recurse -File -Filter 'packages.lock.json' | Where-Object {
  $_.FullName -notmatch '[\\/](bin|obj|node_modules|artifacts)[\\/]'
} | Sort-Object FullName | ForEach-Object {
  $lockRelative = [IO.Path]::GetRelativePath($root, $_.FullName).Replace('\', '/')
  $lock = Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json
  foreach ($framework in $lock.dependencies.PSObject.Properties) {
    foreach ($package in $framework.Value.PSObject.Properties) {
      Add-Component 'nuget' $package.Name ([string]$package.Value.resolved) $lockRelative
    }
  }
}

$pnpmLockPath = Join-Path $root 'apps/portal/pnpm-lock.yaml'
$pnpmContent = Get-Content -LiteralPath $pnpmLockPath -Raw
$packagesMatch = [regex]::Match($pnpmContent, '(?ms)^packages:\s*\r?\n(?<body>.*?)(?=^snapshots:\s*$)')
if (-not $packagesMatch.Success) { throw 'Unable to parse the pnpm packages section for SBOM generation.' }
foreach ($match in [regex]::Matches($packagesMatch.Groups['body'].Value, "(?m)^  (?<key>'[^']+'|[^\s][^:]*):\s*$")) {
  $key = $match.Groups['key'].Value.Trim("'")
  $separator = $key.LastIndexOf('@')
  if ($separator -le 0 -or $separator -eq $key.Length - 1) { continue }
  Add-Component 'npm' $key.Substring(0, $separator) $key.Substring($separator + 1) 'apps/portal/pnpm-lock.yaml'
}

$sortedComponents = @($components.GetEnumerator() | Sort-Object Key | ForEach-Object { $_.Value })
$sbom = [ordered]@{
  bomFormat = 'CycloneDX'
  specVersion = '1.5'
  version = 1
  metadata = [ordered]@{
    component = [ordered]@{
      type = 'application'
      name = 'nk-platform-stage1'
      version = '0.1.0-internal'
    }
    properties = @(
      [ordered]@{ name = 'nk:scope'; value = 'internal pre-production only' },
      [ordered]@{ name = 'nk:signature-status'; value = 'unsigned' },
      [ordered]@{ name = 'nk:source-tree-sha256'; value = $manifest.source_tree_sha256 }
    )
  }
  components = $sortedComponents
}
Write-DeterministicJson $sbom (Join-Path $output 'sbom.cdx.json') 20

$indexFiles = Get-ChildItem -LiteralPath $output -Recurse -File | Where-Object {
  $_.Name -notin @('evidence-index.json', 'stage1-evidence.zip')
} | Sort-Object FullName
$indexEntries = @($indexFiles | ForEach-Object {
  [ordered]@{
    path = [IO.Path]::GetRelativePath($output, $_.FullName).Replace('\', '/')
    length = $_.Length
    sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
  }
})
$index = [ordered]@{
  schema_version = '1.0'
  package = 'NK Platform Stage 1 verification evidence'
  signed = $false
  source_tree_sha256 = $manifest.source_tree_sha256
  files = $indexEntries
}
Write-DeterministicJson $index (Join-Path $output 'evidence-index.json') 20

$archivePath = Join-Path $output 'stage1-evidence.zip'
$archiveInputs = Get-ChildItem -LiteralPath $output -Force | Where-Object { $_.FullName -ne $archivePath }
Compress-Archive -LiteralPath $archiveInputs.FullName -DestinationPath $archivePath -Force

Write-Output "Generated unsigned Stage 1 manifest, CycloneDX SBOM and evidence package under $output"
if (-not $Release) {
  Write-Warning 'Evidence is pre-commit and unsigned. It is not release provenance.'
}
