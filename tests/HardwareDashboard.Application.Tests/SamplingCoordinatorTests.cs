using HardwareDashboard.Application;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Tests;

public sealed class SamplingCoordinatorTests
{
    private static readonly DateTimeOffset FixedNow =
        new(2026, 8, 23, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Constructor_DefaultsToOneSecondAndRejectsDuplicateProviders()
    {
        var provider = new SimulatedHardwareProvider();
        var coordinator = new SamplingCoordinator([provider]);

        Assert.Equal(TimeSpan.FromSeconds(1), coordinator.SamplingInterval);
        Assert.Throws<ArgumentException>(() => new SamplingCoordinator([provider, provider]));
    }

    [Fact]
    public async Task CaptureOnce_IsolatesProviderFailureAndContinuesSequence()
    {
        var simulator = new SimulatedHardwareProvider(0, new FixedTimeProvider(FixedNow));
        var coordinator = new SamplingCoordinator(
            [simulator, new FaultingProvider()],
            timeProvider: new FixedTimeProvider(FixedNow));

        var first = await coordinator.CaptureOnceAsync();
        var second = await coordinator.CaptureOnceAsync();

        Assert.Equal(0, first.Sequence);
        Assert.Equal(1, second.Sequence);
        Assert.Equal(13, first.Readings.Count);
        Assert.Equal(2, first.Providers.Count);
        Assert.Equal(
            ProviderHealth.Healthy,
            first.Providers.Single(status => status.ProviderId == SimulatedHardwareProvider.ProviderId).Health);

        var failed = first.Providers.Single(status => status.ProviderId == "faulting");
        Assert.Equal(ProviderHealth.Unavailable, failed.Health);
        Assert.Contains("test failure", failed.Diagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stream_EmitsImmediatelyThenOnConfiguredTicks()
    {
        var coordinator = new SamplingCoordinator(
            [new SimulatedHardwareProvider()],
            TimeSpan.FromMilliseconds(10));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await using var enumerator = coordinator.StreamAsync(timeout.Token).GetAsyncEnumerator();

        Assert.True(await enumerator.MoveNextAsync());
        Assert.Equal(0, enumerator.Current.Sequence);
        Assert.True(await enumerator.MoveNextAsync());
        Assert.Equal(1, enumerator.Current.Sequence);
    }

    [Fact]
    public async Task CaptureOnce_PropagatesCallerCancellation()
    {
        var coordinator = new SamplingCoordinator([new SimulatedHardwareProvider()]);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await coordinator.CaptureOnceAsync(cancellation.Token));
    }

    [Fact]
    public async Task ConcurrentCaptureRequests_DoNotOverlapHardwareProviderCalls()
    {
        var provider = new ConcurrencyDetectingProvider();
        var coordinator = new SamplingCoordinator([provider]);

        await Task.WhenAll(
            coordinator.CaptureOnceAsync().AsTask(),
            coordinator.CaptureOnceAsync().AsTask());

        Assert.Equal(1, provider.MaximumConcurrency);
    }

    private sealed class FaultingProvider : IHardwareProvider
    {
        public string Id => "faulting";

        public string DisplayName => "Faulting provider";

        public ValueTask<HardwareSnapshot> CaptureAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromException<HardwareSnapshot>(new InvalidOperationException("test failure"));
    }

    private sealed class ConcurrencyDetectingProvider : IHardwareProvider
    {
        private int _activeCaptures;
        private int _maximumConcurrency;
        private long _sequence;

        public string Id => "concurrency-test";

        public string DisplayName => "Concurrency test provider";

        public int MaximumConcurrency => Volatile.Read(ref _maximumConcurrency);

        public async ValueTask<HardwareSnapshot> CaptureAsync(
            CancellationToken cancellationToken = default)
        {
            var active = Interlocked.Increment(ref _activeCaptures);
            InterlockedExtensions.Max(ref _maximumConcurrency, active);

            try
            {
                await Task.Delay(20, cancellationToken);
                return new HardwareSnapshot(
                    Interlocked.Increment(ref _sequence) - 1,
                    FixedNow,
                    [],
                    [],
                    [],
                    [new ProviderStatus(Id, DisplayName, ProviderHealth.Healthy)]);
            }
            finally
            {
                Interlocked.Decrement(ref _activeCaptures);
            }
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static class InterlockedExtensions
    {
        public static void Max(ref int location, int value)
        {
            var current = Volatile.Read(ref location);
            while (current < value)
            {
                var observed = Interlocked.CompareExchange(ref location, value, current);
                if (observed == current)
                {
                    return;
                }

                current = observed;
            }
        }
    }
}
