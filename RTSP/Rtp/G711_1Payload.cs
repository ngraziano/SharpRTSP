using Rtsp.Onvif;
using System;

namespace Rtsp.Rtp
{
    /// <summary>
    /// This class handles the G711.1 Payload
    /// </summary>
    public class G711_1Payload : IPayloadProcessor
    {
        public RawMediaFrame ProcessPacket(RtpPacket packet)
        {
            // Look at the Header. This tells us the G711 mode being used

            // Mode Index (MI) is
            // 1 - R1 40 octets containg Layer 0 data
            // 2 - R2a 50 octets containing Layer 0 plus Layer 1 data
            // 3 - R2b 50 octets containing Layer 0 plus Layer 2 data
            // 4 - R3 60 octets containing Layer 0 plus Layer 1 plus Layer 2 data

            var rtpPayload = packet.Payload;
            byte modeIndex = (byte)(rtpPayload[0] & 0x07);
            int sizeOfOneFrame = modeIndex switch
            {
                1 => 40,
                2 => 50,
                3 => 50,
                4 => 60,
                _ => 0,
            };
            if (sizeOfOneFrame == 0)
            {
                // ERROR
                return RawMediaFrame.Empty;
            }

            var frame = RawMediaFramePool.Rent(packet.Timestamp, RtpPacketOnvifUtils.ProcessRTPTimestampExtension(packet.Extension, headerPosition: out _));

            // Extract each audio frame and place in the audio_data List
            int frame_start = 1; // starts just after the MI header
            while (frame_start + sizeOfOneFrame < rtpPayload.Length)
            {
                // Return just the basic u-Law or A-Law audio (the Layer 0 audio)
                var data = frame.AddBuffer(40);
                // only copy the Layer 0 data (the first 40 bytes)
                rtpPayload[frame_start..(frame_start + 40)].CopyTo(data);
                frame_start += sizeOfOneFrame;
            }

            return frame;
        }
    }
}
