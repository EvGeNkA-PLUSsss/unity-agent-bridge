using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;

namespace AgentBridge
{
    internal sealed class BridgeRequest
    {
        public string Method = "GET";
        public string Path = "/";
        public Dictionary<string, string> Query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string Body = string.Empty;
    }

    internal sealed class BridgeResponse
    {
        public bool Success;
        public object Data;
        public string Error;
        public int Status = 200;

        public static BridgeResponse Ok(object data)
        {
            return new BridgeResponse { Success = true, Data = data, Status = 200 };
        }

        public static BridgeResponse Fail(string error, int status = 200)
        {
            return new BridgeResponse { Success = false, Error = error, Status = status };
        }

        public string ToJson()
        {
            var d = new Dictionary<string, object>();
            d["ok"] = Success;
            if (Success) d["data"] = Data;
            else d["error"] = Error;
            return Json.Serialize(d);
        }
    }

    /// <summary>
    /// Минимальный HTTP/1.1 поверх TcpListener: без http.sys и без прав администратора.
    /// </summary>
    internal static class HttpIo
    {
        private const int MaxHeaderBytes = 256 * 1024;
        private const int MaxBodyBytes = 16 * 1024 * 1024;

        public static BridgeRequest ReadRequest(NetworkStream stream)
        {
            var buffer = new List<byte>(8192);
            var chunk = new byte[8192];
            int headerEnd = -1;

            while (headerEnd < 0)
            {
                int read = stream.Read(chunk, 0, chunk.Length);
                if (read <= 0) return null;
                for (int i = 0; i < read; i++) buffer.Add(chunk[i]);
                headerEnd = FindHeaderEnd(buffer);
                if (headerEnd < 0 && buffer.Count > MaxHeaderBytes) return null;
            }

            string headerText = Encoding.ASCII.GetString(buffer.ToArray(), 0, headerEnd);
            var request = new BridgeRequest();

            string[] lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0) return null;

            string[] requestLine = lines[0].Split(' ');
            if (requestLine.Length < 2) return null;
            request.Method = requestLine[0].ToUpperInvariant();
            string target = requestLine[1];

            int question = target.IndexOf('?');
            string rawPath = question >= 0 ? target.Substring(0, question) : target;
            request.Path = Uri.UnescapeDataString(rawPath);
            if (question >= 0) ParseQuery(target.Substring(question + 1), request.Query);

            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (string.IsNullOrEmpty(line)) continue;
                int colon = line.IndexOf(':');
                if (colon <= 0) continue;
                string key = line.Substring(0, colon).Trim();
                string value = line.Substring(colon + 1).Trim();
                request.Headers[key] = value;
            }

            int bodyStart = headerEnd + 4;
            var bodyBytes = new List<byte>(Math.Max(0, buffer.Count - bodyStart));
            for (int i = bodyStart; i < buffer.Count; i++) bodyBytes.Add(buffer[i]);

            int contentLength = 0;
            string lengthText;
            bool hasLength = request.Headers.TryGetValue("Content-Length", out lengthText) &&
                             int.TryParse(lengthText, out contentLength) && contentLength >= 0;

            string transferEncoding;
            if (request.Headers.TryGetValue("Transfer-Encoding", out transferEncoding) &&
                transferEncoding.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                throw new InvalidOperationException("Chunked body не поддерживается, используйте Content-Length");
            }

            if (hasLength)
            {
                if (contentLength > MaxBodyBytes) throw new InvalidOperationException("Тело запроса слишком большое");
                while (bodyBytes.Count < contentLength)
                {
                    int need = Math.Min(contentLength - bodyBytes.Count, chunk.Length);
                    int read = stream.Read(chunk, 0, need);
                    if (read <= 0) break;
                    for (int i = 0; i < read; i++) bodyBytes.Add(chunk[i]);
                }
                if (bodyBytes.Count > contentLength) bodyBytes.RemoveRange(contentLength, bodyBytes.Count - contentLength);
            }

            if (bodyBytes.Count > 0) request.Body = Encoding.UTF8.GetString(bodyBytes.ToArray());
            return request;
        }

        public static void WriteResponse(NetworkStream stream, BridgeResponse response)
        {
            string payload = response.ToJson();
            byte[] body = Encoding.UTF8.GetBytes(payload);
            string statusText = response.Status == 200 ? "OK" : (response.Status == 400 ? "Bad Request" : (response.Status == 404 ? "Not Found" : "Internal Server Error"));
            var header = new StringBuilder();
            header.Append("HTTP/1.1 ").Append(response.Status).Append(' ').Append(statusText).Append("\r\n");
            header.Append("Content-Type: application/json; charset=utf-8\r\n");
            header.Append("Content-Length: ").Append(body.Length).Append("\r\n");
            header.Append("Cache-Control: no-store\r\n");
            header.Append("Access-Control-Allow-Origin: *\r\n");
            header.Append("Access-Control-Allow-Headers: *\r\n");
            header.Append("Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n");
            header.Append("Connection: close\r\n\r\n");

            byte[] headerBytes = Encoding.ASCII.GetBytes(header.ToString());
            stream.Write(headerBytes, 0, headerBytes.Length);
            stream.Write(body, 0, body.Length);
            stream.Flush();
        }

        private static int FindHeaderEnd(List<byte> buffer)
        {
            for (int i = 3; i < buffer.Count; i++)
            {
                if (buffer[i] == (byte)'\n' && buffer[i - 1] == (byte)'\r' &&
                    buffer[i - 2] == (byte)'\n' && buffer[i - 3] == (byte)'\r')
                {
                    return i - 3;
                }
            }
            return -1;
        }

        private static void ParseQuery(string query, Dictionary<string, string> into)
        {
            if (string.IsNullOrEmpty(query)) return;
            string[] pairs = query.Split('&');
            foreach (string pair in pairs)
            {
                if (pair.Length == 0) continue;
                int eq = pair.IndexOf('=');
                string key = eq >= 0 ? pair.Substring(0, eq) : pair;
                string value = eq >= 0 ? pair.Substring(eq + 1) : string.Empty;
                into[Uri.UnescapeDataString(key)] = Uri.UnescapeDataString(value.Replace('+', ' '));
            }
        }
    }
}
