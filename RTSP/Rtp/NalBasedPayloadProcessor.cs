namespace Rtsp.Rtp;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Rtsp.Onvif;
using System;
using System.Diagnostics;
using System.IO;

public abstract class NalBasedPayloadProcessor: IPayloadProcessor
{
    private readonly ILogger _logger;


    // Stores the NAL units for a Video Frame. May be more than one NAL unit in a video frame.
    private RawMediaFrameWritable? _currentFrame;
    private DateTime _timestamp;
    protected readonly MemoryStream fragmentedNal = new();

    protected NalBasedPayloadProcessor(ILogger? logger = null)
    {
        _logger = logger ?? NullLogger.Instance;
    }

    public RawMediaFrame ProcessPacket(RtpPacket packet)
    {
        if (packet.Extension.Length > 0)
        {
            _timestamp = RtpPacketOnvifUtils.ProcessRTPTimestampExtension(packet.Extension, headerPosition: out _);
        }

        _currentFrame ??= RawMediaFramePool.Rent(packet.Timestamp, _timestamp);

        if(_currentFrame.RtpTimestamp != packet.Timestamp)
        {
            _logger.LogWarning("RTP Timestamp changed within a frame. Previous: {PreviousTimestamp}, Current: {CurrentTimestamp}. Drop previous frame", _currentFrame.RtpTimestamp, packet.Timestamp);
            fragmentedNal.SetLength(0);
            _currentFrame.Dispose();
            _currentFrame = RawMediaFramePool.Rent(packet.Timestamp, _timestamp);
        }

        ProcessRTPFrame(packet.Payload);

        if (!packet.IsMarker)
        {
            // we don't have a frame yet. Keep accumulating RTP packets
            return RawMediaFrame.Empty;
        }


        // End Marker is set return the extracted NALs
        var result = _currentFrame;
        _currentFrame = null;
        return result;
    }

    protected abstract void ProcessRTPFrame(ReadOnlySpan<byte> payload);

    protected Span<byte> PrepareNewNal(int sizeWitoutHeader)
    {
        Debug.Assert(_currentFrame != null, "Current frame should not be null when preparing new NAL");
        var data = _currentFrame!.AddBuffer(sizeWitoutHeader + 4);
        // Add the NAL start code 00 00 00 01
        data[0] = 0;
        data[1] = 0;
        data[2] = 0;
        data[3] = 1;
        return data[4..];
    }
}