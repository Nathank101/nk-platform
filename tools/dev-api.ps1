param(
  [Parameter(Mandatory = $true)]
  [ValidateSet('Migrate', 'Run', 'Test')]
  [string]$Action,

  [string]$ResultsDirectory,

  [ValidateRange(0, 10000)]
  [int]$ExpectedTestCount = 0
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$envPath = Join-Path $root 'infra/local/.env'
if (-not (Test-Path -LiteralPath $envPath -PathType Leaf)) {
  throw 'infra/local/.env is missing. Copy .env.example and replace local-only placeholders first.'
}

$settings = @{}
Get-Content -LiteralPath $envPath | ForEach-Object {
  if ($_ -match '^\s*(?<key>[A-Z][A-Z0-9_]*)=(?<value>.*)$') {
    $settings[$Matches.key] = $Matches.value
  }
}

foreach ($required in @(
  'NK_POSTGRES_DB',
  'NK_POSTGRES_USER',
  'NK_POSTGRES_PASSWORD',
  'NK_POSTGRES_APP_USER',
  'NK_POSTGRES_APP_PASSWORD',
  'NK_POSTGRES_PLATFORM_USER',
  'NK_POSTGRES_PLATFORM_PASSWORD',
  'NK_POSTGRES_AUDIT_USER',
  'NK_POSTGRES_AUDIT_PASSWORD',
  'NK_DATABASE_CONTEXT_CAPABILITY',
  'NK_POSTGRES_PORT'
)) {
  if ([string]::IsNullOrWhiteSpace($settings[$required])) {
    throw "Missing $required in infra/local/.env"
  }
}

$migrationConnection = "Host=127.0.0.1;Port=$($settings.NK_POSTGRES_PORT);Database=$($settings.NK_POSTGRES_DB);Username=$($settings.NK_POSTGRES_USER);Password=$($settings.NK_POSTGRES_PASSWORD);Include Error Detail=false"
$applicationConnection = "Host=127.0.0.1;Port=$($settings.NK_POSTGRES_PORT);Database=$($settings.NK_POSTGRES_DB);Username=$($settings.NK_POSTGRES_APP_USER);Password=$($settings.NK_POSTGRES_APP_PASSWORD);Include Error Detail=false"
$platformConnection = "Host=127.0.0.1;Port=$($settings.NK_POSTGRES_PORT);Database=$($settings.NK_POSTGRES_DB);Username=$($settings.NK_POSTGRES_PLATFORM_USER);Password=$($settings.NK_POSTGRES_PLATFORM_PASSWORD);Include Error Detail=false"
$auditConnection = "Host=127.0.0.1;Port=$($settings.NK_POSTGRES_PORT);Database=$($settings.NK_POSTGRES_DB);Username=$($settings.NK_POSTGRES_AUDIT_USER);Password=$($settings.NK_POSTGRES_AUDIT_PASSWORD);Include Error Detail=false"
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Authentication__Mode = 'Development'
$env:Database__ApplicationConnectionString = $applicationConnection
$env:Database__PlatformConnectionString = $platformConnection
$env:Database__AuditConnectionString = $auditConnection
$env:Database__ContextCapability = $settings.NK_DATABASE_CONTEXT_CAPABILITY
$project = Join-Path $root 'services/control-api/NkPlatform.ControlApi.csproj'

switch ($Action) {
  'Migrate' {
    $env:Database__MigrationConnectionString = $migrationConnection
    & dotnet run --project $project -- migrate --seed
  }
  'Run' {
    Remove-Item Env:Database__MigrationConnectionString -ErrorAction SilentlyContinue
    & dotnet run --project $project
  }
  'Test' {
    Remove-Item Env:Database__MigrationConnectionString -ErrorAction SilentlyContinue
    $env:NK_TEST_DATABASE_ADMIN = $migrationConnection -replace 'Database=[^;]*', 'Database=postgres'
    $arguments = @(
      'test',
      (Join-Path $root 'tests/integration/NkPlatform.ControlApi.IntegrationTests.csproj'),
      '--no-restore'
    )
    if (-not [string]::IsNullOrWhiteSpace($ResultsDirectory)) {
      New-Item -ItemType Directory -Path $ResultsDirectory -Force | Out-Null
      $arguments += @('--results-directory', $ResultsDirectory, '--logger', 'trx;LogFileName=stage1-security.trx')
    }

    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    if ($ExpectedTestCount -gt 0) {
      if ([string]::IsNullOrWhiteSpace($ResultsDirectory)) {
        throw 'ResultsDirectory is required when ExpectedTestCount is set.'
      }
      $trxPath = Join-Path $ResultsDirectory 'stage1-security.trx'
      [xml]$trx = Get-Content -LiteralPath $trxPath -Raw
      $counters = $trx.SelectSingleNode("//*[local-name()='Counters']")
      if ($null -eq $counters) { throw 'The test result does not contain counters.' }
      $total = [int]$counters.total
      $passed = [int]$counters.passed
      $failed = [int]$counters.failed
      if ($total -ne $ExpectedTestCount -or $passed -ne $ExpectedTestCount -or $failed -ne 0) {
        throw "Expected exactly $ExpectedTestCount passing security tests; total=$total passed=$passed failed=$failed."
      }
      Write-Output "Verified exactly $ExpectedTestCount passing Stage 1 security integration tests."
    }
  }
}

exit $LASTEXITCODE
