using Apace.Buildplate.Connector.Model;
using Apace.DB.Models.Common;
using Apace.DB.Models.Player;

namespace Apace.ApiServer.Utils;

internal sealed class DiscardInventories
{
    private readonly Dictionary<(string InstanceId, string PlayerId), Session> _sessions = [];

    internal static bool UsesDiscard(BuildplateInstancesManager.InstanceType type)
        => type is BuildplateInstancesManager.InstanceType.PLAY
            or BuildplateInstancesManager.InstanceType.SHARED_BUILD
            or BuildplateInstancesManager.InstanceType.SHARED_PLAY;

    public void Open(string instanceId, string playerId, InventoryResponse initialContents)
    {
        var session = new Session(initialContents);
        lock (_sessions)
        {
            _sessions[(instanceId, playerId)] = session;
        }
    }

    public void Close(string instanceId, string playerId)
    {
        lock (_sessions)
        {
            _sessions.Remove((instanceId, playerId));
        }
    }

    public void CloseInstance(string instanceId)
    {
        lock (_sessions)
        {
            foreach (var key in _sessions.Keys.Where(key => key.InstanceId == instanceId).ToArray())
            {
                _sessions.Remove(key);
            }
        }
    }

    public Session? Get(string instanceId, string playerId)
    {
        lock (_sessions)
        {
            return _sessions.GetValueOrDefault((instanceId, playerId));
        }
    }

    internal sealed class Session
    {
        private readonly Inventory _inventory = new();
        private Hotbar _hotbar = new();

        public Session(InventoryResponse initialContents)
        {
            foreach (InventoryResponse.Item item in initialContents.Items)
            {
                if (item.InstanceId is null)
                {
                    _inventory.AddItems(item.Id, item.Count);
                }
                else
                {
                    _inventory.AddItems(item.Id, [new NonStackableItemInstance(item.InstanceId, item.Wear)]);
                }
            }

            for (int index = 0; index < _hotbar.Items.Length && index < initialContents.Hotbar.Length; index++)
            {
                InventoryResponse.HotbarItem? item = initialContents.Hotbar[index];
                _hotbar.Items[index] = item is { Count: > 0 } ? new Hotbar.Item(item.Id, item.Count, item.InstanceId) : null;
            }

            _hotbar.LimitToInventory(_inventory);
        }

        public InventoryResponse Contents()
        {
            lock (this)
            {
                return BuildplateInstanceRequestHandler.ToInventoryResponse(_inventory, _hotbar);
            }
        }

        public void Add(string itemId, int count, string? instanceId, int wear)
        {
            lock (this)
            {
                if (instanceId is null)
                {
                    _inventory.AddItems(itemId, count);
                }
                else
                {
                    _inventory.AddItems(itemId, [new NonStackableItemInstance(instanceId, wear)]);
                }
            }
        }

        public object Remove(string itemId, int count, string? instanceId)
        {
            lock (this)
            {
                object result = BuildplateInstanceRequestHandler.TakeFromInventory(_inventory, itemId, count, instanceId, out _);
                _hotbar.LimitToInventory(_inventory);
                return result;
            }
        }

        public void UpdateWear(string itemId, string instanceId, int wear)
        {
            lock (this)
            {
                BuildplateInstanceRequestHandler.SetWear(_inventory, itemId, instanceId, wear);
            }
        }

        public void SetHotbar(InventorySetHotbarMessage message)
        {
            lock (this)
            {
                _hotbar = BuildplateInstanceRequestHandler.HotbarFromMessage(_inventory, message);
            }
        }
    }
}
