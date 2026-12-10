namespace Rtsp.Rtp;

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;

public class RawMediaFrame : IDisposable
{
    private bool disposedValue;
    private readonly IEnumerable<IMemoryOwner<byte>> _owners;
    protected DateTime _clockTimestamp;
    protected uint _rtpTimestamp;

    public IEnumerable<ReadOnlyMemory<byte>> Data
    {
        get
        {
            ObjectDisposedException.ThrowIf(disposedValue, this);
            return field;
        }
    }

    public required DateTime ClockTimestamp { get => _clockTimestamp; init => _clockTimestamp = value; }
    public required uint RtpTimestamp { get => _rtpTimestamp; init => _rtpTimestamp = value; }

    /// <summary>
    /// Initializes a new instance of the <see cref="RawMediaFrame"/> class.
    /// </summary>
    /// <remarks>
    /// The prefered way to create frames is to use the <see cref="RawMediaFramePool"/> to rent a writable frame, which will be returned to the pool when disposed.
    /// </remarks>
    /// <param name="data">The data buffers containing the media frame.</param>
    /// <param name="owners">The memory owners that hold the buffers in <paramref name="data"/>.</param>
    public RawMediaFrame(IEnumerable<ReadOnlyMemory<byte>> data, IEnumerable<IMemoryOwner<byte>> owners)
    {
        Data = data;
        _owners = owners;
    }

    public bool Any() => Data is ICollection<ReadOnlyMemory<byte>> collection ? collection.Count > 0 : Data.Any();

    protected virtual void Dispose(bool disposing)
    {
        // the one empty frame is shared: never disposed
        if (!disposedValue && !ReferenceEquals(this, Empty))
        {
            if (disposing)
            {
                foreach (var owner in _owners)
                {
                    owner.Dispose();
                }
            }
            disposedValue = true;
        }
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected void Restore()
    {
        disposedValue = false;
    }

    public static RawMediaFrame Empty { get; } = new([], []) { RtpTimestamp = 0, ClockTimestamp = DateTime.MinValue };
}
