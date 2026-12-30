using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ZZZScannerHelper;

internal static partial class Program
{
    private sealed partial class DirectForkHttpHelperServer
    {
        private async Task HandleAsync(HttpListenerContext context, CancellationToken token)
        {
            var origin = context.Request.Headers["Origin"];
            if (!HasFixedLoopbackHost(context.Request))
            {
                context.Response.StatusCode = 403;
                context.Response.Close();
                return;
            }
            AddCors(context.Response, origin);
            try
            {
                if (context.Request.HttpMethod == "OPTIONS")
                {
                    context.Response.StatusCode = IsAllowedOrigin(origin) ? 204 : 403;
                    context.Response.Close();
                    return;
                }
                var path = context.Request.Url?.AbsolutePath ?? "/";
                if (context.Request.HttpMethod == "GET" && (path == "/" || path == "/identity"))
                {
                    await JsonAsync(context.Response, 200, new JsonObject { ["service"] = ServiceName, ["version"] = HelperVersion, ["installerVersion"] = ScannerInstallerIdentity.ReadVersion(), ["protocolVersion"] = ProtocolVersion, ["transport"] = "direct-fork-http", ["accountWriteEnabled"] = false, ["importAccess"] = false, ["capabilities"] = new JsonArray("incremental_prefix", "idle_exit", "scan_escape") }, token);
                    return;
                }
                if (context.Request.HttpMethod == "POST" && path == "/token")
                {
                    var builtInClientOrigin = ScannerOriginPolicy.IsAllowedClientOrigin(origin, null);
                    if (!IsAllowedOrigin(origin) || (!builtInClientOrigin && _launchOrigin is not null &&
                        !string.Equals(_launchOrigin, origin, StringComparison.OrdinalIgnoreCase)))
                    {
                        await JsonAsync(context.Response, 403, new JsonObject { ["error"] = "origin_not_allowed" }, token);
                        return;
                    }
                    // The player already initiated pairing on the trusted site. Keep the
                    // exact-origin gate and short-lived token without a second Windows dialog.
                    var issued = _pairings.Issue(origin!, DateTimeOffset.UtcNow);
                    _lifetime.Idle.Paired(issued);
                    await JsonAsync(context.Response, 200, new JsonObject { ["token"] = issued }, token);
                    return;
                }
                if (!string.IsNullOrWhiteSpace(origin) && !IsAllowedOrigin(origin))
                {
                    await JsonAsync(context.Response, 403, new JsonObject { ["error"] = "origin_not_allowed" }, token);
                    return;
                }
                if (!Authorized(context.Request))
                {
                    await JsonAsync(context.Response, 401, new JsonObject { ["error"] = "invalid_session_token" }, token);
                    return;
                }

                var owner = context.Request.Headers["X-Soda-Scanner-Token"]!;
                if (context.Request.HttpMethod == "POST" && path == "/api/revoke")
                {
                    _pairings.Revoke(owner);
                    lock (_gate)
                    {
                        _lifetime.Idle.Finish(owner);
                        foreach (var (client, session) in _eventClients)
                        {
                            if (session != owner) continue;
                            _eventClients.Remove(client);
                            _eventWriteGates.Remove(client);
                            try { client.Close(); } catch { }
                        }
                    }
                    await JsonAsync(context.Response, 200, new JsonObject { ["revoked"] = true }, token);
                    return;
                }

                if (context.Request.HttpMethod == "GET" && path == "/api/health")
                {
                    await JsonAsync(context.Response, 200, new JsonObject { ["ok"] = true, ["binding"] = $"127.0.0.1:{Port}", ["discMarkVersion"] = DiscMarkPlan.Version, ["accountWriteEnabled"] = false, ["importAccess"] = false }, token);
                    return;
                }
                if (context.Request.HttpMethod == "GET" && path == "/api/snapshot")
                {
                    await NodeAsync(context.Response, 200, Snapshot(), token);
                    return;
                }
                if (context.Request.HttpMethod == "GET" && path == "/api/events")
                {
                    context.Response.StatusCode = 200;
                    context.Response.ContentType = "text/event-stream";
                    context.Response.Headers["Cache-Control"] = "no-store";
                    context.Response.SendChunked = true;
                    lock (_gate) _eventClients.Add(context.Response, owner);
                    await EventAsync(context.Response, Snapshot(), token);
                    return;
                }
                if (context.Request.HttpMethod == "POST" && path == "/api/retry")
                {
                    await _initialization.WaitAsync(token);
                    RefreshRuntime();
                    _lifetime.Idle.Paired(owner);
                    await NodeAsync(context.Response, 200, Snapshot(), token);
                    return;
                }
                if (context.Request.HttpMethod == "POST" && path.StartsWith("/api/marks/stop/", StringComparison.Ordinal))
                {
                    bool stopped;
                    lock (_gate)
                    {
                        stopped = _markRoot is not null && _jobs.IsBusy &&
                            path == "/api/marks/stop/" + _snapshot["discMarks"]?["id"]?.GetValue<string>();
                        if (stopped) { StopDirectFork(); _lifetime.Stop(owner); }
                    }
                    await JsonAsync(context.Response, stopped ? 200 : 409, new JsonObject { ["stopped"] = stopped }, token);
                    return;
                }
                if (context.Request.HttpMethod == "POST" && path == "/api/marks")
                {
                    await StartMarksAsync(context, token);
                    return;
                }
                if (context.Request.HttpMethod == "POST" && path == "/api/start")
                {
                    string? requestBody = null;
                    if (context.Request.HasEntityBody)
                    {
                        if (context.Request.ContentLength64 > 4096)
                        {
                            await JsonAsync(context.Response, 400, new JsonObject { ["error"] = "invalid_scan_request" }, token);
                            return;
                        }
                        using var reader = new StreamReader(context.Request.InputStream, context.Request.ContentEncoding ?? Encoding.UTF8);
                        requestBody = await reader.ReadToEndAsync(token);
                    }
                    if (!TryParseStartScanRequest(requestBody, out var maxItems, out var startError))
                    {
                        await JsonAsync(context.Response, 400, new JsonObject { ["error"] = startError ?? "invalid_scan_request" }, token);
                        return;
                    }
                    await _initialization.WaitAsync(token);
                    StartDirectFork(owner, maxItems);
                    await NodeAsync(context.Response, 202, Snapshot(), token);
                    return;
                }
                if (context.Request.HttpMethod == "POST" && path is "/api/pause" or "/api/stop")
                {
                    await _initialization.WaitAsync(token);
                    StopDirectFork();
                    _lifetime.Stop(owner);
                    await NodeAsync(context.Response, 200, Snapshot(), token);
                    return;
                }
                if (context.Request.HttpMethod == "POST" && path == "/api/result")
                {
                    var current = CaptureResult();
                    if (current is null)
                    {
                        await JsonAsync(context.Response, 409, new JsonObject { ["error"] = "result_not_ready" }, token);
                        return;
                    }
                    await JsonAsync(context.Response, 200, new JsonObject { ["resultFileHandle"] = current.Handle, ["resultStatus"] = current.Status, ["accountWriteEnabled"] = false, ["importAccess"] = false, ["preflight"] = "not_run", ["arm"] = "not_run", ["import"] = "not_run" }, token);
                    lock (_gate)
                        if (_resultHandle == current.Handle && _resultPath == current.Path)
                            _lifetime.Offered();
                    return;
                }
                var match = Regex.Match(path, "^/api/result/([^/]+)(?:/evidence/([^/]+)(?:/(detail|card))?)?$");
                if (context.Request.HttpMethod == "GET" && match.Success)
                {
                    var handle = Uri.UnescapeDataString(match.Groups[1].Value);
                    var current = CaptureResult();
                    if (current is null || !string.Equals(handle, current.Handle, StringComparison.Ordinal))
                    {
                        await JsonAsync(context.Response, 409, new JsonObject { ["error"] = "result_handle_invalid" }, token);
                        return;
                    }
                    if (!match.Groups[2].Success)
                    {
                        var staging = BrowserScopedStaging(current);
                        var review = ScannerHostLifetime.NeedsEvidence(current.Status, staging["items"]!.AsArray());
                        await NodeAsync(context.Response, 200, staging, token);
                        ResultDelivered(current, owner, review);
                        return;
                    }
                    var itemId = Uri.UnescapeDataString(match.Groups[2].Value);
                    if (!match.Groups[3].Success)
                    {
                        var item = ResultItem(current.Path, itemId);
                        var encodedHandle = Uri.EscapeDataString(handle);
                        var encodedItem = Uri.EscapeDataString(itemId);
                        await JsonAsync(context.Response, 200, new JsonObject { ["availability"] = "available", ["detailSrc"] = $"/api/result/{encodedHandle}/evidence/{encodedItem}/detail", ["cardSrc"] = $"/api/result/{encodedHandle}/evidence/{encodedItem}/card", ["visualDetailHash"] = item["evidence"]?["visualDetailHash"]?.GetValue<string>() ?? "" }, token);
                        ResultDelivered(current, owner, true);
                        return;
                    }
                    await EvidenceAsync(context.Response, current, itemId, match.Groups[3].Value, token);
                    ResultDelivered(current, owner, true);
                    return;
                }
                await JsonAsync(context.Response, 404, new JsonObject { ["error"] = "not_found" }, token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                HelperLog.RecordException("direct_fork_helper_request", "helper", ex);
                if (context.Response.OutputStream.CanWrite) await JsonAsync(context.Response, 500, new JsonObject { ["error"] = "helper_request_failed" }, token);
            }
        }

        private bool Authorized(HttpListenerRequest request)
        {
            return _pairings.Authorized(request.Headers["X-Soda-Scanner-Token"],
                request.Headers["Origin"], DateTimeOffset.UtcNow);
        }

        private static bool HasFixedLoopbackHost(HttpListenerRequest request)
        {
            if (request.LocalEndPoint is not IPEndPoint local || !IPAddress.IsLoopback(local.Address))
            {
                return false;
            }

            return string.Equals(request.UserHostName, $"127.0.0.1:{local.Port}",
                StringComparison.OrdinalIgnoreCase);
        }

        private sealed record CompletedResult(string Path, string Handle, string EvidenceRoot, string Status);

        private void ResultDelivered(CompletedResult current, string owner, bool review)
        {
            lock (_gate)
                if (_resultHandle == current.Handle && _resultPath == current.Path)
                    _lifetime.Delivered(owner, review);
        }

        private CompletedResult? CaptureResult()
        {
            lock (_gate)
                return _resultPath is null || _resultHandle is null || _evidenceRoot is null ? null :
                    new CompletedResult(_resultPath, _resultHandle, _evidenceRoot, SummaryString("resultStatus"));
        }

        private JsonObject BrowserScopedStaging(CompletedResult current)
        {
            var root = JsonNode.Parse(File.ReadAllText(current.Path))!.AsObject();
            foreach (var node in root["items"]!.AsArray())
            {
                var item = node!.AsObject();
                var evidence = item["evidence"]!.AsObject();
                var id = item["id"]!.GetValue<string>();
                evidence["detailPath"] = $"opaque:{current.Handle}:{id}:detail";
                evidence["cardPath"] = $"opaque:{current.Handle}:{id}:card";
            }
            var identity = new JsonArray(root["items"]!.AsArray().OrderBy(item => item!["sequence"]!.GetValue<int>()).Select(item =>
            {
                var source = item!.AsObject();
                var target = new JsonObject();
                foreach (var name in new[] { "id", "batchId", "sequence", "sourceIdentity", "duplicate", "fingerprint", "lockState", "candidate", "fields", "confirmations", "issues", "state", "evidence" }) target[name] = source[name]?.DeepClone();
                return (JsonNode)target;
            }).ToArray());
            var canonical = BrowserCanonicalJson(identity);
            root["batch"]!["manifest"]!["payloadHash"] = "sha256:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
            return root;
        }

        private static JsonObject ResultItem(string path, string id) => JsonNode.Parse(File.ReadAllText(path))!["items"]!.AsArray().Select(node => node!.AsObject()).Single(item => item["id"]!.GetValue<string>() == id);

        private static async Task EvidenceAsync(HttpListenerResponse response, CompletedResult current, string itemId, string kind, CancellationToken token)
        {
            var source = ResultItem(current.Path, itemId)["evidence"]?[kind == "detail" ? "detailPath" : "cardPath"]?.GetValue<string>() ?? throw new InvalidDataException("result_evidence_unavailable");
            var path = Path.GetFullPath(source);
            var allowed = Path.GetFullPath(current.EvidenceRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!path.StartsWith(allowed, StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) throw new InvalidDataException("result_evidence_out_of_scope");
            var bytes = await File.ReadAllBytesAsync(path, token);
            response.StatusCode = 200; response.ContentType = "image/png"; response.Headers["Cache-Control"] = "no-store"; response.Headers["X-Content-Type-Options"] = "nosniff"; response.ContentLength64 = bytes.Length;
            await response.OutputStream.WriteAsync(bytes, token); response.Close();
        }

        private void Publish()
        {
            HttpListenerResponse[] clients;
            JsonObject snapshot;
            lock (_gate) { clients = [.. _eventClients.Keys]; snapshot = Snapshot(); }
            foreach (var response in clients) _ = SendEventAsync(response, snapshot);
        }

        private async Task SendEventAsync(HttpListenerResponse response, JsonNode snapshot)
        {
            if (!_lifetime.Idle.TryEnter()) return;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try { await EventAsync(response, snapshot, timeout.Token); }
            catch
            {
                lock (_gate) { _eventClients.Remove(response); _eventWriteGates.Remove(response); }
                try { response.Close(); } catch { }
            }
            finally { _lifetime.Idle.Leave(); }
        }

        private async Task SendHeartbeatsAsync(CancellationToken token)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
            try
            {
                while (await timer.WaitForNextTickAsync(token))
                {
                    HttpListenerResponse[] clients;
                    lock (_gate) clients = [.. _eventClients.Keys];
                    foreach (var response in clients) _ = SendHeartbeatAsync(response, token);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        }

        private async Task SendHeartbeatAsync(HttpListenerResponse response, CancellationToken token)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try { await WriteDirectForkFrameAsync(response.OutputStream, EventWriteGate(response), ": keepalive\n\n", timeout.Token); }
            catch
            {
                lock (_gate) { _eventClients.Remove(response); _eventWriteGates.Remove(response); }
                try { response.Close(); } catch { }
            }
        }

        private static JsonObject InitialSnapshot() => new()
        {
            ["state"] = "connecting",
            ["permission"] = "checking",
            ["readiness"] = new JsonObject { ["helperConnected"] = true, ["gameFrameReadable"] = false, ["accountWriteEnabled"] = false },
            ["config"] = new JsonObject { ["scopeLabel"] = "完整驱动盘仓库 · 当场读取数量", ["localOnly"] = true, ["reviewPolicyLabel"] = "领域证据不足时保留检查", ["safeStopAvailable"] = true }
        };

        private static void AddCors(HttpListenerResponse response, string? origin)
        {
            if (IsAllowedOrigin(origin)) response.Headers["Access-Control-Allow-Origin"] = origin;
            response.Headers["Vary"] = "Origin"; response.Headers["Access-Control-Allow-Headers"] = "Content-Type, X-Soda-Scanner-Token"; response.Headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS"; response.Headers["Access-Control-Allow-Private-Network"] = "true";
        }
        private static async Task JsonAsync(HttpListenerResponse response, int status, JsonObject value, CancellationToken token) => await BytesAsync(response, status, Encoding.UTF8.GetBytes(value.ToJsonString()), token);
        private static async Task NodeAsync(HttpListenerResponse response, int status, JsonNode value, CancellationToken token) => await BytesAsync(response, status, Encoding.UTF8.GetBytes(value.ToJsonString()), token);
        private static async Task BytesAsync(HttpListenerResponse response, int status, byte[] bytes, CancellationToken token) { response.StatusCode = status; response.ContentType = "application/json; charset=utf-8"; response.Headers["Cache-Control"] = "no-store"; response.ContentLength64 = bytes.Length; await response.OutputStream.WriteAsync(bytes, token); response.Close(); }
        private Task EventAsync(HttpListenerResponse response, JsonNode value, CancellationToken token)
            => WriteDirectForkEventAsync(response.OutputStream, EventWriteGate(response), value, token);

        private SemaphoreSlim EventWriteGate(HttpListenerResponse response)
        {
            SemaphoreSlim gate;
            lock (_gate)
            {
                if (!_eventWriteGates.TryGetValue(response, out gate!)) _eventWriteGates[response] = gate = new SemaphoreSlim(1, 1);
            }
            return gate;
        }

    }
}
