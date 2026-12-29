<#
Builds a release from master:
  1. builds the Release configuration into bin\Release
  2. copies it to bin\Phidgets2Prosim (only what the build made: no config.yaml, an empty Logs folder, no leftovers)
  3. zips that folder as bin\Phidgets2Prosim_v<version>.zip

The version comes from Properties\AssemblyInfo.cs. Nothing is committed, tagged or pushed.
Run make-release.cmd (double-click it, or from a terminal).

  -Force      replace the zip when this version already has one
  -AnyBranch  try it out from another branch, or with changes that are not committed
#>
param([switch]$Force, [switch]$AnyBranch)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$name = 'Phidgets2Prosim'
$project = Join-Path $root "$name.csproj"
$bin = Join-Path $root 'bin'
$release = Join-Path $bin 'Release'
$target = Join-Path $bin $name

function Write-Step($text) { Write-Host "`n== $text" -ForegroundColor Cyan }
function Invoke-MSBuild {
    & $msbuild $project "-p:SolutionDir=$root\" -nologo -v:minimal @args
    if ($LASTEXITCODE -ne 0) { throw 'The build failed (see above). If the app is running from bin\Release, close it first.' }
}

try {
    # -- Is this what should be released?
    Write-Step 'Checking the source'
    $branch = (& git -C $root rev-parse --abbrev-ref HEAD)
    if ($LASTEXITCODE -ne 0) { throw 'git did not work here.' }
    if ($AnyBranch) { Write-Warning "Trial build from '$branch': do not publish it." }
    else {
        if ($branch -ne 'master') { throw "You are on '$branch'. Switch to master first: git checkout master" }
        if (& git -C $root status --porcelain --untracked-files=no) { throw 'There are changes that are not committed. Commit or stash them first.' }
        & git -C $root fetch --quiet origin master
        if ($LASTEXITCODE -ne 0) { throw 'Could not check master on GitHub (git fetch failed).' }
        $behind = [int](& git -C $root rev-list --count HEAD..origin/master)
        $ahead = [int](& git -C $root rev-list --count origin/master..HEAD)
        if ($behind -gt 0) { throw "master is $behind commit(s) behind GitHub. Update it first: git pull" }
        if ($ahead -gt 0) { throw "master has $ahead commit(s) that are not on GitHub. Push them first: git push" }
    }

    $info = Get-Content (Join-Path $root 'Properties\AssemblyInfo.cs') -Raw
    if ($info -notmatch '(?m)^\[assembly: AssemblyFileVersion\("(\d+\.\d+\.\d+)(\.\d+)?"\)\]') { throw 'No version found in Properties\AssemblyInfo.cs.' }
    $version = $Matches[1]
    $label = Get-Content (Join-Path $root 'Form1.Designer.cs') -Raw
    if ($label -notmatch 'Text = "v(\d+\.\d+\.\d+)"') { throw 'No version label found in Form1.Designer.cs.' }
    if ($Matches[1] -ne $version) { throw "The versions differ: $version in AssemblyInfo.cs, $($Matches[1]) in the sidebar (Form1.Designer.cs)." }

    $zip = Join-Path $bin "${name}_v$version.zip"
    if ((Test-Path $zip) -and -not $Force) { throw "$zip already exists. Update the version, or replace the zip with: make-release.cmd -Force" }
    Write-Host "Version $version, branch $branch, commit $(& git -C $root rev-parse --short HEAD)"

    # -- Build
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (-not (Test-Path $vswhere)) { throw 'Visual Studio was not found.' }
    $msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
    if (-not $msbuild) { throw 'MSBuild was not found in Visual Studio.' }

    Write-Step 'Restoring the NuGet packages'
    Invoke-MSBuild '-t:Restore' '-p:RestorePackagesConfig=true'
    Write-Step 'Building Release'
    Invoke-MSBuild '-t:Rebuild' '-p:Configuration=Release' '-p:Platform=AnyCPU'

    $built = (Get-Item (Join-Path $release "$name.exe")).VersionInfo.FileVersion
    if ($built -ne "$version.0") { throw "The built app says version $built instead of $version.0." }

    # -- What the build made, relative to bin\Release
    $list = Join-Path $root "obj\Release\$name.csproj.FileListAbsolute.txt"
    $files = @(Get-Content $list | Where-Object { $_.StartsWith("$release\", 'OrdinalIgnoreCase') } |
        ForEach-Object { $_.Substring($release.Length + 1) } | Sort-Object -Unique)
    foreach ($needed in "$name.exe", 'Phidget22.NET.dll', 'ProSimSDK.dll', 'YamlDotNet.dll', 'runtimes\win-x64\native\phidget22.dll', 'manual\README.md') {
        if ($files -notcontains $needed) { throw "The build did not make $needed." }
    }

    # -- Copy
    Write-Step "Copying to bin\$name"
    if (Test-Path $target) {
        # Someone may have run the app from there: a folder with anything else in it (config.yaml, logs) is kept
        $own = @(Get-ChildItem $target -Recurse -File | Where-Object { $files -notcontains $_.FullName.Substring($target.Length + 1) })
        if ($own.Count -gt 0) {
            $kept = "${name}_old_$(Get-Date -Format 'yyyyMMdd_HHmmss')"
            Rename-Item $target $kept
            Write-Warning "bin\$name had other files in it ($($own[0].Name)...): kept as bin\$kept"
        }
        else { Remove-Item $target -Recurse -Force }
    }
    foreach ($f in $files) {
        $to = Join-Path $target $f
        New-Item -ItemType Directory -Force (Split-Path $to) | Out-Null
        Copy-Item (Join-Path $release $f) $to
    }
    New-Item -ItemType Directory -Force (Join-Path $target 'Logs') | Out-Null   # empty: the app writes its logs there

    # -- Zip (by hand: Compress-Archive in Windows PowerShell writes \ in the names, which other unzip tools get wrong)
    Write-Step "Zipping"
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $temp = "$zip.tmp"
    if (Test-Path $temp) { Remove-Item $temp }
    $archive = [IO.Compression.ZipFile]::Open($temp, 'Create')
    try {
        foreach ($f in $files) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $target $f), "$name/" + $f.Replace('\', '/'), 'Optimal')
        }
        [void]$archive.CreateEntry("$name/Logs/")
    }
    finally { $archive.Dispose() }

    # Nobody's own settings or logs may go out with it
    $archive = [IO.Compression.ZipFile]::OpenRead($temp)
    try { $private = @($archive.Entries | Where-Object { $_.FullName -match '/config\.yaml|/Logs/.|\.log$' }) }
    finally { $archive.Dispose() }
    if ($private.Count -gt 0) { Remove-Item $temp; throw "The release would contain $($private[0].FullName)." }
    Move-Item $temp $zip -Force

    Write-Host "`nDone: $zip ($($files.Count) files, $([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)" -ForegroundColor Green
}
catch {
    Write-Host "`nNo release made: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
