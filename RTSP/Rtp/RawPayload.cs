namespace Rtsp.Rtp;

using Rtsp.Onvif;
using System;

public class RawPayload : IPayloadProcessor
{
    public RawMediaFrame ProcessPacket(RtpPacket packet)
    {
        var frame = RawMediaFramePool.Rent(packet.Timestamp, RtpPacketOnvifUtils.ProcessRTPTimestampExtension(packet.Extension, headerPosition: out _));
        var data = frame.AddBuffer(packet.PayloadSize);
        packet.Payload.CopyTo(data);
        return frame;
    }
}
