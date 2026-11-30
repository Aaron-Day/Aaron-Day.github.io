<#
.SYNOPSIS
    Rebuilds the published catalogue on this machine, so a correction can be seen before it is pushed.

.DESCRIPTION
    The editor writes corrections to record-store.json. Nothing applies them: MovieLibrary.Enrich does,
    and until it runs the catalogue in src/MovieLibrary.Web/wwwroot/data/ is whatever it was when it was
    last built. A local site serving a catalogue older than the corrections shows every corrected record
    as unmatched, which looks exactly like the corrections not working.

    WHAT IT COSTS. The lookup order is the record store, then the TMDB cache, then a search. A correction
    forces its id without any search, and anything already in enrich-cache/ costs nothing, so a run with
    the committed cache warm spends a request only on details it has never fetched. The budget is 40
    requests unless MAX_REQUESTS_PER_RUN says otherwise, and 0 there means UNLIMITED, not none.

    THE TOKEN IS NEVER PASSED IN. The tool reads the gitignored .env itself. This script does not read,
    print or forward it, and nothing here may ever be given a token on the command line: a command line is
    visible to every process on the machine and lands in the shell history.

.EXAMPLE
    .\scripts\enrich-local.ps1
    Rebuilds the catalogue, then prints what changed under the data folder.

.EXAMPLE
    .\scripts\enrich-local.ps1 -MaxRequests 5
    The same with a tighter budget, for checking one or two corrections.
#>
[CmdletBinding()]
param(
    # The TMDB request ceiling for this run. Omitted leaves the tool's own default of 40. 0 is UNLIMITED.
    [int] $MaxRequests = -1
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# The repository root, found by walking up to the solution file rather than assuming where it was invoked
# from: the tool resolves .env and its output root relative to the working directory.
$root = $PSScriptRoot
while ($root -and -not (Test-Path (Join-Path $root 'MovieLibrary.slnx'))) { $root = Split-Path $root -Parent }
if (-not $root) { throw 'Could not find MovieLibrary.slnx above this script.' }
Push-Location $root

try {
    if (-not (Test-Path (Join-Path $root '.env'))) {
        throw "No .env in $root. The enrich tool reads TMDB_TOKEN from it. Create it with a TMDB_TOKEN line; it is gitignored."
    }

    if ($MaxRequests -ge 0) { $env:MAX_REQUESTS_PER_RUN = "$MaxRequests" }

    Write-Host 'Enriching the catalogue from the sheet, the record store and the TMDB cache...'
    dotnet run --project src/MovieLibrary.Enrich -c Release
    $code = $LASTEXITCODE

    # The tool exits 0 whenever a catalogue was written, a spent budget included, so this is not a verdict
    # on completeness -- the tool's own summary says whether the budget stopped it.
    if ($code -ne 0) { throw "The enrich tool exited $code. The catalogue was not rewritten." }

    Write-Host ''
    Write-Host 'Catalogue files that changed:'
    git status --short -- src/MovieLibrary.Web/wwwroot/data

    Write-Host ''
    Write-Host 'The data folder is tracked, so commit it to deploy what you just saw:'
    Write-Host '  git add src/MovieLibrary.Web/wwwroot/data && git commit -m "chore(data): rebuild the catalogue"'
}
finally {
    Pop-Location
}
