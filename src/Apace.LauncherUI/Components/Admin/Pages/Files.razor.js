// Files page browser-side requests. Kept as a colocation module (imported from
// Files.razor) so it also loads after in-circuit navigation, unlike inline <script> tags.
// The save/upload POSTs always carry the antiforgery token that was rendered during
// prerendering (same pattern as PasskeySubmit) - they are never sent token-less.

export async function request(url, method, body, token) {
    const init = { method: method, headers: {} };
    if (token) init.headers['X-XSRF-TOKEN'] = token;
    if (body !== null && body !== undefined) {
        init.headers['Content-Type'] = 'application/json';
        init.body = body;
    }
    try {
        const response = await fetch(url, init);
        return { status: response.status, text: await response.text() };
    } catch (err) {
        return { status: 0, text: 'Network error: ' + err };
    }
}

// ---------------------------------------------------------------------------
// Uploads: drag & drop onto the file list plus a click-to-browse fallback.
// The files go straight from the browser to FilesController (raw body, same
// pattern as the patcher page) - never through the Blazor circuit. dotnetRef
// exposes GetUploadUrl() (the /api/files/upload URL of the currently browsed
// directory, resolved fresh at drop/pick time) and OnUploadCompleted(results).
// ---------------------------------------------------------------------------

let _dotnetRef = null;
let _token = null;
let _dragDepth = 0;

export function registerDropzone(dotnetRef, token) {
    _dotnetRef = dotnetRef;
    _token = token;

    const zone = document.getElementById('files-dropzone');
    if (zone) {
        zone.addEventListener('dragenter', onDragEnter);
        zone.addEventListener('dragover', onDragOver);
        zone.addEventListener('dragleave', onDragLeave);
        zone.addEventListener('drop', onDrop);
    }

    const input = document.getElementById('files-upload-input');
    if (input) {
        input.addEventListener('change', () => {
            const picked = Array.from(input.files || []);
            input.value = '';
            sendFiles(picked);
        });
    }
}

export function openFilePicker() {
    document.getElementById('files-upload-input')?.click();
}

function onDragEnter(e) {
    e.preventDefault();
    _dragDepth++;
    e.currentTarget.classList.add('files-drop-hover');
}

function onDragOver(e) {
    e.preventDefault();
}

function onDragLeave(e) {
    _dragDepth = Math.max(0, _dragDepth - 1);
    if (_dragDepth === 0) {
        e.currentTarget.classList.remove('files-drop-hover');
    }
}

function onDrop(e) {
    e.preventDefault();
    _dragDepth = 0;
    e.currentTarget.classList.remove('files-drop-hover');
    if (!_dotnetRef) return;

    const transfer = e.dataTransfer;
    if (!transfer) return;

    // webkitGetAsEntry must be called synchronously (the transfer is neutered right
    // after the event) - it is the only reliable way to skip dropped directories.
    const filePromises = [];
    let entryCount = 0;
    if (transfer.items && transfer.items.length > 0) {
        for (const item of transfer.items) {
            const entry = item.webkitGetAsEntry && item.webkitGetAsEntry();
            if (!entry) continue;
            entryCount++;
            if (entry.isFile) {
                filePromises.push(new Promise(resolve => entry.file(
                    file => resolve(file),
                    () => resolve(null))));
            }
        }
    }

    const send = async () => {
        let files = await Promise.all(filePromises);
        files = files.filter(Boolean);
        if (files.length === 0 && entryCount === 0) {
            files = Array.from(transfer.files || []);
        }
        await sendFiles(files);
    };
    send();
}

async function sendFiles(files) {
    if (!_dotnetRef || !files || files.length === 0) return;

    let url;
    try {
        url = await _dotnetRef.invokeMethodAsync('GetUploadUrl');
    } catch (err) {
        return; // circuit is already gone
    }

    const results = [];
    for (const file of files) {
        results.push(await uploadOne(url, file));
    }

    try {
        await _dotnetRef.invokeMethodAsync('OnUploadCompleted', JSON.stringify(results));
    } catch (err) {
        // circuit is already gone
    }
}

async function uploadOne(url, file) {
    try {
        const response = await fetch(url, {
            method: 'POST',
            headers: {
                'Content-Type': 'application/octet-stream',
                'X-File-Name': encodeURIComponent(file.name),
                ...( _token ? { 'X-XSRF-TOKEN': _token } : {})
            },
            body: file
        });
        const text = await response.text();
        const ok = response.status >= 200 && response.status < 300;

        let overwritten = null;
        try {
            const parsed = JSON.parse(text);
            if (typeof parsed.overwritten === 'boolean') overwritten = parsed.overwritten;
        } catch (err) {
            // non-JSON error body - overwritten stays null
        }

        return { name: file.name, ok: ok, status: response.status, error: ok ? null : shortBody(text), overwritten: overwritten };
    } catch (err) {
        return { name: file.name, ok: false, status: 0, error: 'Network error: ' + err, overwritten: null };
    }
}

function shortBody(text) {
    text = (text || '').trim();
    // BadRequest(string) arrives as a JSON string literal - strip the quotes for display.
    if (text.startsWith('"') && text.endsWith('"')) {
        text = text.slice(1, -1);
    }
    return text.length > 300 ? text.slice(0, 300) + '...' : text;
}
