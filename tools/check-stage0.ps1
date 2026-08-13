$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

$required = @(
  'AGENTS.md', 'SECURITY.md', 'README.md', 'docs/PRODUCT.md',
  'docs/ARCHITECTURE.md', 'docs/THREAT-MODEL.md', 'docs/DATA-MODEL.md',
  'docs/API-CONTRACTS.md', 'docs/TEST-STRATEGY.md', 'docs/ROADMAP.md',
  'docs/STAGE-2.md', 'docs/COMPONENT-REGISTRY.md',
  'packages/contracts/README.md',
  'docs/decisions/0001-monorepo-and-primary-stack.md',
  'docs/decisions/0013-stage2a-device-identity-and-enrolment.md',
  'docs/decisions/0014-modular-capabilities-and-provider-adapters.md',
  'docs/decisions/0015-signed-device-ping-and-replay-boundary.md',
  'docs/decisions/0016-reuse-first-component-governance.md',
  'infra/local/compose.yaml', 'infra/local/.env.example',
  'packages/contracts/v1/job-envelope.schema.json',
  'packages/contracts/v1/enrolment-invitation.schema.json',
  'packages/contracts/v1/enrolment-request.schema.json',
  'packages/contracts/v1/enrolment-result.schema.json',
  'packages/contracts/v1/device-capability-declaration.schema.json',
  'packages/contracts/v1/device-entitlement.schema.json',
  'packages/contracts/v1/device-heartbeat.schema.json',
  'packages/contracts/v1/device-receipt.schema.json',
  'packages/contracts/fixtures/manifest.json'
)

$errors = [System.Collections.Generic.List[string]]::new()
foreach ($relative in $required) {
  if (-not (Test-Path -LiteralPath (Join-Path $root $relative) -PathType Leaf)) {
    $errors.Add("Missing required file: $relative")
  }
}

$requiredPhrases = @(
  @{ File = 'docs/ARCHITECTURE.md'; Text = 'outbound initiated' },
  @{ File = 'docs/THREAT-MODEL.md'; Text = 'Cross-tenant access' },
  @{ File = 'docs/ROADMAP.md'; Text = 'Stage 9' },
  @{ File = 'docs/STAGE-2.md'; Text = 'Do not begin Stage 2B without explicit approval' },
  @{ File = 'docs/ARCHITECTURE.md'; Text = 'device never receives database, Redis or NATS credentials' },
  @{ File = 'docs/COMPONENT-REGISTRY.md'; Text = 'Blocked absent written commercial licence' },
  @{ File = 'AGENTS.md'; Text = 'Generic browser-to-shell execution is forbidden' }
)
foreach ($item in $requiredPhrases) {
  $content = Get-Content -LiteralPath (Join-Path $root $item.File) -Raw
  if ($content -notmatch [regex]::Escape($item.Text)) {
    $errors.Add("Required phrase missing from $($item.File): $($item.Text)")
  }
}

$portConfigFiles = @('infra/local/.env.example')
$localEnvPath = Join-Path $root 'infra/local/.env'
if (Test-Path -LiteralPath $localEnvPath -PathType Leaf) {
  $portConfigFiles += 'infra/local/.env'
}

foreach ($relative in $portConfigFiles) {
  Get-Content -LiteralPath (Join-Path $root $relative) | ForEach-Object {
    if ($_ -match '^\s*(?<name>[A-Z][A-Z0-9_]*_PORT)\s*=\s*(?<value>[^#\s]+)') {
      $port = 0
      if (-not [int]::TryParse($Matches.value, [ref]$port) -or $port -lt 1 -or $port -gt 65535) {
        $errors.Add("Invalid host port in ${relative}: $($Matches.name)=$($Matches.value); expected 1-65535")
      }
    }
  }
}

$composePath = Join-Path $root 'infra/local/compose.yaml'
$composeContent = Get-Content -LiteralPath $composePath -Raw
foreach ($match in [regex]::Matches($composeContent, '(?m)^\s*image:\s*(?<image>[^#\r\n]+)')) {
  $image = $match.Groups['image'].Value.Trim()
  if ($image -notmatch '@sha256:[0-9a-f]{64}$') {
    $errors.Add("Compose image is not pinned to an immutable SHA-256 digest: $image")
  }
}
foreach ($match in [regex]::Matches($composeContent, '\$\{(?<name>[A-Z][A-Z0-9_]*_PORT):-(?<value>\d+)\}')) {
  $port = 0
  if (-not [int]::TryParse($match.Groups['value'].Value, [ref]$port) -or $port -lt 1 -or $port -gt 65535) {
    $errors.Add("Invalid Compose host-port default: $($match.Groups['name'].Value)=$($match.Groups['value'].Value); expected 1-65535")
  }
}

foreach ($match in [regex]::Matches($composeContent, '(?m)^\s*-\s*"(?<binding>[^"]*_PORT[^"]*)"\s*$')) {
  if (-not $match.Groups['binding'].Value.StartsWith('127.0.0.1:')) {
    $errors.Add("Local service port is not loopback-bound: $($match.Groups['binding'].Value)")
  }
}

$operationalExtensions = @('*.cs', '*.csproj', '*.ts', '*.tsx', '*.js', '*.exe', '*.dll', '*.ps1')
$protectedAreas = @('agents', 'gateways', 'services/job-orchestrator')
foreach ($area in $protectedAreas) {
  foreach ($pattern in $operationalExtensions) {
    $found = Get-ChildItem -LiteralPath (Join-Path $root $area) -Recurse -File -Filter $pattern -ErrorAction SilentlyContinue
    foreach ($file in $found) { $errors.Add("Operational code is not allowed in Stage 0: $($file.FullName)") }
  }
}

$repositoryFiles = & git -C $root ls-files --cached --others --exclude-standard
if ($LASTEXITCODE -ne 0) {
  $errors.Add('Unable to enumerate repository files for the secret check.')
  $repositoryFiles = @()
}

$textFiles = $repositoryFiles | ForEach-Object {
  $candidate = Join-Path $root $_
  if ((Test-Path -LiteralPath $candidate -PathType Leaf) -and (Split-Path -Leaf $candidate) -ne '.env.example') {
    Get-Item -LiteralPath $candidate
  }
}
$secretPatterns = @(
  '-----BEGIN (RSA |EC |OPENSSH )?PRIVATE KEY-----',
  '(?i)(password|secret|api[_-]?key)\s*[:=]\s*["'']?(?!REPLACE|example|placeholder)[A-Za-z0-9/+_.-]{16,}'
)
foreach ($file in $textFiles) {
  $content = Get-Content -LiteralPath $file.FullName -Raw -ErrorAction SilentlyContinue
  foreach ($pattern in $secretPatterns) {
    if ($content -match $pattern) { $errors.Add("Possible secret in $($file.FullName)") }
  }
}

Get-ChildItem -LiteralPath (Join-Path $root 'packages/contracts') -Recurse -File -Filter '*.json' | ForEach-Object {
  try { Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json | Out-Null }
  catch { $errors.Add("Invalid JSON: $($_.FullName): $($_.Exception.Message)") }
}

if ($errors.Count -gt 0) {
  $errors | ForEach-Object { Write-Error $_ -ErrorAction Continue }
  exit 1
}

Write-Output 'Stage 0 structural checks passed.'
