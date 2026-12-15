using BatteryBar.Models;

namespace BatteryBar.Services;

public interface IBatteryProvider
{
    string Name { get; }
    Task<IReadOnlyList<DeviceBatteryInfo>> PollAsync(CancellationToken ct);
}
