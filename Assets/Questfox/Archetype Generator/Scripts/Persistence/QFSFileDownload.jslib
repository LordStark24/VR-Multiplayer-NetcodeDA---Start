mergeInto(LibraryManager.library, {
    QFS_DownloadTextFile: function(fileNamePtr, contentPtr) {
        var fileName = UTF8ToString(fileNamePtr);
        var content = UTF8ToString(contentPtr);
        var blob = new Blob([content], { type: "application/json;charset=utf-8" });
        var url = URL.createObjectURL(blob);
        var anchor = document.createElement("a");
        anchor.href = url;
        anchor.download = fileName;
        document.body.appendChild(anchor);
        anchor.click();
        document.body.removeChild(anchor);
        URL.revokeObjectURL(url);
    },
    QFS_SyncFS: function() {
        if (typeof FS !== 'undefined' && FS.syncfs) {
            FS.syncfs(false, function(err) { if (err) console.warn("[QFS] IDBFS sync error:", err); });
        }
    },
    QFS_PickJsonFile: function(receiverPtr, methodPtr) {
        var receiver = UTF8ToString(receiverPtr);
        var method = UTF8ToString(methodPtr);
        var input = document.createElement('input');
        input.type = 'file';
        input.accept = '.json,application/json';
        input.style.position = 'fixed';
        input.style.top = '-1000px';
        document.body.appendChild(input);
        input.onchange = function(e) {
            var file = e.target.files[0];
            if (file) {
                var reader = new FileReader();
                reader.onload = function(ev) {
                    SendMessage(receiver, method, ev.target.result);
                };
                reader.readAsText(file);
            }
            document.body.removeChild(input);
        };
        input.click();
    }
});
