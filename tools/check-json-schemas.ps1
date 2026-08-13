[CmdletBinding()]
param(
  [string]$RepositoryRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $RepositoryRoot).Path
$errors = [System.Collections.Generic.List[string]]::new()
$contractsRoot = (Resolve-Path -LiteralPath (Join-Path $root 'packages/contracts')).Path
$schemas = Get-ChildItem -LiteralPath $contractsRoot -Recurse -File -Filter '*.schema.json' | Sort-Object FullName
$supportedFormats = @('date-time', 'uri', 'uuid')
$caseCount = 0

function Get-DeclaredFormats {
  param([object]$Node)

  if ($null -eq $Node) { return }
  if ($Node -is [System.Collections.IEnumerable] -and $Node -isnot [string] -and $Node -isnot [pscustomobject]) {
    foreach ($item in $Node) { Get-DeclaredFormats -Node $item }
    return
  }
  if ($Node -isnot [pscustomobject]) { return }

  foreach ($property in $Node.PSObject.Properties) {
    if ($property.Name -eq 'format') { [string]$property.Value }
    Get-DeclaredFormats -Node $property.Value
  }
}

function Test-CanonicalUuid {
  param([string]$Value)

  $parsed = [Guid]::Empty
  return [Guid]::TryParseExact($Value, 'D', [ref]$parsed) -and
    [string]::Equals($Value, $parsed.ToString('D'), [StringComparison]::Ordinal)
}

function Test-CanonicalDateTime {
  param([string]$Value)

  $parsed = [DateTimeOffset]::MinValue
  $styles = [Globalization.DateTimeStyles]::AssumeUniversal -bor [Globalization.DateTimeStyles]::AdjustToUniversal
  return [DateTimeOffset]::TryParseExact(
    $Value,
    "yyyy-MM-dd'T'HH:mm:ss'Z'",
    [Globalization.CultureInfo]::InvariantCulture,
    $styles,
    [ref]$parsed)
}

function Test-AbsoluteUri {
  param([string]$Value)

  $parsed = $null
  return [Uri]::TryCreate($Value, [UriKind]::Absolute, [ref]$parsed) -and
    $parsed.IsAbsoluteUri -and
    $parsed.IsWellFormedOriginalString()
}

function Test-NormalizedHttpsOrigin {
  param([string]$Value)

  $uri = $null
  if (-not [Uri]::TryCreate($Value, [UriKind]::Absolute, [ref]$uri) -or -not $uri.IsWellFormedOriginalString()) {
    return $false
  }
  if ($uri.Scheme -cne 'https' -or -not $Value.StartsWith('https://', [StringComparison]::Ordinal)) {
    return $false
  }
  if (-not [string]::IsNullOrEmpty($uri.UserInfo) -or
      -not [string]::IsNullOrEmpty($uri.Query) -or
      -not [string]::IsNullOrEmpty($uri.Fragment)) {
    return $false
  }

  $hostText = $null
  switch ($uri.HostNameType) {
    ([UriHostNameType]::IPv4) {
      $address = $null
      if (-not [Net.IPAddress]::TryParse($uri.Host, [ref]$address) -or
          $address.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork) {
        return $false
      }
      $hostText = $address.ToString()
    }
    ([UriHostNameType]::IPv6) {
      $address = $null
      $candidate = $uri.Host.Trim('[', ']')
      if (-not [Net.IPAddress]::TryParse($candidate, [ref]$address) -or
          $address.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetworkV6) {
        return $false
      }
      $hostText = "[$($address.ToString().ToLowerInvariant())]"
    }
    ([UriHostNameType]::Dns) {
      $dnsHost = $uri.IdnHost
      if ($dnsHost.Length -gt 253 -or $dnsHost.EndsWith('.', [StringComparison]::Ordinal) -or
          $dnsHost.Contains('xn--', [StringComparison]::OrdinalIgnoreCase)) {
        return $false
      }
      foreach ($label in $dnsHost.Split('.')) {
        if ($label -cnotmatch '^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$') { return $false }
      }
      $hostText = $dnsHost.ToLowerInvariant()
    }
    default { return $false }
  }

  if ($uri.Port -lt 1 -or $uri.Port -gt 65535) { return $false }
  $canonical = "https://$hostText"
  if (-not $uri.IsDefaultPort) { $canonical += ":$($uri.Port)" }

  # Exact comparison rejects credentials, paths (including '/'), explicit :443,
  # case differences, percent-encoding, trailing dots and non-canonical IP text.
  return [string]::Equals($Value, $canonical, [StringComparison]::Ordinal)
}

function Get-InstanceFormatFailures {
  param(
    [object]$SchemaNode,
    [object]$InstanceNode,
    [string]$Path
  )

  if ($null -eq $SchemaNode -or $SchemaNode -isnot [pscustomobject] -or $InstanceNode -isnot [Text.Json.JsonElement]) { return }

  $formatProperty = $SchemaNode.PSObject.Properties['format']
  if ($null -ne $formatProperty -and $InstanceNode.ValueKind -eq [Text.Json.JsonValueKind]::String) {
    $format = [string]$formatProperty.Value
    $value = $InstanceNode.GetString()
    Write-Verbose "Checking declared $format format at $Path"
    $valid = switch ($format) {
      'uuid' { Test-CanonicalUuid -Value $value }
      'date-time' { Test-CanonicalDateTime -Value $value }
      'uri' {
        $uriValid = Test-AbsoluteUri -Value $value
        $uriKind = $SchemaNode.PSObject.Properties['x-nk-uri-kind']
        if ($uriValid -and $null -ne $uriKind -and [string]$uriKind.Value -eq 'https-origin') {
          $uriValid = Test-NormalizedHttpsOrigin -Value $value
        }
        $uriValid
      }
      default { $false }
    }
    if (-not $valid) {
      Write-Verbose "$Path violates the declared $format format"
      [pscustomobject]@{ Path = $Path; Format = $format }
    }
  }

  $properties = $SchemaNode.PSObject.Properties['properties']
  if ($null -ne $properties -and $InstanceNode.ValueKind -eq [Text.Json.JsonValueKind]::Object) {
    foreach ($propertySchema in $properties.Value.PSObject.Properties) {
      $instanceProperty = [Text.Json.JsonElement]::new()
      if ($InstanceNode.TryGetProperty($propertySchema.Name, [ref]$instanceProperty)) {
        Get-InstanceFormatFailures -SchemaNode $propertySchema.Value -InstanceNode $instanceProperty -Path "$Path.$($propertySchema.Name)"
      }
    }
  }

  $items = $SchemaNode.PSObject.Properties['items']
  if ($null -ne $items -and $InstanceNode.ValueKind -eq [Text.Json.JsonValueKind]::Array) {
    $index = 0
    foreach ($item in $InstanceNode.EnumerateArray()) {
      Get-InstanceFormatFailures -SchemaNode $items.Value -InstanceNode $item -Path "$Path[$index]"
      $index++
    }
  }
}

function Invoke-StructuralValidation {
  param([string]$FixtureText, [string]$SchemaPath)

  try {
    $validatorErrors = @()
    $results = @($FixtureText | Test-Json -SchemaFile $SchemaPath -ErrorVariable +validatorErrors -ErrorAction SilentlyContinue)
  }
  catch {
    throw "JSON Schema validator failed: $($_.Exception.Message)"
  }

  if ($results.Count -ne 1 -or $results[0] -isnot [bool]) {
    throw "JSON Schema validator returned an unsupported result."
  }
  $valid = [bool]$results[0]
  if ($valid -and $validatorErrors.Count -gt 0) {
    throw "JSON Schema validator reported errors for a successful result."
  }
  if (-not $valid) {
    if ($validatorErrors.Count -eq 0) {
      throw "JSON Schema validator returned false without validation diagnostics."
    }
    foreach ($validatorError in $validatorErrors) {
      if (-not $validatorError.FullyQualifiedErrorId.StartsWith('InvalidJsonAgainstSchema', [StringComparison]::Ordinal)) {
        throw "JSON Schema validator produced an unsupported error classification."
      }
    }
  }
  return $valid
}

if ($schemas.Count -eq 0) {
  $errors.Add('No JSON Schema contracts were found.')
}

$schemaDocuments = @{}
foreach ($schemaFile in $schemas) {
  try {
    $schema = Get-Content -LiteralPath $schemaFile.FullName -Raw | ConvertFrom-Json
    $schemaDocuments[$schemaFile.FullName] = $schema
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
    foreach ($format in @(Get-DeclaredFormats -Node $schema | Sort-Object -Unique)) {
      if ($supportedFormats -notcontains $format) {
        $errors.Add("Unsupported declared format '$format': $($schemaFile.FullName)")
      }
    }
  }
  catch {
    $errors.Add("Invalid JSON Schema $($schemaFile.FullName): $($_.Exception.Message)")
  }
}

$entitlementSchemaPath = [IO.Path]::GetFullPath((Join-Path $contractsRoot 'v1/device-entitlement.schema.json'))
$enrolmentResultSchemaPath = [IO.Path]::GetFullPath((Join-Path $contractsRoot 'v1/enrolment-result.schema.json'))
if ($schemaDocuments.ContainsKey($entitlementSchemaPath) -and $schemaDocuments.ContainsKey($enrolmentResultSchemaPath)) {
  $entitlementSchema = $schemaDocuments[$entitlementSchemaPath]
  $embeddedEntitlement = $schemaDocuments[$enrolmentResultSchemaPath].properties.authoritative_entitlement
  $standaloneRequired = @($entitlementSchema.required | Sort-Object)
  $embeddedRequired = @($embeddedEntitlement.required | Sort-Object)
  $standaloneProperties = @($entitlementSchema.properties.PSObject.Properties.Name | Sort-Object)
  $embeddedProperties = @($embeddedEntitlement.properties.PSObject.Properties.Name | Sort-Object)
  if (($standaloneRequired -join "`n") -cne ($embeddedRequired -join "`n") -or
      ($standaloneProperties -join "`n") -cne ($embeddedProperties -join "`n")) {
    $errors.Add('The enrolment result authoritative_entitlement fields have drifted from device-entitlement.schema.json.')
  }

  foreach ($propertyName in $standaloneProperties | Where-Object { $_ -notin @('state', 'modules', 'capabilities') }) {
    $standaloneProperty = $entitlementSchema.properties.PSObject.Properties[$propertyName].Value | ConvertTo-Json -Depth 20 -Compress
    $embeddedProperty = $embeddedEntitlement.properties.PSObject.Properties[$propertyName].Value | ConvertTo-Json -Depth 20 -Compress
    if ($standaloneProperty -cne $embeddedProperty) {
      $errors.Add("Embedded initial entitlement property '$propertyName' has drifted from the standalone entitlement contract.")
    }
  }
  if ($embeddedEntitlement.properties.state.const -ne 'active' -or
      $embeddedEntitlement.properties.modules.minItems -ne 1 -or
      $embeddedEntitlement.properties.capabilities.minItems -ne 1) {
    $errors.Add('The embedded initial entitlement must be active with non-empty modules and capabilities.')
  }
  foreach ($collectionName in @('modules', 'capabilities')) {
    $standaloneCollection = $entitlementSchema.properties.PSObject.Properties[$collectionName].Value
    $embeddedCollection = $embeddedEntitlement.properties.PSObject.Properties[$collectionName].Value
    if ($standaloneCollection.maxItems -ne $embeddedCollection.maxItems -or
        $standaloneCollection.uniqueItems -ne $embeddedCollection.uniqueItems -or
        (@($standaloneCollection.items.enum) -join "`n") -cne (@($embeddedCollection.items.enum) -join "`n")) {
      $errors.Add("Embedded initial entitlement '$collectionName' vocabulary has drifted from the standalone entitlement contract.")
    }
  }
}

$manifestPath = Join-Path $contractsRoot 'fixtures/manifest.json'
if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
  $errors.Add('Contract fixture manifest is missing: packages/contracts/fixtures/manifest.json')
}
else {
  try {
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    if ($manifest.schema_version -ne '1.0') {
      $errors.Add('Unsupported contract fixture manifest version.')
    }

    $fixtureRoot = (Resolve-Path -LiteralPath (Join-Path $contractsRoot 'fixtures')).Path
    $validExpectations = @('schema-valid', 'schema-invalid', 'malformed-json', 'runtime-invalid', 'runtime-restricted')
    $seenCategories = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)

    foreach ($case in @($manifest.cases)) {
      $caseCount++
      if ($validExpectations -notcontains [string]$case.expect) {
        $errors.Add("Unknown fixture expectation '$($case.expect)' for $($case.fixture)")
        continue
      }

      if (-not [string]::IsNullOrWhiteSpace([string]$case.category)) {
        [void]$seenCategories.Add([string]$case.category)
      }
      $fixtureCandidate = [IO.Path]::GetFullPath((Join-Path $fixtureRoot ([string]$case.fixture)))
      $schemaCandidate = [IO.Path]::GetFullPath((Join-Path $contractsRoot ([string]$case.schema)))
      if (-not $fixtureCandidate.StartsWith($fixtureRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        $errors.Add("Fixture path escapes fixture root: $($case.fixture)")
        continue
      }
      if (-not $schemaCandidate.StartsWith($contractsRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        $errors.Add("Schema path escapes contracts root: $($case.schema)")
        continue
      }
      if (-not (Test-Path -LiteralPath $fixtureCandidate -PathType Leaf)) {
        $errors.Add("Fixture does not exist: $($case.fixture)")
        continue
      }
      if (-not (Test-Path -LiteralPath $schemaCandidate -PathType Leaf)) {
        $errors.Add("Fixture schema does not exist: $($case.schema)")
        continue
      }

      $fixtureText = Get-Content -LiteralPath $fixtureCandidate -Raw
      $instance = $null
      $parsed = $false
      try {
        $jsonDocument = [Text.Json.JsonDocument]::Parse($fixtureText)
        $instance = $jsonDocument.RootElement.Clone()
        $jsonDocument.Dispose()
        $parsed = $true
      }
      catch { $parsed = $false }

      if ($case.expect -eq 'malformed-json') {
        if ($parsed) { $errors.Add("Fixture was expected to be malformed JSON: $($case.fixture)") }
        continue
      }
      if (-not $parsed) {
        $errors.Add("Fixture is unexpectedly malformed JSON: $($case.fixture)")
        continue
      }

      try {
        $schemaValid = Invoke-StructuralValidation -FixtureText $fixtureText -SchemaPath $schemaCandidate
      }
      catch {
        $errors.Add("Unable to validate $($case.fixture): $($_.Exception.Message)")
        continue
      }

      $schemaDocument = $schemaDocuments[$schemaCandidate]
      if ($null -eq $schemaDocument) {
        $errors.Add("Parsed schema was unavailable for format assertions: $($case.schema)")
        continue
      }
      $formatFailures = @(Get-InstanceFormatFailures -SchemaNode $schemaDocument -InstanceNode $instance -Path '$')
      $formatsValid = $formatFailures.Count -eq 0
      $contractValid = $schemaValid -and $formatsValid
      Write-Verbose "Fixture $($case.fixture): structural=$schemaValid formats=$formatsValid contract=$contractValid"

      switch ($case.expect) {
        'schema-valid' {
          if (-not $contractValid) { $errors.Add("Positive fixture did not validate: $($case.fixture)") }
        }
        'schema-invalid' {
          if ($contractValid) { $errors.Add("Negative fixture unexpectedly validated: $($case.fixture)") }
          if ([string]::IsNullOrWhiteSpace([string]$case.category)) {
            $errors.Add("Schema-negative fixture has no category: $($case.fixture)")
          }
        }
        'runtime-invalid' {
          if (-not $contractValid) {
            $errors.Add("Runtime-only negative must remain schema/format-valid: $($case.fixture)")
          }
          if ([string]::IsNullOrWhiteSpace([string]$case.category) -or [string]::IsNullOrWhiteSpace([string]$case.runtime_rule)) {
            $errors.Add("Runtime-only negative lacks category/rule: $($case.fixture)")
          }
        }
        'runtime-restricted' {
          if (-not $contractValid) {
            $errors.Add("Runtime-restricted fixture must remain schema/format-valid: $($case.fixture)")
          }
          if ([string]::IsNullOrWhiteSpace([string]$case.category) -or [string]::IsNullOrWhiteSpace([string]$case.runtime_rule)) {
            $errors.Add("Runtime-restricted fixture lacks category/rule: $($case.fixture)")
          }
        }
      }
    }

    $requiredCanaries = @(
      'format-invalid-uuid',
      'format-invalid-date-time-impossible',
      'format-invalid-date-time-noncanonical',
      'format-invalid-uri',
      'origin-http',
      'origin-credentials',
      'origin-path',
      'origin-query',
      'origin-fragment',
      'origin-host',
      'origin-noncanonical',
      'entitlement-active-empty',
      'entitlement-revoked-capability',
      'entitlement-substitution',
      'entitlement-bundle-capability-substitution',
      'entitlement-capability-unsupported'
    )
    foreach ($requiredCanary in $requiredCanaries) {
      if (-not $seenCategories.Contains($requiredCanary)) {
        $errors.Add("Required negative contract canary is missing: $requiredCanary")
      }
    }

    if ($caseCount -lt 25) {
      $errors.Add("Expected at least 25 contract fixture cases; found $caseCount")
    }
  }
  catch {
    $errors.Add("Unable to process contract fixture manifest: $($_.Exception.Message)")
  }
}

if ($errors.Count -gt 0) {
  $errors | ForEach-Object { Write-Error $_ -ErrorAction Continue }
  exit 1
}

Write-Output "JSON Schema checks passed for $($schemas.Count) contracts and $caseCount fixture cases; declared formats were asserted explicitly."
