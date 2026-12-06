// SPDX-License-Identifier: GPL-3.0-or-later

namespace HardwareDashboard.UI.Services;

internal static class TelemetrySamplingLoop
{
    public static async Task RunAsync(
        Func<CancellationToken, Task<TimeSpan>> sample,
        Func<Exception, Task> reportFailure,
        CancellationToken cancellationToken)
    {
        var consecutiveFailures = 0;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                TimeSpan interval;
                try
                {
                    interval = await sample(cancellationToken).ConfigureAwait(false);
                    consecutiveFailures = 0;
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    if (consecutiveFailures == 0)
                    {
                        await reportFailure(exception).ConfigureAwait(false);
                    }

                    interval = TimeSpan.FromSeconds(Math.Min(30, 1 << consecutiveFailures));
                    consecutiveFailures = Math.Min(5, consecutiveFailures + 1);
                }

                if (interval > TimeSpan.Zero)
                {
                    await Task.Delay(interval, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }
}
