namespace BearoundSDK
{
    /// <summary>An asynchronous error reported by the native SDK.</summary>
    public sealed class BearoundError
    {
        public string Message { get; }

        internal BearoundError(string message)
        {
            Message = message ?? string.Empty;
        }

        public override string ToString() => Message;
    }
}
