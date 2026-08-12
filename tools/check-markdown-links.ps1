param(
  [string]$RepositoryRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $RepositoryRoot).Path
$errors = [System.Collections.Generic.List[string]]::new()
$checked = 0

$markdownFiles = @(& git -C $root ls-files --cached --others --exclude-standard -- '*.md')
if ($LASTEXITCODE -ne 0) {
  throw 'Unable to enumerate Markdown files.'
}

foreach ($relative in $markdownFiles) {
  $fullPath = Join-Path $root $relative
  if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) { continue }
  $content = Get-Content -LiteralPath $fullPath -Raw
  foreach ($match in [regex]::Matches($content, '!?(?:\[[^\]]*\])\((?<target><[^>]+>|[^)\s]+)(?:\s+["''][^"'']*["''])?\)')) {
    $target = $match.Groups['target'].Value.Trim('<', '>')
    if ([string]::IsNullOrWhiteSpace($target) -or $target.StartsWith('#')) { continue }
    if ($target -match '^[A-Za-z][A-Za-z0-9+.-]*:') { continue }

    $pathPart = ($target -split '#', 2)[0]
    $pathPart = [uri]::UnescapeDataString($pathPart)
    if ([string]::IsNullOrWhiteSpace($pathPart)) { continue }

    $resolved = [IO.Path]::GetFullPath((Join-Path (Split-Path -Parent $fullPath) $pathPart))
    $checked++
    if (-not $resolved.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) {
      $errors.Add("Link escapes the repository in ${relative}: $target")
    }
    elseif (-not (Test-Path -LiteralPath $resolved)) {
      $errors.Add("Broken local link in ${relative}: $target")
    }
  }
}

if ($errors.Count -gt 0) {
  $errors | Sort-Object -Unique | ForEach-Object { Write-Error $_ -ErrorAction Continue }
  exit 1
}

Write-Output "Markdown link checks passed for $($markdownFiles.Count) files and $checked local targets."
