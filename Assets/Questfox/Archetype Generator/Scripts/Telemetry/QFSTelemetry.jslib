mergeInto(LibraryManager.library, {
    QFS_Telemetry: function(namePtr, propsPtr) {
        try {
            var name = UTF8ToString(namePtr);
            var propsStr = UTF8ToString(propsPtr);
            var props = null;
            if (propsStr && propsStr.length) {
                try { props = JSON.parse(propsStr); } catch (e) {}
            }
            if (window.__tlm && window.__tlm.send) window.__tlm.send(name, props);
        } catch (e) {}
    }
});
