window.factory = {
    focus(id) {
        const field = document.getElementById(id);
        if (field) {
            field.focus({preventScroll: true});
            if (id === "factory-tsv") field.select();
            field.scrollIntoView({block: "center"});
        }
    },
    download(text) {
        const url = URL.createObjectURL(new Blob([text], {type: "application/json"}));
        const link = document.createElement("a");
        link.href = url;
        link.download = "factory-settings.json";
        link.click();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    }
};
