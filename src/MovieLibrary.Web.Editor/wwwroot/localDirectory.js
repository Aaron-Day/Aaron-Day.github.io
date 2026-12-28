// The editor's one piece of JavaScript, because the File System Access API has no .NET surface.
// Nothing here throws across the interop boundary: an exception reaching Blazor surfaces #blazor-error-ui,
// which has an assertive role of its own, and one event must not produce two spoken statements. The handle
// lives in IndexedDB because a directory handle is structured-cloneable and localStorage is not, and
// permission is re-confirmed every session, because a stored handle is not a stored grant.

const DB = "movielibrary-editor";
const STORE = "handles";
const KEY = "root";

function openDb() {
    return new Promise((resolve, reject) => {
        const request = indexedDB.open(DB, 1);
        request.onupgradeneeded = () => request.result.createObjectStore(STORE);
        request.onsuccess = () => resolve(request.result);
        request.onerror = () => reject(request.error);
    });
}

function transact(db, mode, work) {
    return new Promise((resolve, reject) => {
        const request = work(db.transaction(STORE, mode).objectStore(STORE));
        request.onsuccess = () => resolve(request.result);
        request.onerror = () => reject(request.error);
    });
}

async function remember(handle) {
    const db = await openDb();
    try { await transact(db, "readwrite", store => store.put(handle, KEY)); } finally { db.close(); }
}

async function recall() {
    const db = await openDb();
    try { return await transact(db, "readonly", store => store.get(KEY)); } finally { db.close(); }
}

let root = null;

export function supported() {
    return typeof window !== "undefined" && "showDirectoryPicker" in window;
}

export async function grant() {
    if (!supported()) return null;

    try {
        root = await window.showDirectoryPicker({ mode: "readwrite", id: "movielibrary-root" });
    } catch {
        // AbortError when the picker is dismissed, which is an ordinary outcome rather than a failure.
        root = null;
        return null;
    }

    // Remembering the handle is a convenience for next session; having it now is the point. A failed IndexedDB
    // write must not discard a folder the owner has just chosen and granted.
    try { await remember(root); } catch { /* the grant stands for this session; it is just not kept */ }

    return root.name;
}

export async function reconfirm() {
    if (!supported()) return null;

    try {
        const stored = root ?? await recall();
        if (!stored) return null;

        const options = { mode: "readwrite" };
        let state = await stored.queryPermission(options);
        if (state === "prompt") state = await stored.requestPermission(options);
        if (state !== "granted") return null;

        root = stored;
        return stored.name;
    } catch {
        return null;
    }
}

// Query-only twin of reconfirm(), for page load. A picker or a prompt fires on a user gesture and never on load,
// and Chromium rejects requestPermission without transient activation, so reconfirm() on load reports "no
// folder" on every fresh load even with a grant standing. This answers the name only when permission already
// is "granted", sets root so a later read has a handle, and never calls requestPermission or the picker.
export async function status() {
    if (!supported()) return null;

    try {
        const stored = root ?? await recall();
        if (!stored) return null;

        if (await stored.queryPermission({ mode: "readwrite" }) !== "granted") return null;

        root = stored;
        return stored.name;
    } catch {
        return null;
    }
}

// The remembered folder's NAME whatever its permission state, query-only and never a prompt. status() above
// answers null for a handle whose grant has lapsed, which is the ordinary state of every fresh load: a stored
// handle is not a stored grant. This answers the name anyway, so the page can name the folder on the one
// control that can renew it and the owner renews with a click on a browser prompt instead of walking the
// picker back to the same folder. It does NOT set root: nothing may read or write through a handle whose
// permission has not been confirmed.
export async function remembered() {
    if (!supported()) return null;

    try {
        const stored = root ?? await recall();
        return stored ? stored.name : null;
    } catch {
        return null;
    }
}

// Three answers, not two, because "I could not read it" must never look like "it is not there". The first has
// to stop a write; the second is the ordinary state of a repository that has no store yet.
async function peek(dir, name) {
    if (!dir) return { read: false, missing: false };

    try {
        const handle = await dir.getFileHandle(name);
        return { read: true, missing: false, text: await (await handle.getFile()).text() };
    } catch (error) {
        return { read: false, missing: error?.name === "NotFoundError" };
    }
}

// Best effort and silent: a leftover temporary file is untidy rather than harmful, and failing to clear it
// must not turn one failure into two.
async function discard(dir, name) {
    if (!dir) return;

    try { await dir.removeEntry(name); } catch { /* it was already not there, or cannot be removed */ }
}

export async function readText(name) {
    const seen = await peek(root, name);
    return seen.read ? seen.text : null;
}

// Best effort and silent, like discard: a stream that was never closed or aborted can leave its file locked,
// which would make discarding the temporary file fail and can make the next save fail until the page reloads.
async function abort(stream) {
    try { await stream?.abort(); } catch { /* already closed, or cannot be aborted */ }
}

// A file that sits at this repository's root and nowhere else in it.
const MARKER = "MovieLibrary.slnx";

// Is the granted folder the repository? Every write asks first, because a write creates what is not there: in
// the wrong folder it would make a new file, report success and leave the real one untouched. Asked without
// create, so that asking cannot make anything. Three answers: "absent" is the only one that says the folder is
// wrong, and a lookup that failed some other way (a lapsed permission) is "unknown".
//
// THE GUARD IS NOT COMPLETE. A second clone or a worktree of this repository has the marker too, and nothing
// here can tell it from the one the owner meant.
async function marker() {
    if (!root) return "unknown";

    try {
        await root.getFileHandle(MARKER);
        return "present";
    } catch (error) {
        return error?.name === "NotFoundError" ? "absent" : "unknown";
    }
}

// The granted folder's name when it is not the repository, so that a refused write can say so; else null.
export async function wrongFolder() {
    return await marker() === "absent" ? root.name : null;
}

// The owner's corrections: a flat file in the granted root, kept with a backup. The dance is writeIn below,
// which is where every claim about HOW this writes now lives.
export async function writeText(name, text) {
    return await marker() === "present" ? writeIn(root, name, text, true) : false;
}

// The one write dance, performed in whichever directory owns the file, and whole-file and atomic from a
// reader's point of view: the backup first where one is kept, then a temporary file, then a rename over the
// target. The temporary file is created in THAT directory and not in the root, because move(name) renames
// within the file's own directory.
//
// keepBackup is false only for the enrich cache's payloads, which skip the peek as well as the backup: with no
// backup to make, a failed read protects nothing. That costs one thing worth naming: an UNCOMMITTED edit to an
// existing payload is lost by the overwrite, with no .bak and nothing in git to go back to. A payload is
// derived, TMDB will sell it again, and committed payloads are in git -- so this is accepted rather than
// overlooked.
//
// Where a backup IS made it is a copy of the previous CONTENT as text, not of its bytes: Blob.text() decodes
// as UTF-8, which strips a byte-order mark and replaces invalid sequences. For a JSON file this repository
// wrote itself that is harmless, and nothing reads the .bak back programmatically, but it is a property of the
// backup and not a byte-for-byte copy.
async function writeIn(dir, name, text, keepBackup) {
    let open = null;

    try {
        const seen = keepBackup ? await peek(dir, name) : { read: false, missing: true };

        // A read that failed for any reason OTHER than the file being absent stops the write here. Carrying on
        // would overwrite a file we could not copy, and an overwrite with no backup is not reversible, which is
        // the one thing a save must never be. Absence is different: there is nothing to back up and nothing to
        // lose.
        if (!seen.read && !seen.missing) return false;

        if (seen.read) {
            const backup = await dir.getFileHandle(name + ".bak", { create: true });
            open = await backup.createWritable();
            await open.write(seen.text);
            await open.close();
            open = null;
        }

        const temporary = await dir.getFileHandle(name + ".tmp", { create: true });
        open = await temporary.createWritable();
        await open.write(text);
        await open.close();
        open = null;
        await temporary.move(name);
        return true;
    } catch {
        await abort(open);
        await discard(dir, name + ".tmp");
        return false;
    }
}

// Walks the leading segments of a path from the granted root and answers the directory that owns the final
// name. A real directory handle rejects a name containing a separator, "." or "..", so the walk cannot be used
// to leave the granted folder: each segment is handed to the browser, which refuses the ones that would escape.
// Null when any segment cannot be reached or created, which the caller must treat as a refused write.
async function locate(path, create) {
    if (!root) return null;

    const parts = path.split("/");
    const name = parts.pop();
    if (!name) return null;

    let dir = root;
    try {
        for (const part of parts) dir = await dir.getDirectoryHandle(part, { create });
    } catch {
        return null;
    }

    return { dir, name };
}

// The enrich cache's payload write. A nested path, NO backup (the cache is tracked, so git is the one step back,
// and a .bak beside a tracked payload is an untracked file inside a tracked folder -- gitignore covers
// record-store.json.bak by name and every *.tmp, but nothing covers movies/603.json.bak), and the same
// temporary-file-then-rename as above, because a half-written payload makes the next enrich run throw.
export async function writePayload(path, text) {
    if (await marker() !== "present") return false;

    const at = await locate(path, true);
    return at ? writeIn(at.dir, at.name, text, false) : false;
}

// For games.json: the owner's own authored data at a path inside the repository, not a re-fetchable cache
// payload. It KEEPS THE BACKUP, because what cannot be copied is not overwritten: the save would not be
// reversible. It also only REPLACES. The file is committed, so one that is not at this path means the folder or
// the path is wrong, and neither the file nor any directory is created.
export async function writeAt(path, text) {
    if (await marker() !== "present") return false;

    const at = await locate(path, false);
    if (!at) return false;

    try { await at.dir.getFileHandle(at.name); } catch { return false; }

    return writeIn(at.dir, at.name, text, true);
}

export function download(name, text) {
    const url = URL.createObjectURL(new Blob([text], { type: "application/json" }));
    const anchor = document.createElement("a");
    anchor.href = url;
    anchor.download = name;
    anchor.click();
    URL.revokeObjectURL(url);
}
