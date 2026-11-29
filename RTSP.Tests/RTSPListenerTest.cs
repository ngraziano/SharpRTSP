using NSubstitute;
using NUnit.Framework;
using Rtsp.Messages;
using RTSP.Tests.TestUtils;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.IO.Pipelines;
using System.Threading;
using NSubstitute.ClearExtensions;

namespace Rtsp.Tests
{
    [TestFixture]
    public class RtspListenerTest
    {
        IRtspTransport _mockTransport;
        private bool _connected = true;
        readonly Lock _lock = new();
        List<RtspChunk> _receivedMessage;
        List<RtspChunk> _receivedData;
        
        private void MessageReceived(object? sender, RtspChunkEventArgs e)
        {
            lock (_lock)
            {
                _receivedMessage.Add(e.Message);
            }
        }

        private void DataReceived(object? sender, RtspChunkEventArgs e)
        {
            lock (_lock)
            {
                _receivedData.Add(e.Message);
            }
        }

        private async Task WaitNMessageOrTimeout(int nbMessage, int timeout)
        {
            const int interval = 10;
            int time = 0;
            while (time < timeout)
            {
                lock (_lock)
                {
                    if (_receivedMessage.Count + _receivedData.Count >= nbMessage)
                    {
                        return;
                    }
                }
                await Task.Delay(interval);
                time += interval;
            }
        }

        [SetUp]
        public void Init()
        {
            // Setup a mock
            _mockTransport = Substitute.For<IRtspTransport>();
            _connected = true;
            _mockTransport.Connected.Returns(_ => _connected);
            _mockTransport.When(x => x.Close()).Do(_ =>  _connected = false);
            _mockTransport.When(x => x.Reconnect()).Do(_ => _connected = true);

            _receivedData = [];
            _receivedMessage = [];
        }

        [TearDown]
        public void Cleanup()
        {
            _mockTransport.ClearSubstitute();
            _connected = true;
            _receivedData = [];
            _receivedMessage = [];
        }

        [Test]
        public async Task ReceiveOptionsMessage()
        {
            const string message =
                """
                OPTIONS * RTSP/1.0
                CSeq: 1
                Require: implicit-play
                Proxy-Require: gzipped-messages
                
                """;
            _mockTransport.GetStream().Returns(new InOutStream()
            {
                In = new MemoryStream(Encoding.UTF8.GetBytes(message)),
                Out = new MemoryStream()
            });

            // Setup test object.
            using var testedListener = new RtspListener(_mockTransport);
            testedListener.MessageReceived += MessageReceived;
            testedListener.DataReceived += DataReceived;

            // Run
            testedListener.Start();
            await WaitNMessageOrTimeout(1, 100);
            testedListener.Stop();

            // Check the transport was closed.
            _mockTransport.Received().Close();
            //Check the message received
            Assert.That(_receivedMessage, Has.Count.EqualTo(1));
            RtspChunk theMessage = _receivedMessage[0];
            Assert.That(theMessage, Is.InstanceOf<RtspRequest>());
            using (Assert.EnterMultipleScope())
            {
                Assert.That(theMessage.Data.Length, Is.Zero);
                Assert.That(theMessage.SourcePort, Is.SameAs(testedListener));
            }

            Assert.That(theMessage, Is.InstanceOf<RtspRequest>());
            var theRequest = theMessage as RtspRequest;
            using (Assert.EnterMultipleScope())
            {
                Assert.That(theRequest?.RequestTyped, Is.EqualTo(RtspRequest.RequestType.OPTIONS));
                Assert.That(theRequest?.Headers, Has.Count.EqualTo(3));
                Assert.That(theRequest?.CSeq, Is.EqualTo(1));
            }
            Assert.That(theRequest.Headers.Keys, Does.Contain("Require"));
            using (Assert.EnterMultipleScope())
            {
                Assert.That(theRequest.Headers.Keys, Does.Contain("Proxy-Require"));
                Assert.That(theRequest.RtspUri, Is.Null);

                Assert.That(_receivedData, Is.Empty);
            }
        }

        private static int CSeqOf(RtspChunk chunk) => ((RtspMessage)chunk).CSeq;

        private static InOutStream TwoRequests() => new()
        {
            In = new MemoryStream(Encoding.UTF8.GetBytes(
                "OPTIONS * RTSP/1.0\r\nCSeq: 1\r\n\r\n" +
                "OPTIONS * RTSP/1.0\r\nCSeq: 2\r\n\r\n")),
            Out = new MemoryStream(),
        };

        [Test]
        public async Task AnAsyncHandlerIsGivenEachRequestInOrderAfterTheEvent()
        {
            _mockTransport.GetStream().Returns(TwoRequests());

            var handled = new List<int>();
            using var testedListener = new RtspListener(_mockTransport);
            testedListener.MessageReceived += MessageReceived;
            testedListener.MessageReceivedAsync = (listener, e) =>
            {
                lock (_lock)
                {
                    // the event has already seen this one
                    Assert.That(_receivedMessage, Does.Contain(e.Message));
                    handled.Add(CSeqOf(e.Message));
                }
                Assert.That(listener, Is.SameAs(testedListener));
                return default;
            };

            testedListener.Start();
            await WaitNMessageOrTimeout(2, 1000);
            testedListener.Stop();

            lock (_lock)
            {
                Assert.That(handled, Is.EqualTo(new[] { 1, 2 }));
            }
        }

        [Test]
        public async Task TheNextMessageIsNotReadUntilTheAsyncHandlerHasFinished()
        {
            _mockTransport.GetStream().Returns(TwoRequests());

            var firstHeld = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var testedListener = new RtspListener(_mockTransport);
            testedListener.MessageReceived += MessageReceived;
            testedListener.MessageReceivedAsync = (_, e) =>
                CSeqOf(e.Message) == 1 ? new ValueTask(firstHeld.Task) : default;

            testedListener.Start();
            await WaitNMessageOrTimeout(2, 300);

            lock (_lock)
            {
                // the second request was already there to be read, and was not
                Assert.That(_receivedMessage.Select(CSeqOf), Is.EqualTo(new[] { 1 }));
            }

            firstHeld.SetResult(true);
            await WaitNMessageOrTimeout(2, 1000);
            testedListener.Stop();

            lock (_lock)
            {
                Assert.That(_receivedMessage.Select(CSeqOf), Is.EqualTo(new[] { 1, 2 }));
            }
        }

        [Test]
        public async Task AnAsyncHandlerThatFailsEndsTheConnection()
        {
            _mockTransport.GetStream().Returns(TwoRequests());

            using var testedListener = new RtspListener(_mockTransport);
            testedListener.MessageReceived += MessageReceived;
            testedListener.MessageReceivedAsync = async (_, _) =>
            {
                await Task.Yield();
                throw new InvalidOperationException("handler failed");
            };

            testedListener.Start();
            await WaitNMessageOrTimeout(2, 300);

            _mockTransport.Received().Close();
            lock (_lock)
            {
                Assert.That(_receivedMessage.Select(CSeqOf), Is.EqualTo(new[] { 1 }));
            }
        }

        [Test]
        public async Task ReceivePlayMessage()
        {
            string message = string.Empty;
            message += "PLAY rtsp://audio.example.com/audio RTSP/1.0\r\n";
            message += "CSeq: 835\r\n";
            message += "\r\n";
            _mockTransport.GetStream().Returns(new InOutStream()
            {
                In = new MemoryStream(Encoding.UTF8.GetBytes(message)),
                Out = new MemoryStream()
            });

            // Setup test object.
            using var testedListener = new RtspListener(_mockTransport);
            testedListener.MessageReceived += MessageReceived;
            testedListener.DataReceived += DataReceived;

            // Run
            testedListener.Start();
            await WaitNMessageOrTimeout(1, 100);
            testedListener.Stop();

            // Check the transport was closed.
            _mockTransport.Received().Close();
            //Check the message received
            Assert.That(_receivedMessage, Has.Count.EqualTo(1));
            RtspChunk theMessage = _receivedMessage[0];
            Assert.That(theMessage, Is.InstanceOf<RtspRequest>());
            using (Assert.EnterMultipleScope())
            {
                Assert.That(theMessage.Data.Length, Is.Zero);
                Assert.That(theMessage.SourcePort, Is.SameAs(testedListener));
            }

            var theRequest = theMessage as RtspRequest;
            Assert.That(theRequest, Is.Not.Null);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(theRequest.RequestTyped, Is.EqualTo(RtspRequest.RequestType.PLAY));
                Assert.That(theRequest.Headers, Has.Count.EqualTo(1));
                Assert.That(theRequest.CSeq, Is.EqualTo(835));
                Assert.That(theRequest.RtspUri?.ToString(), Is.EqualTo("rtsp://audio.example.com/audio"));

                Assert.That(_receivedData, Is.Empty);
            }
        }

        [Test]
        public async Task ReceiveResponseMessage()
        {
            string message = string.Empty;
            message += "RTSP/1.0 551 Option not supported\n";
            message += "CSeq: 302\n";
            message += "Unsupported: funky-feature\n";
            message += "\r\n";
            _mockTransport.GetStream().Returns(new InOutStream()
            {
                In = new MemoryStream(Encoding.UTF8.GetBytes(message)),
                Out = new MemoryStream()
            });

            // Setup test object.
            using var testedListener = new RtspListener(_mockTransport);
            testedListener.MessageReceived += MessageReceived;
            testedListener.DataReceived += DataReceived;

            // Run
            testedListener.Start();
            await WaitNMessageOrTimeout(1, 100);
            testedListener.Stop();

            // Check the transport was closed.
            _mockTransport.Received().Close();
            //Check the message received
            Assert.That(_receivedMessage, Has.Count.EqualTo(1));
            RtspChunk theMessage = _receivedMessage[0];
            Assert.That(theMessage, Is.InstanceOf<RtspResponse>());
            using (Assert.EnterMultipleScope())
            {
                Assert.That(theMessage.Data.Length, Is.Zero);
                Assert.That(theMessage.SourcePort, Is.SameAs(testedListener));
            }

            var theResponse = theMessage as RtspResponse;
            Assert.That(theResponse, Is.Not.Null);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(theResponse.ReturnCode, Is.EqualTo(551));
                Assert.That(theResponse.ReturnMessage, Is.EqualTo("Option not supported"));
                Assert.That(theResponse.Headers, Has.Count.EqualTo(2));
                Assert.That(theResponse.CSeq, Is.EqualTo(302));

                Assert.That(_receivedData, Is.Empty);
            }
        }

        [Test]
        public async Task ReceiveData()
        {
            var rnd = new Random();
            byte[] data = new byte[0x0234];
            rnd.NextBytes(data);

            byte[] buffer = new byte[data.Length + 4];
            buffer[0] = 0x24; // $
            buffer[1] = 11;
            buffer[2] = 0x02;
            buffer[3] = 0x34;
            Buffer.BlockCopy(data, 0, buffer, 4, data.Length);

            _mockTransport.GetStream().Returns(new InOutStream()
            {
                In = new MemoryStream(buffer),
                Out = new MemoryStream()
            });

            // Setup test object.
            using var testedListener = new RtspListener(_mockTransport);
            testedListener.MessageReceived += MessageReceived;
            testedListener.DataReceived += DataReceived;

            // Run
            testedListener.Start();
            await WaitNMessageOrTimeout(1, 500);
            testedListener.Stop();

            // Check the transport was closed.
            _mockTransport.Received().Close();
            using (Assert.EnterMultipleScope())
            {
                //Check the message received
                Assert.That(_receivedMessage, Is.Empty);
                Assert.That(_receivedData, Has.Count.EqualTo(1));
            }
            Assert.That(_receivedData[0], Is.InstanceOf<RtspData>());
            var dataMessage = _receivedData[0] as RtspData;

            Assert.That(dataMessage, Is.Not.Null);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(dataMessage.Channel, Is.EqualTo(11));
                Assert.That(dataMessage.SourcePort, Is.SameAs(testedListener));
                Assert.That(dataMessage.Data.ToArray(), Is.EqualTo(data));
            }
        }

        [Test]
        public async Task ReusedDataMessagesAreOneMessageOfEachPacketsBytes()
        {
            // two packets, of their bytes copied of the event: the message is filled again after it
            byte[] buffer = [0x24, 1, 0, 2, 0xAA, 0xBB, 0x24, 2, 0, 3, 0xCC, 0xDD, 0xEE];
            _mockTransport.GetStream().Returns(new InOutStream() { In = new MemoryStream(buffer), Out = new MemoryStream() });
            var seen = new List<(RtspChunk, int, byte[])>();

            using var testedListener = new RtspListener(_mockTransport) { ReuseDataMessages = true };
            testedListener.DataReceived += (_, e) =>
            {
                lock (_lock) seen.Add((e.Message, ((RtspData)e.Message).Channel, e.Message.Data.ToArray()));
                DataReceived(_, e);
            };
            testedListener.Start();
            await WaitNMessageOrTimeout(2, 500);
            testedListener.Stop();

            Assert.That(seen, Has.Count.EqualTo(2));
            using (Assert.EnterMultipleScope())
            {
                Assert.That(seen[1].Item1, Is.SameAs(seen[0].Item1));
                Assert.That(seen[0].Item2, Is.EqualTo(1));
                Assert.That(seen[0].Item3, Is.EqualTo(new byte[] { 0xAA, 0xBB }));
                Assert.That(seen[1].Item2, Is.EqualTo(2));
                Assert.That(seen[1].Item3, Is.EqualTo(new byte[] { 0xCC, 0xDD, 0xEE }));
            }
        }

        [Test]
        public async Task ReceiveDataInTwoPart()
        {
            var rnd = new Random();
            byte[] data = new byte[0x0234];
            rnd.NextBytes(data);

            byte[] buffer = new byte[data.Length + 4];
            buffer[0] = 0x24; // $
            buffer[1] = 11;
            buffer[2] = 0x02;
            buffer[3] = 0x34;
            Buffer.BlockCopy(data, 0, buffer, 4, data.Length);

            using var pipeServer = new AnonymousPipeServerStream();
            using var pipeClient = new AnonymousPipeClientStream(pipeServer.GetClientHandleAsString());

            _mockTransport.GetStream().Returns(new InOutStream()
            {
                In = pipeClient,
                Out = new MemoryStream()
            });

            // Setup test object.
            using var testedListener = new RtspListener(_mockTransport);
            testedListener.MessageReceived += MessageReceived;
            testedListener.DataReceived += DataReceived;

            // Run
            testedListener.Start();
            // first message in two part
            pipeServer.Write(buffer.AsSpan()[0..100]);
            await Task.Delay(20);
            pipeServer.Write(buffer.AsSpan()[100..]);
            // second message
            pipeServer.Write(buffer);
            // add some data not finished
            pipeServer.Write(buffer.AsSpan()[100..]);
            await WaitNMessageOrTimeout(2, 500);
            testedListener.Stop();

            // Check the transport was closed.
            _mockTransport.Received().Close();
            using (Assert.EnterMultipleScope())
            {
                //Check the message received
                Assert.That(_receivedMessage, Is.Empty);
                Assert.That(_receivedData, Has.Count.EqualTo(2));
            }
            Assert.That(_receivedData[0], Is.InstanceOf<RtspData>());
            var dataMessage = _receivedData[0] as RtspData;
            Assert.That(dataMessage, Is.Not.Null);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(dataMessage.Channel, Is.EqualTo(11));
                Assert.That(dataMessage.SourcePort, Is.SameAs(testedListener));
                Assert.That(dataMessage.Data.ToArray(), Is.EqualTo(data));
            }

            Assert.That(_receivedData[1], Is.InstanceOf<RtspData>());
            dataMessage = _receivedData[1] as RtspData;
            Assert.That(dataMessage, Is.Not.Null);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(dataMessage.Channel, Is.EqualTo(11));
                Assert.That(dataMessage.SourcePort, Is.SameAs(testedListener));
                Assert.That(dataMessage.Data.ToArray(), Is.EqualTo(data));
            }
        }
        
        [Test]
        public async Task ReceiveResponseWithDataAndOtherPacket()
        {
            var rnd = new Random();

            const string message =
                """
                RTSP/1.0 200 OK
                CSeq: 2
                Content-Type: application/sdp
                Content-Length: 123

                
                """;
            
            var data = new byte[123];
            rnd.NextBytes(data);
            
            const string message2 =
                """
                RTSP/1.0 200 OK
                CSeq: 3

                
                """; 


            using var pipeServer = new AnonymousPipeServerStream();
            using var pipeClient = new AnonymousPipeClientStream(pipeServer.GetClientHandleAsString());

            _mockTransport.GetStream().Returns(new InOutStream()
            {
                In = pipeClient,
                Out = new MemoryStream()
            });

            // Setup test object.
            using var testedListener = new RtspListener(_mockTransport);
            testedListener.MessageReceived += MessageReceived;
            testedListener.DataReceived += DataReceived;

            // Run
            testedListener.Start();
            pipeServer.Write(Encoding.UTF8.GetBytes(message));
            pipeServer.Write(data);
            pipeServer.Write(Encoding.UTF8.GetBytes(message2));
            await WaitNMessageOrTimeout(2, 500);
            testedListener.Stop();

            // Check the transport was closed.
            _mockTransport.Received().Close();
            using (Assert.EnterMultipleScope())
            {
                //Check the message received
                Assert.That(_receivedMessage, Has.Count.EqualTo(2));
                Assert.That(_receivedData, Is.Empty);
            }
            Assert.That(_receivedMessage[0], Is.InstanceOf<RtspResponse>());
            var response = _receivedMessage[0] as RtspResponse;
            Assert.That(response, Is.Not.Null);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(response.Data.ToArray(), Is.EqualTo(data));
                Assert.That(response.SourcePort, Is.SameAs(testedListener));
            }

            Assert.That(_receivedMessage[1], Is.InstanceOf<RtspResponse>());
            response = _receivedMessage[1] as RtspResponse;
            Assert.That(response, Is.Not.Null);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(response.SourcePort, Is.SameAs(testedListener));
                Assert.That(response.Data.ToArray(), Is.Empty);
            }
        }

        [Test]
        public async Task ReceiveNoMessage()
        {
            string message = string.Empty;
            _mockTransport.GetStream().Returns(new InOutStream()
            {
                In = new MemoryStream(Encoding.UTF8.GetBytes(message)),
                Out = new MemoryStream()
            });

            // Setup test object.
            using var testedListener = new RtspListener(_mockTransport);
            testedListener.MessageReceived += MessageReceived;
            testedListener.DataReceived += DataReceived;

            // Run
            testedListener.Start();
            await WaitNMessageOrTimeout(1, 100);
            testedListener.Stop();

            // Check the transport was closed.
            _mockTransport.Received().Close();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(_receivedMessage, Is.Empty);
                Assert.That(_receivedData, Is.Empty);
            }
        }

        [Test]
        public async Task ReceiveMessageInterrupt()
        {
            string message = string.Empty;
            message += "PLAY rtsp://audio.example.com/audio RTSP/1.";
            var stream = new MemoryStream(Encoding.UTF8.GetBytes(message));
            _mockTransport.GetStream().Returns(stream);

            // Setup test object.
            using var testedListener = new RtspListener(_mockTransport);
            testedListener.MessageReceived += MessageReceived;
            testedListener.DataReceived += DataReceived;

            // Run
            testedListener.Start();
            await WaitNMessageOrTimeout(1, 100);
            // No exception should be generated.
            stream.Close();

            // Check the transport was closed.
            _mockTransport.Received().Close();
            using (Assert.EnterMultipleScope())
            {
                //Check the message received
                Assert.That(_receivedMessage, Is.Empty);
                Assert.That(_receivedData, Is.Empty);
            }
        }

        [Test]
        public void SendMessage()
        {
            var stream = new MemoryStream();
            _mockTransport.GetStream().Returns(new InOutStream()
            {
                In = new InBlockingStream(),
                Out = stream,
            });

            // Setup test object.
            using var testedListener = new RtspListener(_mockTransport);
            testedListener.MessageReceived += MessageReceived;
            testedListener.DataReceived += DataReceived;
            testedListener.Start();

            RtspMessage message = new RtspRequestOptions();

            // Run
            var isSuccess = testedListener.SendMessage(message);

            Assert.That(isSuccess, Is.True);
            string result = Encoding.UTF8.GetString(stream.GetBuffer());
            result = result.TrimEnd('\0');
            Assert.That(result, Does.StartWith("OPTIONS * RTSP/1.0\r\n"));
            // packet without payload must end with double return
            Assert.That(result, Does.EndWith("\r\n\r\n"));
        }

        [Test]
        public async Task SendDataAsync()
        {
            const int dataLenght = 300;
            var outStream = new MemoryStream();
            InOutStream stream = new()
            {
                In = new InBlockingStream(),
                Out = outStream,
            };

            _mockTransport.GetStream().Returns(stream);

            // Setup test object.
            using var testedListener = new RtspListener(_mockTransport);
            testedListener.MessageReceived += MessageReceived;
            testedListener.DataReceived += DataReceived;
            testedListener.Start();

            var data = new RtspData
            {
                Channel = 12,
                Data = Enumerable.Range(0, dataLenght).Select(x => (byte)x).ToArray()
            };

            await testedListener.SendDataAsync(data);

            var result = outStream.GetBuffer();

            int index = 0;
            Assert.That(result, Has.Length.EqualTo(4 + dataLenght));
            Assert.That(result[index++], Is.EqualTo((byte)'$'));
            Assert.That(result[index++], Is.EqualTo(data.Channel));
            Assert.That(result[index++], Is.EqualTo((dataLenght & 0xFF00) >> 8));
            Assert.That(result[index++], Is.EqualTo(dataLenght & 0x00FF));
            byte[] dataArray = data.Data.ToArray();
            for (int i = 0; i < dataLenght; i++)
            {
                Assert.That(result[index++], Is.EqualTo(dataArray[i]));
            }
        }

        [Test]
        public void SendDataSync()
        {
            const int dataLenght = 45;

            var stream = new MemoryStream();
            _mockTransport.GetStream().Returns(new InOutStream()
            {
                In = new InBlockingStream(),
                Out = stream
            });

            // Setup test object.
            using var testedListener = new RtspListener(_mockTransport);
            testedListener.MessageReceived += MessageReceived;
            testedListener.DataReceived += DataReceived;
            testedListener.Start();

            var data = new RtspData
            {
                Channel = 12,
                Data = Enumerable.Range(0, dataLenght).Select(x => (byte)x).ToArray()
            };

            // Run
            testedListener.SendData(data.Channel, data.Data);

            var result = stream.GetBuffer();

            int index = 0;
            Assert.That(result[index++], Is.EqualTo((byte)'$'));
            Assert.That(result[index++], Is.EqualTo(data.Channel));
            Assert.That(result[index++], Is.EqualTo((dataLenght & 0xFF00) >> 8));
            Assert.That(result[index++], Is.EqualTo(dataLenght & 0x00FF));
            byte[] dataArray = data.Data.ToArray();
            for (int i = 0; i < dataLenght; i++)
            {
                Assert.That(result[index++], Is.EqualTo(dataArray[i]));
            }
        }

        [Test]
        public void SendDataOfSeveralPacketsWritesEachAsSendDataOfOne()
        {
            var stream = new MemoryStream();
            _mockTransport.GetStream().Returns(new InOutStream()
            {
                In = new InBlockingStream(),
                Out = stream
            });

            using var testedListener = new RtspListener(_mockTransport);
            testedListener.Start();

            byte[] first = [1, 2, 3], second = Enumerable.Range(0, 300).Select(x => (byte)x).ToArray();
            testedListener.SendData(2, new List<Memory<byte>> { first, second });

            byte[] expected = new byte[] { (byte)'$', 2, 0, 3 }.Concat(first).Concat(new byte[] { (byte)'$', 2, 300 >> 8, 300 & 0xFF }).Concat(second).ToArray();
            Assert.That(stream.ToArray(), Is.EqualTo(expected));
        }

        [Test]
        public void SendDataTooLargeAsync()
        {
            const int dataLenght = 0x10001;

            var stream = new MemoryStream();
            _mockTransport.GetStream().Returns(new InOutStream()
            {
                In = new InBlockingStream(),
                Out = stream,
            });

            // Setup test object.
            using var testedListener = new RtspListener(_mockTransport);
            testedListener.MessageReceived += MessageReceived;
            testedListener.DataReceived += DataReceived;

            var data = new RtspData
            {
                Channel = 12,
                Data = new byte[dataLenght]
            };

            Assert.That(
                () => testedListener.SendDataAsync(data)
                , Throws.InstanceOf<ArgumentException>());
        }

        [Test]
        public void SendDataTooLargeSync()
        {
            const int dataLenght = 0x10001;

            var stream = new MemoryStream();
            _mockTransport.GetStream().Returns(stream);

            // Setup test object.
            using var testedListener = new RtspListener(_mockTransport);
            testedListener.MessageReceived += MessageReceived;
            testedListener.DataReceived += DataReceived;

            var data = new RtspData
            {
                Channel = 12,
                Data = new byte[dataLenght]
            };

            Assert.That(
                () => testedListener.SendData(data.Channel, data.Data),
                Throws.InstanceOf<ArgumentException>());
        }

        [Test]
        public async Task InterleavedDataHeaderSplitAcrossPipeSegments()
        {
            var payload = new byte[] { 1, 2, 3, 4, 5 };
            var size = payload.Length;
            byte channel = 7;

            // Setup test object.
            using var testedListener = new RtspListener(_mockTransport);

            var reader = PipeReader.Create(
                Utils.Tests.ReadOnlySequenceExtensionsTests.CreateSequence(
                    [(byte)'$'],
                    [channel, (byte)(size >> 8), (byte)(size & 0xFF)],
                    payload));

            var message = await testedListener.ReadOneMessageAsync(reader);
            Assert.That(message, Is.Not.Null, "Message should be parsed correctly even with split header");
            Assert.That(message, Is.InstanceOf<RtspData>());

            var dataMsg = (RtspData)message;
            using (Assert.EnterMultipleScope())
            {
                Assert.That(dataMsg.Channel, Is.EqualTo(channel));
                Assert.That(dataMsg.Data.Length, Is.EqualTo(payload.Length));
                Assert.That(dataMsg.Data.ToArray(), Is.EqualTo(payload));
            }
        }
    }
}