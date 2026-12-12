namespace Rtsp.Rtp;

using System;
using System.Collections.Generic;
using System.Threading;

public static class RawMediaFramePool
{
    private static readonly Lock _lock = new();
    private static readonly Stack<RawMediaFrameWritable> _idle = new(MaxIdle);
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
        lock (_lock)
        {
            if (_idle.TryPop(out var frame))
            {
                frame.RestoreWithTimestamps(rtpTimestamp, clockTimestamp);
                return frame;
            }
        }

        return new()
        {
            RtpTimestamp = rtpTimestamp,
            ClockTimestamp = clockTimestamp,
        };
    }

    internal static void Return(RawMediaFrameWritable frame)
    {
        lock (_lock)
        {
            if (_idle.Count < MaxIdle)
            {
                _idle.Push(frame);
            }
        }
    }

}