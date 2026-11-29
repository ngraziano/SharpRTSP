using System;
using System.Buffers;

namespace Rtsp.Rtp
{
    // TODO check the RFC 2250
    public class MP2TransportPayload : RawPayload
    {
        [Obsolete("Use of custom MemoryPool may be remove please comment issue #163 if you need it")]
        public MP2TransportPayload(MemoryPool<byte>? memoryPool)
            : base(memoryPool)
        {
        }

        public MP2TransportPayload()
        {
        }
    }
}
