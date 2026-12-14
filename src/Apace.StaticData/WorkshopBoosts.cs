using System.Collections.Frozen;

namespace Apace.StaticData;

public static class WorkshopBoosts
{
    public static readonly FrozenSet<string> ItemIds = new[]
    {
        "77103bc4-d7ba-4d1b-8e5e-16e6f61ef2f1",
        "bbc49cb2-7fc3-4a28-896c-53738333e9be",
        "d125871c-11d0-4868-8d0b-fe2d5bf5b0f8",
        "b0633e20-bc3c-4b5f-a0e4-b5b3b20eb38e",
        "cc576bfd-8ad5-4ae2-a05b-75e9a1805593",
        "0dc51b5f-945b-4c24-b0e0-cc3b13a7361a",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
}
