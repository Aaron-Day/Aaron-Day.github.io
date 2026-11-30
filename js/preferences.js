// THE ONE THING THE LISTS PAGE CANNOT DO IN C#: hand the browser a file to keep.
//
// There is no server, so an export cannot be a URL the browser fetches: the bytes exist only in the tab.
// The platform's way to give a tab's own bytes to the file system is a Blob, an object URL and a click on
// an anchor that carries `download`, and none of the three has a .NET surface in a standalone WebAssembly
// app. So this module exists, it holds exactly this, and the page's button stays a <button>.
//
// WHY NOT AN <a download> IN THE MARKUP, with a data URL for an href. Three reasons, and the first is the
// one that settles it: the href would be the whole document encoded, rebuilt on every render, and a
// screen reader that reads a link's URL would read kilobytes of base64. Safari also ignores `download` on
// a data URL and navigates to it instead, which would replace the library with a page of JSON; and a link
// is a navigation to a reader, where saving a copy of his own data is an action.

/**
 * Hands `text` to the browser as a file named `name`. Returns true when the click was dispatched.
 */
export function save(name, text) {
    const url = URL.createObjectURL(new Blob([text], { type: "application/json" }));
    const link = document.createElement("a");

    link.href = url;
    link.download = name;

    // IN THE DOCUMENT FOR THE CLICK AND OUT AGAIN. Firefox ignores a click on an anchor that is not in the
    // document, and an anchor LEFT there would be a focusable element with no accessible name sitting in
    // the tab order of a page whose tab order the browser gate counts.
    link.style.display = "none";
    document.body.appendChild(link);
    link.click();
    link.remove();

    // Revoked on the next turn of the event loop and not now: revoking synchronously races the download
    // the click just started, and in some browsers the file arrives empty or not at all.
    setTimeout(() => URL.revokeObjectURL(url), 0);

    return true;
}
