using System;
using System.Threading.Tasks;
using EmbedIO;
using EmbedIO.Routing;
using EmbedIO.WebApi;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

public class McpController : WebApiController
{
    [Route(HttpVerbs.Get, "/sse")]
    public async Task OpenSse()
    {
        HttpContext.Response.ContentType = "text/event-stream";
        HttpContext.Response.Headers.Add("Cache-Control", "no-cache");
        HttpContext.Response.Headers.Add("Connection", "keep-alive");

        var token = UnityMcpConfig.Cancellation.Token;

        var transport = new SseResponseStreamTransport(HttpContext.Response.OutputStream);
        var server = McpServer.Create(transport, UnityMcpConfig.Options);

        UnityMcpConfig.CurrentTransport = transport;

        try
        {
            // Run the MCP server over this SSE transport
            await server.RunAsync(token);
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown (Unity stopping or play mode ending)
        }
        finally
        {
            UnityMcpConfig.CurrentTransport = null;

            // Explicit async dispose, no 'await using' so we avoid IAsyncDisposable at compile time
            try
            {
                await server.DisposeAsync();
            }
            catch
            {
            }

            try
            {
                await transport.DisposeAsync();
            }
            catch
            {
            }
        }
    }

    [Route(HttpVerbs.Post, "/message")]
    public async Task PostMessage()
    {
        var transport = UnityMcpConfig.CurrentTransport;
        if (transport == null)
        {
            HttpContext.Response.StatusCode = 400;
            await HttpContext.SendStringAsync(
                "Connect to /mcp/sse before sending messages.",
                "text/plain",
                System.Text.Encoding.UTF8);
            return;
        }

        var token = UnityMcpConfig.Cancellation.Token;

        // Use EmbedIO's default JSON deserializer for IJsonRpcMessage
        var message = await HttpContext.GetRequestDataAsync<JsonRpcMessage>();
        if (message == null)
        {
            HttpContext.Response.StatusCode = 400;
            await HttpContext.SendStringAsync(
                "No message in request body.",
                "text/plain",
                System.Text.Encoding.UTF8);
            return;
        }

        await transport.OnMessageReceivedAsync(message, token);

        HttpContext.Response.StatusCode = 202;
        await HttpContext.SendStringAsync(
            "Accepted",
            "text/plain",
            System.Text.Encoding.UTF8);
    }
}
