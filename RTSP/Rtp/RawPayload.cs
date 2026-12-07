using Rtsp.Onvif;
using System;

namespace Rtsp.Rtp
{
    public class RawPayload : IPayloadProcessor
    {
        public RawPayload()
        {
        }

        public RawMediaFrame ProcessPacket(RtpPacket packet)
        {
            var memory = RawMediaFrame.RentBuffer(packet.PayloadSize, out byte[]? array);
            packet.Payload.CopyTo(memory.Span);
            return RawMediaFrame.Rent(memory, array, packet.Timestamp, RtpPacketOnvifUtils.ProcessRTPTimestampExtension(packet.Extension, headerPosition: out _));
        }
    }
}
