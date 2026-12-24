using SmartScreenLock.Core.Models;
using SmartScreenLock.Core.Services;

namespace SmartScreenLock.Tests;

public sealed class ExemptionEngineTests
{
    [Theory]
    [InlineData("browser.exe", false, false, false, "browser.exe")]
    [InlineData(null, true, false, false, "摄像头")]
    [InlineData(null, false, true, false, "麦克风")]
    [InlineData(null, false, false, true, "音频")]
    public void FullBlockIncludesReadableCause(string? app, bool camera, bool mic, bool audio, string reason)
    {
        var config = new ExemptionConfig { BlockOnAudioPlaying = true };
        var sample = new ExemptionSnapshot(app, camera, mic, audio);
        var result = ExemptionEngine.Evaluate(config, sample);
        Assert.True(result.BlocksScreen);
        Assert.True(result.BlocksSleep);
        Assert.Contains(reason, result.Reason);
        Assert.Equal(ExemptionEvaluationResult.None, ExemptionEngine.Evaluate(config with
        {
            BlockOnAudioPlaying = false, BlockOnCameraOrMicInUse = false, BlockOnFullscreenApp = false
        }, sample));
    }

    [Fact]
    public void StrongestMatchingRuleWinsRegardlessOfCase()
    {
        var config = new ExemptionConfig
        {
            ProcessWhitelist = [new("python.exe", ExemptionLevel.BlockSleepOnly), new("OBS64.exe", ExemptionLevel.BlockScreenOff)]
        };
        var sample = new ExemptionSnapshot(Cpu: 80, Processes: ["PYTHON.EXE", "obs64.exe"]);
        var result = ExemptionEngine.Evaluate(config, sample);
        Assert.True(result.BlocksScreen);
        Assert.Contains("OBS64.exe", result.Reason);
        var partial = ExemptionEngine.Evaluate(config, sample with { Processes = ["Python.exe"] });
        Assert.Equal(ExemptionLevel.BlockSleepOnly, partial.Level);
        Assert.Contains("python.exe", partial.Reason);
        Assert.Contains("CPU", partial.Reason);
    }

    [Theory]
    [InlineData(25, 500, false)]
    [InlineData(26, 500, true)]
    [InlineData(10, 501, true)]
    public void LoadThresholdsOnlyPreventSleep(double cpu, double network, bool blocked)
    {
        var sample = new ExemptionSnapshot(Audio: true, Cpu: cpu, NetworkKBps: network);
        var result = ExemptionEngine.Evaluate(new(), sample);
        Assert.False(result.BlocksScreen);
        Assert.Equal(blocked, result.BlocksSleep);
        Assert.False(ExemptionEngine.Evaluate(new()
        {
            AllowScreenOffButBlockSleepOnHighCpu = false, AllowScreenOffButBlockSleepOnHighNetwork = false
        }, sample).BlocksSleep);
    }

    [Fact]
    public void RollingAverageRequiresFullWindowAndEvictsOldSamples()
    {
        var window = new LoadWindow();
        Assert.Null(window.Add(1, 100));
        Assert.Null(window.Add(28.5, 0));
        Assert.Equal(100d / 30, window.Add(0.5, 0));
        Assert.Equal(50d / 30, window.Add(0.5, 0));
        Assert.Equal(0, window.Add(0.5, 0));
        Assert.Null(window.Add(35, 100));
    }
}
