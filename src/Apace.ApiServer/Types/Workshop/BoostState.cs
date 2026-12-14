namespace Apace.ApiServer.Types.Workshop;

public sealed record BoostState(
    BoostState.TimedRate[] Rates
)
{
    public sealed record TimedRate(
        double Rate,
        string StartTime,
        string? EndTime
    );
}
