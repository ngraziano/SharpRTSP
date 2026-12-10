namespace Rtsp.Rtp;

using System;
using System.Collections.Concurrent;
using System.Threading;

public static class RawMediaFramePool
{
    private static readonly ConcurrentQueue<RawMediaFrameWritable> _idle = new();
    private static int _count = 0;
    private const int MaxIdle = 64;

    /// <summary>
    /// Rents a writable raw media frame with the specified timestamps.
    /// To be used in IPayloadProcessor
    /// </summary>
    /// <remarks>
    /// The rented frame will be returned to the pool when disposed, allowing for reuse of the underlying buffers.
    /// </remarks>
    /// <param name="rtpTimestamp">The RTP timestamp to assign to the rented frame.</param>
    /// <param name="clockTimestamp">The clock timestamp to assign to the rented frame.</param>
    /// <returns>An available reusable frame if one exists; otherwise, a new writable raw media frame.</returns>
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

    internal static void Return(RawMediaFrameWritable frame)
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