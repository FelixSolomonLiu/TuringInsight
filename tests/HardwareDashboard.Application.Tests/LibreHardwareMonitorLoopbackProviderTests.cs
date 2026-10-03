// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Text;
using System.Text.Json;
using HardwareDashboard.Application;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Tests;

public sealed class LibreHardwareMonitorLoopbackProviderTests
{
    private static readonly DateTimeOffset FixedNow =
        new(2026, 8, 28, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Parser_SelectsPackageCpuMaximumStorageAndFastestNonGpuFan()
    {
        using var json = JsonDocument.Parse(SampleJson);

        var aggregate = LibreHardwareMonitorJsonParser.Parse(json.RootElement);

        Assert.Equal(67.4, aggregate.CpuTemperature.Value);
        Assert.Equal("CPU Package", aggregate.CpuTemperature.SensorName);
        Assert.Equal(44.2, aggregate.CpuPower.Value);
        Assert.Equal(50.5, aggregate.StorageTemperature.Value);
        Assert.Equal(1_200, aggregate.ChassisFan.Value);
        Assert.Equal("Chassis #2", aggregate.ChassisFan.SensorName);
    }

    [Fact]
    public void Parser_PrefersRyzenTctlTdieOverPackageAndCoreMaximum()
    {
        using var json = JsonDocument.Parse(
            """
            {
              "Children": [{
                "Text": "CPU",
                "HardwareId": "/amdcpu/0",
                "Children": [
                  { "SensorId": "/amdcpu/0/temperature/0", "Text": "Core Max", "Type": "Temperature", "RawValue": 82, "Children": [] },
                  { "SensorId": "/amdcpu/0/temperature/1", "Text": "CPU Package", "Type": "Temperature", "RawValue": 78, "Children": [] },
                  { "SensorId": "/amdcpu/0/temperature/2", "Text": "CPU (Tctl/Tdie)", "Type": "Temperature", "RawValue": 74, "Children": [] }
                ]
              }]
            }
            """);

        var aggregate = LibreHardwareMonitorJsonParser.Parse(json.RootElement);

        Assert.Equal("CPU (Tctl/Tdie)", aggregate.CpuTemperature.SensorName);
        Assert.Equal(74, aggregate.CpuTemperature.Value);
    }

    [Fact]
    public async Task CaptureAsync_UsesOnlyFixedLoopbackGetAndMapsReadings()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(SampleJson, Encoding.UTF8, "application/json"),
        });
        using var provider = new LibreHardwareMonitorLoopbackProvider(
            new HttpClient(handler),
            new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        Assert.Equal(HttpMethod.Get, handler.Method);
        Assert.Equal("http://127.0.0.1:8085/data.json", handler.RequestUri?.AbsoluteUri);
        Assert.Equal(ProviderHealth.Healthy, Assert.Single(snapshot.Providers).Health);
        AssertReading(
            snapshot,
            LibreHardwareMonitorLoopbackProvider.CpuTemperatureSensorId,
            67.4,
            SensorQuality.Good);
        AssertReading(
            snapshot,
            LibreHardwareMonitorLoopbackProvider.ChassisFanSensorId,
            1_200,
            SensorQuality.Good);
        Assert.DoesNotContain(
            snapshot.Devices,
            static device => device.Capabilities.HasFlag(HardwareCapability.FanControl));
        Assert.Equal(
            8,
            snapshot.Sensors.Count(static sensor =>
                sensor.Id.StartsWith("lhm-loopback/catalog/sensor/", StringComparison.Ordinal)));
        Assert.Equal(
            4,
            snapshot.Devices.Count(static device =>
                device.Id.StartsWith("lhm-loopback/catalog/device/", StringComparison.Ordinal)));
        Assert.Contains(snapshot.Sensors, static sensor =>
            sensor.Name == "Core Max" && sensor.Kind == SensorKind.Temperature);
        Assert.Contains(snapshot.Sensors, static sensor =>
            sensor.Name == "GPU Fan" && sensor.Unit == SensorUnit.RevolutionsPerMinute);
    }

    [Fact]
    public async Task CaptureAsync_UnavailableServerReturnsExplicitUnavailableSnapshot()
    {
        var handler = new RecordingHandler(_ => throw new HttpRequestException("offline"));
        using var provider = new LibreHardwareMonitorLoopbackProvider(
            new HttpClient(handler),
            new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();
        var backoffSnapshot = await provider.CaptureAsync();

        Assert.Equal(ProviderHealth.Unavailable, Assert.Single(snapshot.Providers).Health);
        Assert.Equal(ProviderHealth.Unavailable, Assert.Single(backoffSnapshot.Providers).Health);
        Assert.Equal(1, handler.CallCount);
        Assert.All(snapshot.Readings, static reading =>
        {
            Assert.Equal(SensorQuality.Unavailable, reading.Quality);
            Assert.Null(reading.Value);
        });
    }

    [Fact]
    public void Parser_RejectsControlAndGpuFanNodes()
    {
        using var json = JsonDocument.Parse(
            """
            {
              "Children": [{
                "HardwareId": "/nvidiagpu/0",
                "Children": [
                  { "SensorId": "/nvidiagpu/0/control/0", "Text": "GPU Fan", "Type": "Control", "RawValue": 80, "Children": [] },
                  { "SensorId": "/nvidiagpu/0/fan/0", "Text": "GPU Fan", "Type": "Fan", "RawValue": 2500, "Children": [] }
                ]
              }]
            }
            """);

        var aggregate = LibreHardwareMonitorJsonParser.Parse(json.RootElement);
        var catalog = LibreHardwareMonitorCatalogParser.Parse(json.RootElement);

        Assert.Null(aggregate.ChassisFan.Value);
        Assert.Single(catalog);
        Assert.Equal("Fan", catalog[0].SensorType);
        Assert.DoesNotContain(catalog, static sensor => sensor.SensorType == "Control");
    }

    [Fact]
    public async Task CaptureAsync_CatalogIdsAreStableAndUnsafeSourceIdsStayInDiagnosticsOnly()
    {
        const string source =
            """
            {
              "Children": [{
                "Text": "Board\u0001Name",
                "HardwareId": "/lpc/vendor board?#1",
                "Children": [{
                  "SensorId": "/lpc/vendor board?#1/temperature/socket 1",
                  "Text": "Socket\u0002Temperature",
                  "Type": "Temperature",
                  "RawValue": 42.5,
                  "Children": []
                }]
              }]
            }
            """;
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(source, Encoding.UTF8, "application/json"),
        });
        using var provider = new LibreHardwareMonitorLoopbackProvider(
            new HttpClient(handler),
            new FixedTimeProvider(FixedNow));

        var first = await provider.CaptureAsync();
        var second = await provider.CaptureAsync();
        var firstSensor = first.Sensors.Single(static sensor =>
            sensor.Id.StartsWith("lhm-loopback/catalog/sensor/", StringComparison.Ordinal));
        var secondSensor = second.Sensors.Single(static sensor =>
            sensor.Id.StartsWith("lhm-loopback/catalog/sensor/", StringComparison.Ordinal));

        Assert.Equal(firstSensor.Id, secondSensor.Id);
        Assert.DoesNotContain('?', firstSensor.Id);
        Assert.DoesNotContain(' ', firstSensor.Id);
        Assert.DoesNotContain('\u0002', firstSensor.Name);
        Assert.Contains(
            "/lpc/vendor board?#1/temperature/socket 1",
            first.Readings.Single(reading => reading.SensorId == firstSensor.Id).Diagnostic,
            StringComparison.Ordinal);
    }

    [Fact]
    public void CatalogParser_CapsLargePayloadAndMapsOnlyKnownReadOnlyTypes()
    {
        var children = string.Join(
            ',',
            Enumerable.Range(0, 1_100).Select(index =>
                $"{{\"SensorId\":\"/cpu/0/temperature/{index}\",\"Text\":\"Core {index}\",\"Type\":\"Temperature\",\"RawValue\":50,\"Children\":[]}}"));
        var source =
            $"{{\"Children\":[{{\"Text\":\"CPU\",\"HardwareId\":\"/cpu/0\",\"Children\":[{children}," +
            "{\"SensorId\":\"/cpu/0/control/0\",\"Text\":\"Control\",\"Type\":\"Control\",\"RawValue\":50,\"Children\":[]}] }] }";
        using var json = JsonDocument.Parse(source);

        var catalog = LibreHardwareMonitorCatalogParser.Parse(json.RootElement);

        Assert.Equal(1_024, catalog.Count);
        Assert.All(catalog, static sensor => Assert.Equal("Temperature", sensor.SensorType));
    }

    private static void AssertReading(
        HardwareSnapshot snapshot,
        string sensorId,
        double expected,
        SensorQuality quality)
    {
        var reading = snapshot.Readings.Single(reading => reading.SensorId == sensorId);
        Assert.Equal(expected, reading.Value);
        Assert.Equal(quality, reading.Quality);
    }

    private sealed class RecordingHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responseFactory) : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }

        public Uri? RequestUri { get; private set; }

        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            Method = request.Method;
            RequestUri = request.RequestUri;
            return Task.FromResult(responseFactory(request));
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private const string SampleJson =
        """
        {
          "Version": "0.9.6",
          "Children": [{
            "Text": "Computer",
            "Children": [
              {
                "Text": "CPU",
                "HardwareId": "/intelcpu/0",
                "Children": [
                  { "SensorId": "/intelcpu/0/temperature/0", "Text": "Core Max", "Type": "Temperature", "RawValue": 70.0, "Children": [] },
                  { "SensorId": "/intelcpu/0/temperature/1", "Text": "CPU Package", "Type": "Temperature", "RawValue": "67.4 °C", "Children": [] },
                  { "SensorId": "/intelcpu/0/power/0", "Text": "CPU Package", "Type": "Power", "RawValue": "44.2 W", "Children": [] }
                ]
              },
              {
                "Text": "NVMe",
                "HardwareId": "/nvme/0",
                "Children": [
                  { "SensorId": "/nvme/0/temperature/0", "Text": "Composite", "Type": "Temperature", "RawValue": 45.0, "Children": [] },
                  { "SensorId": "/nvme/0/temperature/1", "Text": "Sensor 1", "Type": "Temperature", "RawValue": 50.5, "Children": [] }
                ]
              },
              {
                "Text": "Super I/O",
                "HardwareId": "/lpc/nct6798d",
                "Children": [
                  { "SensorId": "/lpc/nct6798d/fan/0", "Text": "Chassis #1", "Type": "Fan", "RawValue": 900, "Children": [] },
                  { "SensorId": "/lpc/nct6798d/fan/1", "Text": "Chassis #2", "Type": "Fan", "RawValue": "1,200 RPM", "Children": [] }
                ]
              },
              {
                "Text": "GPU",
                "HardwareId": "/nvidiagpu/0",
                "Children": [
                  { "SensorId": "/nvidiagpu/0/fan/0", "Text": "GPU Fan", "Type": "Fan", "RawValue": 3000, "Children": [] }
                ]
              }
            ]
          }]
        }
        """;
}
