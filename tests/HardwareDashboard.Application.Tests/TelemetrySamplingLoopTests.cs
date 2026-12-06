// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class TelemetrySamplingLoopTests
{
    [Fact]
    public async Task TransientFailure_IsReportedAndNextSampleIsDeliveredInSameSession()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var failure = new InvalidOperationException("transient capture failure");
        var reports = new List<Exception>();
        var delivered = new List<int>();
        var attempt = 0;

        await TelemetrySamplingLoop.RunAsync(
            _ =>
            {
                if (++attempt == 2)
                {
                    throw failure;
                }

                delivered.Add(attempt);
                if (attempt == 3)
                {
                    stop.Cancel();
                }

                return Task.FromResult(TimeSpan.Zero);
            },
            error =>
            {
                reports.Add(error);
                return Task.CompletedTask;
            },
            stop.Token);

        Assert.Equal([1, 3], delivered);
        Assert.Same(failure, Assert.Single(reports));
    }
}
