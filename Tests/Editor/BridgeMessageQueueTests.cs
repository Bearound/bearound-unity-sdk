using System.Threading.Tasks;
using BearoundSDK.Internal;
using NUnit.Framework;

namespace BearoundSDK.Tests
{
    public class BridgeMessageQueueTests
    {
        [Test]
        public void PauseKeepsOnlyNewestEventsWithoutLosingOrReorderingResponses()
        {
            var queue = new BridgeMessageQueue();
            queue.Enqueue(new BridgeMessage { Kind = "response", RequestId = "before" });
            for (int i = 0; i < 10000; ++i)
            {
                if (i == 9900) queue.Enqueue(new BridgeMessage { Kind = "response", RequestId = "during" });
                queue.Enqueue(new BridgeMessage { Kind = "event", Json = i.ToString() });
            }
            queue.Enqueue(new BridgeMessage { Kind = "response", RequestId = "after" });

            Assert.AreEqual("before", Take(queue).RequestId);
            for (int i = 10000 - 256; i < 10000; ++i)
            {
                if (i == 9900) Assert.AreEqual("during", Take(queue).RequestId);
                Assert.AreEqual(i.ToString(), Take(queue).Json);
            }
            Assert.AreEqual("after", Take(queue).RequestId);
            Assert.IsFalse(queue.TryDequeue(out _));
        }

        [Test]
        public void ConcurrentWritersKeepEveryResponseAndPreserveOrderPerWriter()
        {
            var queue = new BridgeMessageQueue();
            const int writers = 4;
            const int count = 1000;
            Parallel.For(0, writers, writer =>
            {
                for (int i = 0; i < count; ++i)
                {
                    queue.Enqueue(new BridgeMessage { Kind = "event" });
                    queue.Enqueue(new BridgeMessage { Kind = "response", SessionId = writer.ToString(), RequestId = i.ToString() });
                }
            });

            var next = new int[writers];
            int events = 0;
            while (queue.TryDequeue(out var message))
            {
                if (message.Kind == "event") ++events;
                else Assert.AreEqual((next[int.Parse(message.SessionId)]++).ToString(), message.RequestId);
            }
            Assert.AreEqual(256, events);
            Assert.That(next, Is.All.EqualTo(count));
        }

        static BridgeMessage Take(BridgeMessageQueue queue)
        {
            Assert.IsTrue(queue.TryDequeue(out var message));
            return message;
        }
    }
}
