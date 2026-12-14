using System;

namespace GotoCore.Requests
{
    public static class SerializerConformance
    {
        /// <summary>
        /// Checks that <paramref name="sample"/> survives a serializer round trip without losing data:
        /// serializing the decoded value must give the same text. Use it in tests and at server startup for
        /// every message type. Throws <see cref="InvalidOperationException"/> on a mismatch.
        /// </summary>
        public static void VerifyRoundTrip<T>(IMessageSerializer serializer, T sample)
        {
            if (serializer == null) throw new ArgumentNullException(nameof(serializer));

            var first = serializer.Serialize(sample);
            var second = serializer.Serialize(serializer.Deserialize<T>(first));
            if (first != second)
                throw new InvalidOperationException(
                    "Round trip of " + typeof(T).Name + " lost data: '" + first + "' became '" + second +
                    "'. Messages need public non-readonly fields and a parameterless constructor (see README).");
        }
    }
}
