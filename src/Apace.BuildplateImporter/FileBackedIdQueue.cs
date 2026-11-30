namespace Apace.BuildplateImporter;

// A queue of string ids backed by a plain JSON file, so it survives panel
// restarts. Shared by the pending-preview queue (template ids whose world
// data still needs an event-bus "preview" request) and the pending store
// cleanup queue (object ids that could not be deleted yet). Purely internal
// bookkeeping — nothing about it is surfaced in the UI.
public class FileBackedIdQueue
{
    private readonly string _path;
    private readonly object _lock = new();
    private List<string> _ids = [];

    protected FileBackedIdQueue(string path)
    {
        _path = path;
        Load();
    }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _ids.Count;
            }
        }
    }

    public bool IsEmpty
    {
        get
        {
            lock (_lock)
            {
                return _ids.Count == 0;
            }
        }
    }

    // Returns false when the id was already queued.
    public bool Enqueue(string id)
    {
        lock (_lock)
        {
            if (_ids.Contains(id))
            {
                return false;
            }

            _ids.Add(id);
            Save();
            return true;
        }
    }

    // Returns false when none of the ids was new. A file write happens at
    // most once per call, not once per id.
    public bool EnqueueAll(IEnumerable<string> ids)
    {
        lock (_lock)
        {
            bool added = false;

            foreach (string id in ids)
            {
                if (!_ids.Contains(id))
                {
                    _ids.Add(id);
                    added = true;
                }
            }

            if (added)
            {
                Save();
            }

            return added;
        }
    }

    // Returns false when the id was not queued.
    public bool Remove(string id)
    {
        lock (_lock)
        {
            if (!_ids.Remove(id))
            {
                return false;
            }

            Save();
            return true;
        }
    }

    public IReadOnlyList<string> Snapshot()
    {
        lock (_lock)
        {
            return _ids.ToArray();
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return;
            }

            List<string>? ids = System.Text.Json.JsonSerializer.Deserialize<List<string>>(File.ReadAllText(_path));
            if (ids is not null)
            {
                _ids = ids;
            }
        }
        catch
        {
            // A corrupt or unreadable queue file must never take the panel
            // down — start over with an empty queue instead.
            _ids = [];
        }
    }

    private void Save()
    {
        try
        {
            string? dir = Path.GetDirectoryName(Path.GetFullPath(_path));
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(_path, System.Text.Json.JsonSerializer.Serialize(_ids, JsonOptions));
        }
        catch
        {
            // Best-effort persistence: losing the queue on a write error only
            // means the affected entries have to be retried or regenerated.
        }
    }

    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new(System.Text.Json.JsonSerializerDefaults.Web);
}
