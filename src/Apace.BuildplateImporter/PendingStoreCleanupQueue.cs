namespace Apace.BuildplateImporter;

// Object store object ids that could not be cleaned up while the object store
// was offline or unreachable (buildplate deletions delete their objects
// straight from the volume then, but an id that is not in the volume either —
// e.g. a store running with a different data directory — can only be deleted
// through the protocol). The queue is a plain JSON file so it survives panel
// restarts; it is drained (protocol DEL) whenever the object store is (or
// becomes) online. Purely internal bookkeeping — nothing about it is
// surfaced in the UI.
public sealed class PendingStoreCleanupQueue(string path) : FileBackedIdQueue(path);
