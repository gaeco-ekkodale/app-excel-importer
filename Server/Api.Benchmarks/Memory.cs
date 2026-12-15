// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Benchmarks;

using System.Diagnostics;
using System.Globalization;

/// <summary>
/// The memory of this process: the managed heap and the resident set, sampled every 10 ms, and
/// the steps of an import with the time and memory at each.
/// </summary>
internal sealed class Memory : IDisposable
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Thread _sampler;
    private readonly List<(string Step, TimeSpan At, long Heap, long Rss)> _steps = [];
    private volatile bool _stopped;
    private long _peakHeap;
    private long _peakRss;
    private string? _peakStep;
    private string _step = "start";

    public Memory()
    {
        _sampler = new Thread(Sample) { IsBackground = true, Name = "memory sampler" };
        _sampler.Start();
    }

    /// <summary>Where the gcdumps go; none takes none.</summary>
    public string? GcDumpDirectory { get; init; }

    /// <summary>The import being measured, for the names of the dumps.</summary>
    public string Run { get; set; } = string.Empty;

    /// <summary>Starts a new measurement: the peaks and steps from here on.</summary>
    public void Reset()
    {
        lock (_steps)
            _steps.Clear();
        ResetPeakRss();
        _peakHeap = GC.GetTotalMemory(false);
        _peakRss = Rss();
        _step = "start";
        _clock.Restart();
    }

    /// <summary>Marks the start of a step of the import.</summary>
    public void Step(string name)
    {
        lock (_steps)
            _steps.Add((name, _clock.Elapsed, GC.GetTotalMemory(false), Rss()));
        _step = name;
    }

    /// <summary>Takes a gcdump of this process, if asked for: a heap breakdown by type.</summary>
    public void Dump(string name)
    {
        if (GcDumpDirectory is null || Run.Length == 0)
            return;

        Directory.CreateDirectory(GcDumpDirectory);
        var file = Path.Combine(GcDumpDirectory, $"{Run}-{name}.gcdump");
        using var dump = Process.Start(new ProcessStartInfo("dotnet-gcdump",
            ["collect", "-p", Environment.ProcessId.ToString(CultureInfo.InvariantCulture), "-o", file])
        {
            RedirectStandardOutput = true,
        })!;
        dump.StandardOutput.ReadToEnd();
        dump.WaitForExit();
        Console.WriteLine($"  gcdump {file}");
    }

    public long PeakHeap => Interlocked.Read(ref _peakHeap);

    /// <summary>The highest resident set since <see cref="Reset"/>: the kernel's own high-water mark on Linux.</summary>
    public long PeakRss => Math.Max(Interlocked.Read(ref _peakRss), HighWaterMark());

    public string? PeakStep => _peakStep;

    public IReadOnlyList<(string Step, TimeSpan At, long Heap, long Rss)> Steps
    {
        get
        {
            lock (_steps)
                return [.. _steps];
        }
    }

    public TimeSpan Elapsed => _clock.Elapsed;

    /// <summary>The resident set of this process now.</summary>
    public static long Rss() => OperatingSystem.IsLinux() ? Status("VmRSS:") : Environment.WorkingSet;

    private static long HighWaterMark() => OperatingSystem.IsLinux() ? Status("VmHWM:") : 0;

    /// <summary>Resets the kernel's high-water mark of the resident set (Linux only).</summary>
    private static void ResetPeakRss()
    {
        if (!OperatingSystem.IsLinux())
            return;
        try
        {
            File.WriteAllText("/proc/self/clear_refs", "5");
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static long Status(string field)
    {
        foreach (var line in File.ReadLines("/proc/self/status"))
        {
            if (line.StartsWith(field, StringComparison.Ordinal))
                return long.Parse(line[field.Length..].Trim().Split(' ')[0], CultureInfo.InvariantCulture) * 1024;
        }
        return 0;
    }

    private void Sample()
    {
        while (!_stopped)
        {
            var heap = GC.GetTotalMemory(false);
            var rss = Rss();
            if (heap > Interlocked.Read(ref _peakHeap))
                Interlocked.Exchange(ref _peakHeap, heap);
            if (rss > Interlocked.Read(ref _peakRss))
            {
                Interlocked.Exchange(ref _peakRss, rss);
                _peakStep = _step;
            }
            Thread.Sleep(10);
        }
    }

    public void Dispose()
    {
        _stopped = true;
        _sampler.Join();
    }

    public static string Mb(long bytes) => (bytes / 1024d / 1024d).ToString("0", CultureInfo.InvariantCulture) + " MB";
}
