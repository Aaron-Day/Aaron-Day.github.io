# Scripts

## `enrich-local.ps1` — rebuild the catalogue on this machine

```powershell
.\scripts\enrich-local.ps1
```

Run it after making corrections in the editor, then commit what changed under
`src/MovieLibrary.Web/wwwroot/data/`.

### Why it exists

The editor writes corrections to `record-store.json`. Nothing applies them on its
own: `MovieLibrary.Enrich` does. Until it runs, the catalogue the local site serves
is whatever it was when it was last built — so every corrected record still shows as
unmatched, which looks exactly like the corrections not working.

### Who writes the catalogue

**You do, locally.** The deploy workflow enriches as well, but only as a backstop for
anything you missed, and it never commits its catalogue back. That leaves exactly one
writer of `movies.json`, so there is no merge conflict on a 1.4 MB file.

The two halves stay in step through `enrich-cache/`, which CI *does* commit back
(`chore(enrich): grow the TMDB match cache [skip ci]`). When the backstop looks
something up, the response is cached and pushed; your next local run reads it from
there and spends nothing.

### What a run costs

The lookup order is the record store, then the cache, then a TMDB search
([`MoviePipeline`](../src/MovieLibrary.Enrich/Pipeline/MoviePipeline.cs)). A correction
forces its id with no search at all, and anything already cached is free, so a run with
the committed cache warm pays only for details it has never fetched — roughly one
request per newly corrected id.

The ceiling is **40 requests** unless `MAX_REQUESTS_PER_RUN` says otherwise. In that
variable **`0` means unlimited, not none.** Pass a smaller budget with
`-MaxRequests 5` when checking one or two corrections.

### The token

The tool reads `TMDB_TOKEN` from the gitignored `.env` itself. The script never reads,
prints or forwards it, and it must never be passed on a command line — a command line
is visible to every process on the machine and lands in the shell history.
`launchSettings.json` is committed, so the token must not go in a Visual Studio launch
profile either.

### If you would rather not run it

The deployed site already serves the current catalogue. To copy it down instead of
rebuilding it — no token, no requests:

```powershell
'meta.json','movies.json','shows.json' | ForEach-Object { Invoke-WebRequest "https://aaron-day.github.io/data/$_" -OutFile "src\MovieLibrary.Web\wwwroot\data\$_" }
```

### A note on what is committed

The catalogue is derived from TMDB and carries the same terms as
[`enrich-cache/`](../enrich-cache/README.md): non-commercial use, not offered for
redistribution, and not for AI or ML training. It is committed for the same reason the
cache is — a clone that cannot see it cannot run the site — and git keeps every version,
which the cache's five-month refresh does not undo.
