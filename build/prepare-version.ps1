param([Parameter(Mandatory=$true)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$base = [version]([IO.File]::ReadAllText((Join-Path $root 'VERSION')).Trim())
if ($base.Build -lt 0 -or $base.Revision -ne -1) { throw 'VERSION doit contenir trois nombres : X.Y.Z.' }
$patch = $base.Build
if ((Test-Path -LiteralPath (Join-Path $root '.git')) -and (Get-Command git -ErrorAction SilentlyContinue)) {
    $shallow = git -C $root rev-parse --is-shallow-repository
    if ($LASTEXITCODE -ne 0) { throw 'Historique Git illisible.' }
    if ($shallow -eq 'true') {
        if ($env:GITHUB_ACTIONS -eq 'true') { throw 'La publication exige un historique Git complet.' }
        Write-Warning 'Clone partiel : compilation avec la version de base. Pour la version exacte, utilisez git fetch --unshallow.'
    } else {
        $anchor = git -C $root log -1 --first-parent --format=%H -- VERSION
        if ($LASTEXITCODE -ne 0) { throw 'Impossible de lire la base de version.' }
        if ($anchor) {
            $distance = git -C $root rev-list --count --first-parent "${anchor}..HEAD"
            if ($LASTEXITCODE -ne 0) { throw 'Impossible de calculer le numero de version.' }
            $patch += [int]$distance
        }
    }
} elseif ($env:GITHUB_ACTIONS -eq 'true') {
    throw 'La publication exige un historique Git complet.'
}
if ([Math]::Max([Math]::Max($base.Major, $base.Minor), $patch) -gt 65534) {
    throw 'La version depasse la limite .NET. Augmentez la serie dans VERSION.'
}
$version = '{0}.{1}.{2}.0' -f $base.Major, $base.Minor, $patch
[void][IO.Directory]::CreateDirectory($OutputDirectory)
$manifest = [xml][IO.File]::ReadAllText((Join-Path $root 'src/app.manifest'))
$manifest.assembly.assemblyIdentity.SetAttribute('version', $version)
$files = @{
    'Version.g.cs' = '[assembly: System.Reflection.AssemblyVersion("' + $version + '")]'
    'app.manifest' = $manifest.OuterXml
}
foreach ($entry in $files.GetEnumerator()) {
    $path = Join-Path $OutputDirectory $entry.Key
    if (!(Test-Path -LiteralPath $path) -or [IO.File]::ReadAllText($path) -cne $entry.Value) {
        [IO.File]::WriteAllText($path, $entry.Value)
    }
}
