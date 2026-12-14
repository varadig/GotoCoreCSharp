using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GotoCore.Requests;
using UnityEngine;
using UnityEngine.Networking;

namespace GotoCore.Samples.ClientServer
{
    /// <summary>Sends envelopes as JSON to POST /rpc. SAMPLE: not compiled in this repository.</summary>
    public sealed class UnityHttpTransport : IRemoteTransport
    {
        private readonly string _url;
        private readonly Func<string> _authorization;

        /// <param name="authorization">Returns the Authorization header value for each call, e.g. "Bearer &lt;steam ticket&gt;".</param>
        public UnityHttpTransport(string url, Func<string> authorization)
        {
            _url = url;
            _authorization = authorization;
        }

        public async Task<ResponseEnvelope> SendAsync(RequestEnvelope envelope, CancellationToken cancellationToken)
        {
            var body = Encoding.UTF8.GetBytes(JsonUtility.ToJson(envelope));
            using (var request = new UnityWebRequest(_url, UnityWebRequest.kHttpVerbPOST))
            {
                request.uploadHandler = new UploadHandlerRaw(body);
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");
                request.SetRequestHeader("Authorization", _authorization());

                using (cancellationToken.Register(request.Abort))
                {
                    var operation = request.SendWebRequest();
                    while (!operation.isDone)
                    {
                        // Runs on the main thread: Unity's SynchronizationContext resumes this method there.
                        await Task.Yield();
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (request.result != UnityWebRequest.Result.Success)
                    throw new IOException(request.error);

                return JsonUtility.FromJson<ResponseEnvelope>(request.downloadHandler.text);
            }
        }
    }

    /// <summary>JsonUtility-based payload serializer for the client. Follows the same message rules as the server.</summary>
    public sealed class UnityJsonSerializer : IMessageSerializer
    {
        public string Serialize<T>(T value) => JsonUtility.ToJson(value);

        public T Deserialize<T>(string payload) => JsonUtility.FromJson<T>(payload);
    }
}
