using System.Text.Json.Serialization;

namespace Apace.DB.Models.Player.Workshop;

public sealed class SmeltingSlots : IJsonOnDeserialized
{
    public const int CurrentLockRevision = 1;

    public SmeltingSlot[] Slots { get; init; }

    public int LockRevision { get; set; }

    public SmeltingSlots()
    {
        Slots = [new SmeltingSlot(), new SmeltingSlot { Locked = true }, new SmeltingSlot { Locked = true }];
    }

    public void Unlock(int index)
    {
        Slots[index].Locked = false;
        LockRevision = CurrentLockRevision;
    }

    public void OnDeserialized()
    {
        if (LockRevision >= CurrentLockRevision)
        {
            return;
        }

        for (int index = 1; index < Slots.Length; index++)
        {
            if (Slots[index].ActiveJob is null)
            {
                Slots[index].Locked = true;
            }
        }

        LockRevision = CurrentLockRevision;
    }
}
