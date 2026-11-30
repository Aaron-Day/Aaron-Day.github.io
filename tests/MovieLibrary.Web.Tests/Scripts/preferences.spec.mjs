// Runs the REAL preferences.js against a fake document. Usage: node preferences.spec.mjs <path to preferences.js>
//
// WHAT THIS CATCHES AND THE SOURCE-LEVEL TESTS CANNOT: the module's whole job is four platform calls in
// the right order -- make a Blob, make an object URL, click an anchor that is IN the document, revoke the
// URL afterwards and not before -- and every one of those is an interop call that bUnit answers with a
// no-op. A test that read the file as text would pass on a save() that clicked an anchor it never
// appended, or revoked the URL on the line above the click.
//
// No seam is needed: the module reaches for `document`, `Blob` and `URL` as globals, so the fakes go in
// through the one door production uses.
import { pathToFileURL } from "node:url";
import { resolve } from "node:path";

const target = process.argv[2];
if (!target) { console.error("usage: node preferences.spec.mjs <path to preferences.js>"); process.exit(2); }

// A document with one body, which records what was clicked and what state the clicked node was in AT THE
// MOMENT of the click: whether it was in the document, what it carried, and whether it was hidden. Read
// afterwards, those facts are unobservable -- the module removes the node again.
function fakeDocument() {
    const clicks = [];
    const revoked = [];
    const blobs = [];
    let next = 0;

    const body = {
        children: [],
        appendChild(node) { node.connected = true; body.children.push(node); return node; },
    };

    globalThis.document = {
        createElement(tag) {
            const node = {
                tagName: tag.toUpperCase(),
                style: {},
                connected: false,
                click() {
                    clicks.push({
                        tag: node.tagName,
                        href: node.href,
                        download: node.download,
                        connected: node.connected,
                        display: node.style.display,
                        revokedSoFar: revoked.length,
                    });
                },
                remove() {
                    node.connected = false;
                    body.children = body.children.filter(child => child !== node);
                },
            };
            return node;
        },
        body,
    };

    globalThis.Blob = class {
        constructor(parts, options) { this.parts = parts; this.type = options?.type; }
    };

    globalThis.URL = {
        createObjectURL(blob) { blobs.push(blob); return `blob:fake/${next++}`; },
        revokeObjectURL(url) { revoked.push(url); },
    };

    return { clicks, revoked, blobs, body };
}

function expect(actual, wanted, what) {
    const got = JSON.stringify(actual);
    const should = JSON.stringify(wanted);
    if (got !== should) throw new Error(`${what}: expected ${should}, got ${got}`);
}

// Lets every already-queued macrotask run, which is where the revoke is.
const settle = () => new Promise(done => setTimeout(done, 0));

let module;

const cases = [
    ["save() clicks an anchor that carries the file name and the object URL, and answers true", async () => {
        const dom = fakeDocument();

        expect(module.save("library.json", "{}"), true, "save()");
        expect(dom.clicks.length, 1, "clicks");
        expect(dom.clicks[0].tag, "A", "the clicked element");
        expect(dom.clicks[0].download, "library.json", "the download attribute");
        expect(dom.clicks[0].href, "blob:fake/0", "the href");
    }],
    ["the anchor is IN the document when it is clicked, and hidden while it is there", async () => {
        const dom = fakeDocument();

        module.save("library.json", "{}");

        // Firefox ignores a click on an anchor that is not in the document, so a save() that skipped the
        // append would silently do nothing in one browser and work in the others.
        expect(dom.clicks[0].connected, true, "the anchor was in the document");

        // And it is hidden while it is there: an anchor with no text is a focusable element with no
        // accessible name, in the tab order of a page whose tab order the browser gate counts.
        expect(dom.clicks[0].display, "none", "the anchor's display");
    }],
    ["the anchor is taken out again, so nothing is left in the page", async () => {
        const dom = fakeDocument();

        module.save("library.json", "{}");
        await settle();

        expect(dom.body.children.length, 0, "what is left in the body");
    }],
    ["the blob holds exactly the text it was given, as JSON", async () => {
        const dom = fakeDocument();
        const text = "{\"v\":1,\"films\":{\"807-110\":{\"i\":807,\"fav\":true}}}";

        module.save("library.json", text);

        expect(dom.blobs.length, 1, "blobs made");
        expect(dom.blobs[0].parts, [text], "the blob's content");
        expect(dom.blobs[0].type, "application/json", "the blob's type");
    }],
    ["the object URL is revoked, but not until after the click", async () => {
        const dom = fakeDocument();

        module.save("library.json", "{}");

        // Revoking synchronously races the download the click just started: in some browsers the file
        // arrives empty or not at all. So nothing may have been revoked at the moment of the click, and
        // nothing yet when save() returns.
        expect(dom.clicks[0].revokedSoFar, 0, "URLs revoked before the click");
        expect(dom.revoked, [], "URLs revoked when save() returned");

        await settle();

        expect(dom.revoked, ["blob:fake/0"], "URLs revoked afterwards");
    }],
    ["two saves are two files and two URLs, each revoked", async () => {
        const dom = fakeDocument();

        module.save("one.json", "{\"v\":1}");
        module.save("two.json", "{\"v\":1}");
        await settle();

        expect(dom.clicks.map(c => c.download), ["one.json", "two.json"], "the names");
        expect(dom.clicks.map(c => c.href), ["blob:fake/0", "blob:fake/1"], "the URLs");
        expect(dom.revoked, ["blob:fake/0", "blob:fake/1"], "the revoked URLs");
        expect(dom.body.children.length, 0, "what is left in the body");
    }],
];

try {
    module = await import(pathToFileURL(resolve(target)).href);
    for (const [name, run] of cases) {
        await run();

        // Drained between cases, with THIS case's fakes still installed. The module resolves `URL` when
        // the timer fires rather than when save() returns, so a revoke left pending by one case would
        // otherwise land in the next case's recording -- and the next case would read a revoke it did
        // not cause.
        await settle();
        console.log(`ok - ${name}`);
    }
    console.log(`${cases.length} cases passed`);
} catch (error) {
    console.error(`FAILED - ${error.message}`);
    process.exit(1);
}
