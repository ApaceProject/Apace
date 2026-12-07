using Microsoft.Extensions.Hosting;
using Serilog;

namespace Apace.LauncherUI.Services;

internal sealed class ComponentSupervisor(ServerManager serverManager) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    serverManager.RefreshComponentStatuses(preserveCurrentStatus: true);
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Component status refresh failed");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
