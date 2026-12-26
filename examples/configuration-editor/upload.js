// A file can be selected without leaving the active editor. Commit its
// change to the draft before InputFile sends the selection to Blazor.
document.addEventListener("change", event => {
    const field = document.activeElement;
    if (event.target.id === "upload" && field?.matches(".workspace section input")) {
        field.blur();
        if (field.isConnected && document.activeElement === document.body) {
            field.focus({ preventScroll: true });
        }
    }
}, true);
