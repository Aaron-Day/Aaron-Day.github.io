// Runs the REAL localDirectory.js against a fake directory handle. Usage: node localDirectory.spec.mjs <path to localDirectory.js>
//
// No seam is needed: the module sets its private `root` from window.showDirectoryPicker() in grant(), so the fake
// handle goes in through the one door production uses. There is deliberately no indexedDB here, which makes
// remember() throw inside grant(), and grant() must keep the folder anyway.
import { pathToFileURL } from "node:url";
import { resolve } from "node:path";

const target = process.argv[2];
if (!target) { console.error("usage: node localDirectory.spec.mjs <path to localDirectory.js>"); process.exit(2); }

function domError(name) { const e = new Error(name); e.name = name; return e; }

// An in-memory directory. Failures are injected by name. A file with an unclosed, unaborted stream is locked and
// cannot be removed, which is what makes the abort in the script observable.
function fakeDirectory(initial = {}, fail = {}) {
    const files = new Map();
    const locked = new Set();
    const aborted = [];
    const children = new Map();

    const handle = name => ({
        async getFile() {
            if (fail.read === name) throw domError("NotAllowedError");
            return { text: async () => files.get(name) };
        },
        async createWritable() {
            locked.add(name);
            let pending = "";
            return {
                async write(chunk) {
                    if (fail.write === name) throw domError("QuotaExceededError");
                    pending += chunk;
                },
                async close() { files.set(name, pending); locked.delete(name); },
                async abort() { aborted.push(name); locked.delete(name); },
            };
        },
        async move(to) {
            if (fail.move) throw domError("InvalidStateError");
            files.set(to, files.get(name));
            files.delete(name);
        },
    });

    // An initial key with a slash seeds a file inside a child directory, so a case can start with a payload
    // already on disk.
    const childFor = name => {
        if (!children.has(name)) children.set(name, fakeDirectory({}, fail));
        return children.get(name);
    };
    for (const [key, text] of Object.entries(initial)) {
        const slash = key.indexOf("/");
        if (slash < 0) files.set(key, text);
        else childFor(key.slice(0, slash)).seed(key.slice(slash + 1), text);
    }

    const dir = {
        name: "fake-repo",
        async getFileHandle(name, options) {
            if (fail.lookup === name) throw domError("SecurityError");
            if (!files.has(name)) {
                if (!options?.create) throw domError("NotFoundError");
                files.set(name, "");
            }
            return handle(name);
        },
        async removeEntry(name) {
            if (locked.has(name)) throw domError("InvalidModificationError");
            if (!files.delete(name)) throw domError("NotFoundError");
        },

        // A real directory handle rejects a name containing a separator, so the walk has to split the path
        // itself; this fake refuses the same names for the same reason.
        async getDirectoryHandle(name, options) {
            if (fail.directory === name) throw domError("NotAllowedError");
            if (name === "" || name.includes("/") || name === "." || name === "..") throw domError("TypeError");
            if (!children.has(name)) {
                if (!options?.create) throw domError("NotFoundError");
                childFor(name);
            }
            return children.get(name).dir;
        },
    };

    // Child files are reported as "child/name" so a spec can assert on a path without walking the fake.
    const view = () => {
        const all = new Map(files);
        for (const [folder, child] of children)
            for (const [name, text] of child.files()) all.set(`${folder}/${name}`, text);
        return all;
    };

    const folders = () => [...children.keys()];

    return { dir, files: view, folders, aborted, seed: (name, text) => files.set(name, text) };
}

// status() recalls the handle from IndexedDB, so the permission cases install a one-handle fake of it, and remove
// it afterwards so the cases above keep running with no indexedDB at all.
function withStoredHandle(handle, run) {
    globalThis.indexedDB = {
        open() {
            const request = {};
            setTimeout(() => {
                request.result = {
                    close() {},
                    transaction: () => ({
                        objectStore: () => ({
                            get() {
                                const get = {};
                                setTimeout(() => { get.result = handle; get.onsuccess(); }, 0);
                                return get;
                            },
                        }),
                    }),
                };
                request.onsuccess();
            }, 0);
            return request;
        },
    };
    return run().finally(() => { delete globalThis.indexedDB; });
}

// A handle whose permission answers `state`, and which FAILS the case if anything asks to be prompted.
function permissionHandle(state, files = {}) {
    const fake = fakeDirectory(files);
    const prompted = [];
    return {
        prompted,
        files: fake.files,
        dir: {
            ...fake.dir,
            async queryPermission() { return state; },
            async requestPermission() { prompted.push("requestPermission"); return "granted"; },
        },
    };
}

// Forgets the module's root: a picker that is dismissed is the one door that clears it.
async function forgetRoot() {
    globalThis.window = { showDirectoryPicker: async () => { throw domError("AbortError"); } };
    expect(await module.grant(), null, "grant() with a dismissed picker");
}

// The file the script looks for before it writes anything.
const MARKER = "MovieLibrary.slnx";

// Opens a fake as the granted folder. It holds the marker unless a case says it is some other folder, and files()
// leaves the seeded marker out, so that a case lists only what it put there or what the script made.
let module;
async function open(initial, fail, { repository = true } = {}) {
    const fake = fakeDirectory(initial, fail);
    if (repository) {
        fake.seed(MARKER, "");
        const all = fake.files;
        fake.files = () => { const seen = all(); seen.delete(MARKER); return seen; };
    }
    globalThis.window = { showDirectoryPicker: async () => fake.dir };
    const granted = await module.grant();
    if (granted !== "fake-repo") throw new Error(`grant() did not keep the handle despite no indexedDB; it answered ${JSON.stringify(granted)}`);
    return fake;
}

function expect(actual, wanted, what) {
    if (JSON.stringify(actual) !== JSON.stringify(wanted))
        throw new Error(`${what}: expected ${JSON.stringify(wanted)} but got ${JSON.stringify(actual)}`);
}

const cases = [
    ["a target that cannot be read (not absent) stops the write, with no .tmp, no .bak and the target untouched", async () => {
        const { files } = await open({ "s.json": "old" }, { read: "s.json" });
        expect(await module.writeText("s.json", "new"), false, "writeText result");
        expect([...files().keys()], ["s.json"], "files");
        expect(files().get("s.json"), "old", "target");
    }],
    ["a target whose lookup fails with something other than NotFoundError also stops the write", async () => {
        const { files } = await open({ "s.json": "old" }, { lookup: "s.json" });
        expect(await module.writeText("s.json", "new"), false, "writeText result");
        expect([...files().keys()], ["s.json"], "files");
        expect(files().get("s.json"), "old", "target");
    }],
    ["an absent target is written, and no .bak is made", async () => {
        const { files } = await open({}, {});
        expect(await module.writeText("s.json", "new"), true, "writeText result");
        expect([...files().keys()], ["s.json"], "files");
        expect(files().get("s.json"), "new", "target");
    }],
    ["a readable target is backed up to .bak with its old content, and holds the new text", async () => {
        const { files } = await open({ "s.json": "old" }, {});
        expect(await module.writeText("s.json", "new"), true, "writeText result");
        expect(files().get("s.json.bak"), "old", ".bak");
        expect(files().get("s.json"), "new", "target");
        expect(files().has("s.json.tmp"), false, ".tmp left behind");
    }],
    ["a failed temporary write leaves the target unchanged, aborts the stream and removes the .tmp", async () => {
        const { files, aborted } = await open({ "s.json": "old" }, { write: "s.json.tmp" });
        expect(await module.writeText("s.json", "new"), false, "writeText result");
        expect(files().get("s.json"), "old", "target");
        expect(files().has("s.json.tmp"), false, ".tmp left behind");
        expect(aborted, ["s.json.tmp"], "aborted streams");
    }],
    ["a failed rename leaves the target unchanged and no .tmp behind", async () => {
        const { files } = await open({ "s.json": "old" }, { move: true });
        expect(await module.writeText("s.json", "new"), false, "writeText result");
        expect(files().get("s.json"), "old", "target");
        expect(files().has("s.json.tmp"), false, ".tmp left behind");
    }],
    ["status() on a granted handle answers its name and sets the root a later read uses", async () => {
        await forgetRoot();
        const held = permissionHandle("granted", { "s.json": "stored text" });
        globalThis.window = { showDirectoryPicker: async () => { throw new Error("status() must never open the picker"); } };
        await withStoredHandle(held.dir, async () => {
            expect(await module.status(), "fake-repo", "status()");
            expect(await module.readText("s.json"), "stored text", "readText after status()");
        });
        expect(held.prompted, [], "requestPermission calls");
    }],
    ["status() on a handle in the prompt state answers null and never calls requestPermission", async () => {
        await forgetRoot();
        const held = permissionHandle("prompt", { "s.json": "stored text" });
        await withStoredHandle(held.dir, async () => {
            expect(await module.status(), null, "status()");
            expect(await module.readText("s.json"), null, "readText must have no handle after a refused status()");
        });
        expect(held.prompted, [], "requestPermission calls");
    }],
    ["status() with no stored handle answers null", async () => {
        await forgetRoot();
        await withStoredHandle(undefined, async () => {
            expect(await module.status(), null, "status()");
        });
    }],
    ["status() answers null rather than throwing when the stored handle cannot be queried", async () => {
        await forgetRoot();
        const held = permissionHandle("granted");
        held.dir.queryPermission = async () => { throw domError("InvalidStateError"); };
        await withStoredHandle(held.dir, async () => {
            expect(await module.status(), null, "status()");
        });
    }],
    ["a payload is written into a subdirectory that did not exist", async () => {
        const { files } = await open({});
        expect(await module.writePayload("enrich-cache/movies/603.json", "{}"), true, "writePayload result");
        expect(files().get("enrich-cache/movies/603.json"), "{}", "the payload in the subdirectory");
    }],
    ["a payload write leaves NO .bak beside it, even over an existing payload", async () => {
        // Seeded, because with nothing to overwrite there is nothing to back up and the case proves nothing.
        const { files } = await open({ "enrich-cache/movies/603.json": "old" });
        expect(await module.writePayload("enrich-cache/movies/603.json", "{\"new\":1}"), true, "writePayload result");
        expect([...files().keys()].filter(k => k.endsWith(".bak")), [], "backups written into the cache");
        expect(files().get("enrich-cache/movies/603.json"), "{\"new\":1}", "the payload");
    }],
    ["a payload overwrites an existing payload it could not read", async () => {
        // fail.read would stop writeText; a payload has git behind it and no backup to make, so an unreadable
        // previous payload is not a reason to refuse. This is the case that tells the two writes apart.
        const { files } = await open({ "enrich-cache/movies/603.json": "old" }, { read: "603.json" });
        expect(await module.writePayload("enrich-cache/movies/603.json", "{\"new\":1}"), true, "writePayload result");
        expect(files().get("enrich-cache/movies/603.json"), "{\"new\":1}", "the payload");
    }],
    ["a payload write leaves no .tmp behind", async () => {
        const { files } = await open({});
        await module.writePayload("enrich-cache/movies/603.json", "{}");
        expect([...files().keys()], ["enrich-cache/movies/603.json"], "files");
    }],
    ["a failed payload write cleans its .tmp out of the subdirectory", async () => {
        const { files } = await open({ "enrich-cache/movies/603.json": "old" }, { write: "603.json.tmp" });
        expect(await module.writePayload("enrich-cache/movies/603.json", "new"), false, "writePayload result");
        expect([...files().keys()], ["enrich-cache/movies/603.json"], "files");
        expect(files().get("enrich-cache/movies/603.json"), "old", "target");
    }],
    ["a directory that cannot be created fails the write and writes nothing", async () => {
        const { files } = await open({}, { directory: "movies" });
        expect(await module.writePayload("enrich-cache/movies/603.json", "{}"), false, "writePayload result");
        expect(files().size, 0, "files written anyway");
    }],
    ["a path that escapes the granted folder is refused", async () => {
        const { files } = await open({});
        expect(await module.writePayload("../outside.json", "{}"), false, "parent segment");
        expect(await module.writePayload("movies/../../outside.json", "{}"), false, "buried parent segment");
        expect(files().size, 0, "files written outside");
    }],
    ["a payload write with no granted folder answers false", async () => {
        await forgetRoot();
        expect(await module.writePayload("enrich-cache/movies/603.json", "{}"), false, "writePayload result");
    }],
    ["the flat write still refuses a target it could not read", async () => {
        // The regression case for the refactor: writeText's own guard must survive it.
        const { files } = await open({ "s.json": "old" }, { read: "s.json" });
        expect(await module.writeText("s.json", "new"), false, "writeText result");
        expect(files().get("s.json"), "old", "target");
    }],
    ["writeAt backs up an existing file beside it, in the subdirectory, and holds the new text", async () => {
        const { files } = await open({ "data/games.json": "old" });
        expect(await module.writeAt("data/games.json", "new"), true, "writeAt result");
        expect(files().get("data/games.json.bak"), "old", ".bak");
        expect(files().get("data/games.json"), "new", "target");
        expect(files().has("data/games.json.tmp"), false, ".tmp left behind");
    }],
    ["writeAt will not overwrite a file it could not read", async () => {
        const { files } = await open({ "data/games.json": "old" }, { read: "games.json" });
        expect(await module.writeAt("data/games.json", "new"), false, "writeAt result");
        expect([...files().keys()], ["data/games.json"], "files");
        expect(files().get("data/games.json"), "old", "target");
    }],
    ["writeAt leaves the file unchanged when the backup cannot be written", async () => {
        const { files } = await open({ "data/games.json": "old" }, { write: "games.json.bak" });
        expect(await module.writeAt("data/games.json", "new"), false, "writeAt result");
        expect(files().get("data/games.json"), "old", "target");
        expect(files().has("data/games.json.tmp"), false, ".tmp left behind");
    }],
    ["writeAt creates neither a file that is not there nor the directories on the way to it", async () => {
        const { files, folders } = await open({});
        expect(await module.writeAt("src/web/data/games.json", "[]"), false, "writeAt result");
        expect([...files().keys()], [], "files");
        expect(folders(), [], "directories");
    }],
    ["writeAt will not create the file in a directory that exists", async () => {
        const { files } = await open({ "data/other.json": "x" });
        expect(await module.writeAt("data/games.json", "[]"), false, "writeAt result");
        expect([...files().keys()], ["data/other.json"], "files");
    }],
    ["in a folder that is not the repository, writeText writes nothing", async () => {
        const { files } = await open({}, {}, { repository: false });
        expect(await module.writeText("record-store.json", "new"), false, "writeText result");
        expect([...files().keys()], [], "files");
    }],
    ["in a folder that is not the repository, an existing file of the same name is left alone", async () => {
        const { files } = await open({ "record-store.json": "old" }, {}, { repository: false });
        expect(await module.writeText("record-store.json", "new"), false, "writeText result");
        expect([...files().keys()], ["record-store.json"], "files");
        expect(files().get("record-store.json"), "old", "target");
    }],
    ["in a folder that is not the repository, writePayload creates no directory", async () => {
        const { files, folders } = await open({}, {}, { repository: false });
        expect(await module.writePayload("enrich-cache/movies/603.json", "{}"), false, "writePayload result");
        expect([...files().keys()], [], "files");
        expect(folders(), [], "directories");
    }],
    ["in a folder that is not the repository, writeAt leaves even an existing games file alone", async () => {
        const { files } = await open({ "data/games.json": "old" }, {}, { repository: false });
        expect(await module.writeAt("data/games.json", "new"), false, "writeAt result");
        expect([...files().keys()], ["data/games.json"], "files");
        expect(files().get("data/games.json"), "old", "target");
    }],
    ["wrongFolder() names a folder without the marker, and answers null for the repository", async () => {
        await open({}, {}, { repository: false });
        expect(await module.wrongFolder(), "fake-repo", "wrongFolder() elsewhere");
        await open({});
        expect(await module.wrongFolder(), null, "wrongFolder() in the repository");
    }],
    ["a marker that cannot be looked up refuses the write without calling the folder wrong", async () => {
        const { files } = await open({}, { lookup: MARKER });
        expect(await module.writeText("s.json", "new"), false, "writeText result");
        expect(await module.wrongFolder(), null, "wrongFolder()");
        expect([...files().keys()], [], "files");
    }],
    ["wrongFolder() with no granted folder answers null", async () => {
        await forgetRoot();
        expect(await module.wrongFolder(), null, "wrongFolder()");
    }],
    ["writeAt with no granted folder answers false", async () => {
        await forgetRoot();
        expect(await module.writeAt("data/games.json", "[]"), false, "writeAt result");
    }],
];

try {
    module = await import(pathToFileURL(resolve(target)).href);
    for (const [name, run] of cases) {
        await run();
        console.log(`ok - ${name}`);
    }
    console.log(`${cases.length} cases passed`);
} catch (error) {
    console.error(`FAILED - ${error.message}`);
    process.exit(1);
}
