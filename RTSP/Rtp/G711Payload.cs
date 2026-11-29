using System;
using System.Buffers;

namespace Rtsp.Rtp
{
    // This class handles the G711 Payload
    // It has methods to process the RTP Payload
    public class G711Payload : RawPayload
    {
        [Obsolete("Use of custom MemoryPool may be remove please comment issue #163 if you need it")]
        public G711Payload(MemoryPool<byte>? memoryPool) : base(memoryPool)
        {
        }

        public G711Payload()
        {
        }
    }
}
