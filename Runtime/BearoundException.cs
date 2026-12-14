using System;

namespace BearoundSDK
{
    /// <summary>Thrown by the awaited API calls when the native layer reports an error.</summary>
    public sealed class BearoundException : Exception
    {
        /// <summary>For example INVALID_ARGUMENT, NATIVE_ERROR, PROTOCOL_MISMATCH or SESSION_CLOSED.</summary>
        public string Code { get; }

        public BearoundException(string code, string message) : base(message)
        {
            Code = code ?? string.Empty;
        }
    }
}
