// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;
using HardwareDashboard.Application;
using HardwareDashboard.Domain;

namespace HardwareDashboard.UI.Views;

public sealed record SnapshotReplayRow(string Name, string Value, string Quality);

public partial class SnapshotReplayWindow : Window
{
    private readonly List<HardwareSnapshot> _frames = [];
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DispatcherTimer _playback = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly bool _english;
    private int _currentIndex;

    public SnapshotReplayWindow()
    {
        InitializeComponent();
    }

    public SnapshotReplayWindow(string path, bool english)
        : this()
    {
        _english = english;
        Title = english ? "Recorded telemetry · TuringInsight" : "快照回放 · 图灵洞见";
        SnapshotStatus.Text = english ? "Loading recorded frames…" : "正在读取快照…";
        PlayButton.Content = english ? "Play (1 frame/s)" : "播放（每秒一帧）";
        PreviousButton.Content = english ? "Previous frame" : "上一帧";
        NextButton.Content = english ? "Next frame" : "下一帧";
        FilterBox.PlaceholderText = english ? "Filter sensor name or quality..." : "过滤传感器名称或质量...";
        IssuesOnlyCheck.Content = english ? "Issues only" : "仅看异常/未读";
        FrameSlider.PropertyChanged += (_, args) =>
        {
            if (args.Property == RangeBase.ValueProperty)
            {
                RenderFrame((int)FrameSlider.Value);
            }
        };
        _playback.Tick += (_, _) =>
        {
            if (FrameSlider.Value >= _frames.Count - 1) StopPlayback();
            else FrameSlider.Value++;
        };
        Opened += async (_, _) =>
        {
            HardwareDashboard.UI.Services.WindowsTitleBarHelper.Apply(this);
            await ReadFramesAsync(path, _lifetime.Token);
        };
        Closed += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
            StopPlayback();
        };
    }

    private async Task ReadFramesAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 16 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (file.Length > SnapshotReplay.MaximumFileBytes)
            {
                SnapshotStatus.Text = _english ? "Recording exceeds 32 MiB." : "录制文件超过 32 MiB。";
                return;
            }

            var frames = await Task.Run(async () =>
            {
                var loaded = new List<HardwareSnapshot>();
                await foreach (var frame in SnapshotReplay.ReadRecordingAsync(file, cancellationToken))
                {
                    loaded.Add(frame);
                }
                return loaded;
            }, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            _frames.AddRange(frames);
            if (_frames.Count == 0)
            {
                SnapshotStatus.Text = _english ? "No recorded frames." : "录制文件没有快照。";
                return;
            }

            FrameSlider.Maximum = Math.Max(1, _frames.Count - 1);
            FrameSlider.IsEnabled = PlayButton.IsEnabled = _frames.Count > 1;
            RenderFrame(0);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
            or System.Text.Json.JsonException)
        {
            _frames.Clear();
            SnapshotStatus.Text = _english
                ? $"Recording could not be loaded ({error.GetType().Name})."
                : $"无法读取录制文件（{error.GetType().Name}）。";
        }
    }

    private void RenderFrame(int index)
    {
        if (index < 0 || index >= _frames.Count) return;
        _currentIndex = index;
        var snapshot = _frames[index];
        var readings = snapshot.Readings.ToDictionary(static reading => reading.SensorId, StringComparer.Ordinal);
        var query = FilterBox.Text?.Trim() ?? string.Empty;
        var issuesOnly = IssuesOnlyCheck.IsChecked == true;

        var rows = snapshot.Sensors
            .Where(sensor => readings.ContainsKey(sensor.Id))
            .Select(sensor =>
            {
                var reading = readings[sensor.Id];
                var value = reading.Value is double measured
                    ? $"{measured.ToString("G6", CultureInfo.InvariantCulture)} {sensor.Unit}"
                    : "—";
                return (Row: new SnapshotReplayRow(sensor.Name, value, reading.Quality.ToString()), reading.Quality);
            })
            .Where(item => !issuesOnly || item.Quality != SensorQuality.Good)
            .Where(item => query.Length == 0 ||
                item.Row.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Row.Quality.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Select(static item => item.Row)
            .ToArray();

        ReadingsList.ItemsSource = rows;
        var time = snapshot.CapturedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture);
        var deltaText = index > 0
            ? $" · Δt {(snapshot.CapturedAt - _frames[index - 1].CapturedAt).TotalSeconds:0.00}s"
            : string.Empty;
        SnapshotStatus.Text = _english
            ? $"Recorded {time}{deltaText} · frame {index + 1}/{_frames.Count} · seq {snapshot.Sequence} · {rows.Length} shown"
            : $"录制于 {time}{deltaText} · 第 {index + 1}/{_frames.Count} 帧 · 序号 {snapshot.Sequence} · 显示 {rows.Length} 项";
        PreviousButton.IsEnabled = index > 0;
        NextButton.IsEnabled = index < _frames.Count - 1;
    }

    private void OnFilterChanged(object? sender, TextChangedEventArgs args) => RenderFrame(_currentIndex);

    private void OnFilterBoxKeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (e.Key == Avalonia.Input.Key.Escape && !string.IsNullOrEmpty(FilterBox.Text))
        {
            FilterBox.Text = string.Empty;
            e.Handled = true;
        }
    }

    private void OnIssuesOnlyChanged(object? sender, RoutedEventArgs args) => RenderFrame(_currentIndex);

    private void OnPlayClick(object? sender, RoutedEventArgs args)
    {
        if (_playback.IsEnabled)
        {
            StopPlayback();
            return;
        }
        if (FrameSlider.Value >= _frames.Count - 1) FrameSlider.Value = 0;
        _playback.Start();
        PlayButton.Content = _english ? "Pause" : "暂停";
    }

    private void OnPreviousClick(object? sender, RoutedEventArgs args) => FrameSlider.Value--;

    private void OnNextClick(object? sender, RoutedEventArgs args) => FrameSlider.Value++;

    private void StopPlayback()
    {
        _playback.Stop();
        PlayButton.Content = _english ? "Play (1 frame/s)" : "播放（每秒一帧）";
    }
}
