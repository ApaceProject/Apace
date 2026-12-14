namespace Apace.DB.Models.Player.Workshop;

public sealed record SpeedWindow(
    long StartTime,
    long EndTime,
    int SpeedPercent
);
