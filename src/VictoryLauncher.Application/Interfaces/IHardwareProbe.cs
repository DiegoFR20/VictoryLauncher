using VictoryLauncher.Domain.Models;

namespace VictoryLauncher.Application.Interfaces;

public interface IHardwareProbe
{
    Task<HardwareSnapshot> InspectAsync();
}
