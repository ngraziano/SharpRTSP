namespace Rtsp.Rtp;

using System;
using System.Buffers;
using System.Collections.Generic;

public sealed class RawMediaFrameWritable : RawMediaFrame
{
    /// <summary>
    /// The read-only memory blocks containing the frame data, same as Data but mutable.
    /// </summary>
    private readonly List<ReadOnlyMemory<byte>> _dataList;
    /// <summary>
    /// The byte arrays rented from the shared array pool.
    /// </summary>
    private readonly List<byte[]> _arrayList = [with(1)];

    /// <remarks>
    /// Contructor used by the rent/take pattern, of the parsers' own: its lists, and the frames disposed kept to be filled again.
    /// </remarks>
    public RawMediaFrameWritable() : this([with(1)])
    {
    }

    // private just to be able to pass the datalist to the base constructor and keep a reference.
    private RawMediaFrameWritable(List<ReadOnlyMemory<byte>> datalist) : base(datalist, [])
    {
        _dataList = datalist;
    }

    internal void RestoreWithTimestamps(uint rtpTimestamp, DateTime clockTimestamp)
    {
        disposedValue = false;
        _rtpTimestamp = rtpTimestamp;
        _clockTimestamp = clockTimestamp;
    }

    /// <summary>
    /// Adds a buffer of the specified size and returns it for writing.
    /// </summary>
    /// <param name="size">The number of bytes in the buffer.</param>
    /// <returns>A writable span over the added buffer.</returns>
    public Span<byte> AddBuffer(int size)
    {
        ObjectDisposedException.ThrowIf(disposedValue, this);

        var array = ArrayPool<byte>.Shared.Rent(size);
        var memory = array.AsMemory(0, size);
        _dataList.Add(memory);
        _arrayList.Add(array);
        return memory.Span;
    }

    protected override void Dispose(bool disposing)
    {
        if(disposedValue)
        {
            return;
        }

        disposedValue = true;
        if (disposing)
        {
            foreach (var array in _arrayList)
            {
                ArrayPool<byte>.Shared.Return(array);
            }
            _arrayList.Clear();
            _dataList.Clear();
            RawMediaFramePool.Return(this);
        }
    }
}
