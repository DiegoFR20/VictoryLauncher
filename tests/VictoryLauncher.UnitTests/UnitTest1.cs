using VictoryLauncher.Application;
using VictoryLauncher.Domain.Models;

namespace VictoryLauncher.UnitTests;

public class SettingsAndProgressTests
{
    [Theory]
    [InlineData("PROGRESS 0/27863", 0)]
    [InlineData("PROGRESS 27863/27863", 100)]
    [InlineData("pipelines: 10/20", 50)]
    [InlineData("INFO Pipelines compiled 3 / 4 done", 75)]
    [InlineData("pipelines 0/10", 0)]
    public void ParsesExplicitStageTotals(string line, int percent) =>
        Assert.Equal(percent, WarmProgress.Parse(line)!.Value.Percent);

    [Theory]
    [InlineData("Shaders: 1/2")]
    [InlineData("Pipelines 9/0")]
    [InlineData("Pipelines 9/8")]
    [InlineData("Pipelines 1/8,000")]
    [InlineData("PROGRESS 64/0")]
    [InlineData("PROGRESS 64/27")]
    [InlineData("WARN PROGRESS 64/27863")]
    [InlineData("PROGRESS 64/27863 invalid")]
    [InlineData("Progress: 99%")]
    public void UnknownProgressStaysUnknown(string line) => Assert.Null(WarmProgress.Parse(line));

    [Theory]
    [InlineData("4K", 60, 1)]
    [InlineData("1920x1080", -1, 1)]
    [InlineData("1920x1080", 60, double.NaN)]
    [InlineData("1920x1080", 60, 0)]
    public void InvalidGraphicsRejected(string resolution, int fps, double scale)
    {
        var settings = new GameSettings { Resolution = resolution, FrameRate = fps, UpscalerScale = scale };
        Assert.Throws<InvalidDataException>(settings.Validate);
    }

    [Fact]
    public void EstimateRequiresSustainedProgressAndResetsWhenPhaseChanges()
    {
        var rate = new WarmRate();
        rate.Observe(new(10, 100), TimeSpan.Zero);
        rate.Observe(new(30, 100), TimeSpan.FromSeconds(2));
        Assert.Null(rate.Estimate(TimeSpan.FromSeconds(2)));
        rate.Observe(new(60, 100), TimeSpan.FromSeconds(5));
        var estimate = rate.Estimate(TimeSpan.FromSeconds(5))!.Value;
        Assert.Equal(10, estimate.PerSecond);
        Assert.Equal(TimeSpan.FromSeconds(4), estimate.Remaining);
        Assert.Null(rate.Estimate(TimeSpan.FromSeconds(21)));
        rate.Observe(new(1, 200), TimeSpan.FromSeconds(22));
        Assert.Null(rate.Estimate(TimeSpan.FromSeconds(22)));
    }

    [Theory]
    [InlineData("[WARN] cache", "Warning")]
    [InlineData("12:30:45 [fatal] unavailable", "Error")]
    [InlineData("INFO: no error reported", "Info")]
    [InlineData("debug data", "Debug")]
    [InlineData("pipelines: 1/8", "Other")]
    public void IdentifiesLogMarkers(string text, string level) =>
        Assert.Equal(level, DiagnosticText.Level(text));
}
