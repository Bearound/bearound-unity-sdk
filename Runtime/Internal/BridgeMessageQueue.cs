using System.Collections.Generic;

namespace BearoundSDK.Internal
{
    internal struct BridgeMessage
    {
        public string SessionId, Kind, RequestId, Name, Json;
        internal long Sequence;
    }

    // Unity can pause for minutes while native callbacks keep arriving. Evict old events on
    // arrival, preserving every response and the relative order of all retained messages.
    internal sealed class BridgeMessageQueue
    {
        const int MaxEvents = 256;
        readonly object _gate = new object();
        readonly Queue<BridgeMessage> _events = new Queue<BridgeMessage>();
        readonly Queue<BridgeMessage> _responses = new Queue<BridgeMessage>();
        long _sequence;

        public void Enqueue(BridgeMessage message)
        {
            lock (_gate)
            {
                message.Sequence = ++_sequence;
                if (message.Kind == "event")
                {
                    if (_events.Count == MaxEvents) _events.Dequeue();
                    _events.Enqueue(message);
                }
                else if (message.Kind == "response")
                {
                    _responses.Enqueue(message);
                }
            }
        }

        public bool TryDequeue(out BridgeMessage message)
        {
            lock (_gate)
            {
                if (_events.Count == 0 && _responses.Count == 0)
                {
                    message = default;
                    return false;
                }
                bool nextIsEvent = _responses.Count == 0 ||
                    (_events.Count > 0 && _events.Peek().Sequence < _responses.Peek().Sequence);
                message = nextIsEvent ? _events.Dequeue() : _responses.Dequeue();
                return true;
            }
        }
    }
}
