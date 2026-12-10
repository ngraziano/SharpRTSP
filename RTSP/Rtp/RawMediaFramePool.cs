namespace Rtsp.Rtp;

using System;
using System.Collections.Concurrent;
using System.Threading;

public static class RawMediaFramePool
{
    private static readonly ConcurrentQueue<RawMediaFrameWritable> _idle = new();
    private static int _count = 0;
    private const int MaxIdle = 64;

    public static RawMediaFrameWritable Rent(uint rtpTimestamp, DateTime clockTimestamp)
    {
        if (_idle.TryDequeue(out var frame))
        {
            Interlocked.Decrement(ref _count);
            frame.RestoreWithTimestamps(rtpTimestamp, clockTimestamp);
            return frame;
        }

        return new()
        {
            RtpTimestamp = rtpTimestamp,
            ClockTimestamp = clockTimestamp,
        };
    }

    public static void Return(RawMediaFrameWritable frame)
    {
        if(Interlocked.Increment(ref _count) <= MaxIdle)
        {
            _idle.Enqueue(frame);
        }
        else
        {
            Interlocked.Decrement(ref _count);
        }
    }

}