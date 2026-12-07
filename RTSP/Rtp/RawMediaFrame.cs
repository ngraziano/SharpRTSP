namespace Rtsp.Rtp;

using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

public class RawMediaFrame : IDisposable
{
    private bool disposedValue;
    private readonly IEnumerable<IMemoryOwner<byte>> _owners;
    private DateTime _clockTimestamp;
    private uint _rtpTimestamp;

    // a frame of the parsers' own: its lists, and the frames disposed kept to be filled again
    // Reference the same object than Data when using rent
    private readonly List<ReadOnlyMemory<byte>>? _dataList;
    // of a parser of no memory pool given: its buffers' arrays of ArrayPool<byte>.Shared, of no owner object of each
    private readonly List<byte[]>? _arrayList;
    
    // TODO look at ConcurentStack
    private static readonly Stack<RawMediaFrame> Idle = new();
    private const int MaxIdle = 64;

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


    // TODO : force user of library to migrate to rent/take pattern.
    // It will simplify the code (double ref to data).
    public RawMediaFrame(IEnumerable<ReadOnlyMemory<byte>> data, IEnumerable<IMemoryOwner<byte>> owners)
    {
        Data = data;
        _owners = owners;
    }

    /// <remarks>
    /// Contructor used by the rent/take pattern, of the parsers' own: its lists, and the frames disposed kept to be filled again. It is never disposed.
    /// </remarks>
    private RawMediaFrame()
    {
        Data = _dataList = [];
        _owners = [];
        _arrayList = [];
    }

    /// <summary>
    /// A frame of copies of the lists, of one disposed before where there is one: disposed, it is kept to be filled
    /// again; one never disposed is collected as any other.
    /// </summary>
    internal static RawMediaFrame Rent(List<ReadOnlyMemory<byte>> data, List<byte[]> arrays, uint rtpTimestamp, DateTime clockTimestamp)
    {
        var frame = Take();
        frame._dataList!.AddRange(data);
        frame._arrayList!.AddRange(arrays);
        frame._rtpTimestamp = rtpTimestamp;
        frame._clockTimestamp = clockTimestamp;
        return frame;
    }

    /// <summary>A frame of one buffer, of its owner or its array (<see cref="RentBuffer(MemoryPool{byte}?, int, out IMemoryOwner{byte}?, out byte[]?)"/>).</summary>
    internal static RawMediaFrame Rent(ReadOnlyMemory<byte> data, byte[] array, uint rtpTimestamp, DateTime clockTimestamp)
    {
        var frame = Take();
        frame._dataList!.Add(data);
        if (array != null)
            frame._arrayList!.Add(array);
        frame._rtpTimestamp = rtpTimestamp;
        frame._clockTimestamp = clockTimestamp;
        return frame;
    }

    /// <summary>
    /// A buffer of a frame of a parser's, of the size: of an array of <see cref="ArrayPool{T}.Shared"/> in the arrays
    /// object was allocated of each buffer.
    /// </summary>
    internal static Memory<byte> RentBuffer(int size, List<byte[]> arrays)
    {
        var memory = RentBuffer(size,  out byte[] array);
        arrays.Add(array);
        return memory;
    }

    /// <summary>A buffer as <see cref="RentBuffer(int, List{byte[]})"/>, of its array.</summary>
    internal static Memory<byte> RentBuffer(int size, out byte[] array)
    {
        array = ArrayPool<byte>.Shared.Rent(size);
        return array.AsMemory(0, size);
    }

    private static RawMediaFrame Take()
    {
        RawMediaFrame? frame = null;
        lock (Idle)
        {
            if (Idle.Count > 0) frame = Idle.Pop();
        }
        frame ??= new RawMediaFrame()
            {
                RtpTimestamp = 0,
                ClockTimestamp = DateTime.MinValue,
            };
        frame.disposedValue = false;
        return frame;
    }

    public bool Any() => Data is ICollection<ReadOnlyMemory<byte>> collection ? collection.Count > 0 : Data.Any();

    protected virtual void Dispose(bool disposing)
    {
        // the one empty frame is shared: never disposed
        if (!disposedValue && !ReferenceEquals(this, Empty))
        {
            // object create by rent/take
            if (_arrayList != null)
            {
                for (int i = 0; i < _arrayList!.Count; i++)
                {
                    ArrayPool<byte>.Shared.Return(_arrayList[i]);
                }
                _arrayList.Clear();
                _dataList!.Clear();
                disposedValue = true;
                lock (Idle)
                {
                    if (Idle.Count < MaxIdle) Idle.Push(this);
                }
                return;
            }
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

    public static RawMediaFrame Empty { get; } = new() { RtpTimestamp = 0, ClockTimestamp = DateTime.MinValue };
}
