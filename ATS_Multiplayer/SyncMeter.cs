using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// R-14: what a session costs this game, over the last ten seconds of real time: bytes sent and received a second (the
/// settlement's state, its checks, the puppets, the news), the time spent on sync in a frame (on average, at worst) and
/// the frame time itself. Each part of the sync that does work wraps it in <see cref="Measure"/>.
/// </summary>
internal static class SyncMeter
{
    private const int Seconds = 10;

    private sealed class Second
    {
        public int Index;
        public long BytesOut;
        public long BytesIn;
        public double SyncMs;
        public double MaxFrameSyncMs;
        public int Frames;
        public double FrameMs;
        public double MaxFrameMs;
        public readonly Dictionary<string, double> ByWhat = new();
    }

    private static readonly Second[] s_Seconds = Enumerable.Range(0, Seconds).Select(_ => new Second { Index = -1 }).ToArray();
    private static int s_Frame = -1;
    private static double s_FrameSyncMs;
    private static readonly Stopwatch s_Watch = new();

    private static Second Now()
    {
        int index = Mathf.FloorToInt(Time.realtimeSinceStartup);
        Second second = s_Seconds[index % Seconds];
        if (second.Index != index)
        {
            second.Index = index;
            second.BytesOut = second.BytesIn = 0;
            second.SyncMs = second.MaxFrameSyncMs = second.FrameMs = second.MaxFrameMs = 0;
            second.Frames = 0;
            second.ByWhat.Clear();
        }

        return second;
    }

    /// <summary>Once a frame, before any sync work of the frame (the state service's late update calls it first).</summary>
    public static void Frame()
    {
        if (Time.frameCount == s_Frame)
        {
            return;
        }

        Second second = Now();
        if (s_Frame >= 0)
        {
            second.MaxFrameSyncMs = Math.Max(second.MaxFrameSyncMs, s_FrameSyncMs);
        }

        s_Frame = Time.frameCount;
        s_FrameSyncMs = 0;
        double frameMs = Time.unscaledDeltaTime * 1000.0;
        second.Frames++;
        second.FrameMs += frameMs;
        second.MaxFrameMs = Math.Max(second.MaxFrameMs, frameMs);
    }

    /// <summary>Runs <paramref name="work"/>, its time counted as sync time of this frame under <paramref name="what"/>.</summary>
    public static void Measure(string what, Action work)
    {
        long start = Stopwatch.GetTimestamp();
        try
        {
            work();
        }
        finally
        {
            double ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            s_FrameSyncMs += ms;
            Second second = Now();
            second.SyncMs += ms;
            second.ByWhat[what] = (second.ByWhat.TryGetValue(what, out double sum) ? sum : 0) + ms;
        }
    }

    public static void Sent(int bytes) => Now().BytesOut += bytes;

    public static void Received(int bytes) => Now().BytesIn += bytes;

    public static Dictionary<string, object> Report()
    {
        int current = Mathf.FloorToInt(Time.realtimeSinceStartup);
        // The complete seconds of the last ten (not the one running)
        List<Second> seconds = s_Seconds.Where(s => s.Index >= 0 && s.Index < current && current - s.Index <= Seconds).ToList();
        int count = Math.Max(1, seconds.Count);
        int frames = Math.Max(1, seconds.Sum(s => s.Frames));
        return new Dictionary<string, object>
        {
            ["seconds"] = seconds.Count,
            ["bytesOutPerSecond"] = seconds.Sum(s => s.BytesOut) / count,
            ["bytesInPerSecond"] = seconds.Sum(s => s.BytesIn) / count,
            ["syncMsPerSecond"] = Math.Round(seconds.Sum(s => s.SyncMs) / count, 2),
            ["syncMsPerFrame"] = Math.Round(seconds.Sum(s => s.SyncMs) / frames, 3),
            ["syncMsWorstFrame"] = Math.Round(seconds.Count > 0 ? seconds.Max(s => s.MaxFrameSyncMs) : 0, 2),
            ["frameMs"] = Math.Round(seconds.Sum(s => s.FrameMs) / frames, 2),
            ["frameMsWorst"] = Math.Round(seconds.Count > 0 ? seconds.Max(s => s.MaxFrameMs) : 0, 2),
            ["fps"] = Math.Round(seconds.Sum(s => s.Frames) / (double)count, 1),
            ["syncMsPerSecondBy"] = seconds.SelectMany(s => s.ByWhat).GroupBy(p => p.Key)
                .ToDictionary(g => g.Key, g => (object)Math.Round(g.Sum(p => p.Value) / count, 2)),
        };
    }
}
