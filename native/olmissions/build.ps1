<#
.SYNOPSIS
Builds the mission plugin olmissions.dll, runs its tests and checks the DLL.

.DESCRIPTION
The one build command of the plugin. It runs these steps and stops at the first step that fails:
 1. Configure an x86 build of native/olmissions with CMake in the build folder.
 2. Build the Release configuration.
 3. Run the CTest entries of the plugin. The retail entries use the game DLLs of OPENLANCER_BASE and
    OPENLANCER_HDE. An entry skips when its variable is not set.
 4. Check the DLL with "python tools/release_check.py plugin": x86 code, the exports CreateInstance and
    DestroyInstance, only imports from KERNEL32.dll, and a version resource.
The script writes only into the build folder. It works in Windows PowerShell 5.1 and in PowerShell 7.
The exit code is 0 when each step passes and 1 when a step fails.

.PARAMETER BuildDir
The build folder. Use a folder outside the repository. CMake makes it when it does not exist.

.PARAMETER Version
The version text of a release, for example 1.0.0-beta.1+abc1234. Without it, the build takes the version of
src/Directory.Build.props, for example 1.0.0-dev. The file version of the DLL is the number part with a fourth part 0.

.EXAMPLE
powershell -NoProfile -ExecutionPolicy Bypass -File native\olmissions\build.ps1 -BuildDir <build folder>
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$BuildDir,
    [string]$Version = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3

# Runs one step. A program can write warnings to stderr, and Windows PowerShell can make error records of these lines.
# So only the exit code tells if the step failed.
function Invoke-Step([string]$Name, [string]$File, [string[]]$Arguments) {
    Write-Host "== $Name"
    Write-Host ("> {0} {1}" -f $File, ($Arguments -join ' '))
    $ErrorActionPreference = 'Continue'
    & $File @Arguments
    $code = $LASTEXITCODE
    if ($code -ne 0) { throw "$Name failed. $File exited with code $code." }
}

function Find-Tool([string]$Name) {
    $command = Get-Command $Name -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $command) { throw "Install $Name, or add it to PATH." }
    return $command.Source
}

try {
    $repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
    $build = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($BuildDir)
    $cmake = Find-Tool 'cmake'
    # The ctest of the same CMake installation.
    $ctest = Join-Path (Split-Path -Parent $cmake) 'ctest.exe'
    if (-not (Test-Path -LiteralPath $ctest -PathType Leaf)) { throw "No ctest.exe next to $cmake." }
    $python = Find-Tool 'python'

    # The version is always given, also when it is empty, so a version of an earlier configure does not stay.
    Invoke-Step 'Configure' $cmake @('-S', $PSScriptRoot, '-B', $build, '-A', 'Win32', "-DOLMISSIONS_VERSION=$Version")
    Invoke-Step 'Build' $cmake @('--build', $build, '--config', 'Release', '--parallel')
    Invoke-Step 'Test' $ctest @('--test-dir', $build, '-C', 'Release', '--output-on-failure')
    # -B: Python writes no cache files into tools.
    Invoke-Step 'DLL check' $python @('-B', (Join-Path $repo 'tools\release_check.py'), 'plugin',
        (Join-Path $build 'Release\olmissions.dll'))
} catch {
    Write-Host "FAIL: $($_.Exception.Message)"
    exit 1
}
Write-Host 'PASS: the build, the tests and the DLL check of olmissions.dll'
exit 0
