param(
  [string]$RepositoryRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $RepositoryRoot).Path
$errors = [System.Collections.Generic.List[string]]::new()
$schemas = Get-ChildItem -LiteralPath (Join-Path $root 'packages/contracts') -Recurse -File -Filter '*.schema.json' | Sort-Object FullName

if ($schemas.Count -eq 0) {
  $errors.Add('No JSON Schema contracts were found.')
}

foreach ($schemaFile in $schemas) {
  try {
    $schema = Get-Content -LiteralPath $schemaFile.FullName -Raw | ConvertFrom-Json
    if ([string]::IsNullOrWhiteSpace([string]$schema.'$schema')) {
      $errors.Add("Missing `$schema declaration: $($schemaFile.FullName)")
    }
    if ([string]::IsNullOrWhiteSpace([string]$schema.'$id')) {
      $errors.Add("Missing `$id declaration: $($schemaFile.FullName)")
    }
    if ($schema.type -ne 'object') {
      $errors.Add("Contract root must be an object: $($schemaFile.FullName)")
    }
    if ($schema.additionalProperties -ne $false) {
      $errors.Add("Contract must reject undeclared properties: $($schemaFile.FullName)")
    }
  }
  catch {
    $errors.Add("Invalid JSON Schema $($schemaFile.FullName): $($_.Exception.Message)")
  }
}

if ($errors.Count -gt 0) {
  $errors | ForEach-Object { Write-Error $_ -ErrorAction Continue }
  exit 1
}

Write-Output "JSON Schema checks passed for $($schemas.Count) contracts."
