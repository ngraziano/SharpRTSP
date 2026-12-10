namespace Rtsp.Rtp;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Buffers.Binary;

public class H264Payload : NalBasedPayloadProcessor
{
    private readonly ILogger _logger;

    
    public H264Payload(ILogger<H264Payload>? logger = null) : base(logger)
    {
        _logger = logger as ILogger ?? NullLogger.Instance;
    }

    // Process a RTP Packet.
    protected override void ProcessRTPFrame(ReadOnlySpan<byte> payload)
    {
        // Examine the first rtp_payload and the first byte (the NAL header)
        int nal_header_f_bit = payload[0] >> 7 & 0x01;
        int nal_header_nri = payload[0] >> 5 & 0x03;
        int nal_header_type = payload[0] >> 0 & 0x1F;

        // If the Nal Header Type is in the range 1..23 this is a normal NAL (not fragmented)
        // So write the NAL to the file
        if (nal_header_type >= 1 && nal_header_type <= 23)
        {
            _logger.LogDebug("Normal NAL");
            var nalSpan = PrepareNewNal(payload.Length);
            // copy the rest of the RTP payload to the memory stream
            payload.CopyTo(nalSpan);
        }
        // There are 4 types of Aggregation Packet (split over RTP payloads)
        else if (nal_header_type == 24)
        {
            _logger.LogDebug("Agg STAP-A");

            // RTP packet contains multiple NALs, each with a 16 bit header
            //   Read 16 byte size
            //   Read NAL
            try
            {
                int ptr = 1; // start after the nal_header_type which was '24'
                             // if we have at least 2 more bytes (the 16 bit size) then consume more data
                while (ptr + 2 < payload.Length - 1)
                {
                    int size = BinaryPrimitives.ReadUInt16BigEndian(payload[ptr..]);
                    ptr += 2;
                    var nalSpan = PrepareNewNal(size);
                    // copy the NAL
                    payload[ptr..(ptr + size)].CopyTo(nalSpan);
                    ptr += size;
                }
            }
            catch (Exception err)
            {
                _logger.LogWarning(err, "H264 Aggregate Packet processing error");
            }
        }
        else if (nal_header_type == 25)
        {
            _logger.LogWarning("Agg STAP-B not supported");
        }
        else if (nal_header_type == 26)
        {
            _logger.LogWarning("Agg MTAP16 not supported");
        }
        else if (nal_header_type == 27)
        {
            _logger.LogWarning("Agg MTAP24 not supported");
        }
        else if (nal_header_type == 28)
        {
            _logger.LogDebug("Frag FU-A");

            // Parse Fragmentation Unit Header
            bool startMarker = (payload[1] >> 7 & 0x01) == 1;
            bool endMarker = (payload[1] >> 6 & 0x01) == 1;

            // int fu_header_r = payload[1] >> 5 & 0x01;  // reserved. should be 0
            int fu_header_type = payload[1] >> 0 & 0x1F; // Original NAL unit header

            if (_logger.IsEnabled(LogLevel.Debug)) // the arguments boxed otherwise, of each packet
                _logger.LogDebug("Frag FU-A s={startMarker} e={endMarker}", startMarker, endMarker);

            if (startMarker)
            {
                // Start of Fragment.
                // Build the NAL header with the original F and NRI flags but use the the Type field from the fu_header_type
                byte reconstructed_nal_type = (byte)((nal_header_f_bit << 7) + (nal_header_nri << 5) + fu_header_type);

                // Empty the stream
                fragmentedNal.SetLength(0);

                // Add reconstructed_nal_type byte to the memory stream
                fragmentedNal.WriteByte(reconstructed_nal_type);
            }

            // copy the rest of the RTP payload to the memory stream
            fragmentedNal.Write(payload[2..]);


            if (endMarker)
            {
                // End part of Fragment
                // Add the NAL to the array of NAL units
                var length = (int)fragmentedNal.Length;
                var nalSpan = PrepareNewNal(length);
                fragmentedNal.GetBuffer().AsSpan()[..length].CopyTo(nalSpan);
            }
        }
        else if (nal_header_type == 29)
        {
            _logger.LogDebug("Frag FU-B not supported");
        }
        else
        {
            _logger.LogDebug("Unknown NAL header {nalHeaderType} not supported", nal_header_type);
        }
    }
}
