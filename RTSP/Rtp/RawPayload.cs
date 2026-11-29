using Rtsp.Onvif;
using System;
using System.Buffers;
using System.Collections.Generic;

namespace Rtsp.Rtp
{
    public class RawPayload : IPayloadProcessor
    {
        // null: of arrays of ArrayPool<byte>.Shared, of no owner object of each buffer
        private readonly MemoryPool<byte>? _memoryPool;

        [Obsolete("Use of custom MemoryPool may be remove please comment issue #163 if you need it")]
        public RawPayload(MemoryPool<byte>? memoryPool)
        {
            _memoryPool = memoryPool;
        }

        public RawPayload()
        {
        }

        public RawMediaFrame ProcessPacket(RtpPacket packet)
        {
            var memory = RawMediaFrame.RentBuffer(_memoryPool, packet.PayloadSize, out IMemoryOwner<byte>? owner, out byte[]? array);
            packet.Payload.CopyTo(memory.Span);
            return RawMediaFrame.Rent(memory, owner, array, packet.Timestamp, RtpPacketOnvifUtils.ProcessRTPTimestampExtension(packet.Extension, headerPosition: out _));
        }
    }
}
