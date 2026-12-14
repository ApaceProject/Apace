namespace Apace.BuildplateImporter;

// Templates imported while the Buildplate Launcher (the only event-bus
// "preview" request handler) was not running: their world data was never
// sent for preview generation. The queue is a plain JSON file so it survives
// panel restarts; the panel drains it the next time the Buildplate Launcher
// is (or becomes) online, applying each entry with
// Importer.RegenerateTemplatePreviewAsync. Purely internal bookkeeping —
// nothing about it is surfaced in the UI.
public sealed class PendingPreviewQueue(string path) : FileBackedIdQueue(path);
