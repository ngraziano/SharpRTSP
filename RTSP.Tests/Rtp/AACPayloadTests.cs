using NUnit.Framework;
using System.Linq;

namespace Rtsp.Rtp.Tests
{
    [TestFixture]
    public class AACPayloadTests
    {
        [Test]
        public void TwoUnitsOfOnePacketOfTheirHeadersFirst()
        {
            // RFC 3640 3.2.1: an AU-headers-length of 32 bits, the headers of 3 and 2 bytes, then the units
            byte[] packet = new byte[12].Concat(new byte[] { 0x00, 0x20, 0x00, 3 << 3, 0x00, 2 << 3, 1, 2, 3, 4, 5 }).ToArray();
            packet[0] = 0x80;
            packet[1] = 0x80 | 96;

            using var frame = new AACPayload("1210").ProcessPacket(new RtpPacket(packet));

            var units = frame.Data.ToArray();
            Assert.That(units, Has.Length.EqualTo(2));
            Assert.That(units[0].ToArray(), Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(units[1].ToArray(), Is.EqualTo(new byte[] { 4, 5 }));
        }
    }
}
