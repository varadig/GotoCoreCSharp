using System;
using System.Text.Json;
using GotoCore.Requests;
using NUnit.Framework;

namespace GotoCore.Tests.Server
{
    public class SerializerConformanceTests
    {
        public readonly struct ReadonlyMessage
        {
            public ReadonlyMessage(int amount) => Amount = amount;
            public int Amount { get; }
        }

        public struct FieldMessage
        {
            public int Amount;
        }

        private sealed class SystemTextJsonSerializer : IMessageSerializer
        {
            private static readonly JsonSerializerOptions Options = new JsonSerializerOptions { IncludeFields = true };

            public string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
            public T Deserialize<T>(string payload) => JsonSerializer.Deserialize<T>(payload, Options);
        }

        [Test]
        public void ReadonlyStructWithGetOnlyProperties_FailsConformance()
        {
            Assert.Throws<InvalidOperationException>(() =>
                SerializerConformance.VerifyRoundTrip(new SystemTextJsonSerializer(), new ReadonlyMessage(5)));
        }

        [Test]
        public void PublicFieldMessage_PassesConformance()
        {
            Assert.DoesNotThrow(() =>
                SerializerConformance.VerifyRoundTrip(new SystemTextJsonSerializer(), new FieldMessage { Amount = 5 }));
        }

        [Test]
        public void Envelopes_RoundTripWithSystemTextJson()
        {
            var serializer = new SystemTextJsonSerializer();
            var envelope = new RequestEnvelope { ProtocolVersion = RequestProtocol.Version, RouteName = "r", RequestId = "id", Payload = "{}" };
            var reply = new ResponseEnvelope { Error = new WireError { Code = "c", Message = "m" } };

            Assert.DoesNotThrow(() => SerializerConformance.VerifyRoundTrip(serializer, envelope));
            Assert.DoesNotThrow(() => SerializerConformance.VerifyRoundTrip(serializer, reply));
        }
    }
}
