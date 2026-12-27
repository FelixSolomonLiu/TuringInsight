using System.Collections.ObjectModel;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

/// <summary>
/// Produces a merged, resilient stream of read-only hardware snapshots.
/// A failed provider is represented as unavailable and does not terminate the stream.
/// </summary>
public sealed class SamplingCoordinator
{
    private readonly ReadOnlyCollection<IHardwareProvider> _providers;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _captureGate = new(1, 1);
    private readonly TimeSpan _providerDeadline;
    private static readonly TimeSpan ProviderDeadline = TimeSpan.FromSeconds(2);
    private readonly ConcurrentDictionary<string, Task<ProviderCapture>> _pendingCaptures = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CachedProviderSnapshot> _lastSuccessfulCaptures =
        new(StringComparer.Ordinal);
    private long _sequence = -1;

    public SamplingCoordinator(
        IEnumerable<IHardwareProvider> providers,
        TimeSpan? samplingInterval = null,
        TimeProvider? timeProvider = null)
        : this(providers, samplingInterval, timeProvider, ProviderDeadline)
    {
    }

    internal SamplingCoordinator(
        IEnumerable<IHardwareProvider> providers,
        TimeSpan? samplingInterval,
        TimeProvider? timeProvider,
        TimeSpan providerDeadline)
    {
        ArgumentNullException.ThrowIfNull(providers);

        var providerArray = providers.ToArray();
        if (providerArray.Length == 0)
        {
            throw new ArgumentException("At least one hardware provider is required.", nameof(providers));
        }

        if (providerArray.Any(static provider => provider is null))
        {
            throw new ArgumentException("Providers cannot contain null elements.", nameof(providers));
        }

        foreach (var provider in providerArray)
        {
            // Reuse the domain invariant here so a fallback status can always be emitted safely.
            _ = new ProviderStatus(provider.Id, provider.DisplayName, ProviderHealth.Healthy);
        }

        var duplicateProviderId = providerArray
            .GroupBy(provider => provider.Id, StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1)?.Key;

        if (duplicateProviderId is not null)
        {
            throw new ArgumentException(
                $"Duplicate provider identifier '{duplicateProviderId}'.",
                nameof(providers));
        }

        var interval = samplingInterval ?? DefaultSamplingInterval;
        if (interval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(samplingInterval),
                interval,
                "Sampling interval must be positive.");
        }

        Array.Sort(providerArray, static (left, right) => StringComparer.Ordinal.Compare(left.Id, right.Id));
        _providers = Array.AsReadOnly(providerArray);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _providerDeadline = providerDeadline > TimeSpan.Zero ? providerDeadline : ProviderDeadline;
        SamplingInterval = interval;
    }

    public static TimeSpan DefaultSamplingInterval { get; } = TimeSpan.FromSeconds(1);

    public TimeSpan SamplingInterval { get; }

    public IReadOnlyList<IHardwareProvider> Providers => _providers;

    public async ValueTask<HardwareSnapshot> CaptureOnceAsync(
        CancellationToken cancellationToken = default)
    {
        await _captureGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var captureTasks = _providers
                .Select(provider => CaptureProviderAsync(provider, cancellationToken))
                .ToArray();
            var captures = await Task.WhenAll(captureTasks).ConfigureAwait(false);

            var devices = new List<HardwareDevice>();
            var sensors = new List<SensorDescriptor>();
            var readings = new List<SensorReading>();
            var statuses = new List<ProviderStatus>();
            var providerIds = new HashSet<string>(StringComparer.Ordinal);
            var deviceIds = new HashSet<string>(StringComparer.Ordinal);
            var sensorIds = new HashSet<string>(StringComparer.Ordinal);

            foreach (var capture in captures)
            {
                if (capture.Error is not null)
                {
                    AddFailureStatus(statuses, providerIds, capture.Provider, Describe(capture.Error));
                    continue;
                }

                var snapshot = capture.Snapshot!;
                if (snapshot.Providers.Count != 1 ||
                    !string.Equals(
                        snapshot.Providers[0].ProviderId,
                        capture.Provider.Id,
                        StringComparison.Ordinal))
                {
                    AddFailureStatus(
                        statuses,
                        providerIds,
                        capture.Provider,
                        "Provider snapshots must contain exactly one matching provider status.");
                    continue;
                }

                var collision = FindCollision(snapshot, providerIds, deviceIds, sensorIds);
                if (collision is not null)
                {
                    AddFailureStatus(statuses, providerIds, capture.Provider, collision);
                    continue;
                }

                statuses.AddRange(snapshot.Providers);
                devices.AddRange(snapshot.Devices);
                sensors.AddRange(snapshot.Sensors);
                readings.AddRange(snapshot.Readings);

                providerIds.UnionWith(snapshot.Providers.Select(status => status.ProviderId));
                deviceIds.UnionWith(snapshot.Devices.Select(device => device.Id));
                sensorIds.UnionWith(snapshot.Sensors.Select(sensor => sensor.Id));
            }

            var capturedAt = _timeProvider.GetUtcNow();
            var normalizedReadings = TelemetrySnapshotNormalizer.NormalizeReadings(
                sensors,
                readings,
                capturedAt,
                SamplingInterval);
            var sequence = Interlocked.Increment(ref _sequence);
            return new HardwareSnapshot(
                sequence,
                capturedAt,
                devices,
                sensors,
                normalizedReadings,
                statuses);
        }
        finally
        {
            _captureGate.Release();
        }
    }

    public async IAsyncEnumerable<HardwareSnapshot> StreamAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        yield return await CaptureOnceAsync(cancellationToken).ConfigureAwait(false);

        using var timer = new PeriodicTimer(SamplingInterval, _timeProvider);
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return await CaptureOnceAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<ProviderCapture> CaptureProviderAsync(
        IHardwareProvider provider,
        CancellationToken cancellationToken)
    {
        if (_pendingCaptures.TryGetValue(provider.Id, out var previous))
        {
            if (!previous.IsCompleted)
            {
                return ProviderTimedOut(provider, "Previous provider capture is still running.");
            }

            // A result that arrived after its deadline must not be accepted on a later tick.
            _pendingCaptures.TryRemove(provider.Id, out _);
        }

        var collectedAt = _timeProvider.GetUtcNow();
        var minimumInterval = TelemetrySamplingCadence.GetMinimumCollectionInterval(
            provider.Id,
            SamplingInterval);
        if (_lastSuccessfulCaptures.TryGetValue(provider.Id, out var cached) &&
            collectedAt >= cached.CollectedAt &&
            collectedAt - cached.CollectedAt < minimumInterval)
        {
            return new ProviderCapture(provider, cached.Snapshot, null);
        }

        // Several hardware adapters do synchronous native work before returning a ValueTask.
        // Start each adapter independently so one such call cannot block the other adapters.
        var task = Task.Run(() => CaptureWithDeadlineAsync(provider, cancellationToken), CancellationToken.None);
        _pendingCaptures[provider.Id] = task;
        try
        {
            var result = await task.WaitAsync(_providerDeadline, _timeProvider, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (result.Snapshot is { } snapshot)
            {
                _lastSuccessfulCaptures[provider.Id] = new CachedProviderSnapshot(snapshot, collectedAt);
            }

            return result;
        }
        catch (TimeoutException)
        {
            return ProviderTimedOut(provider, "Provider exceeded its capture deadline.");
        }
        finally
        {
            if (task.IsCompleted)
            {
                _pendingCaptures.TryRemove(provider.Id, out _);
            }
        }
    }

    private async Task<ProviderCapture> CaptureWithDeadlineAsync(
        IHardwareProvider provider,
        CancellationToken cancellationToken)
    {
        using var deadline = new CancellationTokenSource(_providerDeadline, _timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, cancellationToken);
        try
        {
            linked.Token.ThrowIfCancellationRequested();
            var snapshot = await provider.CaptureAsync(linked.Token).ConfigureAwait(false);
            linked.Token.ThrowIfCancellationRequested();
            if (snapshot is null)
            {
                throw new InvalidOperationException("Provider returned a null snapshot.");
            }

            return new ProviderCapture(provider, snapshot, null);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            return ProviderTimedOut(provider, "Provider exceeded its capture deadline.");
        }
        catch (Exception exception)
        {
            return new ProviderCapture(provider, null, exception);
        }
    }

    private static ProviderCapture ProviderTimedOut(IHardwareProvider provider, string reason) =>
        new(provider, null, new TimeoutException(reason));

    /// <summary>
    /// Releases disposable providers after sampling has stopped. Each adapter waits
    /// only for its own in-flight capture before disposal.
    /// </summary>
    public Task DisposeProvidersWhenIdleAsync() =>
        Task.WhenAll(_providers.OfType<IDisposable>().Select(DisposeProviderWhenIdleAsync));

    private async Task DisposeProviderWhenIdleAsync(IDisposable disposable)
    {
        if (disposable is IHardwareProvider provider &&
            _pendingCaptures.TryGetValue(provider.Id, out var pending))
        {
            await pending.ConfigureAwait(false);
        }

        disposable.Dispose();
    }

    private static string? FindCollision(
        HardwareSnapshot snapshot,
        HashSet<string> providerIds,
        HashSet<string> deviceIds,
        HashSet<string> sensorIds)
    {
        var providerCollision = snapshot.Providers.FirstOrDefault(status => providerIds.Contains(status.ProviderId));
        if (providerCollision is not null)
        {
            return $"Provider identifier collision: '{providerCollision.ProviderId}'.";
        }

        var deviceCollision = snapshot.Devices.FirstOrDefault(device => deviceIds.Contains(device.Id));
        if (deviceCollision is not null)
        {
            return $"Device identifier collision: '{deviceCollision.Id}'.";
        }

        var sensorCollision = snapshot.Sensors.FirstOrDefault(sensor => sensorIds.Contains(sensor.Id));
        return sensorCollision is null
            ? null
            : $"Sensor identifier collision: '{sensorCollision.Id}'.";
    }

    private static void AddFailureStatus(
        ICollection<ProviderStatus> statuses,
        ISet<string> providerIds,
        IHardwareProvider provider,
        string diagnostic)
    {
        // Constructor validation guarantees configured provider IDs are unique. This guard also
        // prevents a malformed aggregate provider from making the fallback snapshot invalid.
        if (providerIds.Add(provider.Id))
        {
            statuses.Add(new ProviderStatus(
                provider.Id,
                provider.DisplayName,
                ProviderHealth.Unavailable,
                Truncate(diagnostic, 1_024)));
        }
    }

    private static string Describe(Exception exception)
    {
        var message = string.IsNullOrWhiteSpace(exception.Message)
            ? exception.GetType().Name
            : $"{exception.GetType().Name}: {exception.Message}";

        return Truncate(message, 1_024);
    }

    private static string Truncate(string value, int maximumLength) =>
        value.Length <= maximumLength ? value : value[..maximumLength];

    private sealed record ProviderCapture(
        IHardwareProvider Provider,
        HardwareSnapshot? Snapshot,
        Exception? Error);

    private sealed record CachedProviderSnapshot(
        HardwareSnapshot Snapshot,
        DateTimeOffset CollectedAt);
}
