using System;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GlazeScratchpad
{
    public sealed class ScratchpadIpcRunner
    {
        private const int MaxMessageBytes = 8 * 1024 * 1024;
        private readonly string _ipcUri;
        private readonly Action<string> _onLog;

        public ScratchpadIpcRunner(string ipcUri, Action<string> onLog)
        {
            _ipcUri = string.IsNullOrWhiteSpace(ipcUri) ? "ws://127.0.0.1:6123" : ipcUri;
            _onLog = onLog;
        }

        public ScratchpadState Execute(ScratchpadOptions options, ScratchpadState currentState)
        {
            return ExecuteAsync(options, currentState).GetAwaiter().GetResult();
        }

        private async Task<ScratchpadState> ExecuteAsync(ScratchpadOptions options, ScratchpadState currentState)
        {
            using (CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(Math.Max(2000, options.SpawnTimeoutMs + 1500))))
            using (ClientWebSocket ws = new ClientWebSocket())
            {
                await ws.ConnectAsync(new Uri(_ipcUri), cts.Token).ConfigureAwait(false);

                string monitorsJson = await SendAndReceiveClientResponseAsync(ws, "query monitors", cts.Token).ConfigureAwait(false);
                GlazeTreeSnapshot tree = GlazeTreeParser.ParseMonitorsResponse(monitorsJson);
                if (tree == null)
                {
                    Log("Failed to parse query monitors response.");
                    return currentState ?? new ScratchpadState();
                }

                ScratchpadPlan plan = options.Action == ScratchpadAction.Stash
                    ? ScratchpadEngine.PlanStash(tree, currentState, options)
                    : ScratchpadEngine.PlanToggle(tree, currentState, options);

                for (int i = 0; i < plan.Commands.Count; i++)
                {
                    await SendAndReceiveClientResponseAsync(ws, plan.Commands[i], cts.Token).ConfigureAwait(false);
                }

                ScratchpadState finalState = plan.NextState;

                if (plan.ShouldSpawn && !string.IsNullOrWhiteSpace(plan.SpawnCommand))
                {
                    HashSet<string> knownIds = tree.CollectAllWindowIds();

                    await SendAndReceiveClientResponseAsync(ws, "sub -e window_managed", cts.Token).ConfigureAwait(false);
                    await SendAndReceiveClientResponseAsync(ws, "command shell-exec " + plan.SpawnCommand, cts.Token).ConfigureAwait(false);

                    string spawnedId = await WaitForNewManagedWindowIdAsync(ws, knownIds, options.SpawnTimeoutMs, cts.Token).ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(spawnedId))
                    {
                        ScratchpadPlan postPlan = ScratchpadEngine.PlanPostSpawn(spawnedId, finalState, options);
                        for (int i = 0; i < postPlan.Commands.Count; i++)
                        {
                            await SendAndReceiveClientResponseAsync(ws, postPlan.Commands[i], cts.Token).ConfigureAwait(false);
                        }
                        finalState = postPlan.NextState;
                    }
                    else
                    {
                        Log("Timed out waiting for spawned scratchpad window: " + plan.SpawnCommand);
                    }
                }

                try
                {
                    if (ws.State == WebSocketState.Open)
                    {
                        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None).ConfigureAwait(false);
                    }
                }
                catch
                {
                }

                return finalState;
            }
        }

        private static async Task<string> WaitForNewManagedWindowIdAsync(
            ClientWebSocket ws,
            HashSet<string> knownIds,
            int timeoutMs,
            CancellationToken outerCt)
        {
            using (CancellationTokenSource waitCts = CancellationTokenSource.CreateLinkedTokenSource(outerCt))
            {
                waitCts.CancelAfter(Math.Max(500, timeoutMs));
                try
                {
                    while (ws.State == WebSocketState.Open && !waitCts.IsCancellationRequested)
                    {
                        string msg = await ReceiveTextAsync(ws, waitCts.Token).ConfigureAwait(false);
                        if (msg == null)
                            return null;

                        string managedId = GlazeTreeParser.TryParseManagedWindowId(msg);
                        if (!string.IsNullOrEmpty(managedId) && !knownIds.Contains(managedId))
                        {
                            return managedId;
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                }
            }
            return null;
        }

        private static async Task<string> SendAndReceiveClientResponseAsync(
            ClientWebSocket ws,
            string command,
            CancellationToken ct)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(command);
            await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);

            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                string payload = await ReceiveTextAsync(ws, ct).ConfigureAwait(false);
                if (payload == null)
                    return null;

                if (payload.IndexOf("\"client_response\"", StringComparison.Ordinal) >= 0)
                    return payload;
            }

            return null;
        }

        private static async Task<string> ReceiveTextAsync(ClientWebSocket ws, CancellationToken ct)
        {
            byte[] buffer = new byte[8192];
            using (MemoryStream ms = new MemoryStream())
            {
                WebSocketReceiveResult result;
                bool overflow = false;

                do
                {
                    result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                        return null;

                    if (ms.Length + result.Count <= MaxMessageBytes)
                        ms.Write(buffer, 0, result.Count);
                    else
                        overflow = true;
                }
                while (!result.EndOfMessage);

                if (overflow || result.MessageType != WebSocketMessageType.Text)
                    return null;

                return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
            }
        }

        private void Log(string msg)
        {
            if (_onLog != null)
            {
                try { _onLog(msg); } catch { }
            }
        }
    }
}
