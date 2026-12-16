namespace Apace.DB.Models.Player;

public sealed class Profile
{
    public int Health { get; set; }
    public int Experience { get; set; }
    public int Level { get; set; }
    public Rubies Rubies { get; set; }

    /// <summary>
    /// The player's last known latitude - where their tappables-around-me
    /// poll last placed them (guarded: only a real move or an idle minute
    /// rewrites it). Null until the first poll. The panel reads it to spawn
    /// a tappable next to the player.
    /// </summary>
    public double? LastLat { get; set; }

    /// <summary>The player's last known longitude; null until the first poll.</summary>
    public double? LastLon { get; set; }

    /// <summary>When <see cref="LastLat"/>/<see cref="LastLon"/> were stored (epoch ms); null until the first poll.</summary>
    public long? LastLocationAt { get; set; }

    public Profile()
    {
        Health = 20;
        Experience = 0;
        Level = 1;
        Rubies = new Rubies();
    }
}
